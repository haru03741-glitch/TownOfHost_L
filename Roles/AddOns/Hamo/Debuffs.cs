using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Core;
using TownOfHostL.Modules;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.AddOns.Hamo;

/// <summary>自分の役職を忘れている。思い出すまで陣営しか分からず、能力も使えない</summary>
public sealed class AmnesiaAddOn : HamoAddOn
{
    private OptionItem optionNoAbility, optionDay, optionDayCount, optionTask, optionTaskCount, optionKill, optionKillCount, optionImpostors;
    private OptionItem optionDefaultCooldown;
    /// <summary>勝敗の判定の間は、忘れていても役職の勝ち方を見る</summary>
    public static bool Suspended;

    public AmnesiaAddOn() : base(CustomRoles.Amnesia, AddOnGroup.Debuff, "#4682b4") { }
    protected override bool Unaware => true;
    protected override void SetupOwnOptions()
    {
        optionNoAbility = Bool("AmnesiaDontCanUseAbility", true);
        optionDefaultCooldown = Bool("AmnesiaDefaultKillCool", true, optionNoAbility);
        optionDay = Bool("AmnesiaCanRealizeDay", true);
        optionDayCount = Int("AmnesiaRealizeDayCount", 1, 99, 4, OptionFormat.day, optionDay);
        optionTask = Bool("AmnesiaCanRealizeTask", true);
        optionTaskCount = Int("AmnesiaRealizeTaskCount", 1, 255, 4, OptionFormat.Pieces, optionTask);
        optionKill = Bool("AmnesiaCanRealizeKill", true);
        optionKillCount = Int("AmnesiaRealizeKillcount", 1, 15, 2, OptionFormat.Players, optionKill);
        optionImpostors = Int("AmnesiaRealizeImpostorCount", 0, 3, 1, OptionFormat.Players, zeroIsOff: true);
    }
    protected override void Init() => Suspended = false;

    /// <summary>忘れている人に見せる役職 (忘れていなければ NotAssigned)</summary>
    public CustomRoles Shown(PlayerControl pc)
        => !Has(pc) ? CustomRoles.NotAssigned : pc.Is(CustomRoleTypes.Impostor) ? CustomRoles.Impostor : CustomRoles.Crewmate;
    /// <summary>本人に見せる陣営の名前</summary>
    public (string name, Color color) TeamName(PlayerControl pc) => pc.GetCustomRole().GetCustomRoleTypes() switch
    {
        CustomRoleTypes.Impostor => (GetString("TeamImpostor"), Palette.ImpostorRed),
        CustomRoleTypes.Crewmate => (GetString("TeamCrewmate"), Palette.CrewmateBlue),
        _ => (GetString("Neutral"), Palette.DisabledGrey),
    };
    /// <summary>本人の名前の色。役職の色を出すと正体が分かるので、陣営の色にする</summary>
    public bool TryGetSelfColor(PlayerControl pc, out Color color)
    {
        color = Color.white;
        if (!Has(pc) || !pc.IsAlive()) return false;
        color = TeamName(pc).color;
        return true;
    }
    /// <summary>能力が止まっているか (役職のクラスを無い物として扱う)</summary>
    public bool Forgets(byte playerId) => InUse && !Suspended && optionNoAbility.GetBool() && Has(playerId);
    public void AdjustKillCooldown(PlayerControl pc)
    {
        if (optionDefaultCooldown.GetBool() && InUse && Forgets(pc.PlayerId)) Main.AllPlayerKillCooldown[pc.PlayerId] = DefaultKillCooldown;
    }
    private static float DefaultKillCooldown => Main.RealOptionsData.GetFloat(FloatOptionNames.KillCooldown);

