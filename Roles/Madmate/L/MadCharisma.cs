using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Madmate;

// マッドカリスマ: 集合の号令。キルボタンで相手をマークし、ファントムのボタンで、マークした全員と自分を、押した所から一番近いベントへ飛ばす (マークは消える)。
// 空集合: 誰もマークせずにファントムのボタンを押すと、全員を一番近いベントへ飛ばして自殺する。
// 飛ばされても知らせない。飛ばすボタンにクールは無い。マークは決めたターンだけ会議の後に持ち越せる (設定)。
public sealed class MadCharisma : RoleBase, IKiller, IUsePhantomButton, IKillFlashSeeable, IDeathReasonSeeable
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadCharisma),
            player => new MadCharisma(player),
            CustomRoles.MadCharisma,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.MadL + 200,
            SetupOptionItem,
            "mch",
            "#ff1919",
            isDesyncImpostor: true,
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );

    public MadCharisma(PlayerControl player)
    : base(RoleInfo, player)
    {
        markCooldown = OptionMarkCooldown.GetFloat();
        carryOver = OptionCarryOver.GetBool();
        carryTurns = OptionCarryTurns.GetInt();
    }

    private static OptionItem OptionMarkCooldown;
    private static OptionItem OptionCarryOver;
    private static OptionItem OptionCarryTurns;
    private enum OptionName
    {
        MadCharismaMarkCooldown,
        MadCharismaCarryOver,
        MadCharismaCarryTurns,
    }

    private static float markCooldown;
    private static bool carryOver;
    private static int carryTurns;

    // マークした人と、持ち越した会議の数
    private readonly Dictionary<byte, int> marked = new();

    private static void SetupOptionItem()
    {
        OptionMarkCooldown = FloatOptionItem.Create(RoleInfo, OptionName.MadCharismaMarkCooldown, new(0.5f, 180f, 0.5f), 15f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCarryOver = BooleanOptionItem.Create(RoleInfo, OptionName.MadCharismaCarryOver, true, false);
        OptionCarryTurns = IntegerOptionItem.Create(RoleInfo, OptionName.MadCharismaCarryTurns, new(1, 99, 1), 2, false)
            .SetValueFormat(OptionFormat.Turns).SetParent(OptionCarryOver);
        Options.SetUpAddOnOptions(RoleInfo.RoleName, RoleInfo.Tab);
    }

    public bool? CheckKillFlash(MurderInfo info) => Options.MadmateCanSeeKillFlash.GetBool();
    public bool CheckSeeDeathReason(PlayerControl seen) => Options.MadmateCanSeeDeathReason.GetBool();
    public override CustomRoles TellResults(PlayerControl player) => Options.MadTellOpt();

    public float CalculateKillCooldown() => markCooldown;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;
    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("MadCharismaMarkButtonText");
        return true;
    }
    public override string GetAbilityButtonText() => GetString("MadCharismaGatherButtonText");
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = 0.1f;
        AURoleOptions.PhantomDuration = 1f;
    }

    // キルボタンはマークするだけ
    public bool OnCheckMurderBeforeGuards(MurderInfo info)
    {
        var target = info.AttemptTarget;
        if (!marked.ContainsKey(target.PlayerId)) marked[target.PlayerId] = 0;
        Player.SetKillCooldown();
        Utils.NotifyRoles(SpecifySeer: Player);
        return false;
    }

    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        // 押しても、キルボタンのクールは変えない
        AdjustKillCooldown = true;
        ResetCooldown = true;
        if (!Player.IsAlive() || ShipStatus.Instance == null) return;
        var vent = ShipStatus.Instance.AllVents.OrderBy(v => Vector2.Distance(Player.transform.position, v.transform.position)).FirstOrDefault();
        if (vent == null) return;

        // マークした人が死んだだけでは空集合にしない
        var empty = marked.Count == 0;
        var targets = empty
            ? Main.AllAlivePlayerControls.ToList()
            : marked.Keys.Select(Utils.GetPlayerById).Where(pc => pc != null && pc.IsAlive()).Append(Player).ToList();
        marked.Clear();
        foreach (var pc in targets.Distinct()) Gather(pc, vent.Id, Time.time + WaitForLanding);
        Logger.Info($"{Player.GetNameWithRole()} が {(empty ? "空集合" : "集合")} を使った ({targets.Count} 人)", nameof(MadCharisma));
        if (empty)
        {
            MyState.DeathReason = CustomDeathReason.Suicide;
            Player.SetRealKiller(Player);
            _ = After(() => { if (Player.IsAlive()) Kill.Suicide(Player); }, 0.3f, "MadCharisma EmptySet");
        }
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    // 梯子・ジップライン・昇降機から降りるのを待つ長さ
    private const float WaitForLanding = 12f;

    // 梯子・ジップライン・昇降機の途中は飛ばせないので、降りてから飛ばす
    private static void Gather(PlayerControl pc, int ventId, float until)
    {
        if (pc == null || pc.Data == null || pc.Data.Disconnected || !pc.IsAlive()) return;
        if (pc.onLadder || pc.inMovingPlat || pc.MyPhysics.Animations.IsPlayingAnyLadderAnimation())
        {
            if (Time.time < until)
                _ = new LateTask(() =>
                {
                    if (GameStates.IsInTask && !GameStates.InMeetingUntilRevert && !GameEndChecker.EndingStarted) Gather(pc, ventId, until);
                }, 0.2f, "MadCharisma.Gather");
            return;
        }
        pc.MyPhysics.RpcExitVent(ventId);
    }

    public override void OnStartMeeting()
    {
        if (!carryOver) { marked.Clear(); return; }
        foreach (var id in marked.Keys.ToArray())
        {
            marked[id]++;
            if (marked[id] > carryTurns) marked.Remove(id);
        }
    }

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!Is(seer) || !marked.ContainsKey(seen.PlayerId)) return "";
        return Utils.ColorString(RoleInfo.RoleColor, "◎");
    }
}
