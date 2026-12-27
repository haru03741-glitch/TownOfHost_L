using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using HarmonyLib;
using UnityEngine;

namespace TownOfHostL.Modules.SpawnEditor;

internal static class SpawnMask
{
    const int Step = 2;
    const int PerFrame = 800;
    const int Version = 2;

    sealed class Learned
    {
        public int Cols, Rows;
        public bool[] Cells;
        public bool At(int px, int py)
        {
            int cx = px / Step, cy = py / Step;
            if (cx < 0 || cy < 0 || cx >= Cols || cy >= Rows) return false;
            return Cells[cy * Cols + cx];
        }
    }

    static readonly Dictionary<int, Learned> cache = new();
    static readonly HashSet<int> missing = new();
    static bool scanning;

    static string PathOf(int id) => $"./TOHL_DATA/SpawnMask_v{Version}_{id}.bin";

    static SpawnPinEditor.MapSheet SheetOf(int id)
    {
        foreach (var s in SpawnPinEditor.Sheets) if (s.Id == id) return s;
        return null;
    }

    static Learned Get(int id)
    {
        if (cache.TryGetValue(id, out var l)) return l;
        if (missing.Contains(id)) return null;
        try
        {
            var path = PathOf(id);
            if (!File.Exists(path)) { missing.Add(id); return null; }
            using var br = new BinaryReader(File.OpenRead(path));
            int cols = br.ReadInt32(), rows = br.ReadInt32();
            var bytes = br.ReadBytes(cols * rows);
            if (bytes.Length != cols * rows) throw new InvalidDataException(path);
            l = new Learned { Cols = cols, Rows = rows, Cells = new bool[cols * rows] };
            for (int i = 0; i < bytes.Length; i++) l.Cells[i] = bytes[i] != 0;
            cache[id] = l;
            return l;
        }
        catch (Exception ex)
        {
            Logger.Warn($"スポーンの立てる所の読み込みに失敗: {ex.Message}", nameof(SpawnMask));
            missing.Add(id);
            return null;
        }
    }

    public static bool Has(int id) => Get(id) != null;
    public static bool HasCurrent => Has(TohlSpawnEditor.ToStorageMapId((int)GameMap.Current));

    public static bool Allows(int id, int px, int py)
    {
        var l = Get(id);
        return l == null || l.At(px, py);
    }

