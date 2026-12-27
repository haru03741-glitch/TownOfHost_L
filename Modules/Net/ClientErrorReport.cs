using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx.Configuration;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Attributes;
using TownOfHostL.Core;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

/// 暗転や会議の画面が出ない不具合の原因は、ホストではなくその人の画面の中の例外のことが多く、ホストのログだけでは分からない。
public static class ClientErrorReport
{
    const string Tag = "ClientError";
    const float SendInterval = 2f;
    const int MaxPerGame = 10;
    const int MaxTextBytes = 700;
    const int MaxFrames = 6;
    const int MaxWaiting = 20;

    static ConfigEntry<bool> enabled;

    static readonly object rawLock = new();
    static readonly List<(DateTime At, string Text)> raw = new();
    static volatile bool collecting;

    internal static void Offer(string body)
    {
        if (!collecting || body == null || !body.Contains("Exception", StringComparison.Ordinal)) return;
        lock (rawLock)
            if (raw.Count < MaxWaiting) raw.Add((DateTime.Now, body));
    }

    static bool hooked;
    static Application.LogCallback callback;

    [PluginModuleInitializer]
    public static void Init()
    {
        enabled = Main.Instance.Config.Bind("Client Options", "Send Errors To Host", true,
            "When you join a room whose host runs the same version of TOHL, errors that happen in your game are written to the host's log.");
        if (hooked) return;
        hooked = true;
        try
        {
            callback = (Action<string, string, LogType>)OnUnityLog;
            Platform.UnityLogHook.Add(callback, OnUnityLog);
        }
        catch (Exception ex) { Logger.Warn($"本編の例外を受けられない: {ex.Message}", Tag); }
    }

    static readonly HashSet<string> tracedHere = new();

    static void OnUnityLog(string condition, string stack, LogType type)
    {
        if (type != LogType.Exception || string.IsNullOrEmpty(condition)) return;
        try
        {
            string body = condition + "\n" + stack;
            if (!string.IsNullOrWhiteSpace(stack) && tracedHere.Count < 200 && tracedHere.Add(body))
                Logger.Warn($"本編の例外の起きた場所: {Summarize(body, 12)}", "UnityException", false);
            Offer(body);
        }
        catch { }
    }

    static readonly Regex Noise = new(@" ?\[0x[0-9a-fA-F]+\] in <[^>]*>:0| \(at <[^>]*>:0\)|^\s*at ", RegexOptions.Compiled);
    static readonly Regex Wrapper = new(@"^(Exception: )?Il2CppInterop\.Runtime\.Il2CppException: ", RegexOptions.Compiled);
    static readonly Regex Head = new(@"^\[[0-9:.]+\](\[[^\]]*\])+(\(同じ例外を[^)]*\) )?", RegexOptions.Compiled);
    static readonly Regex WindowsPath = new(@"[A-Za-z]:[\\/][^\r\n:*?""<>|]*[\\/]", RegexOptions.Compiled);
    static readonly Regex FriendCode = new(@"\b[A-Za-z]{3,}#\d{4}\b", RegexOptions.Compiled);
    static readonly Regex Puid = new(@"\b[0-9a-f]{32}\b", RegexOptions.Compiled);

    static string Summarize(string body, int frames)
    {
        string first = null;
        var calls = new List<string>();
        foreach (var rawLine in body.Split('\n'))
        {
            var line = Head.Replace(rawLine.Trim(), "");
            if (line.Length == 0 || line.StartsWith("---", StringComparison.Ordinal)) continue;
            if (first == null)
            {
                if (line.Contains("Exception", StringComparison.Ordinal)) first = Wrapper.Replace(line, "");
                continue;
            }
            if (line.Contains("Exception:", StringComparison.Ordinal) || line.Contains("RaiseExceptionIfNecessary", StringComparison.Ordinal)
                || line.Contains("(il2cpp -> managed)", StringComparison.Ordinal) || line.Contains("SetupCoroutine", StringComparison.Ordinal)) continue;
            line = Noise.Replace(line, "").Trim();
            if (line.Length == 0 || calls.Count >= frames) continue;
            calls.Add(line.Length > 160 ? line.Substring(0, 160) : line);
        }
        if (first == null) return null;
        if (first.Length > 300) first = first.Substring(0, 300);
        var text = calls.Count == 0 ? first : first + "\n" + string.Join("\n", calls);
        text = WindowsPath.Replace(text, "");
        text = FriendCode.Replace(text, "<friendcode>");
        return Puid.Replace(text, "<puid>");
    }

    static readonly string[] Harmless = { "HatParent.UpdateMaterial ()", "VisorLayer.UpdateMaterial ()" };

    static bool IsHarmless(string text)
    {
        int line = text.IndexOf('\n');
        if (line < 0) return false;
        foreach (var place in Harmless)
            if (string.CompareOrdinal(text, line + 1, place, 0, place.Length) == 0) return true;
        return false;
    }

