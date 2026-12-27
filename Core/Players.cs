using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

using TownOfHostL;

namespace TownOfHostL.Core;

[Modes.PatchBundle(Modes.PatchBundles.Core)]
public static class Players
{
    private static PlayerControl[] all = Array.Empty<PlayerControl>();
    private static readonly PlayerControl[] byId = new PlayerControl[256];
    private static int builtFrame = -1;
    private static int builtSourceCount = -1;
    private static bool dirty = true;

    private static readonly Func<PlayerControl, bool> isAlive = static pc => pc.IsAlive();
    private static readonly Func<PlayerControl, bool> isDead = static pc => !pc.IsAlive();

    public static IEnumerable<PlayerControl> All
    {
        get
        {
            Refresh();
            return NotDestroyed(all);
        }
    }

    private static IEnumerable<PlayerControl> NotDestroyed(PlayerControl[] players)
    {
        foreach (var pc in players)
            if (NativeObject.IsAlive(pc)) yield return pc;
    }

    public static IEnumerable<PlayerControl> Alive => All.Where(isAlive);

    public static IEnumerable<PlayerControl> Dead => All.Where(isDead);

    public static int Count => All.Count();

    public static PlayerControl ById(byte playerId)
    {
        Refresh();
        var pc = byId[playerId];
        return NativeObject.IsAlive(pc) ? pc : null;
    }

    public static void Invalidate()
    {
        dirty = true;
        clientsDirty = true;
    }

    private static readonly InnerNet.ClientData[] clientByPlayerId = new InnerNet.ClientData[256];
    private static int clientsBuiltFrame = -1;
    private static int clientsBuiltSourceCount = -1;
    private static bool clientsDirty = true;
    private static readonly int[] missRetriedFrame = new int[256];

    public static InnerNet.ClientData ClientOf(byte playerId)
    {
        RefreshClients(force: false);
        var client = clientByPlayerId[playerId];
        if (IsClientOf(client, playerId)) return client;

        int frame = Time.frameCount;
        if (missRetriedFrame[playerId] == frame + 1) return null;
        missRetriedFrame[playerId] = frame + 1;
        RefreshClients(force: true);
        client = clientByPlayerId[playerId];
        return IsClientOf(client, playerId) ? client : null;
    }

    private static bool IsClientOf(InnerNet.ClientData client, byte playerId)
        => client != null && client.Character != null && client.Character.PlayerId == playerId;

    private static void RefreshClients(bool force)
    {
        var amongUsClient = AmongUsClient.Instance;
        var source = amongUsClient != null ? amongUsClient.allClients : null;
        if (source == null)
        {
            Array.Clear(clientByPlayerId, 0, clientByPlayerId.Length);
            clientsBuiltSourceCount = -1;
            return;
        }
        int frame = Time.frameCount;
        int count = source.Count;
        if (!force && !clientsDirty && frame == clientsBuiltFrame && count == clientsBuiltSourceCount) return;

        Array.Clear(clientByPlayerId, 0, clientByPlayerId.Length);
        for (int i = 0; i < count; i++)
        {
            var cd = source[i];
            if (cd == null) continue;
            var character = cd.Character;
            if (character == null) continue;
            clientByPlayerId[character.PlayerId] ??= cd;
        }
        clientsBuiltFrame = frame;
        clientsBuiltSourceCount = count;
        clientsDirty = false;
    }

    private static Il2CppSystem.Collections.Generic.List<PlayerControl> sourceList;
    private static int sourceListFrame = -1;
    private static int sizeOffset = -1;

    private static int SourceCount(Il2CppSystem.Collections.Generic.List<PlayerControl> source)
    {
        IntPtr p = source.Pointer;
        if (sizeOffset < 0 && p != IntPtr.Zero)
        {
            sizeOffset = 0;
            try
            {
                IntPtr field = Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_field_from_name(Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_class(p), "_size");
                uint off = field == IntPtr.Zero ? 0 : Il2CppInterop.Runtime.IL2CPP.il2cpp_field_get_offset(field);
                if (off is not (0 or uint.MaxValue)) sizeOffset = (int)off;
            }
            catch { }
        }
        return sizeOffset > 0 && p != IntPtr.Zero ? System.Runtime.InteropServices.Marshal.ReadInt32(p, sizeOffset) : source.Count;
    }

    private static void Refresh()
    {
        int frame = Time.frameCount;
        if (frame != sourceListFrame)
        {
            sourceList = PlayerControl.AllPlayerControls;
            sourceListFrame = frame;
        }
        var source = sourceList;
        if (source == null)
        {
            if (all.Length != 0) Clear();
            return;
        }
        int count = SourceCount(source);
        if (!dirty && frame == builtFrame && count == builtSourceCount) return;

        var buffer = new List<PlayerControl>(count);
        for (int i = 0; i < count; i++)
        {
            var pc = source[i];
            if (pc != null) buffer.Add(pc);
        }
        all = buffer.ToArray();

        Array.Clear(byId, 0, byId.Length);
        foreach (var pc in all)
            byId[pc.PlayerId] ??= pc;

        builtFrame = frame;
        builtSourceCount = count;
        dirty = false;
    }

    private static void Clear()
    {
        all = Array.Empty<PlayerControl>();
        Array.Clear(byId, 0, byId.Length);
        builtSourceCount = -1;
        dirty = true;
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.Start))]
    private static class StartPatch
    {
        public static void Postfix() => Invalidate();
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.OnDestroy))]
    private static class DestroyPatch
    {
        public static void Postfix() => Invalidate();
    }
}
