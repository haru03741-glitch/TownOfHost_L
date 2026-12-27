using AmongUs.GameOptions;
using Hazel;
using UnityEngine;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

public sealed class HathorSekhmet : PortedRole, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(HathorSekhmet),
            player => new HathorSekhmet(player),
            CustomRoles.HathorSekhmet,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 95300,
            SetupOptionItem,
            "Hs",
            "#d8ad32",
            introSound: () => GetIntroSound(RoleTypes.Crewmate),
            countType: CountTypes.None,
            isDesyncImpostor: true
        );

    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionSuicideAfterKillingImpostor;

    public static float KillCooldown => OptionKillCooldown?.GetFloat() ?? 35f;
    private static bool SuicideAfterKillingImpostor => OptionSuicideAfterKillingImpostor?.GetBool() ?? true;

    private bool IsSekhmet;
    private bool? WinningAsSekhmet;

    private static readonly Color HathorColor = Utils.GetRoleColor(CustomRoles.Crewmate);
    private static readonly Color SekhmetColor = Utils.GetRoleColor(CustomRoles.Impostor);

    public HathorSekhmet(PlayerControl player)
        : base(RoleInfo, player, () => HasTask.ForRecompute)
    {
        IsSekhmet = false;
        WinningAsSekhmet = null;
    }

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 1f), 35f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionSuicideAfterKillingImpostor = BooleanOptionItem.Create(RoleInfo, "HathorSekhmetSuicideAfterKillingImpostor", true, false);
    }

    public override RoleTypes? AfterMeetingRole => IsSekhmet ? RoleTypes.Impostor : RoleTypes.Crewmate;

    bool IKiller.CanKill => IsSekhmet;
    bool IKiller.CanUseKillButton() => Player.IsAlive() && IsSekhmet;
    float IKiller.CalculateKillCooldown() => KillCooldown;
    bool IKiller.CanUseSabotageButton() => false;
    bool IKiller.CanUseImpostorVentButton() => false;

    public override void ApplyGameOptions(IGameOptions opt)
    {
        if (IsSekhmet)
            AURoleOptions.KillCooldown = KillCooldown;
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || WinningAsSekhmet.HasValue) return;

        IsSekhmet = !IsSekhmet;
        var nextBaseRole = IsSekhmet ? RoleTypes.Impostor : RoleTypes.Crewmate;
        Player.RpcSetRole(nextBaseRole, true);
        Player.MarkDirtySettings();
        Utils.MarkEveryoneDirtySettings();
        Player.RpcResetAbilityCooldown(sync: true);

        After(
            () =>
            {
                if (AmongUsClient.Instance.AmHost && Player != null && Player.IsAlive())
                    Utils.NotifyRoles(NoCache: true, ForceLoop: true);
            },
            Main.LagTime,
            "HathorSekhmet.SwitchDivinity");
    }

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (!AmongUsClient.Instance.AmHost || !IsSekhmet || !SuicideAfterKillingImpostor) return;
        if (info.AttemptTarget == null || !info.AttemptTarget.GetCustomRole().IsImpostor()) return;

        LockWinningPhase();
        var state = PlayerState.GetByPlayerId(Player.PlayerId);
        if (state != null) state.DeathReason = CustomDeathReason.Suicide;
        Kill.Suicide(Player);
    }

    public override void OnMurderPlayerAsTarget(MurderInfo info)
        => LockWinningPhase();

    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (exiled?.PlayerId == Player.PlayerId)
            LockWinningPhase();
    }

    private void LockWinningPhase()
    {
        if (WinningAsSekhmet.HasValue) return;
        WinningAsSekhmet = IsSekhmet;
        if (AmongUsClient.Instance.AmHost) { }
    }

    public override void CheckWinner(GameOverReason reason)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (CustomWinnerHolder.CantWinPlayerIds.Contains(Player.PlayerId)) return;

        bool winsAsSekhmet = WinningAsSekhmet ?? IsSekhmet;
        bool shouldAddWin = winsAsSekhmet
            ? CustomWinnerHolder.WinnerTeam is not (CustomWinner.Default or CustomWinner.Draw or CustomWinner.None or CustomWinner.Crewmate)
            : CustomWinnerHolder.WinnerTeam is CustomWinner.Crewmate;

        if (!shouldAddWin) return;

        CustomWinnerHolder.AdditionalWinnerRoles.Add(CustomRoles.HathorSekhmet);
        CustomWinnerHolder.WinnerIds.Add(Player.PlayerId);
    }

    public override void OverrideShowMainRoleText(ref Color roleColor, ref string roleText)
    {
        roleColor = IsSekhmet ? SekhmetColor : HathorColor;
        roleText = GetString(IsSekhmet ? "Sekhmet" : "Hathor");
    }

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(IsSekhmet ? SekhmetColor : HathorColor, GetString(IsSekhmet ? "HathorSekhmetNeutralMark" : "HathorSekhmetCrewMark"));

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seen.PlayerId != Player.PlayerId || isForMeeting) return "";

        string key = IsSekhmet ? "SekhmetIntro" : "HathorIntro";
        return isForHud ? GetString(key) : $"<size=60%>{GetString(key)}</size>";
    }

}
