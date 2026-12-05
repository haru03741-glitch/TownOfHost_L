using System;
using System.Collections.Generic;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// <summary>
/// ロビーで、/cmd を付けずに打ったコマンドを他の人に見せない (ホストのみ・Mod の無い人にも効く)。
/// 本編は「生きている人の画面に、死んだ人の書き込みを出さない」。そこで客ごとに「自分 (とホスト) だけ生きていて、他は全員死んでいる」
/// という PlayerInfo をその客にだけ送る。客同士の書き込みはどの画面にも出なくなり、ホストにだけ届く。
/// ホストはコマンドでない書き込みだけを、宛先ごとに「その間だけ送り手を生きている扱い」にして送り直す (送り手の見た目のまま出る)。
/// ロビーの体は死んでも幽霊にならない (Die を呼ばないので、見た目は変わらない)。
/// 試合が始まる前 (開始のカウントダウン) に全員へ本物を送り直す。会議は投票の欄が死亡扱いを毎フレーム見るので使わない (今までどおり押し出す)。
/// 本編は生きている人の画面で死んだ人の体を毎フレーム隠すので、本編の客の画面ではロビーの他の人の姿も見えなくなる (2026-12-05 実機)。
/// そのため設定で選ぶ形にし、TOHL 入りの客には嘘を送らない (TOHL の客は手元で他の人のコマンドを隠す: ChatCommands.AddChatPatch)
/// </summary>
public static class ChatShield
{
    const string Tag = "ChatShield";
    // 嘘を送ってある (ロビーで客の画面の他の人が死亡扱い)
    static bool active;
    // 開始のカウントダウン中 (本物へ戻して、嘘を送らない)
    static bool starting;
    // 自分で書き出している間 (全員への配りの送り分けに入らない)
    static bool writing;
    // SendAllStreamedObjects の中 (全員への配りの最中)
    static bool inStream;
    static readonly List<float> reapplyAt = new();
    // 本物を送ってある TOHL 入りの客 (ClientId)。入ってすぐは本編の客か分からず嘘を送るので、TOHL と分かったら本物を送り直す
    static readonly HashSet<int> realSent = new();
    // 本編がどこかで本物を配っても戻るよう、時々かけ直す
    const float KeepInterval = 10f;
    static float nextKeep;

    public static bool Active => active;

    static bool Wanted
        => Options.HideLobbyCommands?.GetBool() == true
            && AmongUsClient.Instance && AmongUsClient.Instance.AmHost
            && AmongUsClient.Instance.GameState == InnerNetClient.GameStates.Joined
            && GameStates.IsLobby && !starting && !GameStates.IsFreePlay
            && PlayerControl.LocalPlayer && GameData.Instance;

    static void Tick()
    {
        if (!Wanted)
        {
            if (active) Restore("off");
            reapplyAt.Clear();
            return;
        }
        var now = Time.realtimeSinceStartup;
        var due = !active || now >= nextKeep;
        for (var i = reapplyAt.Count - 1; i >= 0; i--)
            if (now >= reapplyAt[i]) { due = true; reapplyAt.RemoveAt(i); }
        if (!due) return;
        nextKeep = now + KeepInterval;
        ApplyAll();
    }

    /// <summary>客全員へ「本人とホスト以外は死亡」を送る</summary>
    static void ApplyAll()
    {
        var hostId = PlayerControl.LocalPlayer.PlayerId;
        var sent = 0;
        foreach (var target in Main.AllPlayerControls)
        {
            if (!IsClient(target)) continue;
            if (target.IsModClient())
            {
                if (realSent.Add(target.GetClientId())) SendReal(target);
                continue;
            }
            realSent.Remove(target.GetClientId());
            var writer = Begin(target);
            if (writer == null) continue;
            var written = 0;
            foreach (var data in GameData.Instance.AllPlayers)
            {
                if (data == null || data.Disconnected || data.PlayerId == target.PlayerId || data.PlayerId == hostId) continue;
                if (writer.Length > 500)
                {
                    Finish(writer);
                    writer = Begin(target);
                }
                WriteData(writer, data, dead: true);
                written++;
            }
            // 隠す相手がいない (ホストと本人だけ) 時は空の電文を送らない
            if (written == 0) { writer.Recycle(); continue; }
            Finish(writer);
            sent++;
        }
        if (!active) Logger.Info($"ロビーのコマンド隠し: {sent} 人の画面で他の人を死亡扱いにした", Tag);
        active = true;
    }

