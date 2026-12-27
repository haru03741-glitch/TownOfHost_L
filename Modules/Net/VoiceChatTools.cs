using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using HarmonyLib;
using Hazel;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// <summary>
/// ボイスチャットのツール (AutoMuteUs の amonguscapture・BetterCrewLink) と一緒に遊ぶための決まり。設定「ボイスチャットのツールと一緒に使う」。
/// <para>
/// 2 つともゲームのメモリから GameData.AllPlayers の PlayerInfo を直に読み (書き込みはしない)、名前 (既定の外見の PlayerName)・色・死亡・切断を見る。
/// AutoMuteUs はプレイヤーを名前で見分け、名前が変わると「抜けた + 入った」として扱い、Discord の人との紐付けを外す
/// (古い 5.0.0 は名前を辞書のキーにしていて、同じ名前が 2 つあると読み取りが毎回止まる)。BetterCrewLink も人ごとの音量を名前で覚える。
/// </para>
/// <para>
/// TOHL はロビーでホストの名前に部屋の行 (TOHL の版・モード・GM) や印 (二つ名・準備OK・モデレーター・開発者) を足し、試合の始まりに外す。
/// 試合中はホストの手元の PlayerInfo の名前を、ホストから見た表示 (役職・タスク数・隠した名前など) に何度も書き換える。
/// そのため AutoMuteUs ではホストが試合の始まりに「抜けた」ことになって紐付けが外れ、試合中も名前が変わるたびに抜けたり入ったりして、ミュートが効かなくなっていた。
/// </para>
/// この設定の間は:
/// <list type="bullet">
/// <item>ロビーの名前に部屋の行や印を足さない (足してある物は外す)</item>
/// <item>試合中もホストの手元の PlayerInfo の名前を本当の名前のままにし、名前の上の見た目の文字だけを書き換える</item>
/// </list>
/// 客へ送る名前と、ホストの画面の名前の見た目は変わらない。
/// <para>
/// 設定が OFF でも、ホストの PC でツール (AmongUsCapture・BetterCrewLink・VC Plus) が動いている時と、
/// 同じ版の TOHL の客が「自分の PC で動いている」と知らせてきた時は、自動で同じ扱いにする (ツールを使う人がいるのに名前が崩れて、つながらない・会議の声が消えるのを防ぐ)。
/// 客の知らせは <see cref="CustomRPC.VoiceToolNote"/> (ホストにだけ宛てる)。
/// </para>
/// </summary>
public static class VoiceChatTools
{
    public static bool Enabled => (Options.VoiceChatToolSupport != null && Options.VoiceChatToolSupport.GetBool()) || auto;

    /// <summary>設定は OFF だが、ツールを使っている人がいるので自動で ON の扱いにしている</summary>
    public static bool AutoEnabled => auto && !(Options.VoiceChatToolSupport != null && Options.VoiceChatToolSupport.GetBool());

    // AutoMuteUs (amonguscapture)・BetterCrewLink (CrewLink)・VC Plus (AUVoiceReader) の exe の名前
    static readonly string[] ToolProcesses = { "AmongUsCapture", "Better-CrewLink", "BetterCrewLink", "CrewLink", "VCPlus", "AUVoiceReader" };

    static readonly HashSet<string> ToolNames = new(ToolProcesses, StringComparer.OrdinalIgnoreCase);
    static volatile bool localTool;
    static volatile bool checking;
    static float nextCheck, nextTick;
    static bool auto, sentState, sentAny, toldHost;
    static int sentHost = -1;
    static readonly Dictionary<int, bool> peerTools = new();

    /// <summary>この PC でツールが動いているか (10 秒ごとに別のスレッドで見る)</summary>
    public static bool LocalToolRunning => localTool;

    static void CheckProcesses()
    {
        if (checking) return;
        checking = true;
        Task.Run(() =>
        {
            try
            {
                // 名前ごとに探すと毎回全部のプロセスを数え直すので、1 回だけ数えて名前を見る
                bool found = false;
                foreach (var p in Process.GetProcesses())
                {
                    try { if (!found && ToolNames.Contains(p.ProcessName)) found = true; }
                    catch { }
                    p.Dispose();
                }
                localTool = found;
            }
            catch { }
            finally { checking = false; }
        });
    }