    public override void OnTask(PlayerControl pc)
    {
        if (optionTask.GetBool() && Has(pc) && !pc.Is(CustomRoleTypes.Impostor)
            && PlayerState.GetByPlayerId(pc.PlayerId).GetTaskState().CompletedTasksCount >= optionTaskCount.GetInt()) Realize(pc);
    }
    public void OnKill(PlayerControl pc)
    {
        // 今のキルはまだ数に入っていない
        if (InUse && optionKill.GetBool() && Has(pc) && PlayerState.GetByPlayerId(pc.PlayerId).GetKillCount(true) + 1 >= optionKillCount.GetInt()) Realize(pc);
    }
    public override void AfterMeeting(int endedDay)
    {
        if (optionDay.GetBool() && MeetingStates.Day >= optionDayCount.GetInt()) foreach (var pc in Holders) Realize(pc);
    }
    public override void OnAliveChanged()
    {
        if (!InUse || !Playing || optionImpostors.GetInt() == 0 || Main.AliveImpostorCount > optionImpostors.GetInt()) return;
        foreach (var pc in Holders) if (pc.Is(CustomRoleTypes.Impostor)) Realize(pc);
    }
    public void Clear(byte playerId)
    {
        if (Has(playerId)) Take(playerId);
    }
    private void Realize(PlayerControl pc)
    {
        if (!Has(pc)) return;
        Take(pc.PlayerId);
        Logger.Info($"{pc.GetNameWithRole()} が役職を思い出した", "Amnesia");
        Utils.AddGameLog("Amnesia", string.Format(GetString("Am.log"), pc.ColoredName()));
        _ = new LateTask(() => Restore(pc), 0.2f, "Amnesia.Restore");
    }
    private static void Restore(PlayerControl pc)
    {
        if (pc == null || !GameStates.IsInGame) return;
        if (!GameStates.IsInTask || GameStates.InMeetingWindow)
        {
            _ = new LateTask(() => Restore(pc), 1f, "");
            return;
        }
        if (pc.IsAlive())
        {
            RoleView.ApplyBasisChange(pc);
            pc.ResetKillCooldown();
            pc.SetKillCooldown(ForceProtect: true);
        }
        Utils.MarkEveryoneDirtySettings();
        Utils.NotifyRoles(ForceLoop: true);
    }
}

public sealed class NotvoterAddOn : HamoAddOn
{
    public NotvoterAddOn() : base(CustomRoles.Notvoter, AddOnGroup.Debuff, "#6c848d", "Ｖ") { }
}

/// <summary>会議でスキップに投票できない (MeetingHudPatch の CastVote から)</summary>
public sealed class ElectorAddOn : HamoAddOn
{
    public ElectorAddOn() : base(CustomRoles.Elector, AddOnGroup.Debuff, "#544a47", "Ｅ") { }
}

public sealed class SecurerAddOn : HamoAddOn
{
    private OptionItem optionJackal;
    public SecurerAddOn() : base(CustomRoles.Securer, AddOnGroup.Debuff, "#ff1919", "ＳＵ") { }
    protected override bool ByTeam => false;
    protected override void SetupOwnOptions() => optionJackal = Bool("SecurerAssignToJackalTeam", false);
    protected override bool CanHave(PlayerControl pc)
        => pc.CanUseSabotageButton() && (pc.Is(CustomRoleTypes.Impostor) || (optionJackal.GetBool() && pc.GetCountTypes() == CountTypes.Jackal));
}

public sealed class SealerAddOn : HamoAddOn
{
    public SealerAddOn() : base(CustomRoles.Sealer, AddOnGroup.Debuff, "#ff1919", "ＳＥ") { }
    protected override bool CanHave(PlayerControl pc) => LAddOnAssign.CanVent(pc);
}

/// <summary>リアクターと酸素を直せない</summary>
public sealed class SlackerAddOn : HamoAddOn
{
    public SlackerAddOn() : base(CustomRoles.Slacker, AddOnGroup.Debuff, "#980098", "ＳＬ") { }
}

/// <summary>停電を直せない</summary>
public sealed class WaterAddOn : HamoAddOn
{
    public WaterAddOn() : base(CustomRoles.Water, AddOnGroup.Debuff, "#003f8e", "Ｗ") { }
}

/// <summary>死体が通報されない</summary>
public sealed class TransparentAddOn : HamoAddOn
{
    public TransparentAddOn() : base(CustomRoles.Transparent, AddOnGroup.Debuff, "#7b7c7d", "Ｔ") { }
    public bool Hides(PlayerControl reporter, NetworkedPlayerInfo body)
        => body != null && Has(body.PlayerId) && !HamoAddOns.Reporting.SeesThrough(reporter);
}

