using System.Linq;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using TownOfHostL.Attributes;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// アドミン・カメラ (ドアログを含む)・バイタルを使える時間の上限。全員で 1 つの持ち時間を使い、尽きたら誰も使えない。
/// 使っているかは、装置の前で止まっているかで見る (本編は客が装置を開いたことをホストに知らせないため)。
/// 尽きた装置は、装置の無効化と同じく、近づいた人にだけ通信妨害を送って使えなくする。持ち時間は試合ごと、または会議ごとに戻す。
/// </summary>
/// <remarks>TownOfHost-K (KYMario/TownOfHost-K@4c57eede Modules/DisableDevice.cs TimeLimitDevices) を元にした (TownOfHost-hamo rar006/TownOfHost-hamo@f7b00a9e 経由)。</remarks>
public static class DeviceTimer
{
    public enum Kind { Admin, Camera, Vital }
    public enum ResetMode { PerGame, PerMeeting }

    public static OptionItem Enabled;
    static OptionItem resetMode;
    static OptionItem adminLimit;
    static OptionItem cameraLimit;
    static OptionItem vitalLimit;
    static OptionItem showInMeeting;
    static OptionItem plateOnName;
    static OptionItem turnLimit, turnAdmin, turnCamera, turnVital;
    static OptionItem reviveCount, reviveAdmin, reviveCamera, reviveVital;
    static OptionItem canSee, canSeeImp, canSeeMad, canSeeCrew, canSeeNeu;

    public static void SetupCustomOption()
    {
        Enabled = StringOptionItem.Create("DeviceTimeLimit", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.yellow)
            .SetGameMode(CustomGameMode.Standard);
        resetMode = StringOptionItem.Create("DeviceTimeLimitReset", new string[] { "DeviceTimeLimit.PerGame", "DeviceTimeLimit.PerMeeting" }, 0, TabGroup.ModMainSettings, false).SetParent(Enabled)
            .SetGameMode(CustomGameMode.Standard);
        adminLimit = FloatOptionItem.Create("DeviceTimeLimitAdmin", new(0f, 300f, 5f), 60f, TabGroup.ModMainSettings, false).SetParent(Enabled)
            .SetValueFormat(OptionFormat.Seconds).SetZeroNotation(OptionZeroNotation.Infinity)
            .SetGameMode(CustomGameMode.Standard);
        cameraLimit = FloatOptionItem.Create("DeviceTimeLimitCamera", new(0f, 300f, 5f), 60f, TabGroup.ModMainSettings, false).SetParent(Enabled)
            .SetValueFormat(OptionFormat.Seconds).SetZeroNotation(OptionZeroNotation.Infinity)
            .SetGameMode(CustomGameMode.Standard);
        vitalLimit = FloatOptionItem.Create("DeviceTimeLimitVital", new(0f, 300f, 5f), 60f, TabGroup.ModMainSettings, false).SetParent(Enabled)
            .SetValueFormat(OptionFormat.Seconds).SetZeroNotation(OptionZeroNotation.Infinity)
            .SetGameMode(CustomGameMode.Standard);
        showInMeeting = StringOptionItem.Create("DeviceTimeLimitShowInMeeting", new string[] { "ColoredOff", "ColoredOn" }, 1, TabGroup.ModMainSettings, false).SetParent(Enabled)
            .SetGameMode(CustomGameMode.Standard).SetTopic(OptionTopic.Meeting);
        SetupHamoOptions();
    }

    static OptionItem Sec(string key, float def, OptionItem parent) => FloatOptionItem.Create(key, new(0f, 300f, 5f), def, TabGroup.ModMainSettings, false).SetParent(parent)
        .SetValueFormat(OptionFormat.Seconds).SetZeroNotation(OptionZeroNotation.Infinity).SetGameMode(CustomGameMode.Standard);
    static OptionItem Flag(string key, bool def, OptionItem parent) => BooleanOptionItem.Create(key, def, TabGroup.ModMainSettings, false).SetParent(parent).SetGameMode(CustomGameMode.Standard);

