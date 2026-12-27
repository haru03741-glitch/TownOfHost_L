using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Patches;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

public static class DeadBodyEraser
{
    private static readonly HashSet<byte> erasedBodies = new();
    private static readonly Dictionary<byte, CoverState> covers = new();
    private static readonly Dictionary<byte, HashSet<int>> erasedOnClients = new();

    private const int CoverColumns = 6;
    private const int CoverRows = 6;
    private const string CoverPrefix = "<size=70%><line-height=97%><cspace=0.16em>";
    private const float CoverWidth = 0.85f;
    private const float CoverHeight = 0.75f;
    private const int MaxCoverBytes = 560;
    private const int SegmentBytes = 41;
    private const float MinSplitGain = 0.05f;
    private const float CoverGrace = 2f;
    private static readonly Vector2 CoverPark = new(50f, 50f);
    private const float CoverParkPoll = 0.1f;
    private const float CoverParkTimeout = 40f;

    private sealed class CoverState
    {
        public byte PlayerId;
        public Vector2 Pos;
        public float Since;
        public readonly List<Core.CustomNetObject> Objects = new();
        public readonly HashSet<int> Done = new();
    }

    [GameModuleInitializer]
    public static void Init()
    {
        erasedBodies.Clear();
        covers.Clear();
        erasedOnClients.Clear();
    }

    public static DeadBody FindNearestBody(Vector2 from, float range)
        => Object.FindObjectsOfType<DeadBody>().Where(body => body != null && !erasedBodies.Contains(body.ParentId) && Vector2.Distance(from, body.TruePosition) <= range)
            .OrderBy(body => Vector2.Distance(from, body.TruePosition)).FirstOrDefault();

    public static bool KillWithoutBody(PlayerControl killer, PlayerControl target, CustomDeathReason reason, bool force = true)
    {
        if (!AmongUsClient.Instance.AmHost || killer == null || target == null || !target.IsAlive()) return false;
        CustomRoleManager.OnCheckMurder(killer, target, target, target, force, deathReason: reason, noBody: true);
        return !target.IsAlive();
    }

    public static void ExileInsteadOfMurder(PlayerControl appearanceKiller, PlayerControl target)
    {
        target.Exiled();
        var writer = AmongUsClient.Instance.StartRpcImmediately(target.NetId, (byte)RpcCalls.Exiled, Hazel.SendOption.Reliable, -1);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
        CustomRoleManager.OnMurderPlayer(appearanceKiller, target);
        RemovePet(target);
        Logger.Info($"{target.GetNameWithRole().RemoveHtmlTags()} を死体を残さずにキルしました", "DeadBodyEraser");
    }

    public static bool IsErased(byte playerId) => erasedBodies.Contains(playerId);

    public static void Erase(byte playerId)
    {
        var body = Object.FindObjectsOfType<DeadBody>().FirstOrDefault(b => b != null && b.ParentId == playerId);
        Vector2? bodyPos = DeadBodyState.IsPresent(body) ? BodyCenter(body) : null;
        erasedBodies.Add(playerId);
        HideLocal(playerId);
        EraseOnModClients(playerId);
        var dissolved = DissolveKill.TakeHandled(playerId);
        if (dissolved != null) erasedOnClients[playerId].UnionWith(dissolved);
        if (bodyPos.HasValue)
        {
            Cover(playerId, bodyPos.Value);
            ClientBodySync.Request(dissolved);
        }
        RemovePet(Utils.GetPlayerById(playerId));
        Logger.Info($"{playerId} の死体を消しました", "DeadBodyEraser");
    }

    private const float AfterKillWait = 2f;
    private const float AfterKillPoll = 0.1f;