/// <summary>死体に近付くと勝手に通報する</summary>
public sealed class ReportingAddOn : HamoAddOn
{
    private const float Interval = 0.2f;
    private OptionItem optionPenetrate, optionRange;
    private readonly Dictionary<byte, float> next = new();
    public ReportingAddOn() : base(CustomRoles.Reporting, AddOnGroup.Debuff, "#3366ff", "®") { }
    protected override void SetupOwnOptions()
    {
        optionPenetrate = Bool("ReportingPenetrateTransparent", true);
        optionRange = Float("ReportingDetectRange", new(0.5f, 5f, 0.25f), 1.5f, OptionFormat.Multiplier);
    }
    protected override void Init() => next.Clear();
    protected override void OnGiven(byte playerId) => CustomRoleManager.OnFixedUpdateOthers.Add(Tick);
    public bool SeesThrough(PlayerControl pc) => Has(pc) && optionPenetrate.GetBool();
    private void Tick(PlayerControl pc)
    {
        if (!AmongUsClient.Instance.AmHost || !Playing || pc == null || !Has(pc)) return;
        if (Time.time < next.GetValueOrDefault(pc.PlayerId)) return;
        next[pc.PlayerId] = Time.time + Interval;
        if (!GameStates.IsInTask || MeetingStates.MeetingCalled || !pc.IsAlive() || pc.inVent) return;
        foreach (var body in UnityEngine.Object.FindObjectsOfType<DeadBody>())
        {
            if (body == null || body.Reported || !body.enabled) continue;
            var at = pc.GetTruePosition();
            var distance = Vector2.Distance(at, body.TruePosition);
            if (distance > optionRange.GetFloat()
                && (distance > pc.MaxReportDistance || PhysicsHelpers.AnythingBetween(at, body.TruePosition, Constants.ShipAndObjectsMask, false))) continue;
            var data = Utils.GetPlayerInfoById(body.ParentId);
            if (data == null || HamoAddOns.Transparent.Hides(pc, data)) continue;
            next[pc.PlayerId] = Time.time + 2f;
            pc.CmdReportDeadBody(data);
            return;
        }
    }
}

/// <summary>持っている人がいることを、最初の会議で全員に知らせる</summary>
public sealed class SilverBuzzerAddOn : HamoAddOn
{
    private OptionItem optionLater, optionCount;
    private readonly HashSet<byte> initial = new();
    private readonly HashSet<CustomRoles> initialRoles = new();
    private bool closed, told, later;
    public SilverBuzzerAddOn() : base(CustomRoles.SilverBuzzer, AddOnGroup.Debuff, "#C0C0C0", "Sb") { }
    protected override void SetupOwnOptions()
    {
        optionLater = Bool("SilverBuzzerNotifyAfterFirstGrant", true);
        optionCount = Bool("SilverBuzzerShowInitialCount", false);
    }
    protected override void Init()
    {
        initial.Clear();
        initialRoles.Clear();
        closed = told = later = false;
    }
    public void CloseInitial() => closed = true;
    protected override void OnGiven(byte playerId)
    {
        if (closed)
        {
            later = true;
            return;
        }
        initial.Add(playerId);
        initialRoles.Add(Utils.GetPlayerById(playerId).GetCustomRole());
    }
    public override void OnMeetingStart()
    {
        bool first = !told;
        told = true;
        if (first ? initial.Count == 0 : !later || !optionLater.GetBool()) return;
        later = false;
        var text = $"{GetString("SilverBuzzerAmbush")}\n{Silver(GetString("SilverBuzzerAlarm"))}";
        if (first)
        {
            if (optionCount.GetBool()) text += "\n" + Silver(string.Format(GetString("SilverBuzzerInitialCount"), initial.Count));
            text += "\n" + Silver(string.Format(GetString("SilverBuzzerInitialRoles"),
                $"<size=65%> {string.Join(", ", initialRoles.OrderBy(r => r.ToString()).Select(r => Utils.ColorString(Utils.GetRoleColor(r), Utils.GetRoleName(r))))}</size>"));
        }
        Announce(text);
    }
    private static string Silver(string text) => $"<size=80%><#C0C0C0>{text}</color></size>";
}