    /// <summary>客全員へ本物の PlayerInfo を送り直す</summary>
    static void Restore(string why)
    {
        active = false;
        reapplyAt.Clear();
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameData.Instance) return;
        foreach (var target in Main.AllPlayerControls)
            if (IsClient(target) && !realSent.Contains(target.GetClientId())) SendReal(target);
        realSent.Clear();
        Logger.Info($"ロビーのコマンド隠し: 本物へ戻した ({why})", Tag);
    }

    /// <summary>1 人の客へ、他の全員の本物の PlayerInfo を送る</summary>
    static void SendReal(PlayerControl target)
    {
        var writer = Begin(target);
        if (writer == null) return;
        foreach (var data in GameData.Instance.AllPlayers)
        {
            if (data == null || data.Disconnected || data.PlayerId == target.PlayerId) continue;
            if (writer.Length > 500)
            {
                Finish(writer);
                writer = Begin(target);
            }
            WriteData(writer, data, dead: data.IsDead);
        }
        Finish(writer);
    }

    /// <summary>
    /// 客の書き込み (や定型文) を、送り手以外の本編の客へ送り直す (TOHL の客には元の書き込みが見えている)。宛先ごとに、送る間だけ送り手を生きている扱いにする
    /// </summary>
    public static void Relay(PlayerControl sender, byte callId, Action<MessageWriter> payload)
    {
        if (!active || sender == null || sender.Data == null || sender.AmOwner) return;
        foreach (var target in Main.AllPlayerControls)
        {
            if (!IsClient(target) || target.PlayerId == sender.PlayerId || realSent.Contains(target.GetClientId())) continue;
            var writer = Begin(target);
            if (writer == null) continue;
            try
            {
                WriteData(writer, sender.Data, dead: false);
                writer.StartMessage(2);
                writer.WritePacked(sender.NetId);
                writer.Write(callId);
                payload(writer);
                writer.EndMessage();
                WriteData(writer, sender.Data, dead: true);
            }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            Finish(writer);
        }
    }

    /// <summary>この書き込みを送り直すか (コマンドは送り直さない)</summary>
    public static bool ShouldRelay(string text)
        => active && !string.IsNullOrWhiteSpace(text) && !text.TrimStart().StartsWith('/');

    static bool IsClient(PlayerControl pc)
        => pc != null && !pc.AmOwner && pc.Data != null && !pc.Data.Disconnected && pc.GetClientId() >= 0;

    static MessageWriter Begin(PlayerControl target)
    {
        var cid = target.GetClientId();
        if (cid < 0) return null;
        var writer = MessageWriter.Get(SendOption.Reliable);
        writer.StartMessage(6);
        writer.Write(AmongUsClient.Instance.GameId);
        writer.WritePacked(cid);
        return writer;
    }

    /// <summary>閉じて送り、返す</summary>
    static void Finish(MessageWriter writer)
    {
        try
        {
            writer.EndMessage();
            AmongUsClient.Instance.SendOrDisconnect(writer);
        }
        finally { writer.Recycle(); }
    }

    static void WriteData(MessageWriter writer, NetworkedPlayerInfo data, bool dead)
    {
        var isDead = data.IsDead;
        // 宛先 1 人への書き出しで dirty を消すと、同じ時に他の客へ配るはずの更新が届かなくなる
        var dirty = data.DirtyBits;
        writing = true;
        GameDataSerializePatch.SerializeMessageCount++;
        try
        {
            data.IsDead = dead;
            writer.StartMessage(1);
            writer.WritePacked(data.NetId);
            data.Serialize(writer, false);
            writer.EndMessage();
        }
        finally
        {
            data.IsDead = isDead;
            data.DirtyBits = dirty;
            GameDataSerializePatch.SerializeMessageCount--;
            writing = false;
        }
    }

    /// <summary>
    /// 全員への PlayerInfo の配り (名前・色などが変わった時) を、本人には本物・他の客には死亡扱いで送り分ける。
    /// そのまま配ると、受けた客の画面でその人が生き返り、書き込みが見えてしまう。送り分けたら true
    /// </summary>
    public static bool TrySplitBroadcast(NetworkedPlayerInfo data)
    {
        if (!active || writing || !inStream || data == null || data.DirtyBits == 0) return false;
        if (!AmongUsClient.Instance.AmHost || data.PlayerId == PlayerControl.LocalPlayer.PlayerId) return false;
        var sent = 0;
        foreach (var target in Main.AllPlayerControls)
        {
            if (!IsClient(target)) continue;
            var writer = Begin(target);
            if (writer == null) continue;
            var hide = target.PlayerId != data.PlayerId && !realSent.Contains(target.GetClientId());
            WriteData(writer, data, dead: hide || data.IsDead);
            Finish(writer);
            sent++;
        }
        if (sent > 0) Logger.Info($"送り分け: {data.PlayerId} → {sent} 人", Tag);
        return sent > 0;
    }

