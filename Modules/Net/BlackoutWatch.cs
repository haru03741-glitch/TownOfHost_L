using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TownOfHostL.Attributes;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// 暗転したまま動けない人を見つけて、ホストが自動で戻す。
public static class BlackoutWatch
{
    private const string Tag = nameof(BlackoutWatch);
    private const float Quiet = 20f, FirstQuiet = 25f;
    private const float AfterRescue = 24f;
    private const float SeatSeconds = 6f;
    private const float StepSeconds = 0.4f;
    private const int StepsNeeded = 3;
    private const float CrowdAfter = 11f, CrowdGap = 0.4f;
    internal static int CrowdMin = 3;

    private sealed class Seat
    {
        public float At;
        public int Tries;
        public float MoveFrom;
    }

    private static readonly Dictionary<byte, Seat> waiting = new();
    private static readonly Dictionary<byte, (Vector2 at, int count)> steps = new();
    private static float nextStepAt;
    private static HashSet<byte> active = new(), before;
    private const float KillGrace = 1.5f, VanillaKillTimer = 10f, EarlyMargin = 3f;
    private static readonly HashSet<byte> brokenIntro = new();
    private static float introEndAt = -1f;
    private static readonly HashSet<byte> unsure = new();
    private static bool noted;
    private static int crowd;
    private static float crowdAt;
    private static readonly string[] BlackWords = { "暗転", "真っ暗", "まっくら", "真っ黒", "black screen", "blackscreen" };

    public static bool IntroSettled => GameStates.IsFreePlay || introEndAt >= 0f && Time.realtimeSinceStartup >= introEndAt + KillGrace;

    [GameModuleInitializer]
    public static void Init()
    {
        waiting.Clear();
        active.Clear();
        steps.Clear();
        before = null;
        open = false;
        brokenIntro.Clear();
        introEndAt = -1f;
        unsure.Clear();
        noted = false;
        crowd = 0;
    }

    public static void Begin()
    {
        waiting.Clear();
        open = true;
        if (introEndAt < 0f) introEndAt = Time.realtimeSinceStartup;
        if (!AmongUsClient.Instance.AmHost || !(Options.BlackoutAutoRescue?.GetBool() ?? true)) return;
        float now = Time.realtimeSinceStartup;
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            if (!pc || pc.AmOwner || pc.Data == null || pc.Data.Disconnected || pc.GetClientId() < 0 || TownOfHostL.Core.CustomNetObject.Is(pc)) continue;
            // 同じ版の TOHL の人は暗転しない (DontBlackoutPatch)
            if (IsSafe(pc) || before != null && !before.Contains(pc.PlayerId) && !active.Contains(pc.PlayerId) && !unsure.Contains(pc.PlayerId)) continue;
            // かくれんぼでは、すぐ隠れて動かなくなる人と、しばらく動けない鬼がいる
            bool hns = !PatchBundleSet.StandardLive;
            if (hns && !pc.IsAlive()) continue;
            waiting[pc.PlayerId] = new Seat { At = now + (hns || before == null ? FirstQuiet : Quiet), MoveFrom = now + (hns ? 0f : SeatSeconds) };
        }
        crowd = before == null && !GameMap.IsAirship ? waiting.Count : 0;
        crowdAt = now + CrowdAfter;
        foreach (var id in brokenIntro) Hurry(id);
        unsure.Clear();
        if (waiting.Count > 0) Logger.Info($"見張る人: {string.Join(", ", waiting.Keys)}", Tag);
    }

    public static void End()
    {
        if (open)
        {
            unsure.UnionWith(waiting.Keys);
            noted = false;
        }
        waiting.Clear();
        if (!open) return;
        open = false;
        before = active;
        active = new();
    }

    private static bool open;

    /// <summary>暗転しない客か (同じ版の TOHL)</summary>
    public static bool IsSafe(PlayerControl pc) => !AsVanilla && ModClientSync.IsPeer(pc.OwnerId);

    public static bool AsVanilla;
#if DEBUG
    /// <summary>試験用: 会議の後の人数の足しを止めて、わざと暗転させる</summary>
    public static bool MakeBlack;
