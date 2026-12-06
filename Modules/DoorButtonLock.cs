using System.Collections.Generic;
using Hazel;
using HarmonyLib;
using TownOfHostL.Roles.AddOns.Common;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// ドアのサボタージュを使えない人に、ドアのボタンを押させない (ホストのみ)。
/// ドアを閉める RPC には送り主が無く、届いてから止められないので、本人の画面でだけボタンを待ち時間中にする。
/// </summary>
/// <remarks>
/// - ポーラス以降 (DoorsSystemType) は、部屋ごとの待ち時間を状態と一緒に送れる。全員への送りで戻るので送り直す。
/// - スケルド (AutoDoorsSystemType) の待ち時間は客の手元にしか無く、ドアが閉まると 30 秒になる。
///   「閉」と「開」を 1 つのパケットで送る。ドアの動きと音が出るので、その部屋のドアが全部、本人から見えない距離の時だけ送る。
/// </remarks>
public static class DoorButtonLock
{
    const float CooldownSeconds = 30f;
    const float RefreshInterval = 15f;
    const float TickInterval = 0.5f;
    // 画面に映る範囲 (中心から) に、ドアの大きさの分を足した物
    const float SightX = 8f;
    const float SightY = 5f;

    static float nextTick;
    static bool overwritten;
    // ポーラス以降は人ごと、スケルドは人と部屋ごとの、次に送る時刻
    static readonly Dictionary<(byte, SystemTypes), float> nextSend = new();

    static void Reset()
    {
        nextTick = 0f;
        overwritten = false;
        nextSend.Clear();
    }

    /// <summary>この人の画面で、ドアのボタンを待ち時間中にしているか (ドアの状態を送る所が、待ち時間を合わせるのに使う)</summary>
    public static bool Locks(PlayerControl pc) => Minimum.BlocksSabotage(pc) && pc.IsAlive();

    static void Update()
    {
        var now = Time.time;
        if (now < nextTick) return;
        nextTick = now + TickInterval;
        if (Options.DisableSabotageDoors.GetBool()) return;
        var ship = ShipStatus.Instance;
        if (!ship.Systems.TryGetValue(SystemTypes.Doors, out var sys)) return;
        var auto = sys.TryCast<AutoDoorsSystemType>();
        var doors = auto == null ? sys.TryCast<DoorsSystemType>() : null;
        if (auto == null && doors == null) return;

        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc.AmOwner || pc.Data == null || pc.Data.Disconnected || !Locks(pc)) continue;
            if (doors != null)
            {
                var key = (pc.PlayerId, SystemTypes.Doors);
                if (!overwritten && nextSend.TryGetValue(key, out var at) && now < at) continue;
                nextSend[key] = now + RefreshInterval;
                PersonalDoors.SendState(pc);
            }
            else SendAuto(ship, pc, now);
        }
        overwritten = false;
    }

    static void SendAuto(ShipStatus ship, PlayerControl pc, float now)
    {
        var pos = pc.GetTruePosition();
        Dictionary<SystemTypes, List<int>> rooms = new();
        HashSet<SystemTypes> skip = new();
        for (var i = 0; i < ship.AllDoors.Count && i < 32; i++)
        {
            var door = ship.AllDoors[i];
            if (door == null) continue;
            if (!rooms.TryGetValue(door.Room, out var list)) rooms[door.Room] = list = new();
            list.Add(i);
            // 閉まっているドアと、見える距離のドアには触らない
            if (!door.IsOpen || PersonalDoors.IsClosedFor(pc.PlayerId, i)
                || (Mathf.Abs(pos.x - door.transform.position.x) < SightX && Mathf.Abs(pos.y - door.transform.position.y) < SightY)) skip.Add(door.Room);
        }
        uint mask = 0;
        foreach (var (room, list) in rooms)
        {
            if (skip.Contains(room) || (nextSend.TryGetValue((pc.PlayerId, room), out var at) && now < at)) continue;
            nextSend[(pc.PlayerId, room)] = now + RefreshInterval;
            foreach (var i in list) mask |= 1u << i;
        }
        if (mask == 0) return;

        var w = MessageWriter.Get(SendOption.Reliable);
        try
        {
            w.StartMessage(6);
            w.Write(AmongUsClient.Instance.GameId);
            w.WritePacked(pc.OwnerId);
            foreach (var open in new[] { false, true })
            {
                w.StartMessage(1);
                w.WritePacked(ship.NetId);
                w.StartMessage((byte)SystemTypes.Doors);
                w.WritePacked(mask);
                for (var i = 0; i < 32; i++)
                    if ((mask & (1u << i)) != 0) w.Write(open);
                w.EndMessage();
                w.EndMessage();
            }
            w.EndMessage();
            AmongUsClient.Instance.SendOrDisconnect(w);
        }
        finally
        {
            w.Recycle();
        }
    }

    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class ResetPatch
    {
        public static void Postfix() => Reset();
    }

    // 全員へドアの状態を送ると、本人の画面の待ち時間が本物に戻る
    [HarmonyPatch(typeof(DoorsSystemType), nameof(DoorsSystemType.Serialize))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class SerializePatch
    {
        public static void Postfix(bool initialState)
        {
            if (!initialState) overwritten = true;
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class UpdatePatch
    {
        public static void Postfix(PlayerControl __instance)
        {
            if (__instance != PlayerControl.LocalPlayer || !AmongUsClient.Instance.AmHost || ShipStatus.Instance == null
                || !GameStates.IsInTask || GameStates.Intro || !Minimum.BlocksAnySabotage || GameEndChecker.EndingStarted) return;
            try { Update(); }
            catch (System.Exception e) { Logger.Exception(e, nameof(DoorButtonLock)); }
        }
    }

    // ホスト自身の操作は、手元で止める
    [HarmonyPatch(typeof(MapRoom), nameof(MapRoom.SabotageDoors))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class LocalPatch
    {
        public static bool Prefix() => !AmongUsClient.Instance.AmHost || !Locks(PlayerControl.LocalPlayer);
    }
}