    public static void EraseAfterKill(byte playerId)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        WaitBodyThenErase(playerId, AfterKillWait);
    }

    private static void WaitBodyThenErase(byte playerId, float left)
        => _ = new LateTask(() =>
        {
            if (!GameStates.IsInTask || erasedBodies.Contains(playerId)) return;
            var pc = Utils.GetPlayerById(playerId);
            if (pc == null || pc.IsAlive()) return;
            if (Object.FindObjectsOfType<DeadBody>().Any(b => b != null && b.ParentId == playerId))
            {
                Erase(playerId);
                return;
            }
            if (left > AfterKillPoll) WaitBodyThenErase(playerId, left - AfterKillPoll);
            else Logger.Warn($"{playerId} の死体が出ないので、消すのをやめました", "DeadBodyEraser");
        }, AfterKillPoll, "");

    public static Vector2? HideLeftover(byte playerId)
    {
        erasedBodies.Remove(playerId);
        Vector2? pos = null;
        foreach (var b in Object.FindObjectsOfType<DeadBody>())
        {
            if (b == null || b.ParentId != playerId) continue;
            if (DeadBodyState.IsPresent(b)) pos ??= BodyCenter(b);
            b.gameObject.SetActive(false);
        }
        if (pos.HasValue)
        {
            EraseOnModClients(playerId);
            ClientBodySync.Request();
            Logger.Info($"{playerId} の残った死体を隠しました", "DeadBodyEraser");
        }
        return pos;
    }

    public static void CoverLeftover(byte playerId, Vector2 pos)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (covers.Remove(playerId, out var old)) DespawnAll(old);
        Cover(playerId, pos);
    }

    public static void HideLocal(byte playerId)
    {
        erasedBodies.Add(playerId);
        foreach (var body in Object.FindObjectsOfType<DeadBody>().Where(b => b != null && b.ParentId == playerId).ToArray())
            body.gameObject.SetActive(false);
    }

    private static void EraseOnModClients(byte playerId)
    {
        var sentTo = new HashSet<int>();
        erasedOnClients[playerId] = sentTo;
        Net.ModClientSync.SendBodyErase(playerId, sentTo);
    }

    private const float ClientDestroyDelay = 5f;

    public static void EraseOnClient(byte playerId)
    {
        int n = 0;
        foreach (var body in Object.FindObjectsOfType<DeadBody>())
        {
            if (body == null || body.ParentId != playerId) continue;
            var go = body.gameObject;
            go.SetActive(false);
            Object.Destroy(go, ClientDestroyDelay);
            n++;
        }
        if (n > 0) Logger.Info($"{playerId} の死体を消しました ({n} 個)", "DeadBodyEraser");
        else Logger.Warn($"{playerId} の死体を消すよう届きましたが、手元に死体がありません", "DeadBodyEraser");
    }

    private static Vector2 BodyCenter(DeadBody body)
    {
        Vector2 pos = body.transform.position;
        try
        {
            var renderers = body.bodyRenderers;
            if (renderers == null) return pos;
            Bounds? bounds = null;
            foreach (var r in renderers)
            {
                if (r == null || !r.enabled) continue;
                if (bounds == null) bounds = r.bounds;
                else { var b = bounds.Value; b.Encapsulate(r.bounds); bounds = b; }
            }
            if (bounds.HasValue) pos = bounds.Value.center;
        }
        catch { }
        return pos;
    }

    private static void Cover(byte playerId, Vector2 pos)
    {
        if (!AmongUsClient.Instance.AmHost || covers.ContainsKey(playerId)) return;
        if (!(Options.ErasedBodyCover?.GetBool() ?? true)) return;
        var state = new CoverState { PlayerId = playerId, Pos = pos, Since = Time.realtimeSinceStartup };
        covers[playerId] = state;
        if (ClientBodySync.WillSync)
        {
            CoverClients(state, null, ClientBodySync.CannotSync);
            return;
        }
        CoverClients(state, null);
    }

    public static void CoverUnsynced(HashSet<int> exclude, bool force = false)
    {
        if (covers.Count == 0) return;
        float now = Time.realtimeSinceStartup;
        foreach (var state in covers.Values)
            if (force || now - state.Since >= CoverGrace) CoverClients(state, exclude);
    }

    private static void CoverClients(CoverState state, HashSet<int> exclude, System.Func<PlayerControl, bool> only = null)
    {
        HashSet<int> targets = null;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (!pc || pc.AmOwner || Core.CustomNetObject.Is(pc) || pc.Data == null || pc.Data.Disconnected || pc.OwnerId < 0) continue;
            int id = pc.OwnerId;
            if (state.Done.Contains(id) || (exclude != null && exclude.Contains(id))) continue;
            if (only != null && !only(pc)) continue;
            (targets ??= new()).Add(id);
        }
        if (targets == null) return;
        erasedOnClients.TryGetValue(state.PlayerId, out var erasedOn);
        if (erasedOn != null) targets.ExceptWith(erasedOn);
        if (targets.Count == 0) return;
        var cover = Core.CustomNetObject.Create(CoverSpriteAt(state.Pos), CoverPark);
        if (cover == null) return;
        cover.PrepareAt(state.Pos);
        cover.HideFrom(p => p.AmOwner || !targets.Contains(p.OwnerId) || (erasedOn != null && erasedOn.Contains(p.OwnerId)));
        cover.ResendSprite();
        state.Objects.Add(cover);
        state.Done.UnionWith(targets);
        MoveWhenLive(cover, state.Pos, CoverParkTimeout);
    }

    private static void MoveWhenLive(Core.CustomNetObject cover, Vector2 pos, float left)
        => _ = new LateTask(() =>
        {
            if (cover.IsGone) return;
            if (cover.IsLive) { cover.MoveTo(pos); return; }
            if (left > CoverParkPoll) MoveWhenLive(cover, pos, left - CoverParkPoll);
        }, CoverParkPoll, "");

    private static void DespawnAll(CoverState state)
    {
        foreach (var cover in state.Objects) cover?.Despawn();
    }

    public static Core.CustomNetObject CoverAt(Vector2 pos, HashSet<int> skipClients)
    {
        var cover = Core.CustomNetObject.Create(CoverSpriteAt(pos), pos);
        cover?.HideFrom(p => p.AmOwner || (skipClients != null && skipClients.Contains(p.OwnerId)));
        cover?.ResendSprite();
        return cover;
    }

    public static string CoverSpriteAt(Vector2 pos)
        => CoverArt(FloorColorSampler.SampleGrid(pos, CoverWidth, CoverHeight, CoverColumns, CoverRows));

    public static Vector2 CenterOf(DeadBody body) => BodyCenter(body);

    private static string CoverArt(Color[,] colors)
    {
        var segments = new int[CoverRows];
        int fixedBytes = System.Text.Encoding.UTF8.GetByteCount(CoverPrefix) + CoverColumns * CoverRows + (CoverRows - 1);
        int bytes = fixedBytes + CoverRows * SegmentBytes;
        for (int r = 0; r < CoverRows; r++) segments[r] = 1;
        while (bytes + SegmentBytes <= MaxCoverBytes)
        {
            int bestRow = -1;
            float bestGain = MinSplitGain;
            for (int r = 0; r < CoverRows; r++)
            {
                if (segments[r] >= CoverColumns) continue;
                float gain = PartitionCost(colors, r, segments[r], out _) - PartitionCost(colors, r, segments[r] + 1, out _);
                if (gain > bestGain) { bestGain = gain; bestRow = r; }
            }
            if (bestRow < 0) break;
            segments[bestRow]++;
            bytes += SegmentBytes;
        }

        var sb = new System.Text.StringBuilder(CoverPrefix);
        for (int r = 0; r < CoverRows; r++)
        {
            PartitionCost(colors, r, segments[r], out var parts);
            foreach (var (start, end, color) in parts)
                sb.Append("<alpha=#FF><mark=#").Append(TownOfHostL.Platform.HtmlColor.ToRgb(color)).Append("><alpha=#00>")
                  .Append('W', end - start).Append("</mark>");
            if (r < CoverRows - 1) sb.Append('\n');
        }
        return sb.ToString();
    }

    private static float PartitionCost(Color[,] colors, int r, int k, out List<(int start, int end, Color color)> parts)
    {
        int n = CoverColumns;
        var best = new float[k + 1, n + 1];
        var from = new int[k + 1, n + 1];
        for (int a = 0; a <= k; a++)
            for (int b = 0; b <= n; b++) best[a, b] = float.PositiveInfinity;
        best[0, 0] = 0f;
        for (int a = 1; a <= k; a++)
            for (int b = a; b <= n; b++)
                for (int c = a - 1; c < b; c++)
                {
                    if (float.IsPositiveInfinity(best[a - 1, c])) continue;
                    float cost = best[a - 1, c] + RunCost(colors, r, c, b, out _);
                    if (cost < best[a, b]) { best[a, b] = cost; from[a, b] = c; }
                }
        parts = new List<(int, int, Color)>();
        int end = n;
        for (int a = k; a >= 1; a--)
        {
            int start = from[a, end];
            RunCost(colors, r, start, end, out var color);
            parts.Insert(0, (start, end, color));
            end = start;
        }
        return best[k, n];
    }

    private static float RunCost(Color[,] colors, int r, int start, int end, out Color color)
    {
        float bestCost = float.PositiveInfinity;
        color = colors[start, r];
        for (int i = start; i < end; i++)
        {
            float cost = 0f;
            for (int j = start; j < end; j++) cost += ColorDistance(colors[i, r], colors[j, r]);
            if (cost < bestCost) { bestCost = cost; color = colors[i, r]; }
        }
        return bestCost;
    }

    private static float ColorDistance(Color a, Color b)
    {
        float dr = a.r - b.r, dg = a.g - b.g, db = a.b - b.b;
        return Mathf.Sqrt(dr * dr + dg * dg + db * db);
    }

    public static void OnReportDeadBody()
    {
        foreach (var state in covers.Values) DespawnAll(state);
        covers.Clear();
    }

    public static void ForgetSynced(int clientId)
    {
        foreach (var state in covers.Values) state.Done.Remove(clientId);
    }

    public static void HideCoversFrom(int clientId)
    {
        foreach (var state in covers.Values)
        {
            state.Done.Add(clientId);
            foreach (var cover in state.Objects) cover?.HideFromClient(clientId);
        }
    }

    private static void RemovePet(PlayerControl pc)
    {
        if (pc == null || !AmongUsClient.Instance.AmHost) return;
        if (!(Options.ErasedBodyRemovePet?.GetBool() ?? true)) return;
        PetAbility.RemovePet(pc);
    }
}