#endif

    private static bool KilledTooEarly(PlayerControl pc)
    {
        // かくれんぼはキルの待ち時間の決まりが違うので、キルの早さでは見分けない
        if (!PatchBundleSet.StandardLive || !pc || before != null || IsSafe(pc) || brokenIntro.Contains(pc.PlayerId)) return false;
        if (introEndAt < 0f) return true;
        float cool = Main.AllPlayerKillCooldown.TryGetValue(pc.PlayerId, out var k) ? k : VanillaKillTimer;
        return Time.realtimeSinceStartup - introEndAt < Mathf.Min(VanillaKillTimer, cool) - EarlyMargin;
    }

    private static void Hurry(byte id)
    {
        if (!AmongUsClient.Instance.AmHost || !(Options.BlackoutAutoRescue?.GetBool() ?? true)) return;
        float now = Time.realtimeSinceStartup;
        waiting[id] = new Seat { At = now + 0.5f, MoveFrom = now + SeatSeconds };
    }

    public static void OnRpc(PlayerControl pc, byte callId)
    {
        if ((RpcCalls)callId is RpcCalls.CheckMurder && KilledTooEarly(pc))
        {
            brokenIntro.Add(pc.PlayerId);
            Logger.Warn($"{pc.PlayerId} はイントロが落ちている (押せないはずの時にキルが届いた)", Tag);
            if (introEndAt >= 0f) Hurry(pc.PlayerId);
            return;
        }
        if ((RpcCalls)callId is RpcCalls.SendChat or RpcCalls.SendQuickChat)
        {
            if (!pc) return;
            active.Add(pc.PlayerId);
            if (!pc.IsAlive()) Note(pc, ((RpcCalls)callId).ToString());
            return;
        }
        if ((RpcCalls)callId is RpcCalls.CompleteTask or RpcCalls.ReportDeadBody or RpcCalls.CheckMurder
            or RpcCalls.CheckShapeshift or RpcCalls.CheckProtect or RpcCalls.CheckVanish or RpcCalls.CheckAppear or RpcCalls.CastVote)
            Note(pc, ((RpcCalls)callId).ToString());
    }

    public static void OnChat(PlayerControl pc, string text)
    {
        if (!pc || !AmongUsClient.Instance.AmHost || !(Options.BlackoutAutoRescue?.GetBool() ?? true)) return;
        if (!BlackWords.Any(w => text.Contains(w, System.StringComparison.OrdinalIgnoreCase))) return;
        if (waiting.TryGetValue(pc.PlayerId, out var seat))
        {
            if (seat.Tries > 0) return;
            float now = Time.realtimeSinceStartup;
            seat.At = Mathf.Min(seat.At, now + (IntroRolePage.AnyPlanned ? 6f : 0.5f));
            Logger.Info($"{pc.PlayerId} が暗転を訴えたので、早く画面を戻す", Tag);
            return;
        }
        if (noted || !GameStates.IsMeeting) return;
        var names = unsure.Select(id => Utils.GetPlayerById(id)).Where(p => p && p.Data != null && !p.Data.Disconnected).Select(p => p.GetPlainName()).ToList();
        if (names.Count == 0) return;
        noted = true;
        HostNote.Post(string.Format(Translator.GetString("BlackoutWatch.InMeeting"), string.Join("・", names)));
    }

    private static void Note(PlayerControl pc, string why)
    {
        if (!pc) return;
        active.Add(pc.PlayerId);
        unsure.Remove(pc.PlayerId);
        if (waiting.Count > 0 && waiting.Remove(pc.PlayerId)) Logger.Info($"{pc.PlayerId} は動いている ({why})", Tag);
    }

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
            else if (moved is > 0.15f and < 3f) s.count++;
            steps[pc.PlayerId] = (at, s.count);
            if (s.count < StepsNeeded) continue;
            steps[pc.PlayerId] = (at, 0);
            Note(pc, "歩いた");
        }
    }

    private static void CheckCrowd(float now)
    {
        if (crowd == 0) return;
        if (IntroRolePage.AnyPlanned)
        {
            crowdAt = Mathf.Max(crowdAt, now + SeatSeconds);
            return;
        }
        if (now < crowdAt) return;
        int total = crowd;
        crowd = 0;
        var still = waiting.Where(kv => kv.Value.Tries == 0 && Utils.GetPlayerById(kv.Key) is { } pc && pc.Data != null && !pc.Data.Disconnected && pc.IsAlive()).ToArray();
        if (still.Length < CrowdMin || still.Length * 4 < total * 3) return;
        Logger.Warn($"イントロの後、{total} 人のうち {still.Length} 人が止まったままなので、まとめて早く助ける", Tag);
        for (int i = 0; i < still.Length; i++) still[i].Value.At = Mathf.Min(still[i].Value.At, now + i * CrowdGap);
    }

    private static void Update()
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameStates.IsInTask) return;
        CountSteps();
        if (waiting.Count == 0) return;
        float now = Time.realtimeSinceStartup;
        CheckCrowd(now);
        if (!waiting.Values.Any(s => now >= s.At)) return;
        if (MeetingHud.Instance || ExileController.Instance || MeetingStates.MeetingCalled || AntiBlackout.IsCached || AntiBlackout.IsRevertPending) return;
        foreach (var (id, seat) in waiting.Where(kv => now >= kv.Value.At).ToArray())
        {
            var pc = Utils.GetPlayerById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected || pc.GetCustomRole().IsSpectator() || !PatchBundleSet.StandardLive && !pc.IsAlive())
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
            if (PlayerSpeed.Get(id) <= Main.MinSpeed || VanillaHnsFreeze.IsFrozen(id)) { seat.At = now + 5f; continue; }
            seat.Tries++;
            seat.At = now + AfterRescue;
            seat.MoveFrom = now + 18f;
            Logger.Warn($"{pc.GetNameWithRole().RemoveHtmlTags()} から何も届かないので、画面を戻す ({seat.Tries} 回目)", Tag);
            Incidents.Add(Incidents.Kind.Blackout, string.Format(Translator.GetString("Incident.BlackoutWatch"), pc.GetRealName(), seat.Tries));
            ScreenRescue.AutoRescue(new[] { pc });
        }
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate)), PatchBundle(PatchBundles.EveryMode)]
    private static class DrivePatch
    {
        public static void Postfix() => Update();
    }
}
