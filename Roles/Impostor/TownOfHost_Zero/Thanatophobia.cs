using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Core;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

public sealed class Thanatophobia : PortedRole, IImpostor, IUnaware
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Thanatophobia),
            player => new Thanatophobia(player),
            CustomRoles.Thanatophobia,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpL + 1500,
            SetupOptionItem,
            "tph",
            introSound: () => GetIntroSound(RoleTypes.Crewmate)
        );

    public Thanatophobia(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.False)
    { }

    private static OptionItem OptionNearTime;
    private static OptionItem OptionRange;
    private static OptionItem OptionKillsToRealize;
    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionCanVent;
    private static OptionItem OptionCanSabotage;
    private static OptionItem OptionKeepAutoKill;
    private enum OptionName
    {
        ThanatophobiaNearTime,
        ThanatophobiaRange,
        ThanatophobiaKillsToRealize,
        ThanatophobiaKillCooldown,
        ThanatophobiaCanVent,
        ThanatophobiaCanSabotage,
        ThanatophobiaKeepAutoKill,
    }

    private static void SetupOptionItem()
    {
        OptionNearTime = FloatOptionItem.Create(RoleInfo, OptionName.ThanatophobiaNearTime, new(0f, 999f, 0.5f), 25f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionRange = FloatOptionItem.Create(RoleInfo, OptionName.ThanatophobiaRange, new(0.25f, 10f, 0.25f), 1.5f, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionKillsToRealize = IntegerOptionItem.Create(RoleInfo, OptionName.ThanatophobiaKillsToRealize, new(1, 15, 1), 2, false)
            .SetValueFormat(OptionFormat.Times);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.ThanatophobiaKillCooldown, new(0f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, OptionName.ThanatophobiaCanVent, true, false);
        OptionCanSabotage = BooleanOptionItem.Create(RoleInfo, OptionName.ThanatophobiaCanSabotage, true, false);
        OptionKeepAutoKill = BooleanOptionItem.Create(RoleInfo, OptionName.ThanatophobiaKeepAutoKill, false, false);
    }

    private float nearTime;
    private int autoKills;
    private bool realized;

    public bool Unaware => !realized;
    public override CustomRoles Misidentify() => realized ? CustomRoles.NotAssigned : CustomRoles.Crewmate;
    public override RoleTypes? CurrentSelfRole => realized ? RoleTypes.Impostor : RoleTypes.Crewmate;
    public override RoleTypes? AfterMeetingRole => CurrentSelfRole;
    public override bool CanTask() => !realized;

    public bool CanBeLastImpostor => realized;
    public bool CanUseKillButton() => realized && Player.IsAlive();
    public bool CanUseImpostorVentButton() => realized && OptionCanVent.GetBool();
    public bool CanUseSabotageButton() => realized && OptionCanSabotage.GetBool();
    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();
    public override void ApplyGameOptions(IGameOptions opt) => opt.SetVision(realized);

    protected override void OnTick(float seconds)
    {
        if (!Player.IsAlive() || !GameStates.IsInTask || GameStates.CalledMeeting || GameStates.Intro || !MyState.HasSpawned) return;
        if (realized && !OptionKeepAutoKill.GetBool()) return;
        if (Player.inVent || FindNearest() is not { } target) return;
        nearTime += seconds;
        if (nearTime < OptionNearTime.GetFloat()) return;
        if (!Kill.Attempt(target, target, realKiller: Player)) { nearTime = 0f; return; }
        nearTime = 0f;
        autoKills++;
        Logger.Info($"{Player.GetNameWithRole()} が近くにいた {target.GetNameWithRole()} を自動でキルした ({autoKills}/{OptionKillsToRealize.GetInt()})", nameof(Thanatophobia));
        if (!realized && autoKills >= OptionKillsToRealize.GetInt()) After(Realize, 0.3f, "Thanatophobia.Realize", LateTaskUntil.Death);
    }

    private PlayerControl FindNearest()
    {
        PlayerControl best = null;
        var range = OptionRange.GetFloat();
        var from = Player.GetTruePosition();
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (Is(pc) || CustomNetObject.Is(pc) || pc.inVent || TempGhost.IsGhost(pc)) continue;
            var distance = Vector2.Distance(from, pc.GetTruePosition());
            if (distance > range) continue;
            range = distance;
            best = pc;
        }
        return best;
    }

    private void Realize()
    {
        if (realized || !Player.IsAlive()) return;
        realized = true;
        Logger.Info($"{Player.GetNameWithRole()} が自覚した", nameof(Thanatophobia));
        SendRoleInfoNextMeeting(Player.PlayerId);
        if (!GameStates.IsInTask || GameStates.CalledMeeting) return;
        RoleView.SendIfChanged(Player, Player, RoleTypes.Impostor);
        foreach (var mate in Main.AllAlivePlayerControls)
        {
            if (Is(mate) || !mate.Is(CustomRoleTypes.Impostor) || mate.IsLoneImpostor()) continue;
            RoleView.SendIfChanged(mate, Player, RoleTypes.Impostor);
            RoleView.SendIfChanged(Player, mate, RoleTypes.Impostor);
        }
        Player.ResetKillCooldown();
        Player.SyncSettings();
        Player.SetKillCooldown();
        Player.KillFlash();
        Utils.NotifyRoles();
    }

    public override bool OnCompleteTask()
    {
        if (!realized) After(() => Utils.NotifyRoles(SpecifySeer: Player), 0.2f, "Thanatophobia.Task");
        return true;
    }

    public override string GetProgressText(bool comms = false)
    {
        if (realized || Player.Data?.Tasks == null) return "";
        int all = Player.Data.Tasks.Count, done = 0;
        foreach (var task in Player.Data.Tasks) if (task.Complete) done++;
        if (all == 0) return "";
        return Utils.ColorString(comms ? Color.gray : done >= all ? Color.green : Color.yellow, $"({(comms ? "?" : done.ToString())}/{all})");
    }

    protected override void RoleNameAsSeen(PlayerControl seer, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
    {
        if (realized || seer == null || seer.IsAlive()) return;
        roleText += $"({Utils.ColorString(RoleInfo.RoleColor, Utils.GetRoleName(CustomRoles.Thanatophobia))})";
    }
}
