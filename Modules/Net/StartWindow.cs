using System;
using AmongUs.GameOptions;
using HarmonyLib;
using Hazel;
using TownOfHostL.Core.Modes;

namespace TownOfHostL.Modules.Net;

/// 試合の開始の待ち (通常モード)。流れは TownOfHost-K と同じ。
public static class StartWindow
{
    public enum Phase
    {
        Idle,
        Holding,
        Restoring,
    }

    public static Phase Current { get; private set; }
    public static bool Holding => Current == Phase.Holding;

    const float HoldDelay = 0.5f;
    const float RestoreRestDelay = 0.75f;
    const int FirstRestoreCount = 4;
    const int ChunkBytes = 800;

    static int generation;

    static void Reset()
    {
        Current = Phase.Idle;
        generation++;
    }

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
        foreach (var data in GameData.Instance.AllPlayers)
            if (data != null) data.Disconnected = HasLeft(data);
    }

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

    static bool HasLeft(NetworkedPlayerInfo data)
    {
        if (data.Object == null) return true;
        if (data.Object.isDummy) return false;
        if (data.PlayerId != PlayerControl.LocalPlayer.PlayerId && AmongUsClient.Instance.GetClientFromCharacter(data.Object) == null) return true;
        var state = PlayerState.GetByPlayerId(data.PlayerId);
        return state != null && state.IsDead && state.DeathReason == CustomDeathReason.Disconnected;
    }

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

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Start))]
    static class LobbyPatch
    {
        public static void Postfix() => Reset();
    }
}
