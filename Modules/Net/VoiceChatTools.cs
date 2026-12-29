using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using HarmonyLib;
using Hazel;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

public static class VoiceChatTools
{
    public static bool Enabled => (Options.VoiceChatToolSupport != null && Options.VoiceChatToolSupport.GetBool()) || auto;

    public static bool AutoEnabled => auto && !(Options.VoiceChatToolSupport != null && Options.VoiceChatToolSupport.GetBool());

    static readonly string[] ToolProcesses = { "AmongUsCapture", "Better-CrewLink", "BetterCrewLink", "CrewLink", "VCPlus", "AUVoiceReader" };

    static readonly HashSet<string> ToolNames = new(ToolProcesses, StringComparer.OrdinalIgnoreCase);
    static volatile bool localTool;
    static volatile bool checking;
    static float nextCheck, nextTick;
    static bool auto, sentState, sentAny, toldHost;
    static int sentHost = -1;
    static readonly Dictionary<int, bool> peerTools = new();

    public static bool LocalToolRunning => localTool;

    static void CheckProcesses()
    {
        if (checking) return;
        checking = true;
        Task.Run(() =>
        {
            try
            {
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
        if (auto || (Options.VoiceChatToolSupport?.GetBool() ?? false))
            if (client && client.AmHost && InMatch) RestoreNames();
        if (now < nextTick) return;
        nextTick = now + 1f;
        if (Enabled && client && client.AmHost && FirstMeetingChatBlock.HidingForVanilla) FirstMeetingChatBlock.ShowRealScreens();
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
        if (!ModClientSync.IsLinked || !PlayerControl.LocalPlayer) return;
        bool state = localTool;
        if (sentAny && sentState == state && sentHost == client.HostId) return;
        if (!sentAny && !state) { sentAny = true; sentState = false; sentHost = client.HostId; return; }
        var w = client.StartRpcImmediately(PlayerControl.LocalPlayer.NetId, (byte)CustomRPC.VoiceToolNote, SendOption.Reliable, client.HostId);
        w.Write(state);
        client.FinishRpcImmediately(w);
        sentAny = true;
        sentState = state;
        sentHost = client.HostId;
        Logger.Info($"ボイスチャットのツールの知らせをホストへ: {state}", "VoiceChatTools");
    }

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
