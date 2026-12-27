using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Neutral;

public sealed class Suicider : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Suicider),
            player => new Suicider(player),
            CustomRoles.Suicider,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 54800,
            SetupOptionItem,
            "sc",
            "#696969",
            true,
            countType: CountTypes.OutOfGame
        );

    public Suicider(PlayerControl player)
        : base(RoleInfo, player, () => HasTask.ForRecompute)
    {
        InitialTimer = OptionInitialTimer.GetFloat();
        TaskTimeBonus = OptionTaskTimeBonus.GetFloat();
        //FallChance = OptionFallChance.GetFloat() / 100f;
        AfterMeetingTimer = OptionAfterMeetingTimer.GetFloat();
        HasWon = false;
        timer = InitialTimer;
        hasExploded = false;
        LastCooltime = -1;
    }

    static OptionItem OptionInitialTimer; static float InitialTimer;
    static OptionItem OptionTaskTimeBonus; static float TaskTimeBonus;
    //static OptionItem OptionFallChance; static float FallChance;
    static OptionItem OptionAfterMeetingTimer; static float AfterMeetingTimer;

    enum OptionName
    {
        SuiciderInitialTimer,
        SuiciderTaskTimeBonus,
        SuiciderFallChance,
        SuiciderAfterMeetingTimer
    }

    static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 1);
        OptionInitialTimer = FloatOptionItem.Create(RoleInfo, OptionName.SuiciderInitialTimer,
            new(10f, 300f, 5f), 60f, false).SetValueFormat(OptionFormat.Seconds);
        OptionTaskTimeBonus = FloatOptionItem.Create(RoleInfo, OptionName.SuiciderTaskTimeBonus,
            new(0f, 60f, 1f), 15f, false).SetValueFormat(OptionFormat.Seconds).SetZeroNotation(OptionZeroNotation.Off);
        /*OptionFallChance = FloatOptionItem.Create(RoleInfo, OptionName.SuiciderFallChance,
            new(0f, 100f, 5f), 0f, false).SetValueFormat(OptionFormat.Percent).SetZeroNotation(OptionZeroNotation.Off);*/
        OptionAfterMeetingTimer = FloatOptionItem.Create(RoleInfo, OptionName.SuiciderAfterMeetingTimer,
            new(0f, 60f, 0.5f), 15f, false).SetValueFormat(OptionFormat.Seconds).SetZeroNotation(OptionZeroNotation.Off);
        Options.OverrideTasksData.Create(RoleInfo);
    }

    float timer;
    bool hasExploded;
    bool HasWon;
    int LastCooltime;

    public override void Add()
    {
        timer = InitialTimer;
        hasExploded = false;
        HasWon = false;
        LastCooltime = -1;
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = Mathf.Max(timer, 0.1f);
        AURoleOptions.EngineerInVentMaxTime = 0f;
    }

    public override bool CanClickUseVentButton => false;
    public override bool OnEnterVent(PlayerPhysics physics, int ventId) => false;

    public override void OnSpawn(bool initialState = false)
    {
        AURoleOptions.EngineerCooldown = Mathf.Max(timer, 0.1f);
        Player.RpcResetAbilityCooldown(sync: true);
    }

    public override bool OnCompleteTask()
    {
        if (!Player.IsAlive()) return true;

        timer += TaskTimeBonus;
        if (timer > InitialTimer) timer = InitialTimer;

        if (MyTaskState.IsTaskFinished && !HasWon)
            HasWon = true;

        SyncCooldown();
        return true;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!GameStates.IsInTask || GameStates.IsMeeting) return;
        if (!Player.IsAlive() || hasExploded) return;
        if (MyTaskState.IsTaskFinished) return;

        timer -= Time.fixedDeltaTime;
        if (timer < 0f) timer = 0f;

        var now = Mathf.FloorToInt(timer);
        if (now != LastCooltime)
        {
            LastCooltime = now;
            SyncCooldown();
        }

        if (timer <= 0f)
            Explode();
    }

    void SyncCooldown()
    {
        Player.MarkDirtySettings();
        After(() =>
        {
            if (Player.IsAlive())
                Player.RpcResetAbilityCooldown(sync: true);
        }, 0.1f, "Suicider.SyncCD");
    }

    void Explode()
    {
        if (hasExploded) return;
        hasExploded = true;

        PlayerState.GetByPlayerId(Player.PlayerId).DeathReason =
            CustomDeathReason.Suicide;

        Kill.Suicide(Player);

        Utils.AddGameLog("Suicider",
            string.Format(GetString("Suicider.LogSuicide"), Player.ColoredName()));
    }

    public override void OnStartMeeting()
    {
        LastCooltime = -1;
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!Player.IsAlive()) return;
        if (timer < AfterMeetingTimer && AfterMeetingTimer != 0)
        {
            timer = AfterMeetingTimer;
        }
        LastCooltime = -1;
        SyncCooldown();
    }

    public override void CheckWinner(GameOverReason reason)
    {
        if (HasWon && Player.IsAlive())
        {
            if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Suicider, Player.PlayerId, true))
            {
                CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);
                CustomWinnerHolder.WinnerIds.Add(Player.PlayerId);
            }
            return;
        }

        if (Player.IsAlive() && CustomWinnerHolder.WinnerTeam != CustomWinner.Suicider)
            CustomWinnerHolder.WinnerIds.Add(Player.PlayerId);
    }

    public override string GetProgressText(bool comms = false)
    {
        if (!Player.IsAlive()) return "";
        if (MyTaskState.IsTaskFinished)
            return $"<color={RoleInfo.RoleColorCode}>{GetString("Suicider.Done")}</color>";

        int sec = Mathf.CeilToInt(timer);
        string color = timer > InitialTimer * 0.5f ? RoleInfo.RoleColorCode : "#ff4444";
        return $"<color={color}>({sec}s)</color>";
    }
}
