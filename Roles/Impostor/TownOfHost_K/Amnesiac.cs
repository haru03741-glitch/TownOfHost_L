using AmongUs.GameOptions;
using System.Linq;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;
using Hazel;

namespace TownOfHostL.Roles.Impostor;

public sealed class Amnesiac : PortedRole, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Amnesiac),
            player => new Amnesiac(player),
            CustomRoles.Amnesiac,
            () => PetModeSwitch.Enabled ? RoleTypes.Crewmate : RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)TownOfHostL.Options.offsetId.Hamo + 2200,
            SetupCustomOption,
            "am",
            "#f8cd46",
            introSound: () => GetIntroSound(RoleTypes.Crewmate),
            flags: RoleFlags.LoneImpostor
        );
    public Amnesiac(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => Sheriff.RequiresTasks ? HasTask.ForRecompute : HasTask.False
    )
    {
        CantKillImpostor = OptCantKillImpostor.GetBool();
        MatchSettingstoSheriff = OptMatchSettingstoSheriff.GetBool();
        CanRealize = OptRealize.GetBool();
        ImpNeedtoKill = OptImpNeedtoKill.GetBool();
        NeedtoKill = OptNeedtoKill.GetBool();
        KillsRequired = OptKillsRequired.GetInt();
        CanUseVent = OptCanUseVent.GetBool();
        CanUseSabotage = OptCanUseSabotage.GetBool();
        IsWolf = OptIsWolfBoy.GetBool();
        ShShotLimit = IsWolf ? WolfBoy.ShotLimitOpt.GetInt() : Sheriff.ShotLimitOpt.GetInt();
        ShKillCooldown = IsWolf ? WolfBoy.KillCooldown.GetFloat() : Sheriff.KillCooldown.GetFloat();
        ShCanKillAllAlive = IsWolf ? WolfBoy.CanKillAllAlive.GetBool() : Sheriff.CanKillAllAlive.GetBool();
        IsNeedLastImpostor = OptNeedtoLastImpostor.GetBool();

        Realized = false;
        KillCount = 0;
        mode = new PetModeSwitch(player);
    }
    readonly PetModeSwitch mode;
    public override RoleTypes? CurrentSelfRole => mode.SelfRole;
    public override void Add()
    {
        SetPetAction(() => { if (!Realized) mode.Toggle(); });
        mode.Start();
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (PetModeSwitch.Enabled && !Realized && Player.IsAlive()) mode.Set(true);
    }
    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost || !PetModeSwitch.Enabled || !Player.IsAlive()) return;
        After(() => { if (Player.IsAlive()) mode.Set(!Realized && mode.TaskMode); }, Main.LagTime + 0.5f, "Amnesiac.Mode");
    }

    static OptionItem OptCantKillImpostor;
    static OptionItem OptMatchSettingstoSheriff;
    static OptionItem OptRealize;
    static OptionItem OptImpNeedtoKill;
    static OptionItem OptNeedtoKill;
    static OptionItem OptKillsRequired;
    static OptionItem OptCanUseVent;
    static OptionItem OptCanUseSabotage;
    static OptionItem OptNeedtoLastImpostor;
    static OptionItem OptIsWolfBoy;
    static OptionItem OptRealizedKillCooldown;
    static AssignOptionItem OptRealizedRole;
    static AssignOptionItem OptRealizedAddons;
    public static bool CantKillImpostor;
    public static bool MatchSettingstoSheriff;
    public static bool CanRealize;
    public static bool ImpNeedtoKill;
    public static bool NeedtoKill;
    public static int KillsRequired;
    public static bool CanUseVent;
    public static bool CanUseSabotage;
    public static int ShShotLimit;
    public static float ShKillCooldown;
    public static bool ShCanKillAllAlive;
    public static bool IsWolf;
    static bool IsNeedLastImpostor;

    public bool Realized;
    public int KillCount;

    enum Options
    {
        AmnesiacCantKillImpostor,
        AmnesiacMatchSettingstoSheriff,
        AmnesiacRealize,//←がONの状態での追加設定↓
        AmnesiacImpNeedtoKill,
        AmnesiacNeedtoKill,
        AmnesiacKillsRequired,
        AmnesiacNeedtoLastImpostor,
        AmnesiacCanUseVent,
        AmnesiacCanUseSabotage,
        AmnesiacIsWolfboy,
        AmnesiacRealizedKillCooldown,
        AmnesiacRealizedRole,
        AmnesiacRealizedAddons
    }

    public static void SetupCustomOption()
    {
        OptCantKillImpostor = BooleanOptionItem.Create(RoleInfo, Options.AmnesiacCantKillImpostor, true, false);
        OptMatchSettingstoSheriff = BooleanOptionItem.Create(RoleInfo, Options.AmnesiacMatchSettingstoSheriff, true, false);
        OptRealize = BooleanOptionItem.Create(RoleInfo, Options.AmnesiacRealize, false, false);
        OptImpNeedtoKill = BooleanOptionItem.Create(RoleInfo, Options.AmnesiacImpNeedtoKill, false, false, OptRealize);
        OptNeedtoKill = BooleanOptionItem.Create(RoleInfo, Options.AmnesiacNeedtoKill, false, false, OptRealize);
        OptKillsRequired = IntegerOptionItem.Create(RoleInfo, Options.AmnesiacKillsRequired, new(1, 6, 1), 2, false, OptNeedtoKill);
        OptNeedtoLastImpostor = BooleanOptionItem.Create(RoleInfo, Options.AmnesiacNeedtoLastImpostor, false, false, OptRealize);
        OptCanUseVent = BooleanOptionItem.Create(RoleInfo, Options.AmnesiacCanUseVent, false, false, OptRealize);
        OptCanUseSabotage = BooleanOptionItem.Create(RoleInfo, Options.AmnesiacCanUseSabotage, false, false, OptRealize);
        OptIsWolfBoy = BooleanOptionItem.Create(RoleInfo, Options.AmnesiacIsWolfboy, false, false);
        OptRealizedKillCooldown = FloatOptionItem.Create(RoleInfo, Options.AmnesiacRealizedKillCooldown, new(0f, 180f, 0.5f), 0f, false, OptRealize)
            .SetValueFormat(OptionFormat.Seconds)
            .SetZeroNotation(OptionZeroNotation.Hyphen);
        // 思い出した後に変わる役職(その役職の能力が使える)。選ばなければ記憶喪失者のまま。何個か選んだ時はその中からランダム
        OptRealizedRole = AssignOptionItem.Create(RoleInfo, Options.AmnesiacRealizedRole, 0, false, OptRealize, imp: true, notassing: CustomRoles.Amnesiac);
        // 思い出した時に付く属性(スタックのように何個でも)
        OptRealizedAddons = AssignOptionItem.Create(RoleInfo, Options.AmnesiacRealizedAddons, 0, false, OptRealize, addon: true, notassing: Fortuner.RemoveAddon);
        SaruWarningOption.AddTo(RoleInfo);
    }

    public float CalculateKillCooldown()
    {
        if (MatchSettingstoSheriff && !Realized) return ShKillCooldown;
        // 思い出した後は、設定があればそのキルクール
        if (Realized && OptRealizedKillCooldown != null && OptRealizedKillCooldown.GetFloat() > 0f) return OptRealizedKillCooldown.GetFloat();
        return TownOfHostL.Options.DefaultKillCooldown;
    }

    public bool CanUseImpostorVentButton() => Realized && CanUseVent;
    public bool CanUseSabotageButton() => Realized && CanUseSabotage;
    public bool CanUseKillButton()
    {
        if (!Player.IsAlive()) return false;
        if (!Realized && mode.TaskMode) return false; // タスクモード中はキルできない
        if (!MatchSettingstoSheriff || Realized) return true;
        return ShCanKillAllAlive || GameStates.AlreadyDied;
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(Realized || (MatchSettingstoSheriff && IsWolf && WolfBoy.ImpostorVision.GetBool()));
    }

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;
        if (!Is(killer)) return;

        if (CantKillImpostor && (target.GetCustomRole().IsImpostor() || target.GetCustomRole() is CustomRoles.Egoist))
            info.DoKill = false;
        if (CanRealize && ImpNeedtoKill && !Realized)
            Realize();
    }
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;
        if (!Is(killer)) return;

        KillCount++;
        if (CanRealize && NeedtoKill && !Realized && KillCount >= KillsRequired)
            Realize();
    }

    private void Realize()
    {
        Realized = true;

        var clientId = Player.GetClientId();
        foreach (var pc in Main.AllPlayerControls)
        {
            var role = pc.GetCustomRole();
            if (!role.IsImpostor() && role is not CustomRoles.Egoist) continue;

            RoleTypes roleTypes = role.GetRoleTypes();
            if (!pc.IsAlive()) roleTypes = RoleTypes.ImpostorGhost;
            pc.RpcSetRoleDesync(roleTypes, clientId);
        }

        SendRoleInfoNextMeeting(Player.PlayerId);
        if (PetModeSwitch.Enabled) mode.Set(false); // 思い出したらキルモードに固定
        Player.SetKillCooldown();
        Utils.NotifyRoles();
        GiveRealizedRoles();
    }

    // 思い出した時の属性と役職。キルの判定の途中で役職を変えると処理が壊れるので、少し待ってから変える
    private void GiveRealizedRoles()
    {
        var pc = Player;
        var addons = OptRealizedAddons?.GetNowRoleValue()?.ToArray() ?? new CustomRoles[0];
        var roles = OptRealizedRole?.GetNowRoleValue()?.Where(r => r is not CustomRoles.Amnesiac && r < CustomRoles.NotAssigned).ToArray() ?? new CustomRoles[0];
        if (addons.Length == 0 && roles.Length == 0) return;
        var role = roles.Length == 0 ? CustomRoles.NotAssigned : roles[IRandom.Instance.Next(roles.Length)];
        _ = new LateTask(() =>
        {
            if (pc == null || !pc.IsAlive() || !GameStates.IsInTask) return;
            if (role is not CustomRoles.NotAssigned)
            {
                pc.RpcChangeRole(role);
                Logger.Info($"{pc.Data.PlainName()} は思い出して {role} になった", "Amnesiac");
            }
            foreach (var addon in addons)
            {
                if (!pc.GivableAddons().Contains(addon)) continue;
                pc.RpcChangeRole(addon);
            }
            Utils.NotifyRoles();
        }, 0.5f, "Amnesiac.Realized", true);
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || Realized || !player.IsAlive() || !IsNeedLastImpostor || !MyState.HasSpawned) return;

        if (Main.AliveImpostorCount is 1)
        {
            Realize();
        }
    }

    protected override void RoleNameAsSeen(PlayerControl seer, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
    {
        seer ??= Player;
        if (seer.GetCustomRole().IsImpostor() || seer.Is(CustomRoles.Egoist))
        {
            roleColor = Vanilla.Impostor.RoleInfo.RoleColor;
            roleText = Realized ? roleText : GetString("Amnesiac");
        }
        //本人にはシェリフ、インポスターにはロールカラーを赤に
        if (Is(seer))
        {
            roleColor = IsWolf ? WolfBoy.RoleInfo.RoleColor : Sheriff.RoleInfo.RoleColor;
            roleText = Realized ? roleText : (IsWolf ? GetString(CustomRoles.WolfBoy.ToString()) : GetString(CustomRoles.Sheriff.ToString()));
        }
        if (!seer.IsAlive() && !Realized)
        {
            roleText += $"(<#ff1919>{GetString("Amnesiac")}</color>)";
        }
    }
    public override string GetProgressText(bool comms = false)
        => MatchSettingstoSheriff && !Realized
            ? Utils.ColorString(ShShotLimit - KillCount > 0 ? Color.yellow : Color.gray, $"({ShShotLimit - KillCount})") + (GameStates.CalledMeeting || false ? "" : mode.ModeText())
            : "";

}