/// <summary>生きている間、決めた日か人数になると、会議で役職を全員に知らせる</summary>
public sealed class NewsAddOn : HamoAddOn
{
    private OptionItem optionDay, optionDayEvery, optionPlayers, optionPlayersEvery;
    private bool dayTold, playersTold;
    public NewsAddOn() : base(CustomRoles.News, AddOnGroup.Debuff, "#828282", "Ｎ") { }
    protected override void SetupOwnOptions()
    {
        optionDay = Int("NewsSendDay", 0, 30, 4, OptionFormat.day, zeroIsOff: true);
        optionDayEvery = Bool("Everyturn", false, optionDay);
        optionPlayers = Int("NewsSendPlayerCount", 0, 15, 6, OptionFormat.Players, zeroIsOff: true);
        optionPlayersEvery = Bool("Everyturn", false, optionPlayers);
    }
    protected override void Init() => dayTold = playersTold = false;
    public override void OnMeetingStart()
    {
        var alive = Holders.Where(pc => pc.IsAlive()).ToList();
        if (alive.Count == 0) return;
        bool byDay = optionDay.GetInt() > 0 && MeetingStates.Day >= optionDay.GetInt() && (!dayTold || optionDayEvery.GetBool());
        bool byPlayers = optionPlayers.GetInt() > 0 && Main.AllAlivePlayerControls.Count() <= optionPlayers.GetInt() && (!playersTold || optionPlayersEvery.GetBool());
        if (!byDay && !byPlayers) return;
        dayTold |= byDay;
        playersTold |= byPlayers;
        var roles = string.Join("、", alive.Select(pc => pc.GetCustomRole()).Select(r => Utils.ColorString(Utils.GetRoleColor(r), Utils.GetRoleName(r))));
        Announce(string.Format(GetString($"News_MeetingNews{IRandom.Instance.Next(3)}"), roles));
    }
}

/// <summary>死体が通報されると、通報した人に役職が知られる</summary>
public sealed class NoticeAddOn : HamoAddOn
{
    private OptionItem optionTeam, optionEveryone;
    public NoticeAddOn() : base(CustomRoles.Notice, AddOnGroup.Debuff, "#33455e", "Ｎo") { }
    protected override void SetupOwnOptions()
    {
        optionTeam = Bool("NoticeTellTeam", false);
        optionEveryone = Bool("NoticeTellEveryone", false);
    }
    public override void OnReport(PlayerControl reporter, NetworkedPlayerInfo body)
    {
        if (body == null || reporter == null || !Has(body.PlayerId)) return;
        var victim = Utils.GetPlayerById(body.PlayerId);
        var role = victim.GetCustomRole();
        string subject;
        if (optionTeam.GetBool())
        {
            var team = victim.IsLovers() || victim.Is(CustomRoles.Amanojaku) ? CustomRoleTypes.Neutral : role.GetCustomRoleTypes();
            subject = team switch
            {
                CustomRoleTypes.Impostor or CustomRoleTypes.Madmate => Utils.ColorString(Palette.ImpostorRed, GetString("TeamImpostor")),
                CustomRoleTypes.Neutral => Utils.ColorString(Palette.DisabledGrey, GetString("Neutral")),
                _ => Utils.ColorString(Palette.CrewmateBlue, GetString("TeamCrewmate")),
            };
        }
        else subject = Utils.ColorString(Utils.GetRoleColor(role), Utils.GetRoleName(role));
        Announce(string.Format(GetString(optionTeam.GetBool() ? "NoticeRevealTeamMessage" : "NoticeRevealRoleMessage"), victim.ColoredName(), subject),
            optionEveryone.GetBool() ? byte.MaxValue : reporter.PlayerId);
    }
}

/// <summary>殺した人に役職が知られる</summary>
public sealed class SurrenderAddOn : HamoAddOn
{
    private OptionItem optionOnGuard;
    private readonly HashSet<(byte killer, byte victim)> revealed = new();
    public SurrenderAddOn() : base(CustomRoles.Surrender, AddOnGroup.Debuff, "#FF7500", "s") { }
    protected override void SetupOwnOptions() => optionOnGuard = Bool("SurrenderRevealOnGuard", true);
    protected override void Init() => revealed.Clear();
    protected override void OnGiven(byte playerId)
    {
        CustomRoleManager.SuffixOthers.Add(Suffix);
        CustomRoleManager.EveryoneNeedsSeenNamesOthers.Add(AnyRevealed);
    }
    private bool AnyRevealed() => revealed.Count > 0;
    public void OnMurder(PlayerControl killer, PlayerControl victim)
    {
        if (killer != null && victim != null && killer.PlayerId != victim.PlayerId && Has(victim)) revealed.Add((killer.PlayerId, victim.PlayerId));
    }
    public void OnGuarded(PlayerControl killer, PlayerControl victim)
    {
        if (InUse && optionOnGuard.GetBool()) OnMurder(killer, victim);
    }
    private string Suffix(PlayerControl seer, PlayerControl seen, bool isMeeting)
    {
        if (!isMeeting || seen == null || !revealed.Contains((seer.PlayerId, seen.PlayerId))) return "";
        var role = seen.GetCustomRole();
        return "\n" + Utils.ColorString(Utils.GetRoleColor(role), Utils.GetRoleName(role));
    }
}

