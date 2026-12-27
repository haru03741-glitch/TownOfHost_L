using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Neutral;

/// <summary>その場で細かく動いて踊る。周りの人に死の予言を掛け、予言の間に決めた人数が死ぬと勝つ。死体のそばで踊ると次は死のダンスになる</summary>
public sealed class Dancer : PortedRole, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Dancer),
            player => new Dancer(player),
            CustomRoles.Dancer,
            () => OptionCanVent.GetBool() ? RoleTypes.Impostor : RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 994300,
            SetupOptionItem,
            "dc",
            "#f39800",
            isDesyncImpostor: true
        );
    public Dancer(PlayerControl player) : base(RoleInfo, player, () => HasTask.False)
    {
        Holdings.Subscribe(CustomRoleManager.InstantWinsOthers, CheckInstantWin);
        if (OptionDeathNotice.GetBool()) Holdings.Subscribe(CustomRoleManager.BeforeMurderOthers, SoundDeath);
    }

    static OptionItem OptionNumToWin;
    static OptionItem OptionCooldown;
    static OptionItem OptionDuration;
    static OptionItem OptionRange;
    static OptionItem OptionForecast;
    static OptionItem OptionFollow;
    static OptionItem OptionCanVent;
    static OptionItem OptionLastDance;
    static OptionItem OptionDeathNotice;

    enum OptionName
    {
        DancerNumToWin, DancerDanceCooldown, DancerDanceDuration, DancerDanceRange, DancerForecastDuration,
        DancerFollowingSuicide, DancerLastDanceMode, DancerDeathNotification,
    }
    static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 20);
        OptionNumToWin = IntegerOptionItem.Create(RoleInfo, OptionName.DancerNumToWin, new(1, 10, 1), 4, false).SetValueFormat(OptionFormat.Players);
        OptionCooldown = FloatOptionItem.Create(RoleInfo, OptionName.DancerDanceCooldown, new(0f, 60f, 2.5f), 10f, false).SetValueFormat(OptionFormat.Seconds);
        OptionDuration = FloatOptionItem.Create(RoleInfo, OptionName.DancerDanceDuration, new(1f, 20f, 1f), 3f, false).SetValueFormat(OptionFormat.Seconds);
        OptionRange = FloatOptionItem.Create(RoleInfo, OptionName.DancerDanceRange, new(1f, 10f, 0.5f), 3f, false).SetValueFormat(OptionFormat.Multiplier);
        OptionForecast = FloatOptionItem.Create(RoleInfo, OptionName.DancerForecastDuration, new(20f, 300f, 10f), 90f, false).SetValueFormat(OptionFormat.Seconds);
        OptionFollow = BooleanOptionItem.Create(RoleInfo, OptionName.DancerFollowingSuicide, true, false);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
        OptionLastDance = BooleanOptionItem.Create(RoleInfo, OptionName.DancerLastDanceMode, false, false);
        OptionDeathNotice = BooleanOptionItem.Create(RoleInfo, OptionName.DancerDeathNotification, true, false);
    }

    // 踊りの見分け: 歩いた長さはあるのに、場所がほとんど変わっていない
    Vector2? last;
    float path;
    Vector2 moved;
    float gauge;
    float dancing;
    float resting;
    bool counted;
    Vector2 startedAt;
    float cooldown;
    int shownCooldown;

    bool nextIsDeathDance;
    readonly HashSet<byte> usedCorpses = new();
    readonly Dictionary<byte, float> forecasts = new();
    readonly HashSet<byte> fulfilled = new();
    bool winReady;

    public bool CanUseKillButton() => false;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => OptionCanVent.GetBool();
    public float CalculateKillCooldown() => 0f;
    public override void ApplyGameOptions(IGameOptions opt) => opt.SetVision(false);

    static void SoundDeath(PlayerControl target)
    {
        foreach (var pc in Main.AllAlivePlayerControls)
            if (pc.Is(CustomRoles.Dancer)) target.SoundDeathTo(pc);
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || !GameStates.IsInTask || GameStates.CalledMeeting || GameStates.Intro) return;
        foreach (var id in forecasts.Keys.ToArray())
        {
            forecasts[id] -= Time.fixedDeltaTime;
            if (forecasts[id] > 0f) continue;
            forecasts.Remove(id);
            Utils.NotifyRoles(SpecifySeer: Player);
        }
        if (cooldown > 0f)
        {
            cooldown -= Time.fixedDeltaTime;
            int now = Mathf.CeilToInt(Mathf.Max(0f, cooldown));
            if (now != shownCooldown)
            {
                shownCooldown = now;
                Utils.NotifyRoles(SpecifySeer: Player);
            }
            last = null;
            return;
        }
        DetectDance();
    }
    void DetectDance()
    {
        var here = Player.GetTruePosition();
        if (last is { } before)
        {
            path = path * 0.89f + Vector2.Distance(here, before);
            moved = moved * 0.89f + (here - before);
        }
        last = here;
        gauge = path > 0.3f && moved.magnitude < 0.18f ? Mathf.Min(gauge + Time.fixedDeltaTime * 4.2f, 1f) : Mathf.Max(gauge - Time.fixedDeltaTime * 2.7f, 0f);
        if (gauge > 0.7f)
        {
            if (dancing < 0.1f) startedAt = here;
            dancing += Time.fixedDeltaTime;
            resting = 0f;
            if (counted || dancing <= OptionDuration.GetFloat()) return;
            counted = true;
            FinishDance(startedAt);
            return;
        }
        counted = false;
        resting += Time.fixedDeltaTime;
        if (resting > 0.5f) ResetDance();
    }
    void ResetDance()
    {
        last = null;
        path = gauge = dancing = resting = 0f;
        moved = Vector2.zero;
        counted = false;
    }

    void FinishDance(Vector2 center)
    {
        Player.RpcProtectedMurderPlayer();
        bool deathDance = nextIsDeathDance;
        float range = OptionRange.GetFloat();
        // 死体 1 つにつき 1 回だけ、次の踊りが死のダンスになる
        nextIsDeathDance = false;
        foreach (var corpse in Object.FindObjectsOfType<DeadBody>())
            if (Vector2.Distance(center, corpse.transform.position) <= range && usedCorpses.Add(corpse.ParentId)) nextIsDeathDance = true;

        var near = Main.AllAlivePlayerControls.Where(pc => pc.PlayerId != Player.PlayerId && !fulfilled.Contains(pc.PlayerId)
            && Vector2.Distance(center, pc.GetTruePosition()) <= range).ToArray();
        foreach (var target in near)
        {
            if (!deathDance) forecasts[target.PlayerId] = OptionForecast.GetFloat();
            else if (CustomRoleManager.OnCheckMurder(Player, target, target, target, true))
            {
                forecasts.Remove(target.PlayerId);
                fulfilled.Add(target.PlayerId);
            }
        }
        // ラストダンスでは、人数がそろった後にもう一度誰かのそばで踊ると勝つ
        if (fulfilled.Count >= OptionNumToWin.GetInt() && (!OptionLastDance.GetBool() || near.Length > 0)) winReady = true;
        cooldown = OptionCooldown.GetFloat();
        ResetDance();
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override void OnPlayerDead(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (Is(player))
        {
            if (OptionFollow.GetBool()) After(Follow, 0.2f, "Dancer.Follow");
            return;
        }
        if (!Player.IsAlive() || !forecasts.Remove(player.PlayerId)) return;
        fulfilled.Add(player.PlayerId);
        if (fulfilled.Count >= OptionNumToWin.GetInt() && !OptionLastDance.GetBool()) winReady = true;
    }
    // 予言を掛けたまま死ぬと、掛けられていた人も死ぬ
    void Follow()
    {
        foreach (var id in forecasts.Keys.ToArray())
        {
            if (Utils.GetPlayerById(id) is not { } target || !target.IsAlive()) continue;
            if (GameStates.IsMeeting || GameStates.ExiledAnimate)
            {
                target.RpcExileV3(CustomDeathReason.FollowingSuicide);
                continue;
            }
            PlayerState.GetByPlayerId(id).DeathReason = CustomDeathReason.FollowingSuicide;
            Kill.Suicide(target);
        }
        forecasts.Clear();
    }
    public override void AfterMeetingTasks()
    {
        ResetDance();
        cooldown = OptionCooldown.GetFloat();
    }

    static bool CheckInstantWin(TownOfHostL.Core.Win.GameEndCounts counts)
    {
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc.GetRoleClass() is not Dancer { winReady: true } dancer) continue;
            if (!CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Dancer, pc.PlayerId, AddWin: false)) continue;
            CustomWinnerHolder.NeutralWinnerIds.Add(pc.PlayerId);
            // 予言どおりに死んだ人も一緒に勝つ
            foreach (var id in dancer.fulfilled) CustomWinnerHolder.WinnerIds.Add(id);
            return true;
        }
        return false;
    }

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!Is(seer)) return "";
        return fulfilled.Contains(seen.PlayerId) ? Utils.ColorString(RoleInfo.RoleColor, "◆")
            : forecasts.ContainsKey(seen.PlayerId) ? Utils.ColorString(RoleInfo.RoleColor, "◇") : "";
    }
    public override string GetProgressText(bool comms = false) => Utils.ColorString(RoleInfo.RoleColor, $"({fulfilled.Count}/{OptionNumToWin.GetInt()})");
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || !Is(seen) || isForMeeting || !Player.IsAlive()) return "";
        var text = shownCooldown > 0 ? string.Format(GetString("DancerWait"), shownCooldown)
            : fulfilled.Count >= OptionNumToWin.GetInt() ? GetString("DancerLast")
            : GetString(nextIsDeathDance ? "DancerDeathDance" : "DancerDance");
        text = Utils.ColorString(RoleInfo.RoleColor, text);
        return isForHud ? text : $"<size=60%>{text}</size>";
    }
}