    static void SetupHamoOptions()
    {
        turnLimit = Flag("TurnTimeLimitDevice", false, Enabled);
        turnAdmin = Sec("TurnTimeLimitAdmin", 20f, turnLimit);
        turnCamera = Sec("TurnTimeLimitCamAndLog", 20f, turnLimit);
        turnVital = Sec("TurnTimeLimitVital", 20f, turnLimit);
        reviveCount = IntegerOptionItem.Create("ReviveTimelimitplayercount", new(0, 15, 1), 0, TabGroup.ModMainSettings, false).SetParent(Enabled)
            .SetValueFormat(OptionFormat.Players).SetZeroNotation(OptionZeroNotation.Off).SetGameMode(CustomGameMode.Standard);
        reviveAdmin = FloatOptionItem.Create("ReviveAddAdmin", new(0f, 300f, 5f), 15f, TabGroup.ModMainSettings, false).SetParent(reviveCount).SetValueFormat(OptionFormat.Seconds).SetGameMode(CustomGameMode.Standard);
        reviveCamera = FloatOptionItem.Create("ReviveAddCamAndLog", new(0f, 300f, 5f), 15f, TabGroup.ModMainSettings, false).SetParent(reviveCount).SetValueFormat(OptionFormat.Seconds).SetGameMode(CustomGameMode.Standard);
        reviveVital = FloatOptionItem.Create("ReviveAddVital", new(0f, 300f, 5f), 15f, TabGroup.ModMainSettings, false).SetParent(reviveCount).SetValueFormat(OptionFormat.Seconds).SetGameMode(CustomGameMode.Standard);
        plateOnName = Flag("DeviceTimeLimitShowOnPlate", true, showInMeeting);
        canSee = Flag("CanSeeTimeLimit", false, showInMeeting);
        canSeeImp = Flag("CanseeImpTimeLimit", true, canSee);
        canSeeMad = Flag("CanseeMadTimeLimit", true, canSee);
        canSeeCrew = Flag("CanseeCrewTimeLimit", true, canSee);
        canSeeNeu = Flag("CanseeNeuTimeLimit", true, canSee);
    }

    public static bool IsActive => Enabled != null && Enabled.GetBool() && Options.CurrentGameMode == CustomGameMode.Standard;

    // 種類ごとの使った秒数
    static readonly float[] used = new float[3];
    // 人ごとの、前に見た位置と時刻
    static readonly Dictionary<byte, (Vector2 pos, float at)> lastSeen = new();
    static readonly bool[] announced = new bool[3];

    [GameModuleInitializer]
    public static void Init()
    {
        for (var i = 0; i < bonus.Length; i++) bonus[i] = 0f;
        bonusAdded = false;
        plateSnapshot = null;
        lastBonusCheck = 0f;
        ResetAll();
    }

    static readonly float[] turnUsed = new float[3];
    static readonly float[] bonus = new float[3];
    static bool bonusAdded;
    static float lastBonusCheck;

    static void ResetAll()
    {
        for (var i = 0; i < used.Length; i++) { used[i] = 0f; announced[i] = false; turnUsed[i] = 0f; }
        lastSeen.Clear();
    }

    static float BaseLimit(Kind kind) => (kind switch { Kind.Admin => adminLimit, Kind.Camera => cameraLimit, _ => vitalLimit }).GetFloat();
    static float Limit(Kind kind) => BaseLimit(kind) <= 0f ? 0f : BaseLimit(kind) + bonus[(int)kind];
    static float TurnLimit(Kind kind) => turnLimit == null || !turnLimit.GetBool() ? 0f
        : (kind switch { Kind.Admin => turnAdmin, Kind.Camera => turnCamera, _ => turnVital }).GetFloat();

    static bool GameExhausted(Kind kind)
    {
        var limit = Limit(kind);
        return limit > 0f && used[(int)kind] >= limit;
    }

    static bool TurnExhausted(Kind kind)
    {
        var limit = TurnLimit(kind);
        return limit > 0f && turnUsed[(int)kind] >= limit;
    }

    public static bool IsExhausted(Kind kind)
    {
        if (!IsActive) return false;
        return GameExhausted(kind) || TurnExhausted(kind);
    }

    static void CheckBonus()
    {
        if (bonusAdded || reviveCount == null) return;
        var n = reviveCount.GetInt();
        if (n <= 0 || Main.AllAlivePlayerControls.Count() > n) return;
        bonusAdded = true;
        bonus[(int)Kind.Admin] += reviveAdmin.GetFloat();
        bonus[(int)Kind.Camera] += reviveCamera.GetFloat();
        bonus[(int)Kind.Vital] += reviveVital.GetFloat();
        for (var i = 0; i < announced.Length; i++) announced[i] = GameExhausted((Kind)i);
    }

    static bool CanSeeInMeeting(PlayerControl pc)
    {
        if (canSee == null || !canSee.GetBool()) return true;
        if (pc == null) return false;
        return (pc.Is(Roles.Core.CustomRoleTypes.Impostor) && canSeeImp.GetBool())
            || (pc.Is(Roles.Core.CustomRoleTypes.Madmate) && canSeeMad.GetBool())
            || (pc.Is(Roles.Core.CustomRoleTypes.Crewmate) && canSeeCrew.GetBool())
            || (pc.Is(Roles.Core.CustomRoleTypes.Neutral) && canSeeNeu.GetBool());
    }

