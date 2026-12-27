using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Roles.Crewmate;

/// <summary>ペットで決めた場所を、もう一度ペットを撫でて見に行く。ほかの人には元の場所に立って見える</summary>
public sealed class Sentry : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Sentry),
            player => new Sentry(player),
            CustomRoles.Sentry,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 993300,
            SetupOptionItem,
            "sty",
            "#4169e1",
            introSound: () => GetIntroSound(RoleTypes.Crewmate)
        );
    public Sentry(PlayerControl player) : base(RoleInfo, player)
    {
        usesLeft = OptionUseCount.GetInt();
        awakened = !OptionAwakening.GetBool();
        cooldown = OptionMarkCooldown.GetFloat();
        SetPetAction(OnPet);
    }

    static OptionItem OptionMarkCooldown;
    static OptionItem OptionCooldown;
    static OptionItem OptionTime;
    static OptionItem OptionUseCount;
    static OptionItem OptionAwakening;
    static OptionItem OptionTask;
    const string FreezeKey = "Sentry";

    int usesLeft;
    bool awakened;
    float cooldown;
    int shownCooldown = -1;
    Vector2? mark;
    /// <summary>見に行っている間の、体がある場所</summary>
    Vector2? body;
    float watchLeft;

    enum OptionName { SetryBasyoCool, SentryCooldown }

    static void SetupOptionItem()
    {
        OptionMarkCooldown = FloatOptionItem.Create(RoleInfo, OptionName.SetryBasyoCool, OptionBaseCoolTime, 10f, false).SetValueFormat(OptionFormat.Seconds);
        OptionCooldown = FloatOptionItem.Create(RoleInfo, OptionName.SentryCooldown, OptionBaseCoolTime, 15f, false).SetValueFormat(OptionFormat.Seconds);
        OptionTime = FloatOptionItem.Create(RoleInfo, GeneralOption.Duration, new(1f, 180f, 0.5f), 10f, false).SetValueFormat(OptionFormat.Seconds);
        OptionUseCount = IntegerOptionItem.Create(RoleInfo, GeneralOption.OptionCount, new(1, 99, 1), 1, false).SetValueFormat(OptionFormat.Times);
        OptionAwakening = BooleanOptionItem.Create(RoleInfo, GeneralOption.AbilityAwakening, true, false);
        OptionTask = IntegerOptionItem.Create(RoleInfo, GeneralOption.cantaskcount, new(1, 255, 1), 5, false).SetValueFormat(OptionFormat.Pieces);
    }

    bool HasTasks => MyTaskState.HasCompletedEnoughCountOfTasks(OptionTask.GetInt());
    public override int? UsesRemaining => usesLeft;
    public override bool StealOneUse()
    {
        if (usesLeft <= 0) return false;
        usesLeft--;
        return true;
    }
    public override CustomRoles Misidentify() => awakened ? CustomRoles.NotAssigned : CustomRoles.Crewmate;
    public override bool OnCompleteTask()
    {
        if (!awakened && HasTasks)
        {
            awakened = true;
            SendRoleInfoNextMeeting(Player.PlayerId);
        }
        return true;
    }

    void OnPet()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || body != null || cooldown > 0f || usesLeft <= 0 || !HasTasks) return;
        // はしご・ジップラインの途中は、動かすと戻れなくなる
        if (Player.onLadder || Player.inMovingPlat || Player.walkingToVent || Player.inVent) return;
        if (mark == null)
        {
            mark = Player.transform.position;
            cooldown = OptionCooldown.GetFloat();
            Utils.NotifyRoles(SpecifySeer: Player);
            return;
        }
        usesLeft--;
        body = Player.transform.position;
        watchLeft = OptionTime.GetFloat();
        Holdings.Freeze(Player.PlayerId, FreezeKey);
        Player.MarkDirtySettings();
        var goal = mark.Value;
        mark = null;
        // 止まった速さが客に届いてから飛ばす (歩いたまま飛ぶと、飛んだ先の位置がほかの人へ流れ続ける)
        After(() =>
        {
            if (body == null) return;
            Player.ShowAt(Player, goal);
            // 客の画面で動いた分がほかの人へ届くので、元の場所へ戻して見せる
            HoldBody(0.3f);
            HoldBody(1f);
        }, 0.5f, "Sentry.Watch", LateTaskUntil.Death | LateTaskUntil.Meeting);
        Utils.NotifyRoles(SpecifySeer: Player);
    }
    void HoldBody(float after) => After(() =>
    {
        if (body is not { } home) return;
        foreach (var seer in Main.AllPlayerControls)
            if (seer.PlayerId != Player.PlayerId) Player.ShowAt(seer, home);
    }, after, "Sentry.HoldBody", LateTaskUntil.Death | LateTaskUntil.Meeting);

    void Return()
    {
        if (body is not { } home) return;
        body = null;
        Holdings.RemoveSpeed(Player.PlayerId, FreezeKey);
        if (Player.IsAlive() && GameStates.IsInTask && !GameStates.IsMeeting) Player.RpcSnapTo(home, force: true);
        Player.MarkDirtySettings();
        cooldown = OptionMarkCooldown.GetFloat();
        Utils.NotifyRoles(SpecifySeer: Player);
    }
    public override void OnDestroy() => Holdings.RemoveSpeed(Player.PlayerId, FreezeKey);
    // 見に行っている先の死体は通報できない (体は元の場所にある)
    public override bool CancelReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target, ref DontReportReason reason) => body != null && Is(reporter);

    protected override void OnTick(float seconds)
    {
        if (!GameStates.IsInTask || GameStates.Intro) return;
        if (body != null)
        {
            watchLeft -= seconds;
            if (watchLeft <= 0f || !Player.IsAlive()) Return();
            return;
        }
        if (!awakened || !Player.IsAlive() || cooldown <= 0f) return;
        cooldown = Mathf.Max(0f, cooldown - seconds);
        int now = Mathf.CeilToInt(cooldown);
        if (now == shownCooldown) return;
        shownCooldown = now;
        Utils.NotifyRoles(SpecifySeer: Player);
    }
    public override void OnStartMeeting() => Return();
    public override void AfterMeetingTasks()
    {
        mark = null;
        cooldown = OptionMarkCooldown.GetFloat();
    }

    public override string GetProgressText(bool comms = false) => awakened ? Utils.ColorString(usesLeft > 0 ? RoleInfo.RoleColor : Color.gray, $"({usesLeft})") : "";
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen) || !Player.IsAlive() || !awakened) return "";
        if (body == null && usesLeft <= 0) return "";
        var text = Utils.ColorString(RoleInfo.RoleColor, body != null ? GetString("SentryWatching")
            : !HasTasks ? "" : cooldown > 0f ? string.Format(GetString("SentryWait"), Mathf.CeilToInt(cooldown)) : GetString(mark == null ? "SentryMark" : "SentryGo"));
        return isForHud ? text : $"<size=60%>{text}</size>";
    }
}
