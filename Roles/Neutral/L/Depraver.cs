using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Modules;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

// デプラバー: 君の愛を僕のものに。強奪: 会議で自分に投票してから相手に投票する。相手がラバーズなら、その仲を切って自分と相手をラバーズにする。
// 相手の元のラバーズは死ぬ (死因 自殺・設定)。相手がラバーズでなければ失敗して、決めた役職になる。
// 執着: 強奪の後は、自分へのキルを何度でも防ぐ。防ぐと、キルした人と自分に知らせる。防いだ回数だけキルできる。占いの結果はクルー。
public sealed class Depraver : RoleBase, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Depraver),
            player => new Depraver(player),
            CustomRoles.Depraver,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuL + 100,
            SetupOptionItem,
            "dpv",
            "#d6457e",
            isDesyncImpostor: true
        );

    public Depraver(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.False)
    {
        killCooldown = OptionKillCooldown.GetFloat();
        Holdings.Subscribe(CustomRoleManager.LowerOthers, GetLowerOthers);
    }

    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionPartnerDies;
    private static OptionItem OptionFailRole;
    private enum OptionName
    {
        DepraverPartnerDies,
        DepraverFailRole,
    }

    // 失敗した時の役職 (元の既定はカウントキラー。この MOD には無いので、ここにある役職から選ぶ)
    private static readonly CustomRoles[] FailRoles = [CustomRoles.Opportunist, CustomRoles.Jester, CustomRoles.Crewmate];

    private static float killCooldown;
    private bool obsessed;
    private int killsLeft;

    // キルを防がれた知らせを出す人と、消す時刻
    private static readonly Dictionary<byte, float> blockedNotice = new();
    [GameModuleInitializer]
    public static void Init() => blockedNotice.Clear();

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 1f), 35f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionPartnerDies = BooleanOptionItem.Create(RoleInfo, OptionName.DepraverPartnerDies, true, false);
        OptionFailRole = StringOptionItem.Create(RoleInfo, OptionName.DepraverFailRole, FailRoles.Select(r => r.ToString()).ToArray(), 0, false);
    }

    public override CustomRoles TellResults(PlayerControl player) => CustomRoles.Crewmate;

    public bool CanKill => obsessed && killsLeft > 0;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;
    public float CalculateKillCooldown() => killCooldown;
    public override RoleTypes? AfterMeetingRole => CanKill ? RoleTypes.Impostor : RoleTypes.Crewmate;

    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !Player.IsAlive() || obsessed || !SelfVoteManager.Canuseability()) return true;
        var pick = SelfVoteManager.SelfVotePick(Player, votedForId, "Mode.Depraver", "Vote.Depraver");
        if (pick == SelfVoteManager.PickResult.Pass) return true;
        if (pick == SelfVoteManager.PickResult.Cancel) return false;
        var target = Utils.GetPlayerById(votedForId);
        if (target == null || !target.IsAlive() || Is(target)) return false;
        Steal(target);
        return false;
    }

    private void Steal(PlayerControl target)
    {
        if (!target.Is(CustomRoles.Lovers))
        {
            var role = FailRoles[Mathf.Clamp(OptionFailRole.GetValue(), 0, FailRoles.Length - 1)];
            Logger.Info($"{Player.GetNameWithRole()} の強奪は失敗 ({target.GetNameWithRole()} はラバーズでない) → {role}", nameof(Depraver));
            Utils.SendMessage(string.Format(GetString("DepraverFailed"), target.GetRealName(), Utils.GetRoleName(role)), Player.PlayerId, Utils.ColorString(RoleInfo.RoleColor, GetString("Depraver")));
            _ = After(() => Player.RpcChangeRole(role), 0.5f, "Depraver Fail");
            return;
        }
        var partners = Lovers.playersList.Where(pc => pc != null && pc.PlayerId != target.PlayerId && !Is(pc)).ToList();
        foreach (var partner in partners)
        {
            Lovers.playersList.Remove(partner);
            PlayerState.GetByPlayerId(partner.PlayerId).RemoveSubRole(CustomRoles.Lovers);
            if (OptionPartnerDies.GetBool() && partner.IsAlive())
            {
                PlayerState.GetByPlayerId(partner.PlayerId).DeathReason = CustomDeathReason.Suicide;
                partner.SetRealKiller(partner);
                MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Suicide, partner.PlayerId);
            }
            // 生き残る相手には、ラバーズの勝ち方を失ったことを知らせる
            else if (partner.IsAlive())
                Utils.SendMessage(GetString("DepraverPartnerLost"), partner.PlayerId, Utils.ColorString(Utils.GetRoleColor(CustomRoles.Lovers), GetString("Lovers")));
        }
        PlayerState.GetByPlayerId(Player.PlayerId).SetSubRole(CustomRoles.Lovers);
        Lovers.Add(Player.PlayerId);
        obsessed = true;
        Logger.Info($"{Player.GetNameWithRole()} が {target.GetNameWithRole()} を強奪した", nameof(Depraver));
        Utils.SendMessage(string.Format(GetString("DepraverStole"), target.GetRealName()), Player.PlayerId, Utils.ColorString(RoleInfo.RoleColor, GetString("Depraver")));
        Utils.NotifyRoles();
    }

    // 執着: 強奪の後は自分へのキルを何度でも防ぐ
    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        if (!obsessed || info.IsSuicide) return true;
        var killer = info.AttemptKiller;
        killer.RpcProtectedMurderPlayer(Player);
        killer.SetKillCooldown();
        killsLeft++;
        blockedNotice[killer.PlayerId] = Time.time + 4f;
        blockedNotice[Player.PlayerId] = Time.time + 4f;
        if (killsLeft == 1 && GameStates.IsInTask) RoleView.SendIfChanged(Player, Player, RoleTypes.Impostor);
        Player.SetKillCooldown();
        Logger.Info($"{Player.GetNameWithRole()} が {killer.GetNameWithRole()} のキルを防いだ (キル {killsLeft} 回)", nameof(Depraver));
        Utils.NotifyRoles(SpecifySeer: killer);
        Utils.NotifyRoles(SpecifySeer: Player);
        _ = After(() =>
        {
            Utils.NotifyRoles(SpecifySeer: killer);
            Utils.NotifyRoles(SpecifySeer: Player);
        }, 4.1f, "Depraver Notice");
        return false;
    }

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (info.IsSuicide) return;
        killsLeft--;
        if (killsLeft <= 0 && GameStates.IsInTask) RoleView.SendIfChanged(Player, Player, RoleTypes.Crewmate);
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    private string GetLowerOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting, bool isForHud)
    {
        seen ??= seer;
        if (isForMeeting || seer != seen || !blockedNotice.TryGetValue(seer.PlayerId, out var until) || Time.time >= until) return "";
        var key = Is(seer) ? "DepraverBlockedSelf" : "DepraverBlockedKiller";
        return Utils.ColorString(RoleInfo.RoleColor, GetString(key));
    }

    public override int? UsesRemaining => obsessed ? killsLeft : null;
    public override string GetProgressText(bool comms = false)
        => obsessed ? Utils.ColorString(killsLeft > 0 ? RoleInfo.RoleColor : Color.gray, $"({killsLeft})") : "";

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || !Is(seen) || obsessed || !Player.IsAlive()) return "";
        return GetString("DepraverVote").Color(RoleInfo.RoleColor);
    }
}