    public static bool AllowsShip(Vector2 pos)
    {
        int mapId = (int)GameMap.Current;
        if (mapId == 3) pos.x = -pos.x;
        int id = TohlSpawnEditor.ToStorageMapId(mapId);
        var s = SheetOf(id);
        if (s == null || Get(id) == null) return true;
        var p = s.ToPixel(pos.x, pos.y);
        return Allows(id, Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y));
    }

    public static bool TryNearest(Vector2 pos, float maxDist, out Vector2 result, Func<Vector2, bool> accept = null)
    {
        result = pos;
        int mapId = (int)GameMap.Current;
        bool mirror = mapId == 3;
        int id = TohlSpawnEditor.ToStorageMapId(mapId);
        var s = SheetOf(id);
        var l = s == null ? null : Get(id);
        if (l == null) return false;
        var q = mirror ? new Vector2(-pos.x, pos.y) : pos;
        var pp = s.ToPixel(q.x, q.y);
        int sx = Mathf.FloorToInt(pp.x) / Step, sy = Mathf.FloorToInt(pp.y) / Step;
        bool Cell(int x, int y) => x >= 0 && y >= 0 && x < l.Cols && y < l.Rows && l.Cells[y * l.Cols + x];
        bool Roomy(int x, int y)
        {
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    if (!Cell(x + dx, y + dy)) return false;
            return true;
        }
        Vector2 ShipOf(int x, int y)
        {
            var v = s.ToShip(x * Step + Step * 0.5f, y * Step + Step * 0.5f);
            return mirror ? new Vector2(-v.x, v.y) : v;
        }
        if (Roomy(sx, sy)) return true;
        float cell = Mathf.Min(Mathf.Abs(s.Ax), Mathf.Abs(s.Ay)) * Step;
        int maxR = Mathf.CeilToInt(maxDist / cell);
        int tries = 0;
        for (int r = 1; r <= maxR; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                    int x = sx + dx, y = sy + dy;
                    if (!Roomy(x, y)) continue;
                    var cand = ShipOf(x, y);
                    if (accept != null && tries < 24 && !accept(cand)) { tries++; continue; }
                    result = cand;
                    return true;
                }
            }
        }
        return false;
    }

    public static bool ScanIfNeeded(bool force = false)
    {
        if (scanning || !ShipStatus.Instance) return false;
        int mapId = (int)GameMap.Current;
        if (mapId == 3) return false;
        var s = SheetOf(mapId);
        if (s == null || !SpawnPinEditor.Load(s)) return false;
        if (!force && Has(mapId)) return false;
        scanning = true;
        ShipStatus.Instance.StartCoroutine(Scan(s, mapId).WrapToIl2Cpp());
        return true;
    }

    static IEnumerator Scan(SpawnPinEditor.MapSheet s, int mapId)
    {
        var ship = ShipStatus.Instance;
        float until = Time.realtimeSinceStartup + 2f;
        while (Time.realtimeSinceStartup < until) yield return null;

        int cols = (s.W + Step - 1) / Step, rows = (s.H + Step - 1) / Step;
        var stand = new bool[cols * rows];
        int done = 0, standCount = 0;
        for (int cy = 0; cy < rows; cy++)
        {
            for (int cx = 0; cx < cols; cx++)
            {
                int px = Mathf.Min(cx * Step + Step / 2, s.W - 1), py = Mathf.Min(cy * Step + Step / 2, s.H - 1);
                var pos = s.ToShip(px + 0.5f, py + 0.5f);
                if (TohlSpawnEditor.CanStand(pos)) { stand[cy * cols + cx] = true; standCount++; }
                if (++done % PerFrame == 0)
                {
                    yield return null;
                    if (!ship || ShipStatus.Instance != ship) { scanning = false; yield break; }
                }
            }
        }

        var seeds = new List<Vector2>();
        if (PlayerControl.LocalPlayer) seeds.Add(PlayerControl.LocalPlayer.GetTruePosition() + new Vector2(0f, 0.3636f));
        foreach (var v in ship.AllVents) if (v) seeds.Add(v.transform.position);
        foreach (var l in UnityEngine.Object.FindObjectsOfType<Ladder>()) if (l) seeds.Add(l.transform.position);
        try { seeds.AddRange(RandomSpawn.ForMap((MapNames)mapId).Positions.Values); } catch { }

        var reached = new bool[cols * rows];
        var queue = new Queue<int>();
        float cellShip = Mathf.Abs(s.Ax) * Step;
        int radius = Mathf.CeilToInt(1.2f / cellShip);
        foreach (var seed in seeds)
        {
            var p = s.ToPixel(seed.x, seed.y);
            int sx = Mathf.FloorToInt(p.x) / Step, sy = Mathf.FloorToInt(p.y) / Step;
            int best = -1, bestD = int.MaxValue;
            for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                {
                    int x = sx + dx, y = sy + dy;
                    if (x < 0 || y < 0 || x >= cols || y >= rows || !stand[y * cols + x]) continue;
                    int d = dx * dx + dy * dy;
                    if (d < bestD) { bestD = d; best = y * cols + x; }
                }
            if (best >= 0 && !reached[best]) { reached[best] = true; queue.Enqueue(best); }
        }
        int reachedCount = queue.Count;
        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            int x = i % cols, y = i / cols;
            void Try(int nx, int ny)
            {
                if (nx < 0 || ny < 0 || nx >= cols || ny >= rows) return;
                int j = ny * cols + nx;
                if (!stand[j] || reached[j]) return;
                reached[j] = true;
                reachedCount++;
                queue.Enqueue(j);
            }
            Try(x + 1, y); Try(x - 1, y); Try(x, y + 1); Try(x, y - 1);
        }

        if (reachedCount < standCount / 5)
        {
            Logger.Warn($"つながる所が少なすぎるので立てる所をそのまま使う: map={mapId} {reachedCount}/{standCount}", nameof(SpawnMask));
            reached = stand;
            reachedCount = standCount;
        }

        scanning = false;
        if (!ship || ShipStatus.Instance != ship) yield break;
        try
        {
            Directory.CreateDirectory("./TOHL_DATA");
            using (var bw = new BinaryWriter(File.Create(PathOf(mapId))))
            {
                bw.Write(cols);
                bw.Write(rows);
                var bytes = new byte[reached.Length];
                for (int i = 0; i < reached.Length; i++) bytes[i] = reached[i] ? (byte)1 : (byte)0;
                bw.Write(bytes);
            }
            cache[mapId] = new Learned { Cols = cols, Rows = rows, Cells = reached };
            for (int v = 1; v < Version; v++)
                try { File.Delete($"./TOHL_DATA/SpawnMask_v{v}_{mapId}.bin"); } catch { }
            missing.Remove(mapId);
            Logger.Info($"スポーンの立てる所を覚えた: map={mapId} 立てる={standCount} つながる={reachedCount} 種={seeds.Count}", nameof(SpawnMask));
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(SpawnMask)); }
    }

    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class ShipStartPatch
    {
        public static void Postfix()
        {
            scanning = false;
            try { ScanIfNeeded(); }
            catch (Exception ex) { Logger.Exception(ex, nameof(SpawnMask)); }
        }
    }
}
