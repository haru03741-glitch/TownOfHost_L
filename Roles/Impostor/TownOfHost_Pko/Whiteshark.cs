using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

/// <summary>
/// ホオジロザメ。止まり続けると死ぬインポスター (マグロのインポスター版)。
/// ファントムのボタンは押しても何も起きず、ボタンのクールが「死ぬまでの残り秒数」になる。ベントの中では止まった秒数を数えない。
/// </summary>
public sealed class Whiteshark : RoleBase, IImpostor, IUsePhantomButton
{
    // 役職の元: TownOfHost-Pko (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Whiteshark),
            player => new Whiteshark(player),
            CustomRoles.Whiteshark,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 126900,
            SetupOptionItem,
            "wsk",
            "#ff1919",
            introSound: () => GetIntroSound(RoleTypes.Phantom)
        );
    public Whiteshark(PlayerControl player)
    : base(RoleInfo, player)
    {
        StopTime = OptStopTime.GetFloat();
        shownCooldown = StopTime;
        ResetTimer();
    }

    static OptionItem OptionKillCooldown;
    static OptionItem OptStopTime;
    static OptionItem OptionCanVent;

    static float StopTime;
    float stopTimer;
    Vector2 lastPosition;
    bool positionInitialized;
    float spawnTimer;
    // ボタンのクールに出している残り秒数と、最後に出し直した時刻
    float shownCooldown;
    float lastShownAt;
    static float KillCooldown => OptionKillCooldown?.GetFloat() ?? 17.5f;
    static bool CanVent => OptionCanVent?.GetBool() ?? false;

    enum OptionName
    {
        TunaStopTime,
    }
    static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 17.5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        OptStopTime = FloatOptionItem.Create(RoleInfo, OptionName.TunaStopTime, new(0.5f, 180f, 0.5f), 4f, false)
            .SetValueFormat(OptionFormat.Seconds);
    }

    public float CalculateKillCooldown() => KillCooldown;
    public bool CanUseSabotageButton() => true;
    public bool CanUseImpostorVentButton() => CanVent;
    public override bool CanClickUseVentButton => CanVent;
    public override bool CanVentMoving(PlayerPhysics physics, int ventId) => CanVent;
    public override bool OnEnterVent(PlayerPhysics physics, int ventId) => CanVent;

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = Mathf.Max(0.25f, shownCooldown);
    }
    bool IUsePhantomButton.IsPhantomRole => true;
    bool IUsePhantomButton.IsresetAfterKill => false;
    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        ResetCooldown = true;
    }

    static bool IsUsingMovingPlatform(PlayerControl pc)
    {
        if (pc.MyPhysics.Animations.IsPlayingAnyLadderAnimation()) return true;
        if (pc.onLadder) return true;
        if (GameMap.IsAirship
            && Vector2.Distance(pc.GetTruePosition(), new Vector2(7.76f, 8.56f)) <= 1.9f) return true;
        if (pc.MyPhysics.Animations.Animator.GetCurrentAnimation()?.name?.Contains("Zipline") == true) return true;
        if (pc.MyPhysics.Animations.Animator.GetCurrentAnimation()?.name?.Contains("Platform") == true) return true;
        return false;
    }

    void ResetTimer()
    {
        stopTimer = 0f;
        lastPosition = Vector2.zero;
        positionInitialized = false;
        spawnTimer = 0f;
    }

    /// <summary>ファントムのボタンのクールを、死ぬまでの残り秒数に合わせる (送りすぎないよう 0.5 秒に 1 回まで)</summary>
    void ShowRemaining()
    {
        var remaining = Mathf.Max(0.25f, StopTime - stopTimer);
        if (Time.time - lastShownAt < 0.5f) return;
        lastShownAt = Time.time;
        if (Mathf.Abs(remaining - shownCooldown) > 0.2f)
        {
            shownCooldown = remaining;
            Player.SyncSettings();
        }
        Player.RpcResetAbilityCooldown();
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
        if (GameStates.CalledMeeting || GameStates.Intro || !GameStates.IsInTask) return;

        if (choosingSpawn) return;
        spawnTimer += Time.fixedDeltaTime;
        if (spawnTimer < 5f || IsUsingMovingPlatform(player))
        {
            stopTimer = 0f;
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
            // ベントの中では止まった秒数を増やさない
            if (!player.inVent)
            {
                stopTimer += Time.fixedDeltaTime;
                if (stopTimer >= StopTime)
                {
                    PlayerState.GetByPlayerId(player.PlayerId).DeathReason = CustomDeathReason.Suicide;
                    Kill.Suicide(player);
                    stopTimer = 0f;
                    return;
                }
            }
        }
        else
        {
            stopTimer = 0f;
        }
        ShowRemaining();
    }

    public override void AfterMeetingTasks()
    {
        ResetTimer();
        shownCooldown = StopTime;
        Player.SyncSettings();
    }
    public override string GetAbilityButtonText() => GetString("WhitesharkAbility");
}
