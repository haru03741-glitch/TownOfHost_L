using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Core.Win;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

// シフトアプロウ: 有利な陣営に寝返ろう。視界に人がいるとベントのクールが上がり、いないと下がる。
// ベントのクールの値で陣営が変わる (名前の横に C / N / M)。ターンの始めにベントのクールを決めた値に戻す。会議の時の陣営で固まる。
// 勝利: クルーの時はクルーに、インポスターの時はインポスターに追加で勝つ。第三陣営の時は勝てない。第三陣営の時だけキルできる (設定)。
public sealed class ShiftApprove : RoleBase, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(ShiftApprove),
            player => new ShiftApprove(player),
            CustomRoles.ShiftApprove,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuL + 200,
            SetupOptionItem,
            "sap",
            "#8fbc8f",
            isDesyncImpostor: true,
            winTakeOvers: [new(WinTakeOverStage.AfterSoloWins, 0, (ref GameOverReason reason, CustomWinner team) => AddWin(team))]
        );

    public ShiftApprove(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.False)
    {
        ventCooldown = OptionStartCooldown.GetFloat();
        fixedSide = SideOf(ventCooldown);
    }

    private static OptionItem OptionMaxCooldown;
    private static OptionItem OptionCrewMax;
    private static OptionItem OptionNeutralMax;
    private static OptionItem OptionStartCooldown;
    private static OptionItem OptionTurnStartCooldown;
    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionNeutralCanKill;
    private enum OptionName
    {
        ShiftApproveMaxCooldown,
        ShiftApproveCrewMax,
        ShiftApproveNeutralMax,
        ShiftApproveStartCooldown,
        ShiftApproveTurnStartCooldown,
        ShiftApproveNeutralCanKill,
    }

    public enum Side { Crew, Neutral, Impostor }

    private float ventCooldown;
    private Side side;
    private Side fixedSide;
    private float tick;
    private bool killView;

    private static void SetupOptionItem()
    {
        OptionMaxCooldown = FloatOptionItem.Create(RoleInfo, OptionName.ShiftApproveMaxCooldown, new(0f, 255f, 1f), 45f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCrewMax = FloatOptionItem.Create(RoleInfo, OptionName.ShiftApproveCrewMax, new(0f, 255f, 1f), 14f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionNeutralMax = FloatOptionItem.Create(RoleInfo, OptionName.ShiftApproveNeutralMax, new(0f, 255f, 1f), 29f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionStartCooldown = FloatOptionItem.Create(RoleInfo, OptionName.ShiftApproveStartCooldown, new(0f, 255f, 1f), 22f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionTurnStartCooldown = FloatOptionItem.Create(RoleInfo, OptionName.ShiftApproveTurnStartCooldown, new(0f, 255f, 1f), 22f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 1f), 35f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionNeutralCanKill = BooleanOptionItem.Create(RoleInfo, OptionName.ShiftApproveNeutralCanKill, true, false);
    }

    private static Side SideOf(float value)
    {
        if (value <= OptionCrewMax.GetFloat()) return Side.Crew;
        if (value <= OptionNeutralMax.GetFloat()) return Side.Neutral;
        return Side.Impostor;
    }

    public override void Add() => side = SideOf(ventCooldown);

    public bool CanKill => side == Side.Neutral && OptionNeutralCanKill.GetBool();
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;
    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();
    public override RoleTypes? AfterMeetingRole => CanKill ? RoleTypes.Impostor : RoleTypes.Engineer;

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = Mathf.Max(0.1f, ventCooldown);
        AURoleOptions.EngineerInVentMaxTime = 0f;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || !GameStates.IsInTask) return;
        tick += Time.fixedDeltaTime;
        if (tick < 1f) return;
        tick -= 1f;

        // 視界に人がいるか (自分の視界の広さの中)
        var range = 5f * Main.NormalOptions.CrewLightMod;
        var seesSomeone = Main.AllAlivePlayerControls.Any(pc => !Is(pc)
            && Vector2.Distance(pc.transform.position, Player.transform.position) <= range
            && !PhysicsHelpers.AnythingBetween(Player.GetTruePosition(), pc.GetTruePosition(), Constants.ShipOnlyMask, false));
        var max = OptionMaxCooldown.GetFloat();
        ventCooldown = Mathf.Clamp(ventCooldown + (seesSomeone ? 1f : -1f), 0f, max);
        Player.MarkDirtySettings();

        var now = SideOf(ventCooldown);
        if (now == side) return;
        side = now;
        // 第三陣営の時だけキルのボタンを出す
        var wantKill = CanKill;
        if (wantKill != killView)
        {
            killView = wantKill;
            RoleView.SendIfChanged(Player, Player, wantKill ? RoleTypes.Impostor : RoleTypes.Engineer);
            if (wantKill) Player.SetKillCooldown();
        }
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    // 会議の時の陣営で固める
    public override void OnStartMeeting() => fixedSide = side;

    public override void AfterMeetingTasks()
    {
        ventCooldown = OptionTurnStartCooldown.GetFloat();
        side = SideOf(ventCooldown);
        killView = CanKill;
        Player.MarkDirtySettings();
    }

    private static bool AddWin(CustomWinner team)
    {
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.GetRoleClass() is not ShiftApprove sa) continue;
            var wins = (sa.fixedSide == Side.Crew && team == CustomWinner.Crewmate)
                || (sa.fixedSide == Side.Impostor && team == CustomWinner.Impostor);
            if (!wins || !CustomWinnerHolder.WinnerTeam.Equals(team)) continue;
            CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
            CustomWinnerHolder.CantWinPlayerIds.Remove(pc.PlayerId);
            CustomWinnerHolder.AdditionalWinnerRoles.Add(CustomRoles.ShiftApprove);
        }
        return false;
    }

    private string SideMark(Side s) => s switch
    {
        Side.Crew => Utils.ColorString(Palette.CrewmateBlue, "C"),
        Side.Neutral => Utils.ColorString(Color.gray, "N"),
        _ => Utils.ColorString(Palette.ImpostorRed, "M"),
    };

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!Is(seer) || !Is(seen)) return "";
        return SideMark(isForMeeting ? fixedSide : side);
    }
}
