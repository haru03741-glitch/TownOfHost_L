using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TownOfHostL.Attributes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// <summary>
/// エアシップで、イントロや追放の画面の後に湧き位置を選べないまま止まった人 (画面が暗いまま) を、ホストが自動で戻す。
///
/// 本編の客は湧き位置を選ぶと、選んだ場所への SnapTo を送る (RandomSpawn の FirstTP が下りる)。選ぶ画面には 10 秒の制限があり、
/// 時間が来ると本編が勝手に選ぶので、ホストの画面で湧く場面が始まってから十分たっても SnapTo が来ない人は、
/// 選ぶ画面まで進めずに止まっている。2026-12-06 のログでは、続けて 3 試合、客の全員が湧けないまま暗転した。
/// その人には /bo と同じ戻し (本人の画面にだけ見えない会議を出して閉じる。ScreenRescue) を 1 回だけ行う。
/// 同じ日の 5 試合目でホストが /bo を打つと、10 人全員がその 10 秒後に湧き位置を選べた。
/// 会議を開くだけでは戻らない (会議の間も真っ暗のまま。戻した直後に会議を開くと「見えない」が残る) ので、
/// 初手会議は戻している間と、戻した人が湧くまで待つ (FirstTurnMeeting)。
/// </summary>
public static class SpawnStuckWatch
{
    // ホストの画面で湧く場面が始まってから、止まっているとみなすまでの秒数。
    // 客のイントロはホストより先に終わり、無事な試合では客はホストのイントロの終わりから 3 秒以内に湧いている。
    // 選ぶ画面の制限 10 秒と SnapTo が届くまでの遅れを足した物
    private const float StuckSeconds = 12f;
    // 戻しを始めてから、「誰も追放されなかった」の演出を終えて湧き位置を選び終えるまで (実機で約 10 秒) + 余裕
    private const float RescueSeconds = 14f;
    private static float rescuedAt = float.NegativeInfinity;

    /// <summary>湧けない人を戻している途中か (この間は会議を開かない)</summary>
    public static bool Rescuing => Time.realtimeSinceStartup - rescuedAt < RescueSeconds;

    private static float phaseAt = float.PositiveInfinity;
    private static readonly HashSet<byte> rescued = new();

    [GameModuleInitializer]
    public static void Init()
    {
        phaseAt = float.PositiveInfinity;
        rescuedAt = float.NegativeInfinity;
        rescued.Clear();
    }

    /// <summary>ホストの画面で湧く場面が始まった (イントロの終わり・追放の画面の終わり)</summary>
    public static void Begin()
    {
        phaseAt = Time.realtimeSinceStartup;
        rescued.Clear();
    }

    /// <summary>会議が始まった (湧く場面の見張りをやめる)</summary>
    public static void End() => phaseAt = float.PositiveInfinity;

    private static void Update()
    {
        if (float.IsPositiveInfinity(phaseAt)) return;
        var client = AmongUsClient.Instance;
        if (!client || !client.AmHost || !GameStates.IsInGame || !GameMap.IsAirship) return;
        if (Time.realtimeSinceStartup - phaseAt < StuckSeconds) return;
        if (!GameStates.IsInTask || MeetingHud.Instance || ExileController.Instance) return;
        // 会議が開き始めたところなら、見えない会議と重ねない (初手会議は戻すのを待つので、ここには来ない)
        if (MeetingStates.MeetingCalled) return;

        var firstTp = RandomSpawn.CustomNetworkTransformPatch.FirstTP;
        var stuck = Main.AllAlivePlayerControls
            .Where(pc => pc != null && !pc.AmOwner && pc.Data != null && !pc.Data.Disconnected
                && !rescued.Contains(pc.PlayerId) && !pc.GetCustomRole().IsSpectator()
                && !TownOfHostL.Core.CustomNetObject.Is(pc)
                && firstTp.TryGetValue(pc.PlayerId, out var waiting) && waiting)
            .ToList();
        // 見張りは 1 つの湧く場面につき 1 回だけ (直した後も SnapTo が来ない人へ繰り返さない)
        phaseAt = float.PositiveInfinity;
        if (stuck.Count == 0) return;
        foreach (var pc in stuck) rescued.Add(pc.PlayerId);
        Logger.Warn($"湧き位置を選べないまま {StuckSeconds} 秒たった人を戻す: {string.Join(", ", stuck.Select(pc => pc.GetRealName()))}", "SpawnStuckWatch");
        Incidents.Add(Incidents.Kind.Blackout, string.Format(Translator.GetString("Incident.SpawnStuck"), string.Join(", ", stuck.Select(pc => pc.GetRealName())), StuckSeconds));
        // 1 人ずつずらして戻すので、最後の人の戻しの始まりから数える
        int n = ScreenRescue.AutoRescue(stuck);
        if (n > 0) rescuedAt = Time.realtimeSinceStartup + (n - 1) * ScreenRescue.AutoRescueGap;
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class DrivePatch
    {
        public static void Postfix() => Update();
    }
}
