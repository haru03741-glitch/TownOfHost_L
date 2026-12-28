using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using InnerNet;
using TownOfHostL.Attributes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// 暗転しないだけの人数を、1 人の客の画面にだけ一時的に足す (本編の客にも効く)。
public static class HeadcountFiller
{
    private const string Tag = nameof(HeadcountFiller);
    public const float AfterClose = 2.5f;
    private const float SpawnSeconds = 0.5f;
    private const byte SpareId = 120;
    private const int Max = 4;
    private static readonly Vector2 Outside = new(49f, 49f);

    private sealed class Fill
    {
        public PlayerControl Seer;
        public readonly List<uint> Added = new();
        public int Crew;
        public bool Impostor;
        public bool Closed;
    }

    private static readonly Dictionary<int, Fill> fills = new();

    [GameModuleInitializer]
    public static void Init()
    {
        fills.Clear();
        cleaningUntil = 0f;
    }

    public static int CrewOf(int clientId) => fills.TryGetValue(clientId, out var f) ? f.Crew : 0;
    public static bool HasImpostor(int clientId) => fills.TryGetValue(clientId, out var f) && f.Impostor;

    public static bool Add(PlayerControl seer, int crew, bool impostor = false)
    {
        int clientId = seer != null ? seer.GetClientId() : -1;
        if (clientId < 0 || seer.AmOwner || !AmongUsClient.Instance.AmHost || fills.ContainsKey(clientId)) return false;
        crew = Math.Min(crew, Max);
        if (!PlayerControl.LocalPlayer || PlayerControl.LocalPlayer.Data == null || crew + (impostor ? 1 : 0) <= 0) return false;
        var fill = fills[clientId] = new Fill { Seer = seer, Crew = crew, Impostor = impostor };
        Send(clientId, w =>
        {
            var bodies = new List<(uint body, RoleTypes role)>();
            for (int i = 0; i < crew + (impostor ? 1 : 0); i++)
            {
                byte id = (byte)(SpareId + i);
                fill.Added.Add(WriteInfo(w, id));
                uint body = WriteBody(w, id);
                fill.Added.Add(body);
                bodies.Add((body, i < crew ? RoleTypes.Crewmate : RoleTypes.Impostor));
            }
            foreach (var (body, role) in bodies) WriteRole(w, body, role);
        });
        Logger.Info($"{seer.GetNameWithRole().RemoveHtmlTags()} の画面に人数を足す (クルー {crew}{(impostor ? "・インポスター 1" : "")})", Tag);
        return true;
    }

    public static void Clear(int clientId)
    {
        if (!fills.Remove(clientId, out var fill)) return;
        fill.Closed = true;
        if (Gone(fill)) return;
        Send(clientId, w => { foreach (var id in fill.Added) InfoAlias.WriteDespawn(w, id); });
        _ = new LateTask(() =>
        {
            if (!Gone(fill) && !fills.ContainsKey(clientId)) Send(clientId, InfoAlias.WriteScene);
        }, SpawnSeconds, "HeadcountFiller.Scene");
        Logger.Info($"{fill.Seer.GetNameWithRole().RemoveHtmlTags()} の画面に足した人数を消した", Tag);
    }

    private static bool Gone(Fill fill) => fill.Seer == null || fill.Seer.Data == null || fill.Seer.Data.Disconnected || !AmongUsClient.Instance.AmHost;

    public static void ClearAll()
    {
        foreach (var id in fills.Keys.ToArray()) Clear(id);
    }

    /// 今足してある分だけを後で消す (その前に次の会議が来て足し直した分は、その会議の締めまで残す)
    public static void ClearLater(float seconds)
    {
        if (fills.Count == 0) return;
        var now = fills.ToArray();
        _ = new LateTask(() =>
        {
            foreach (var (id, fill) in now)
                if (fills.TryGetValue(id, out var cur) && cur == fill) Clear(id);
        }, seconds, "HeadcountFiller.ClearLater");
    }

    private static float cleaningUntil;

    public static bool FlushForMeeting()
    {
        if (fills.Count > 0)
        {
            ClearAll();
            cleaningUntil = Time.realtimeSinceStartup + SpawnSeconds + 0.5f;
        }
        return Time.realtimeSinceStartup < cleaningUntil;
    }

    private static void Send(int clientId, Action<MessageWriter> write)
    {
        var w = InfoAlias.Begin(clientId);
        GameDataSerializePatch.SerializeMessageCount++;
        try { write(w); InfoAlias.Finish(w); }
        finally { GameDataSerializePatch.SerializeMessageCount--; }
    }

    private static uint WriteInfo(MessageWriter w, byte playerId)
    {
        var info = PlayerControl.LocalPlayer.Data;
        var (id, dead, dirty) = (info.PlayerId, info.IsDead, info.DirtyBits);
        try
        {
            info.PlayerId = playerId;
            info.IsDead = false;
            return InfoAlias.WriteTempSpawn(w, info);
        }
        finally { (info.PlayerId, info.IsDead, info.DirtyBits) = (id, dead, dirty); }
    }

    private static uint WriteBody(MessageWriter w, byte playerId)
    {
        var client = AmongUsClient.Instance;
        uint first = client.NetIdCnt;
        client.NetIdCnt = first + 3U;
        w.StartMessage(4);
        w.WritePacked(client.PlayerPrefab.SpawnId);
        w.WritePacked(-2);
        w.Write((byte)SpawnFlags.None);
        w.WritePacked(3);
        w.WritePacked(first);
        w.StartMessage(1);
        w.Write(false);
        w.Write(playerId);
        w.EndMessage();
        w.WritePacked(first + 1U);
        w.StartMessage(1);
        w.EndMessage();
        w.WritePacked(first + 2U);
        w.StartMessage(1);
        w.Write((ushort)1);
        NetHelpers.WriteVector2(Outside, w);
        w.EndMessage();
        w.EndMessage();
        return first;
    }

    private static void WriteRole(MessageWriter w, uint body, RoleTypes role)
    {
        w.StartMessage(2);
        w.WritePacked(body);
        w.Write((byte)RpcCalls.SetRole); // 画面の表は変わらない (足した体に付けるだけ)
        w.Write((ushort)role);
        w.Write(true);
        w.EndMessage();
    }
}
