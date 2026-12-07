using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Core.Win;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

public sealed class Tuna : RoleBase
{
    // 役職の元: SuperNewRoles (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Tuna),
            player => new Tuna(player),
            CustomRoles.Tuna,
            () => OptionCanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 55100,
            SetupOptionItem,
            "tn",
            "#8cffff",
            winTakeOvers: [new(WinTakeOverStage.AfterSoloWins, 200, (ref GameOverReason reason, CustomWinner _) => CheckWin(ref reason))]
        );

    public Tuna(PlayerControl player)
        : base(RoleInfo, player, () => HasTask.False)
    {
        StopTime = OptStopTime.GetFloat();
        stopTimer = 0f;
        isStopped = false;
        lastPosition = Vector2.zero;
        positionInitialized = false;
        spawnTimer = 0f;
    }

    static OptionItem OptStopTime;
    static float StopTime;
    static OptionItem OptionCanVent;
    static OptionItem OptionVentCooldown;
    static OptionItem OptionVentMaxTime;

    float stopTimer;
    bool isStopped;
    Vector2 lastPosition;
    bool positionInitialized;
    float spawnTimer;

    enum OptionName
    {
        TunaStopTime,
    }

    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 15);
        OptStopTime = FloatOptionItem.Create(RoleInfo, OptionName.TunaStopTime, new(0.5f, 5f, 0.5f), 3f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        OptionVentCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0f, 180f, 0.5f), 15f, false, OptionCanVent)
            .SetValueFormat(OptionFormat.Seconds);
        OptionVentMaxTime = FloatOptionItem.Create(RoleInfo, GeneralOption.EngineerInVentCooldown, new(0f, 180f, 0.5f), 0f, false, OptionCanVent)
            .SetZeroNotation(OptionZeroNotation.Infinity)
            .SetValueFormat(OptionFormat.Seconds);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = OptionVentCooldown.GetFloat();
        AURoleOptions.EngineerInVentMaxTime = OptionVentMaxTime.GetFloat();
    }

    public override bool CanVentMoving(PlayerPhysics physics, int ventId) => OptionCanVent.GetBool();

    internal static bool IsUsingMovingPlatform(PlayerControl pc)
    {
        if (pc.MyPhysics.Animations.IsPlayingAnyLadderAnimation()) return true;
        if (pc.onLadder) return true;
        if (GameMap.IsAirship
            && Vector2.Distance(pc.GetTruePosition(), new Vector2(7.76f, 8.56f)) <= 1.9f) return true;
        if (pc.MyPhysics.Animations.Animator.GetCurrentAnimation()?.name?.Contains("Zipline") == true) return true;
        if (pc.MyPhysics.Animations.Animator.GetCurrentAnimation()?.name?.Contains("Platform") == true) return true;
        return false;
    }

    // エアシップで湧く所を選んでいる間 (動けないので数えない)
    bool choosingSpawn;
    public override void OnIntroEnd() => choosingSpawn = GameMap.IsAirship;
    public override void OnStartMeeting() => choosingSpawn = GameMap.IsAirship;
    public override void OnSpawn(bool initialState = false)
    {
        choosingSpawn = false;
        spawnTimer = 0f;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!player.IsAlive()) return;
        if (GameStates.CalledMeeting || GameStates.Intro) return;

        if (choosingSpawn) return;
        spawnTimer += Time.fixedDeltaTime;
        if (spawnTimer < 5f)
        {
            stopTimer = 0f;
            isStopped = false;
            lastPosition = player.GetTruePosition();
            return;
        }

        // ★ 梯子・ぬーん・ジップラインと、ほかの役職の足止めで動けない間はカウントしない
        // (ベントの中は自分で選んで止まっているので、今まで通り数える)
        if (IsUsingMovingPlatform(player) || Modules.PlayerSpeed.Get(player.PlayerId) <= Main.MinSpeed + 0.001f)
        {
            stopTimer = 0f;
            isStopped = false;
            lastPosition = player.GetTruePosition();
            return;
        }

        var currentPos = player.GetTruePosition();

        if (!positionInitialized)
        {
            lastPosition = currentPos;
            positionInitialized = true;
            return;
        }

        float moved = Vector2.Distance(currentPos, lastPosition);
        lastPosition = currentPos;

        if (moved < 0.01f)
        {
            if (!isStopped)
                isStopped = true;

            stopTimer += Time.fixedDeltaTime;

            if (stopTimer >= StopTime)
            {
                PlayerState.GetByPlayerId(player.PlayerId).DeathReason = CustomDeathReason.Suicide;
                Kill.Suicide(player);
                stopTimer = 0f;
                isStopped = false;
            }
        }
        else
        {
            stopTimer = 0f;
            isStopped = false;
        }
    }

    public override void AfterMeetingTasks()
    {
        stopTimer = 0f;
        isStopped = false;
        positionInitialized = false;
        spawnTimer = 0f;
    }

    private static bool CheckWin(ref GameOverReason reason)
    {
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.GetRoleClass() is not Tuna) continue;
            if (!pc.IsAlive()) continue;

            if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Tuna, pc.PlayerId))
            {
                // 生き残ったマグロは全員勝つ (1 人目だけにしない)
                foreach (var other in Main.AllAlivePlayerControls)
                {
                    if (other.GetRoleClass() is not Tuna) continue;
                    CustomWinnerHolder.WinnerIds.Add(other.PlayerId);
                    CustomWinnerHolder.NeutralWinnerIds.Add(other.PlayerId);
                    CustomWinnerHolder.CantWinPlayerIds.Remove(other.PlayerId);
                }
                reason = GameOverReason.ImpostorsByKill;
                return true;
            }
        }
        return false;
    }
}