#if DEBUG
    /// <summary>
    /// 試験 (客 1 人でも確かめられるよう、ホストを「他の人」に見立てる): 客の画面でホストを死亡扱いにして話す (見えないはず)・
    /// 送り直しと同じ形で話す (見えるはず)。hold なら死亡扱いのまま返す (ロビーの見た目を確かめる)
    /// </summary>
    public static string DebugSelfTest(bool hold)
    {
        var host = PlayerControl.LocalPlayer;
        var n = 0;
        foreach (var target in Main.AllPlayerControls)
        {
            if (!IsClient(target)) continue;
            var w = Begin(target);
            WriteData(w, host.Data, dead: true);
            w.StartMessage(2); w.WritePacked(host.NetId); w.Write((byte)RpcCalls.SendChat); w.Write("SHIELD-HIDDEN"); w.EndMessage();
            WriteData(w, host.Data, dead: false);
            w.StartMessage(2); w.WritePacked(host.NetId); w.Write((byte)RpcCalls.SendChat); w.Write("SHIELD-RELAY"); w.EndMessage();
            WriteData(w, host.Data, dead: hold);
            Finish(w);
            n++;
        }
        return $"SHIELDTEST sent to {n} active={active} hold={hold}";
    }
#endif

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.FixedUpdate))]
    static class TickPatch
    {
        public static void Postfix()
        {
            try { Tick(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.SendAllStreamedObjects))]
    static class StreamPatch
    {
        public static void Prefix() => inStream = true;
        public static void Postfix() => inStream = false;
    }

    // 入ってきた人には本物が届き、その人の PlayerInfo も全員へ本物で届くので、少し後にかけ直す
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnPlayerJoined))]
    static class JoinPatch
    {
        public static void Postfix()
        {
            if (!active) return;
            var now = Time.realtimeSinceStartup;
            reapplyAt.Add(now + 2f);
            reapplyAt.Add(now + 5f);
        }
    }

    // 開始のカウントダウンが始まったら本物へ戻す (試合の始まりの画面・役職の配りが本物の生死で動くように)
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.BeginGame))]
    static class BeginPatch
    {
        public static void Postfix()
        {
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
            starting = true;
            if (active) Restore("countdown");
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.ResetStartState))]
    static class ResetPatch
    {
        public static void Postfix() => starting = false;
    }

    // カウントダウンを通らずに始める時 (コマンド・自動開始など) も、始める前に戻す
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.StartGame))]
    static class StartGamePatch
    {
        public static void Prefix()
        {
            starting = true;
            if (active) Restore("start");
        }
    }

    // ロビーへ戻った・部屋を出た時
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Start))]
    static class LobbyPatch
    {
        public static void Postfix()
        {
            starting = false;
            active = false;
            reapplyAt.Clear();
            realSent.Clear();
        }
    }
}
