using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;
using UnityEngine;

namespace TownOfHostL.Roles.Neutral;

/// <summary>自分をシェリフだと思い込んでいる。誤射はせず誰でも撃ててしまい、クルーを撃ったかで勝ち方が変わる。動きと設定はシェリフと同じ</summary>
public sealed class Vanity : PortedRole, IKiller, ISchrodingerCatOwner, IAdditionalWinner, IUsePetButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Vanity),
            player => new Vanity(player),
            CustomRoles.Vanity,
            () => Sheriff.RequiresTasks || Sheriff.ShootsWithPet ? RoleTypes.Crewmate : RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 994900,
            SetupOptionItem,
            "van",
            "#aa8d22",
            true,
            introSound: () => GetIntroSound(RoleTypes.Crewmate),
            countType: CountTypes.Crew,
            killingFaction: new(CountTypes.Vanity, CustomWinner.Vanity, 170, addWinners: AddWinners)
        );
    public Vanity(PlayerControl player) : base(RoleInfo, player, () => Sheriff.RequiresTasks ? HasTask.ForRecompute : HasTask.False)
    {
        shotsLeft = Sheriff.ShotLimitOpt.GetInt();
        cooldown = Sheriff.KillCooldown.GetFloat();
        shownCooldown = Mathf.CeilToInt(cooldown);
        taskMode = Sheriff.RequiresTasks;
    }

    static OptionItem OptionWinWhenDead;
    static OptionItem OptionSoloKiller;
    static OptionItem OptionRealizeByKill;
    static OptionItem OptionRealizeByTask;
    static OptionItem OptionRealizeTaskCount;
    enum OptionName { VanityCanWinIsDead, VanitySoloKiller, VanityCanAwarenessKillCrew, VanityCanAwarenessTasks, VanityCanAwarenessCount }
    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 1);
        OptionWinWhenDead = BooleanOptionItem.Create(RoleInfo, OptionName.VanityCanWinIsDead, true, false);
        OptionSoloKiller = BooleanOptionItem.Create(RoleInfo, OptionName.VanitySoloKiller, false, false);
        OptionRealizeByKill = BooleanOptionItem.Create(RoleInfo, OptionName.VanityCanAwarenessKillCrew, true, false);
        OptionRealizeByTask = BooleanOptionItem.Create(RoleInfo, OptionName.VanityCanAwarenessTasks, true, false);
        OptionRealizeTaskCount = IntegerOptionItem.Create(RoleInfo, OptionName.VanityCanAwarenessCount, new(1, 255, 1), 8, false, OptionRealizeByTask);
        Options.OverrideTasksData.Create(RoleInfo);
    }

    int shotsLeft;
    float cooldown;
    int shownCooldown;
    bool taskMode;
    bool killedCrew;
    bool realized;
    readonly RoleView.KillerMask killerMask = new();

    /// <summary>クルーを撃って、独りで全員を狙う側になったか</summary>
    bool Solo => killedCrew && OptionSoloKiller.GetBool();
    bool NeedsTasks => Sheriff.RequiresTasks && !realized;
    bool InTaskMode => NeedsTasks && taskMode;
    bool CountsCooldown => Sheriff.RequiresTasks || Sheriff.ShootsWithPet;
    bool CanShoot => Player.IsAlive() && (Sheriff.CanKillAllAlive.GetBool() || GameStates.AlreadyDied) && (Solo || shotsLeft > 0);

    public override CustomRoles Misidentify() => realized ? CustomRoles.NotAssigned : CustomRoles.Sheriff;
    public override bool? KillsAsNeutral => Solo;
    public SchrodingerCat.TeamType SchrodingerCatChangeTo => Solo ? SchrodingerCat.TeamType.Vanity : SchrodingerCat.TeamType.Crew;
    public override RoleTypes? CurrentSelfRole => Sheriff.RequiresTasks ? (InTaskMode ? RoleTypes.Crewmate : RoleTypes.Impostor) : Sheriff.ShootsWithPet ? RoleTypes.Crewmate : null;
    public override RoleTypes? AfterMeetingRole => CurrentSelfRole;
    bool IKiller.GhostDoesTasks => Sheriff.RequiresTasks;
    public override bool CanTask() => Sheriff.RequiresTasks && (taskMode || !Player.IsAlive()) && base.CanTask();
    public float CalculateKillCooldown() => Sheriff.KillCooldown.GetFloat();
    public bool CanUseKillButton() => CanShoot && !InTaskMode;
    public bool CanUseImpostorVentButton() => false;
    public bool CanUseSabotageButton() => false;
    public override void ApplyGameOptions(IGameOptions opt) => opt.SetVision(false);

    // ---- ペット (シェリフと同じ) ----
    bool IUsePetButton.UsesPet => NeedsTasks || Sheriff.ShootsWithPet;
    string IUsePetButton.PetButtonText => GetString(NeedsTasks ? "PetButtonSwitchMode" : "KillButtonText");
    bool IUsePetButton.PetReplacesKillButton => !Sheriff.RequiresTasks;
    public override bool UsesOnPetButton => !Sheriff.RequiresTasks && Sheriff.ShootsWithPet;
    void IUsePetButton.OnPet()
    {
        if (!Player.IsAlive()) return;
        if (NeedsTasks)
        {
            if (shotsLeft > 0 && killerMask.TryToggle()) SwitchMode(!taskMode);
            return;
        }
        if (!Sheriff.ShootsWithPet || !CanShoot || cooldown > 0f || PetKill.FindTarget(Player) is not { } target) return;
        CustomRoleManager.OnCheckMurder(Player, target);
    }
    void SwitchMode(bool toTaskMode)
    {
        taskMode = toTaskMode && NeedsTasks;
        if (!Player.IsAlive()) return;
        if (!taskMode) killerMask.Hide(Player, includeHost: true);
        RoleView.SendIfChanged(Player, Player, taskMode ? RoleTypes.Crewmate : RoleTypes.Impostor);
        if (taskMode) killerMask.Restore(Player);
        Player.ResetKillCooldown();
        Player.MarkDirtySettings();
        if (!taskMode)
            After(() => { if (!taskMode) Player.SetKillCooldown(Mathf.Max(cooldown, 0.1f), ForceProtect: true); }, 0.15f, "Vanity.ModeCooldown", LateTaskUntil.Death);
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    // ---- 撃つ ----
    public bool OnCheckMurderBeforeGuards(MurderInfo info)
        => !Is(info.AttemptKiller) || info.IsSuicide || (CanShoot && !InTaskMode && !(CountsCooldown && cooldown > 0f));
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (!Is(info.AttemptKiller) || info.IsSuicide || !info.CanKill) return;
        shotsLeft = Mathf.Max(0, shotsLeft - 1);
        cooldown = Sheriff.KillCooldown.GetFloat();
        shownCooldown = Mathf.CeilToInt(cooldown);
        if (NeedsTasks) After(() => SwitchMode(true), 0.3f, "Vanity.BackToTaskMode", LateTaskUntil.Death | LateTaskUntil.Meeting);
    }
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (!Is(info.AttemptKiller) || info.IsSuicide || !info.AttemptTarget.Is(CustomRoleTypes.Crewmate) || killedCrew) return;
        killedCrew = true;
        if (Solo) MyState.SetCountType(CountTypes.Vanity);
        // 独りで狙う側になった人は、気付かないままだと弾切れで止まるので必ず気付く
        if (OptionRealizeByKill.GetBool() || Solo) Realize();
    }
    void Realize()
    {
        if (realized) return;
        realized = true;
        SendRoleInfoNextMeeting(Player.PlayerId);
        if (Sheriff.RequiresTasks) After(() => SwitchMode(false), 0.3f, "Vanity.Realize", LateTaskUntil.Death | LateTaskUntil.Meeting);
        else After(() => Utils.NotifyRoles(SpecifySeer: Player), 0.3f, "Vanity.Realize");
    }
    public override bool OnCompleteTask()
    {
        if (AmongUsClient.Instance.AmHost && Player.IsAlive() && OptionRealizeByTask.GetBool() && MyTaskState.CompletedTasksCount >= OptionRealizeTaskCount.GetInt()) Realize();
        return true;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !CountsCooldown || !Player.IsAlive() || !GameStates.IsInTask || GameStates.Intro) return;
        cooldown = Mathf.Max(0f, cooldown - Time.fixedDeltaTime);
        int now = Mathf.CeilToInt(cooldown);
        if (now == shownCooldown) return;
        shownCooldown = now;
        if (!Player.AmOwner) Utils.NotifyRoles(SpecifySeer: Player);
    }
    public override void OnStartMeeting()
    {
        if (NeedsTasks) taskMode = true;
    }
    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost || !CountsCooldown || !Player.IsAlive()) return;
        cooldown = Sheriff.KillCooldown.GetFloat();
        shownCooldown = Mathf.CeilToInt(cooldown);
        if (Sheriff.RequiresTasks) AntiBlackout.RunAfterRevert(() => { if (Player.GetRoleClass() == this) SwitchMode(NeedsTasks); });
    }
    public void OnInitialKillCooldown(float seconds)
    {
        cooldown = seconds;
        shownCooldown = Mathf.CeilToInt(seconds);
    }

    // ---- 勝ち方 ----
    static void AddWinners()
    {
        foreach (var pc in Main.AllPlayerControls)
            if (pc.GetRoleClass() is Vanity { Solo: true }) CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
    }
    public bool CheckWin(ref CustomRoles winnerRole)
    {
        if (Solo || (!Player.IsAlive() && !OptionWinWhenDead.GetBool())) return false;
        // クルーを撃っていなければクルーと、撃っていればクルーが負けた時に勝つ
        return CustomWinnerHolder.WinnerTeam == CustomWinner.Crewmate != killedCrew;
    }

    public override int? UsesRemaining => shotsLeft;
    public override bool StealOneUse()
    {
        if (shotsLeft <= 0) return false;
        shotsLeft--;
        return true;
    }
    public override string GetProgressText(bool comms = false)
    {
        var text = Solo ? "" : Utils.ColorString(CanShoot ? Color.yellow : Color.gray, $"〈{shotsLeft}〉");
        if (!CountsCooldown || !Player.IsAlive() || GameStates.IsMeeting) return text;
        if (NeedsTasks) text += Utils.ColorString(Color.yellow, $" {GetString(taskMode ? "SheriffTaskModeMark" : "SheriffKillModeMark")}");
        else if (!CanShoot) return text;
        return text + $"<color=#ffffff>({shownCooldown})</color>";
    }
}
