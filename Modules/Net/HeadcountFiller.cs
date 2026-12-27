using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using InnerNet;
using TownOfHostL.Attributes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// <summary>
/// 暗転しないだけの人数を、1 人の客の画面にだけ一時的に足す (本編の客にも効く)。
///
/// 本編は追放の演出の終わりに、手元の PlayerInfo を数えて「生きたキル役が 1 人以上いて、生きたクルーがそれより多い」時だけ画面を戻す
/// (LogicGameFlowNormal.IsGameOverDueToDeath。役職の部品が無い PlayerInfo と Disconnected は数えない。2026.12.1 の機械語で確かめた)。
/// 残りの人が 2 人の時などは、役職の見せ方をどう変えてもこの形にできない。
///
/// そこで、本人の画面にだけ PlayerInfo を増やす。役職の部品は体への SetRole で付き、体は最初に引いた PlayerInfo を覚えて放さない
/// (PlayerControl.CachedPlayerData) ので、使っていない番号の PlayerInfo と一緒に、同じ番号の体も地図の外に作って SetRole を送る。
/// 演出の後で両方を消し、並びからも抜く (残すと次の会議に見えない人の欄が出る)
/// </summary>
public static class HeadcountFiller
{
    private const string Tag = nameof(HeadcountFiller);
    /// <summary>
    /// 会議を閉じる電文から、足すまでの秒数。閉じてから約 1 秒で追放の演出が始まり、その始まりで全員の役職を数えるので、それより後で、
    /// 演出の終わり (約 7 秒) より前に届くようにする
    /// </summary>
    public const float AfterClose = 2.5f;
    // 客の手元で消去が終わるまでの待ち
    private const float SpawnSeconds = 0.5f;
    private const byte SpareId = 120;
    private const int Max = 4;
    private static readonly Vector2 Outside = new(49f, 49f);

    private sealed class Fill
    {
        public PlayerControl Seer;
        // 足した PlayerInfo と体の netId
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

    /// <summary>その客の画面に足してある (足している途中の) クルーの数</summary>
    public static int CrewOf(int clientId) => fills.TryGetValue(clientId, out var f) ? f.Crew : 0;
    public static bool HasImpostor(int clientId) => fills.TryGetValue(clientId, out var f) && f.Impostor;

    /// <summary>seer の画面に、生きたクルーを crew 人 (と、impostor なら生きたインポスターを 1 人) 足す。<see cref="Clear"/> で消す</summary>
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
            // 役職の無い PlayerInfo がある間に追放の演出が始まると、残りのインポスターの数え上げが例外で止まり、黒いまま進まなくなる。
            // 役職も必ず同じ電文で送る
            foreach (var (body, role) in bodies) WriteRole(w, body, role);
        });
        Logger.Info($"{seer.GetNameWithRole().RemoveHtmlTags()} の画面に人数を足す (クルー {crew}{(impostor ? "・インポスター 1" : "")})", Tag);
        return true;
    }

    /// <summary>足した人数を消す</summary>
    public static void Clear(int clientId)
    {
        if (!fills.Remove(clientId, out var fill)) return;
        fill.Closed = true;
        if (Gone(fill)) return;
        Send(clientId, w => { foreach (var id in fill.Added) InfoAlias.WriteDespawn(w, id); });
        // 消した物が PlayerInfo の並びに壊れたまま残るので、並びから抜かせる (客の手元で消え終わってから)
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

    private static float cleaningUntil;

    /// <summary>
    /// 会議を開く前に呼ぶ。足した人数が残っていれば消し、客の手元で消え終わるまでは true を返す (その間は会議を待たせる。
    /// 残ったまま会議を開くと、見えない人の欄が会議の画面に出る)
    /// </summary>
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

    // ホストと同じ見た目の PlayerInfo を、使っていない番号で作る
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

    // その番号の体を地図の外に作る (部品は PlayerControl・PlayerPhysics・CustomNetworkTransform の順)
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
        w.Write(false); // isNew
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
