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
/// 選ぶ画面まで進めずに止まっている。2026-12-06 のログでは、10 人の部屋で客 9 人全員が湧けないまま暗転し、4 人が抜けた。
/// その人には /bo と同じ戻し (本人の画面にだけ見えない会議を出して閉じる。ScreenRescue) を 1 回だけ行う。
/// 会議が開くところ (初手会議・預かった通報) なら、会議そのもので戻るので行わない。
/// </summary>
public static class SpawnStuckWatch
{
    // ホストの画面で湧く場面が始まってから、止まっているとみなすまでの秒数
    // (客のイントロの終わりの遅れ数秒 + 選ぶ画面の制限 10 秒 + SnapTo が届くまでの遅れ)
    private const float StuckSeconds = 18f;

    private static float phaseAt = float.PositiveInfinity;
    private static readonly HashSet<byte> rescued = new();

    [GameModuleInitializer]
    public static void Init()
    {
        phaseAt = float.PositiveInfinity;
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
        // 会議が開くところなら、会議で戻る (見えない会議と重ねない)
        if (MeetingStates.MeetingCalled || GameStates.CalledMeeting || Revive.HasHeldReport) return;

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
        ScreenRescue.AutoRescue(stuck);
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    private static class DrivePatch
    {
        public static void Postfix() => Update();
    }
}