/// <summary>動き続けると疲れて遅くなり、止まると戻る</summary>
public sealed class StaminaAddOn : HamoAddOn
{
    private const float Interval = 0.25f;
    private OptionItem optionMax, optionDrain, optionRecover, optionFast, optionSlow, optionThreshold;
    private readonly Dictionary<byte, (float left, Vector2 at, float time, float speed)> states = new();
    public StaminaAddOn() : base(CustomRoles.Stamina, AddOnGroup.Debuff, "#88ccff", "ＳＴ") { }
    protected override void SetupOwnOptions()
    {
        optionMax = Float("StaminaMax", new(5f, 60f, 1f), 20f, OptionFormat.Seconds);
        optionDrain = Float("StaminaDrainRate", new(0.1f, 5f, 0.1f), 1f, OptionFormat.Multiplier);
        optionRecover = Float("StaminaRecoverRate", new(0.1f, 5f, 0.1f), 0.5f, OptionFormat.Multiplier);
        optionFast = Float("StaminaMaxSpeed", new(0.25f, 3f, 0.05f), 1f, OptionFormat.Multiplier);
        optionSlow = Float("StaminaSlowSpeed", new(0.1f, 2f, 0.05f), 0.5f, OptionFormat.Multiplier);
        optionThreshold = Float("StaminaDrainThreshold", new(0f, 1f, 0.05f), 0.5f, OptionFormat.None);
    }
    protected override void Init() => states.Clear();
    protected override void OnGiven(byte playerId) => CustomRoleManager.OnFixedUpdateOthers.Add(Tick);
    public override void OnMeetingStart() => states.Clear();
    private void Tick(PlayerControl pc)
    {
        if (!AmongUsClient.Instance.AmHost || !Playing || pc == null || !GameStates.IsInTask || !Has(pc)) return;
        var id = pc.PlayerId;
        var now = Time.time;
        Vector2 at = pc.transform.position;
        if (!states.TryGetValue(id, out var s))
        {
            states[id] = (optionMax.GetFloat(), at, now, 0f);
            Apply(pc, 1f);
            return;
        }
        var passed = now - s.time;
        if (passed < Interval) return;
        var moved = Vector2.Distance(at, s.at) / passed;
        // テレポートは動いた内に入れない
        bool drains = moved > 0.15f && moved < 20f;
        var left = Mathf.Clamp(s.left + passed * (drains ? -optionDrain.GetFloat() : optionRecover.GetFloat()), 0f, optionMax.GetFloat());
        states[id] = (left, at, now, s.speed);
        Apply(pc, left / optionMax.GetFloat());
    }
    private void Apply(PlayerControl pc, float ratio)
    {
        // 決めた割合を切るまでは息切れしない
        ratio = optionThreshold.GetFloat() is > 0f and var from ? Mathf.Clamp01(ratio / from) : 1f;
        // 設定の送り直しを減らすため、10 段で変える
        var speed = Mathf.Lerp(optionSlow.GetFloat(), optionFast.GetFloat(), Mathf.Round(ratio * 10f) / 10f);
        var s = states[pc.PlayerId];
        if (Mathf.Approximately(s.speed, speed)) return;
        states[pc.PlayerId] = s with { speed = speed };
        PlayerSpeed.Multiply(pc.PlayerId, nameof(CustomRoles.Stamina), speed);
        PlayerGameOptionsSender.SetDirty(pc.PlayerId);
    }
}

