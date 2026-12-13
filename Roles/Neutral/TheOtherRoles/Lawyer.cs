using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;
public sealed class Lawyer : RoleBase, ILateWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Lawyer),
            player => new Lawyer(player),
            CustomRoles.Lawyer,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuY + 500,
            SetupOptionItem,
            "弁護士",
            "#daa520",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );
    public Lawyer(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        HasImpostorVision = OptionHasImpostorVision.GetBool();
        KnowTargetRole = OptionKnowTargetRole.GetBool();
        TargetKnows = OptionTargetKnows.GetBool();
        PursuerGuardNum = OptionPursuerGuardNum.GetInt();

        Lawyers.Add(this);
        Holdings.Subscribe(CustomRoleManager.MarkOthers, GetMarkOthers);
        Holdings.SubscribeShared(CustomRoleManager.OnPlayerDeadOthers, OnPlayerDeadOthers);

        Target = null;
    }
    public override void OnDestroy()
    {
        Lawyers.Remove(this);

    }

    private static OptionItem OptionHasImpostorVision;
    private static OptionItem OptionKnowTargetRole;
    private static OptionItem OptionTargetKnows;
    private static OptionItem OptionPursuerGuardNum;
    enum OptionName
    {
        LawyerTargetKnows,
        LawyerKnowTargetRole,
        PursuerGuardNum
    }
    public static bool HasImpostorVision;
    private static bool KnowTargetRole;
    private static bool TargetKnows;
    public static int PursuerGuardNum;

    private static HashSet<Lawyer> Lawyers = new(15);
    private PlayerControl Target = null;
    public static CustomRoles[] AdditionalRoles => [CustomRoles.Pursuer];

    private static void SetupOptionItem()
    {
        OptionHasImpostorVision = BooleanOptionItem.Create(RoleInfo, GeneralOption.ImpostorVision, false, false);
        OptionKnowTargetRole = BooleanOptionItem.Create(RoleInfo, OptionName.LawyerKnowTargetRole, false, false);
        OptionTargetKnows = BooleanOptionItem.Create(RoleInfo, OptionName.LawyerTargetKnows, false, false);
        OptionPursuerGuardNum = IntegerOptionItem.Create(RoleInfo, OptionName.PursuerGuardNum, new(0, 20, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
    }
    public override void Add()
    {
        //ターゲット割り当て
        if (AmongUsClient.Instance.AmHost)
        {
            var rand = IRandom.Instance;
            var targetList = GetTargetList(false);
            if (targetList.Count == 0) targetList = GetTargetList(true);
            // 候補がいない時は依頼人なしのまま (例外で役職の配布を止めない)
            if (targetList.Count == 0)
            {
                Logger.Warn($"{Player.GetNameWithRole()}:依頼人の候補がいない", "Lawyer");
                return;
            }
            var SelectedTarget = targetList[rand.Next(targetList.Count)];
            Target = SelectedTarget;
            Logger.Info($"{Player.GetNameWithRole()}:{SelectedTarget.GetNameWithRole()}", "Lawyer");
        }
    }
    private List<PlayerControl> GetTargetList(bool includeLovers)
    {
        List<PlayerControl> targetList = new();
        foreach (var target in Main.AllPlayerControls)
        {
            if (Player == target) continue;
            if ((target.Is(CustomRoleTypes.Impostor) || target.IsCountedNeutralKiller()) &&
                (includeLovers || !target.Is(CustomRoles.Lovers))
            ) targetList.Add(target);
        }
        return targetList;
    }
    public override void ApplyGameOptions(IGameOptions opt) => opt.SetVision(HasImpostorVision);
    /// <summary>依頼人が追放以外で死んだら追跡者になる (追放された時は OnExileWrapUp で、生きていれば少し後に変わる)</summary>
    public static void OnPlayerDeadOthers(byte playerId, CustomDeathReason _)
    {
        if (playerId == CustomRoleManager.ExileWrapUpPlayerId) return;
        foreach (var lawyer in Lawyers.ToArray())
        {
            if (lawyer.Target?.PlayerId != playerId) continue;
            // 死んだ弁護士は弁護士のまま残す (死んでいても依頼人の勝ちに乗れる。追放の時と同じ)
            if (!lawyer.Player.IsAlive()) continue;

            // 同じ依頼人の弁護士が何人いても、全員変える
            lawyer.ChangeRole();
        }
    }
    public override bool KnowsRoleOf(PlayerControl seen, bool isMeeting) => KnowTargetRole && Target != null && seen.PlayerId == Target.PlayerId;
    public override string GetMark(PlayerControl seer, PlayerControl seen, bool _ = false)
    {
        //seenが省略の場合seer
        seen ??= seer;

        if (seer == Player && seen == Target)
            return Utils.ColorString(RoleInfo.RoleColor, "§");
        return string.Empty;
    }
    public string GetMarkOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;

        if (TargetKnows && seer == Target && seen == Target && Player.IsAlive())
            return Utils.ColorString(RoleInfo.RoleColor, "§");
        return string.Empty;
    }
    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (Player == null) return;
        if (Target != null && Target.PlayerId == exiled.PlayerId && Player.IsAlive())
        {
            _ = After(() => ChangeRole(), 0.5f, "LawyerChangeRoleByExile");
        }
    }

    public void ChangeRole()
    {
        Player.RpcSetCustomRole(CustomRoles.Pursuer);
        Utils.NotifyRoles();
    }
    /// <summary>勝者に依頼人がいれば、生きていれば単独勝利・死んでいれば追加勝利</summary>
    public void CheckLateWin()
    {
        // 勝者をリセットすると後の弁護士が依頼人の勝ちを見られないので、最初に呼ばれた人が全員分を決める
        if (CustomWinnerHolder.WinnerTeam == CustomWinner.Lawyer) return;
        var winners = Main.AllPlayerControls.Select(pc => pc.GetRoleClass() as Lawyer).Where(l => l != null && l.ClientWon).ToArray();
        if (winners.Length == 0) return;
        // 弁護士が生きている時 リセットして単独勝利
        // 今の勝者より勝利優先度が小さい時は奪えず、追加勝利になる
        var solo = winners.Any(l => l.Player.IsAlive()) && CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Lawyer, byte.MaxValue);
        foreach (var lawyer in winners)
        {
            CustomWinnerHolder.WinnerIds.Add(lawyer.Player.PlayerId);
            // 弁護士が死んでいる時 勝者と共に追加勝利
            if (!solo || !lawyer.Player.IsAlive()) CustomWinnerHolder.AdditionalWinnerRoles.Add(CustomRoles.Lawyer);
        }
    }
    private bool ClientWon => Target != null &&
        (CustomWinnerHolder.WinnerIds.Contains(Target.PlayerId) || CustomWinnerHolder.WinnerRoles.Contains(Target.GetCustomRole()));
}