    static string Limit(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) <= MaxTextBytes) return text;
        int length = Math.Min(text.Length, MaxTextBytes);
        while (length > 0 && Encoding.UTF8.GetByteCount(text.AsSpan(0, length)) > MaxTextBytes) length--;
        if (length > 0 && char.IsHighSurrogate(text[length - 1])) length--;
        return text.Substring(0, length);
    }

    static readonly List<(DateTime At, string Scene, string Text)> waiting = new();
    static readonly HashSet<string> seen = new();
    static int roomId, gameId, sentInGame;
    static float nextSendAt;

    static string Scene()
    {
        if (LobbyBehaviour.Instance) return "ロビー";
        if (IntroCutscene.Instance) return "イントロ";
        if (ExileController.Instance) return "追放の画面";
        if (MeetingHud.Instance) return "会議";
        return ShipStatus.Instance ? "試合" : "その他";
    }

    static void Tick()
    {
        var client = AmongUsClient.Instance;
        bool want = enabled != null && enabled.Value && VanillaHideAndSeek.IsClientMode && client && !client.AmHost;
        collecting = want;
        if (!want)
        {
            if (waiting.Count > 0 || raw.Count > 0 || seen.Count > 0) Clear();
            return;
        }
        if (client.GameId != roomId) { Clear(); roomId = client.GameId; }
        int game = GameSession.Current?.Id ?? 0;
        if (game != 0 && game != gameId)
        {
            gameId = game;
            seen.Clear();
            sentInGame = 0;
            waiting.RemoveAll(x => (DateTime.Now - x.At).TotalSeconds > 15);
        }

        if (raw.Count > 0)
        {
            (DateTime At, string Text)[] batch;
            lock (rawLock) { batch = raw.ToArray(); raw.Clear(); }
            string scene = Scene();
            foreach (var (at, body) in batch)
            {
                var text = Summarize(body, MaxFrames);
                if (text == null || IsHarmless(text) || waiting.Count >= MaxWaiting || !seen.Add(text)) continue;
                waiting.Add((at, scene, Limit(text)));
            }
        }

        if (waiting.Count == 0 || sentInGame >= MaxPerGame) return;
        float now = Time.realtimeSinceStartup;
        if (now < nextSendAt || !ModClientSync.IsLinked || !PlayerControl.LocalPlayer) return;
        nextSendAt = now + SendInterval;
        sentInGame++;
        var item = waiting[0];
        waiting.RemoveAt(0);
        var writer = client.StartRpcImmediately(PlayerControl.LocalPlayer.NetId, (byte)CustomRPC.ModClientError, SendOption.Reliable, client.HostId);
        writer.WritePacked((int)Math.Clamp((DateTime.Now - item.At).TotalSeconds, 0, 3600));
        writer.Write(item.Scene);
        writer.Write(item.Text);
        client.FinishRpcImmediately(writer);
        Logger.Info($"例外をホストへ知らせた: {item.Text.Split('\n')[0]}", Tag);
    }

    static void Clear()
    {
        lock (rawLock) raw.Clear();
        waiting.Clear();
        seen.Clear();
        sentInGame = 0;
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    static class DrivePatch
    {
        static void Postfix()
        {
            try { Tick(); }
            catch (Exception ex)
            {
                Clear();
                Logger.Warn($"例外を知らせられなかった: {ex.Message}", Tag);
            }
        }
    }

    static readonly Dictionary<int, (int Game, int Count)> received = new();

    internal static void Receive(PlayerControl pc, MessageReader reader)
    {
        try
        {
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !pc || !ModClientSync.IsPeer(pc.OwnerId)) return;
            int game = GameSession.Current?.Id ?? 0;
            received.TryGetValue(pc.OwnerId, out var count);
            if (count.Game != game) count = (game, 0);
            if (count.Count >= MaxPerGame * 2) return;
            received[pc.OwnerId] = (game, count.Count + 1);

            int age = reader.ReadPackedInt32();
            string scene = Clean(reader.ReadString(), 20).Replace("\n", " ");
            string text = Clean(reader.ReadString(), MaxTextBytes);
            Logger.Warn($"{NetTrace.Plain(pc.Data ? pc.Data.PlayerName : null)} (cid:{pc.OwnerId}) の画面で例外 ({scene}・{Math.Clamp(age, 0, 3600)} 秒前): {text.Replace("\n", "\n    | ")}", Tag, false);
            LogStore.MarkIncident();
        }
        catch (Exception ex) { Logger.Warn($"クライアントの例外を読めなかった: {ex.Message}", Tag); }
    }

    static string Clean(string s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "?";
        if (s.Length > max) s = s.Substring(0, max);
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
            if (c == '\n' || !char.IsControl(c)) sb.Append(c);
        return sb.ToString();
    }
}
