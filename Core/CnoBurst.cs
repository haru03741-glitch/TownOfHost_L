using System.Collections.Generic;
using HarmonyLib;
using TownOfHostL.Core.Modes;
using TownOfHostL.Modules.Net;
using UnityEngine;

namespace TownOfHostL.Core;

[PatchBundle(PatchBundles.Core)]
public static class CnoBurst
{
    private const float MaxWait = 2f;
    private const float MinGap = 1f;
    private const int MaxAlive = 3;
    private const float ShakeFor = 0.5f, ShakeGap = 0.1f;
    private const float ShakeReserve = 40f;

    private sealed class Burst
    {
        public CustomNetObject Cno;
        public string[] Frames;
        public float FrameGap, Life, Shake;
        public Vector2 Position;
        public float CreatedAt, LiveAt = -1f, NextFrameAt, NextShakeAt;
        public int Frame, ShakeStep;
        public bool Settled, Aborted;
    }

    private static readonly List<Burst> bursts = new();
    private static float lastPlayAt = float.NegativeInfinity;

    public static bool Play(Vector2 position, string[] frames, byte bodyColor, float frameGap, float life, float shake = 0f, byte onlyTo = byte.MaxValue)
    {
        if (frames == null || frames.Length == 0) return false;
        if (bursts.Count >= MaxAlive) { Logger.Info($"出さない: 同時に {bursts.Count} 個", nameof(CnoBurst)); return false; }
        if (Time.realtimeSinceStartup - lastPlayAt < MinGap) { Logger.Info("出さない: 前の演出から 1 秒たっていない", nameof(CnoBurst)); return false; }
        foreach (var b in bursts)
            if (!b.Cno.IsLive) { Logger.Info("出さない: 前の演出がまだ出ていない", nameof(CnoBurst)); return false; }
        var cno = CustomNetObject.Create(frames[0], position, bodyColor);
        if (cno == null) { Logger.Info("出さない: CNO を作れない", nameof(CnoBurst)); return false; }
        if (onlyTo != byte.MaxValue) cno.ShowOnlyTo(onlyTo);
        lastPlayAt = Time.realtimeSinceStartup;
        bursts.Add(new Burst
        {
            Cno = cno,
            Frames = frames,
            FrameGap = Mathf.Max(frameGap, 0.25f),
            Life = life,
            Shake = shake,
            Position = position,
            CreatedAt = Time.realtimeSinceStartup,
        });
        return true;
    }

    private static void Update()
    {
        if (bursts.Count == 0) return;
        float now = Time.realtimeSinceStartup;
        bool meeting = MeetingHud.Instance || ExileController.Instance;
        for (int i = bursts.Count - 1; i >= 0; i--)
        {
            var b = bursts[i];
            if (b.Cno.IsGone) { bursts.RemoveAt(i); continue; }
            if (meeting) b.Aborted = true;
            if (!b.Cno.IsLive)
            {
                if (b.Cno.IsWaiting && (meeting || now - b.CreatedAt > MaxWait)) { Logger.Info(meeting ? "会議なので出す前に捨てた" : "出すのが間に合わないので捨てた", nameof(CnoBurst)); b.Cno.Despawn(); bursts.RemoveAt(i); }
                continue;
            }
            if (b.Aborted) { b.Cno.Despawn(); bursts.RemoveAt(i); continue; }
            if (b.LiveAt < 0f)
            {
                b.LiveAt = now;
                b.NextFrameAt = now + b.FrameGap;
                b.NextShakeAt = now;
            }
            float age = now - b.LiveAt;
            if (age >= b.Life) { b.Cno.Despawn(); bursts.RemoveAt(i); continue; }

            if (b.Frame + 1 < b.Frames.Length && now >= b.NextFrameAt)
            {
                b.Frame++;
                b.Cno.ChangeSprite(b.Frames[b.Frame]);
                b.NextFrameAt = now + b.FrameGap;
            }

            if (b.Shake <= 0f || b.Settled) continue;
            if (age >= ShakeFor)
            {
                b.Cno.MoveTo(b.Position);
                b.Settled = true;
                continue;
            }
            if (now < b.NextShakeAt || !SnapToBudget.HasHeadroom(ShakeReserve)) continue;
            float fade = 1f - age / ShakeFor;
            float side = (b.ShakeStep++ % 2 == 0) ? 1f : -1f;
            b.Cno.MoveTo(b.Position + new Vector2(side * b.Shake * fade, 0f));
            b.NextShakeAt = now + ShakeGap;
        }
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    private static class DrivePatch
    {
        public static void Postfix() => Update();
    }
}