    static float Remaining(Kind kind) => Mathf.Max(0f, Limit(kind) - used[(int)kind]);

    // 会議の始めに残り時間を写しておく (会議ごとに戻す設定だと、会議の始めに使った分が 0 に戻るため)
    static string plateSnapshot;

    static string PlateBody()
    {
        var parts = new List<string>();
        foreach (var k in new[] { Kind.Admin, Kind.Camera, Kind.Vital })
        {
            if (Limit(k) <= 0f || !OnMap(k)) continue;
            parts.Add($"{KindName(k)}:{(GameExhausted(k) ? "×" : $"{Mathf.CeilToInt(Remaining(k))}s")}");
        }
        return string.Join(" ", parts);
    }

    /// <summary>
    /// 会議で、名前の下に出す装置の残り時間 (hamo と同じ)。
    /// 出さない時は空。死んでいる人はいつでも見える。
    /// </summary>
    public static string MeetingPlateText(PlayerControl seer)
    {
        if (!IsActive || showInMeeting == null || !showInMeeting.GetBool() || plateOnName == null || !plateOnName.GetBool()) return "";
        if (seer == null || (seer.IsAlive() && !CanSeeInMeeting(seer))) return "";
        var body = plateSnapshot ?? PlateBody();
        // 名札は本人の画面だと役職の行と名前も入る。折り返すと枠からはみ出すので、1 行に収まる大きさにする
        return body == "" ? "" : $"<size={MeetingDisplayText.FitSize(body, 45)}%><nobr>{body}</nobr></size>";
    }

    /// <summary>
    /// 名前の下に残り時間を出す人 (生きている人のうち PlayerId がいちばん大きい人)。
    /// 見る人自身の名札は役職などの行があって枠に収まらないので、ほかに生きている人がいれば避ける
    /// </summary>
    public static PlayerControl MeetingPlateTarget(PlayerControl seer)
    {
        PlayerControl last = null;
        foreach (var p in Main.AllAlivePlayerControls)
            if (p.PlayerId != seer.PlayerId && (last == null || p.PlayerId > last.PlayerId)) last = p;
        return last ?? (seer.IsAlive() ? seer : null);
    }

    /// <summary>その位置の近くにある装置。無ければ null</summary>
    static Kind? NearKind(Vector2 pos)
    {
        EnsureDevices();
        var distance = DisableDevice.UsableDistance();
        foreach (var (devicePos, kind) in devices)
            if (Vector2.Distance(pos, devicePos) <= distance) return kind;
        return null;
    }

    // 今のマップの装置の位置と種類 (マップが変わった時だけ作り直す)
    static readonly List<(Vector2 pos, Kind kind)> devices = new();
    static int devicesMap = -1;

    static void EnsureDevices()
    {
        var map = (int)GameMap.Current;
        if (map != devicesMap) BuildDevices(map);
    }

    static bool OnMap(Kind kind)
    {
        EnsureDevices();
        foreach (var (_, k) in devices)
            if (k == kind) return true;
        return false;
    }

    static void BuildDevices(int map)
    {
        devicesMap = map;
        devices.Clear();
        var prefix = GameMap.ToBase((MapNames)map).ToString();
        foreach (var (name, _) in DisableDevice.DevicePos)
        {
            if (!name.StartsWith(prefix)) continue;
            var devicePos = DisableDevice.Pos(name);
            if (name.EndsWith("Admin")) devices.Add((devicePos, Kind.Admin));
            else if (name.EndsWith("Camera") || name.EndsWith("DoorLog")) devices.Add((devicePos, Kind.Camera));
            else if (name.EndsWith("Vital")) devices.Add((devicePos, Kind.Vital));
        }
    }