/// <summary>時間がたつと名前が大きくなっていく</summary>
public sealed class JumboAddOn : HamoAddOn
{
    private const int Steps = 12;
    private OptionItem optionTime, optionSize, optionReset;
    private float startedAt = -1f, before;
    private int step;
    public JumboAddOn() : base(CustomRoles.Jumbo, AddOnGroup.Debuff, "#ffcc00", "Ｊ") { }
    protected override void SetupOwnOptions()
    {
        optionTime = Float("JumboTimeToMax", new(10f, 300f, 5f), 60f, OptionFormat.Seconds);
        optionSize = IntegerOptionItem.Create("JumboMaxSize", new(150, 10000, 50), 500, TabGroup.Addons, false).SetParent(Parent).SetValueFormat(OptionFormat.Percent);
        optionReset = Bool("JumboResetOnMeeting", true);
    }
    protected override void Init()
    {
        startedAt = -1f;
        before = 0f;
        step = 0;
    }
    protected override void OnGiven(byte playerId)
    {
        CustomRoleManager.OnFixedUpdateOthers.Add(Tick);
        CustomRoleManager.MarkOthers.Add(Mark);
    }
    public override void OnMeetingStart()
    {
        if (startedAt >= 0f && !optionReset.GetBool()) before = Passed;
        else before = 0f;
        startedAt = -1f;
    }
    private float Passed => before + Mathf.Max(0f, Time.time - startedAt - 3f);
    private void Tick(PlayerControl pc)
    {
        if (!Playing || pc == null || !pc.AmOwner || !GameStates.IsInTask || MeetingStates.MeetingCalled) return;
        if (startedAt < 0f) startedAt = Time.time;
        var now = Mathf.Clamp((int)(Passed / optionTime.GetFloat() * Steps), 0, Steps);
        if (now == step) return;
        step = now;
        if (AmongUsClient.Instance.AmHost) Utils.NotifyRoles(ForceLoop: true);
    }
    private int Percent => 100 + (optionSize.GetInt() - 100) * step / Steps;
    /// <summary>名前を囲む大きさ (会議では大きくしない)</summary>
    public string Enlarge(PlayerControl seen, string name, bool isMeeting)
        => !InUse || isMeeting || step == 0 || !Has(seen) || !seen.IsAlive() ? name : $"<size={Percent}%>{name}</size>";
    private string Mark(PlayerControl seer, PlayerControl seen, bool isMeeting)
        => !isMeeting && Has(seen ?? seer) && Has(seer) ? $"<size=60%><#ffcc00>({Percent}%)</color></size>" : "";
}

/// <summary>決めた日より前に死ぬと、陣営が勝っても負ける</summary>
/// <summary>決めた人数をキルしないと勝てない。キルすれば、陣営が負けても勝つ</summary>
public sealed class BorderAddOn : HamoAddOn
{
    private OptionItem optionCooldown, optionKills;
    public BorderAddOn() : base(CustomRoles.Border, AddOnGroup.Debuff, "#8b0000", "Ｂ") { }
    protected override bool CanHave(PlayerControl pc) => IsKiller(pc) && !pc.Is(CustomRoles.BorderKiller) && !pc.Is(CustomRoles.CountKiller);
    protected override void SetupOwnOptions()
    {
        optionCooldown = Float("KillCooldown", new(0f, 180f, 0.5f), 20f, OptionFormat.Seconds);
        optionKills = Int("BorderKillerMissionKillcount", 1, 14, 3, OptionFormat.Players);
    }
    public void AdjustKillCooldown(PlayerControl pc)
    {
        if (Has(pc)) Main.AllPlayerKillCooldown[pc.PlayerId] = optionCooldown.GetFloat();
    }
    public override void CheckWin(GameOverReason reason)
    {
        foreach (var pc in Holders)
            if (PlayerState.GetByPlayerId(pc.PlayerId).GetKillCount(true) >= optionKills.GetInt()) Win(pc);
            else Lose(pc);
    }
}

public sealed class SurvivingAddOn : HamoAddOn
{
    private OptionItem optionDays;
    private readonly Dictionary<byte, int> diedOn = new();
    public SurvivingAddOn() : base(CustomRoles.Surviving, AddOnGroup.Debuff, "#10FF00", "Sv") { }
    protected override void SetupOwnOptions() => optionDays = Int("SurvivingDays", 1, 99, 3, OptionFormat.day);
    protected override void Init() => diedOn.Clear();
    public void NoteDeaths()
    {
        foreach (var pc in Holders)
            if (pc.IsAlive()) diedOn.Remove(pc.PlayerId);
            else diedOn.TryAdd(pc.PlayerId, MeetingStates.Day);
    }
    public override void CheckWin(GameOverReason reason)
    {
        NoteDeaths();
        foreach (var pc in Holders)
            if (!pc.IsAlive() && diedOn.GetValueOrDefault(pc.PlayerId) < optionDays.GetInt()) Lose(pc);
    }
}
