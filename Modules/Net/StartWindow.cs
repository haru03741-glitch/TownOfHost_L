using System;
using AmongUs.GameOptions;
using HarmonyLib;
using Hazel;
using TownOfHostL.Core.Modes;

namespace TownOfHostL.Modules.Net;

/// <summary>
/// 試合の開始の待ち (通常モード)。流れは TownOfHost-K と同じ。
/// 本編の客のイントロは、本人の画面で全員が Disconnected の瞬間に届いた SetRole でだけ始まり、後から見直されない。
/// <list type="number">
/// <item>開始の 0.5 秒後: ホスト以外の全員を Disconnected にした PlayerInfo を全員へ配り、配役まで抱える (<see cref="Phase.Holding"/>)</item>
/// <item>配役の時: 「ホストを Disconnected にした PlayerInfo + ホストの SetRole + 先頭の 4 人の戻し」を 1 パケットで配る。
/// このホストの SetRole が、客の全員のイントロの起点になる (同じパケットの中なので順は崩れない)</item>
/// <item>その 0.75 秒後: 残りの人を戻す (客のイントロが陣営の画面の顔ぶれを組む前に戻し終える)</item>
/// </list>
/// 抱えている間に本物の PlayerInfo (Disconnected=false) が 1 本でも出ると、客の全員のイントロが始まらず、湧けないまま暗転する。
/// 抱えている間は <see cref="GameDataSerializePatch"/> が Serialize を止める。
/// 戻す時、本当に抜けた人は Disconnected のまま送る (戻すと、客の画面で抜けた人が生きている人として残る)。
/// </summary>
public static class StartWindow
{
    public enum Phase
    {
        /// <summary>開始の待ちの外</summary>
        Idle,
        /// <summary>全員を Disconnected にして配役を待っている</summary>
        Holding,
        /// <summary>起点を送り、残りの人を戻すのを待っている</summary>
        Restoring,
    }

    public static Phase Current { get; private set; }
    /// <summary>全員を Disconnected にして抱えている間。この間は PlayerInfo を配らない</summary>
    public static bool Holding => Current == Phase.Holding;

    const float HoldDelay = 0.5f;
    const float RestoreRestDelay = 0.75f;
    const int FirstRestoreCount = 4;
    // 1 パケットに積む PlayerInfo の目安 (1 人 約 110 バイト)
    const int ChunkBytes = 800;

    // 試合をまたいで、前の試合の遅れた処理が走らないようにする
    static int generation;

    static void Reset()
    {
        Current = Phase.Idle;
        generation++;
    }

    /// <summary>試合の開始 (CoStartGame)。前の試合の残りを捨て、通常モードなら抱えるのを予約する</summary>
    public static void Begin()
    {
        Reset();
        if (!ModeCatalog.Current.UsesStandardRoles) return;
        int gen = generation;
        _ = new LateTask(() => { if (gen == generation) Hold(); }, HoldDelay, "CoGameIntroWeight");
    }

    static void Hold()
    {
        var host = PlayerControl.LocalPlayer;
        GameDataSerializePatch.SerializeMessageCount++;
        try
        {
            using var chunks = new Chunks();
            foreach (var data in GameData.Instance.AllPlayers)
            {
                // ホストは起点のパケットで Disconnected にする (ここで混ぜると、ホストの SetRole より前に客の条件がそろってしまう)
                if (data == null || data.PlayerId == host.PlayerId) continue;
                data.Disconnected = true;
                chunks.Write(data);
            }
        }
        finally
        {
            GameDataSerializePatch.SerializeMessageCount--;
        }
        Current = Phase.Holding;
        // ホストの手元は本当の状態に戻す (配りは止めているので客へは出ない)
        foreach (var data in GameData.Instance.AllPlayers)
            if (data != null) data.Disconnected = HasLeft(data);
    }