    static void Tick()
    {
        float now = Time.realtimeSinceStartup;
        if (now >= nextCheck)
        {
            nextCheck = now + 10f;
            CheckProcesses();
        }
        var client = AmongUsClient.Instance;
        // 名前の送り直しは同じ名前なら飛ばされ、チャットの送り手の名前などで一時的に書き換えた後も見た目の名前に戻されるので、
        // 毎フレームの最後に本当の名前へ戻しておく (ツールが読む欄に役職などの文字が残らないように)
        if (auto || (Options.VoiceChatToolSupport?.GetBool() ?? false))
            if (client && client.AmHost && InMatch) RestoreNames();
        if (now < nextTick) return;
        nextTick = now + 1f;
        if (!client || client.GameState == InnerNet.InnerNetClient.GameStates.NotJoined)
        {
            peerTools.Clear();
            auto = false;
            sentAny = false;
            sentHost = -1;
            toldHost = false;
            return;
        }
        if (client.AmHost)
        {
            // 抜けた客の分は数えない
            bool peer = false;
            foreach (var kv in peerTools)
                if (kv.Value && client.GetClient(kv.Key) != null) { peer = true; break; }
            bool was = auto;
            auto = localTool || peer;
            if (auto && !was)
            {
                Logger.Info($"ボイスチャットのツールが動いているので、一緒に使う形にした (この PC: {localTool} / プレイヤー: {peer})", "VoiceChatTools");
                if (!toldHost && !(Options.VoiceChatToolSupport?.GetBool() ?? false))
                {
                    toldHost = true;
                    Logger.SendInGame(Translator.GetString("VoiceChatToolAuto"));
                }
                Utils.MarkEveryoneDirtySettings();
            }
            return;
        }
        auto = false;
        // 客: ホストと握手が済んでいれば、ツールが動いているかを知らせる (変わった時と、ホストが替わった時)
        if (!ModClientSync.IsLinked || !PlayerControl.LocalPlayer) return;
        bool state = localTool;
        if (sentAny && sentState == state && sentHost == client.HostId) return;
        if (!sentAny && !state) { sentAny = true; sentState = false; sentHost = client.HostId; return; } // 使っていない時は黙っている
        var w = client.StartRpcImmediately(PlayerControl.LocalPlayer.NetId, (byte)CustomRPC.VoiceToolNote, SendOption.Reliable, client.HostId);
        w.Write(state);
        client.FinishRpcImmediately(w);
        sentAny = true;
        sentState = state;
        sentHost = client.HostId;
        Logger.Info($"ボイスチャットのツールの知らせをホストへ: {state}", "VoiceChatTools");
    }

    // 試合中 (役職を配る所から。GameStates.IsInGame は役職を配る時にはまだ立っていないことがある)
    static bool InMatch => GameStates.IsInGame || (AmongUsClient.Instance && AmongUsClient.Instance.IsGameStarted);

    static void RestoreNames()
    {
        if (Main.AllPlayerNames == null) return;
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            var outfit = pc ? pc.Data?.DefaultOutfit : null;
            if (outfit == null || !Main.AllPlayerNames.TryGetValue(pc.PlayerId, out var real) || string.IsNullOrEmpty(real)) continue;
            if (outfit.PlayerName != real) outfit.PlayerName = real;
        }
    }

    /// <summary>ホストが受ける: 握手の済んだ客から、その人の PC でツールが動いているか</summary>
    internal static void Receive(PlayerControl pc, MessageReader reader)
    {
        try
        {
            var client = AmongUsClient.Instance;
            if (!client || !client.AmHost || !pc || !ModClientSync.IsPeer(pc.OwnerId)) return;
            bool on = reader.ReadBoolean();
            peerTools[pc.OwnerId] = on;
            Logger.Info($"{pc.Data?.PlayerName}: ボイスチャットのツール {(on ? "あり" : "なし")}", "VoiceChatTools");
            nextTick = 0f;
        }
        catch (Exception ex) { Logger.Warn($"ツールの知らせを読めない: {ex.Message}", "VoiceChatTools"); }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    static class DrivePatch
    {
        static void Postfix()
        {
            try { Tick(); }
            catch (Exception ex) { Logger.Warn($"tick: {ex.Message}", "VoiceChatTools"); }
        }
    }

    /// <summary>
    /// ホストの画面での player の名前を name にする (見る人がホストの時の RpcSetNamePrivate)。
    /// 設定の間は、試合中の PlayerInfo の名前 (ツールが読む欄) を本当の名前へ戻し、見た目の文字だけを name のままにする。
    /// ホストの画面の名前は FixedUpdatePatch が、会議の名前は MeetingHudPatch が毎回組み直すので、PlayerInfo の名前には頼っていない。
    /// PlayerInfo を客へ送る時も GameDataSerializePatch が本当の名前に差し替えて送っているので、送る中身も変わらない
    /// </summary>
    public static void SetLocalName(PlayerControl player, string name)
    {
        player.SetName(name);
        if (!Enabled || !InMatch) return;
        var outfit = player.Data?.DefaultOutfit;
        if (outfit == null || Main.AllPlayerNames == null) return;
        if (!Main.AllPlayerNames.TryGetValue(player.PlayerId, out var real) || string.IsNullOrEmpty(real)) return;
        if (outfit.PlayerName != real) outfit.PlayerName = real;
    }
}
