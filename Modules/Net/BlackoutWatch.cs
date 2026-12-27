using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TownOfHostL.Attributes;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// <summary>
/// 暗転したまま動けない人を見つけて、ホストが自動で戻す。
///
/// 客の画面が黒いかどうかはホストから見えないが、黒いままの人は HUD が出ず、ほとんどの人は歩きも操作もしなくなる。
/// イントロや会議の後しばらくたっても何も届かない人へ、/bo と同じ戻し (<see cref="ScreenRescue"/>) を行う。
/// それでも何も届かなければもう 1 回だけ戻し、駄目ならホストに知らせる。
/// 離席しているだけの人に続けて当てないよう、前の場面と会議で一度も動いていない人には行わない (戻しても、本人の画面に短い演出が出るだけ)
/// </summary>
public static class BlackoutWatch
{
    private const string Tag = nameof(BlackoutWatch);
    // 湧く場面が始まってから戻すまでの秒数 (最初の場面は、読み込みの遅い人を待つ)
    private const float Quiet = 20f, FirstQuiet = 45f;
    // 戻しの演出 (約 11 秒) が終わってから、動き出すのを待つ分も足した秒数
    private const float AfterRescue = 24f;
    private const float SeatSeconds = 6f;
    private const float StepSeconds = 0.4f;
    private const int StepsNeeded = 3;

    private sealed class Seat
    {
        public float At;
        public int Tries;
        // これより前に届いた位置は、本編が会議明けに席へ戻した分なので数えない
        public float MoveFrom;
    }

    private static readonly Dictionary<byte, Seat> waiting = new();
    private static readonly Dictionary<byte, (Vector2 at, int count)> steps = new();
    private static float nextStepAt;
    // この場面・前の場面で本人の動きが届いた人
    private static HashSet<byte> active = new(), before;

    [GameModuleInitializer]
    public static void Init()
    {
        waiting.Clear();
        active.Clear();
        steps.Clear();
        before = null;
        open = false;
    }

    /// <summary>湧く場面が始まった (イントロの終わり・追放の画面の終わり)</summary>
    public static void Begin()
    {
        waiting.Clear();
        open = true;
        if (!AmongUsClient.Instance.AmHost || !(Options.BlackoutAutoRescue?.GetBool() ?? true)) return;
        float now = Time.realtimeSinceStartup;
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            if (!pc || pc.AmOwner || pc.Data == null || pc.Data.Disconnected || pc.GetClientId() < 0 || TownOfHostL.Core.CustomNetObject.Is(pc)) continue;
            // 同じ版の TOHL の人は暗転しない (DontBlackoutPatch)
            if (IsSafe(pc) || before != null && !before.Contains(pc.PlayerId) && !active.Contains(pc.PlayerId)) continue;
            waiting[pc.PlayerId] = new Seat { At = now + (before == null ? FirstQuiet : Quiet), MoveFrom = now + SeatSeconds };
        }
        if (waiting.Count > 0) Logger.Info($"見張る人: {string.Join(", ", waiting.Keys)}", Tag);
    }

    /// <summary>会議が始まった</summary>
    public static void End()
    {
        waiting.Clear();
        if (!open) return; // 1 つの場面の終わりに何度か呼ばれる
        open = false;
        before = active;
        active = new();
    }

    private static bool open;

    /// <summary>暗転しない客か (同じ版の TOHL)</summary>
    public static bool IsSafe(PlayerControl pc) => !AsVanilla && ModClientSync.IsPeer(pc.OwnerId);

    /// <summary>試験用: TOHL の客を本編の客と同じに扱う</summary>
    public static bool AsVanilla;
#if DEBUG
    /// <summary>試験用: 会議の後の人数の足しを止めて、わざと暗転させる</summary>
    public static bool MakeBlack;
#endif

    /// <summary>電文が届いた。本人が画面を見て行う操作だけを数える (体の知らせや、同じ版の TOHL の知らせは数えない)</summary>
    public static void OnRpc(PlayerControl pc, byte callId)
    {
        if ((RpcCalls)callId is RpcCalls.SendChat or RpcCalls.SendQuickChat or RpcCalls.CompleteTask or RpcCalls.ReportDeadBody or RpcCalls.CheckMurder
            or RpcCalls.CheckShapeshift or RpcCalls.CheckProtect or RpcCalls.CheckVanish or RpcCalls.CheckAppear or RpcCalls.CastVote)
            Note(pc, ((RpcCalls)callId).ToString());
    }

    private static void Note(PlayerControl pc, string why)
    {
        if (!pc) return;
        active.Add(pc.PlayerId);
        if (waiting.Count > 0 && waiting.Remove(pc.PlayerId)) Logger.Info($"{pc.PlayerId} は動いている ({why})", Tag);
    }

    // 位置の知らせは立っているだけでも届くことがあり、受け取った列もすぐには空にならないので、本人の体が続けて動いた時だけ「歩いた」と数える
    private static void CountSteps()
    {
        float t = Time.realtimeSinceStartup;
        if (t < nextStepAt) return;
        nextStepAt = t + StepSeconds;
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            if (!pc || pc.AmOwner || !pc.NetTransform || TownOfHostL.Core.CustomNetObject.Is(pc)) continue;
            bool watched = waiting.TryGetValue(pc.PlayerId, out var seat);
            if (!watched && active.Contains(pc.PlayerId)) continue;
            Vector2 at = pc.transform.position;
            bool known = steps.TryGetValue(pc.PlayerId, out var s);
            float moved = known ? Vector2.Distance(at, s.at) : 0f;
            if (watched && t < seat.MoveFrom) s.count = 0;
            else if (moved is > 0.15f and < 3f) s.count++; // 大きく飛んだ分は、湧き直しやワープ
            steps[pc.PlayerId] = (at, s.count);
            if (s.count < StepsNeeded) continue;
            steps[pc.PlayerId] = (at, 0);
            Note(pc, "歩いた");
        }
    }

    private static void Update()
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameStates.IsInTask) return;
        CountSteps();
        if (waiting.Count == 0) return;
        float now = Time.realtimeSinceStartup;
        if (!waiting.Values.Any(s => now >= s.At)) return;
        if (MeetingHud.Instance || ExileController.Instance || MeetingStates.MeetingCalled || AntiBlackout.IsCached || AntiBlackout.IsRevertPending) return;
        foreach (var (id, seat) in waiting.Where(kv => now >= kv.Value.At).ToArray())
        {
            var pc = Utils.GetPlayerById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected || pc.GetCustomRole().IsSpectator())
            {
                waiting.Remove(id);
                continue;
            }
            if (seat.Tries >= 2)
            {
                waiting.Remove(id);
                HostNote.Post(string.Format(Translator.GetString("BlackoutWatch.Still"), pc.GetPlainName()));
                continue;
            }
            // 役職の力で止められている間は待つ
            if (PlayerSpeed.Get(id) <= Main.MinSpeed) { seat.At = now + 5f; continue; }
            seat.Tries++;
            seat.At = now + AfterRescue;
            seat.MoveFrom = now + 18f; // 戻しの演出の終わりにも席へ戻る
            Logger.Warn($"{pc.GetNameWithRole().RemoveHtmlTags()} から何も届かないので、画面を戻す ({seat.Tries} 回目)", Tag);
            Incidents.Add(Incidents.Kind.Blackout, string.Format(Translator.GetString("Incident.BlackoutWatch"), pc.GetRealName(), seat.Tries));
            ScreenRescue.AutoRescue(new[] { pc });
        }
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate)), PatchBundle(PatchBundles.Standard)]
    private static class DrivePatch
    {
        public static void Postfix() => Update();
    }
}