    /// <summary>
    /// 配役の時に起点を送る。0.75 秒後に残りの人を戻し、<paramref name="onRestored"/> を呼ぶ。
    /// 送っている間 (戻し終えるまで) は SerializeMessageCount を立てたままにする
    /// </summary>
    public static void Trigger(Action onRestored)
    {
        var host = PlayerControl.LocalPlayer;
        Current = Phase.Restoring;
        GameDataSerializePatch.SerializeMessageCount++;

        var stream = MessageWriter.Get(SendOption.Reliable);
        stream.StartMessage(5);
        stream.Write(AmongUsClient.Instance.GameId);
        {
            var data = host.Data;
            data.Disconnected = true;
            stream.StartMessage(1);
            stream.WritePacked(data.NetId);
            data.Serialize(stream, false);
            stream.EndMessage();
        }
        stream.StartMessage(2);
        stream.WritePacked(host.NetId);
        stream.Write((byte)RpcCalls.SetRole); // 画面の表は送った後で、全員の画面のホストを分からないにする (呼び元の RoleView.Unknown)
        stream.Write((ushort)RoleTypes.Crewmate);
        stream.Write(true);
        stream.EndMessage();

        int i = 0;
        foreach (var data in GameData.Instance.AllPlayers)
        {
            if (data == null) continue;
            i++;
            data.Disconnected = HasLeft(data);
            if (i > FirstRestoreCount) continue;
            WriteRestored(stream, data);
        }
        stream.EndMessage();
        AmongUsClient.Instance.SendOrDisconnect(stream);
        stream.Recycle();

        int gen = generation;
        _ = new LateTask(() =>
        {
            if (gen != generation || Current != Phase.Restoring) return;
            RestoreRest();
            Current = Phase.Idle;
            onRestored?.Invoke();
            // 待つ間に次の試合の開始で 0 に戻っていることがあるので、負にしない
            if (GameDataSerializePatch.SerializeMessageCount > 0) GameDataSerializePatch.SerializeMessageCount--;
        }, RestoreRestDelay, "StandardIntro_RestoreDisconnected");
    }

    static void RestoreRest()
    {
        bool any = false;
        using (var chunks = new Chunks())
        {
            int i = 0;
            foreach (var data in GameData.Instance.AllPlayers)
            {
                if (data == null) continue;
                i++;
                if (i <= FirstRestoreCount) continue;
                data.Disconnected = HasLeft(data);
                chunks.Write(data, restore: true);
                any = true;
            }
        }
        if (any) IntroTeamLabel.OnLateDataSent();
    }

    /// <summary>
    /// 試合の開始の後に抜けた人。本編は抜けた人の PlayerInfo を Disconnected にして残すが、抱えている間は配りを止めていて、
    /// ここで戻すと本物 (Disconnected=false) で上書きしてしまうので、体と接続と記録の死因から見る
    /// </summary>
    static bool HasLeft(NetworkedPlayerInfo data)
    {
        if (data.Object == null) return true;
        // 本編の練習用のダミー (フリープレイ・開発の撮影) は客を持たないが、抜けた人ではない
        if (data.Object.isDummy) return false;
        if (data.PlayerId != PlayerControl.LocalPlayer.PlayerId && AmongUsClient.Instance.GetClientFromCharacter(data.Object) == null) return true;
        var state = PlayerState.GetByPlayerId(data.PlayerId);
        return state != null && state.IsDead && state.DeathReason == CustomDeathReason.Disconnected;
    }

    // デシンクの役職の人は、戻しの PlayerInfo の役職をクルーにして送る (本物の基底を全員へ見せない)
    static void WriteRestored(MessageWriter stream, NetworkedPlayerInfo data)
    {
        var pc = Utils.GetPlayerById(data.PlayerId);
        bool isDesync = pc != null && RoleView.IsDesync(pc);
        var originalRole = data.Role?.Role ?? RoleTypes.Crewmate;
        if (isDesync && data.Role != null) data.Role.Role = RoleTypes.Crewmate;
        stream.StartMessage(1);
        stream.WritePacked(data.NetId);
        data.Serialize(stream, false);
        stream.EndMessage();
        if (isDesync && data.Role != null) data.Role.Role = originalRole;
    }

    /// <summary>PlayerInfo を全員宛てのパケットに積み、<see cref="ChunkBytes"/> を超えたら送って次のパケットにする</summary>
    sealed class Chunks : IDisposable
    {
        MessageWriter stream;

        public void Write(NetworkedPlayerInfo data, bool restore = false)
        {
            if (stream == null)
            {
                stream = MessageWriter.Get(SendOption.Reliable);
                stream.StartMessage(5);
                stream.Write(AmongUsClient.Instance.GameId);
            }
            if (restore) WriteRestored(stream, data);
            else
            {
                stream.StartMessage(1);
                stream.WritePacked(data.NetId);
                data.Serialize(stream, false);
                stream.EndMessage();
            }
            if (stream.Length > ChunkBytes) Flush();
        }

        void Flush()
        {
            if (stream == null) return;
            stream.EndMessage();
            AmongUsClient.Instance.SendOrDisconnect(stream);
            stream.Recycle();
            stream = null;
        }

        public void Dispose() => Flush();
    }

    // ロビーへ戻った・部屋を作った時は、開始の待ちの途中でも捨てる
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Start))]
    static class LobbyPatch
    {
        public static void Postfix() => Reset();
    }
}