    /// <summary>
    /// DisableDevice.FixedUpdate から 1 人ずつ呼ぶ。装置の前で止まっている間を持ち時間から引く。
    /// 近くの装置が尽きていれば true (使えなくする)
    /// </summary>
    public static bool Track(PlayerControl pc, Vector2 pos)
    {
        if (!IsActive || pc == null || !pc.IsAlive()) return false;
        if (Time.time - lastBonusCheck >= 1f)
        {
            lastBonusCheck = Time.time;
            CheckBonus();
        }
        var kind = NearKind(pos);
        if (kind == null)
        {
            lastSeen.Remove(pc.PlayerId);
            return false;
        }
        var k = kind.Value;
        if (IsExhausted(k))
        {
            if (pc.AmOwner) CloseHostDevice(k);
            return true;
        }
        var now = Time.time;
        // ホストは開いているかを自分の画面で見る。客は分からないので、装置の前で止まっている間を使っているとみなす
        var inUse = pc.AmOwner ? IsHostDeviceOpen(k) : (lastSeen.TryGetValue(pc.PlayerId, out var seen) && (seen.pos - pos).sqrMagnitude < 0.0001f);
        if (inUse && lastSeen.TryGetValue(pc.PlayerId, out var last)
            && !pc.inVent && GameStates.IsInTask && !Utils.IsActive(SystemTypes.Comms))
        {
            used[(int)k] += now - last.at;
            turnUsed[(int)k] += now - last.at;
            if (GameExhausted(k) && !announced[(int)k])
            {
                announced[(int)k] = true;
                Utils.SendMessageAutoSplit(string.Format(GetString("DeviceTimeLimit.Exhausted"), KindName(k)), true, GetString("DeviceTimeLimit.Title"));
                Logger.Info($"{k} の持ち時間が尽きた", nameof(DeviceTimer));
            }
        }
        lastSeen[pc.PlayerId] = (pos, now);
        return false;
    }

    // ホストの画面でその種類の装置が開いているか
    static bool IsHostDeviceOpen(Kind kind)
    {
        if (kind == Kind.Admin)
            return MapBehaviour.Instance != null && MapBehaviour.Instance.IsOpen && MapBehaviour.Instance.countOverlay != null
                && MapBehaviour.Instance.countOverlay.gameObject.activeSelf;
        var game = Minigame.Instance;
        if (game == null) return false;
        if (kind == Kind.Vital) return game.TryCast<VitalsMinigame>() != null;
        return game.TryCast<SurveillanceMinigame>() != null || game.TryCast<PlanetSurveillanceMinigame>() != null
            || game.TryCast<FungleSurveillanceMinigame>() != null || game.TryCast<SecurityLogGame>() != null;
    }

    // ホストは自分の画面で装置を開いているので、尽きたら閉じる
    /// <summary>ホストが開いている情報機器を全部閉じる</summary>
    public static void CloseHostDevices()
    {
        foreach (var kind in new[] { Kind.Admin, Kind.Camera, Kind.Vital }) CloseHostDevice(kind);
    }
    static void CloseHostDevice(Kind kind)
    {
        if (!IsHostDeviceOpen(kind)) return;
        if (kind == Kind.Admin) MapBehaviour.Instance.Close();
        else Minigame.Instance.Close();
    }

    static string KindName(Kind kind) => GetString(kind switch
    {
        Kind.Admin => "DeviceTimeLimit.Admin",
        // MIRA HQ にはカメラの代わりにドアログがある
        Kind.Camera => GameMap.Base == MapNames.MiraHQ ? "DeviceTimeLimit.DoorLog" : "DeviceTimeLimit.CameraOnly",
        _ => "DeviceTimeLimit.Vital",
    });

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.OnDestroy))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class MeetingEndPatch
    {
        public static void Postfix() => plateSnapshot = null;
    }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class MeetingStartPatch
    {
        public static void Postfix()
        {
            if (!AmongUsClient.Instance.AmHost || !IsActive) return;
            lastSeen.Clear();
            CheckBonus();
            for (var i = 0; i < turnUsed.Length; i++) turnUsed[i] = 0f;
            plateSnapshot = PlateBody();
            if (showInMeeting.GetBool())
            {
                var lines = new List<string>();
                foreach (var k in new[] { Kind.Admin, Kind.Camera, Kind.Vital })
                {
                    if (Limit(k) <= 0f || !OnMap(k)) continue;
                    lines.Add($"{KindName(k)}: {(GameExhausted(k) ? "×" : $"{Mathf.CeilToInt(Remaining(k))}s")}");
                }
                if (lines.Count > 0)
                {
                    var text = string.Join("\n", lines);
                    if (canSee != null && canSee.GetBool())
                    {
                        foreach (var pc in Main.AllPlayerControls)
                            if (CanSeeInMeeting(pc))
                                Utils.SendMessageAutoSplit(text, true, GetString("DeviceTimeLimit.Title"), pc.PlayerId);
                    }
                    else Utils.SendMessageAutoSplit(text, true, GetString("DeviceTimeLimit.Title"));
                }
            }
            // 会議ごとに戻す時は、会議の後の分として数え直す
            if (resetMode.GetValue() == (int)ResetMode.PerMeeting) ResetAll();
        }
    }
}
