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

/// <summary>
/// 同じバージョンの TOHL を入れたクライアントで起きた例外を、ホストのログへ残す。
/// 暗転や会議の画面が出ない不具合の原因は、ホストではなくその人の画面の中の例外のことが多く、ホストのログだけでは分からない。
/// <para>
/// 送る側 (クライアント): ホストと握手が済んでいる (<see cref="ModClientSync.IsLinked"/>) 時だけ、ホスト 1 人に宛てて送る。
/// 送るのは例外の種類と文・呼び出しの先頭・場面・何秒前か。パス・フレンドコード・PUID は伏せる。
/// 同じ例外は 1 試合に 1 回、間は <see cref="SendInterval"/> 秒、1 試合に <see cref="MaxPerGame"/> 本まで。BepInEx の設定 Send Errors To Host で止められる。
/// </para>
/// <para>受ける側 (ホスト): 握手の済んだ相手からだけ受け、本数を数えてログに書く。ほかの動きは変えない。</para>
/// 本編の例外は、本編のログの行には起きた場所が載らないので、どの立場でも呼び出しの並びを自分のログに足す。
/// </summary>
public static class ClientErrorReport
{
    const string Tag = "ClientError";
    const float SendInterval = 2f;
    const int MaxPerGame = 10;
    // 1 本の文の上限 (UTF-8 のバイト)。公式サーバーが通す 1 メッセージ 1199 バイトに余裕を持たせる
    const int MaxTextBytes = 700;
    const int MaxFrames = 6;
    const int MaxWaiting = 20;

    static ConfigEntry<bool> enabled;

    // ===== 拾う (どのスレッドからも来る) =====

    static readonly object rawLock = new();
    static readonly List<(DateTime At, string Text)> raw = new();
    // クライアントとして部屋にいる間だけ拾う。メインスレッドが毎フレーム決める
    static volatile bool collecting;

    /// <summary>ログに出た警告・エラーの本文 (LogStore から)。本編の物は起きた場所が無いので、OnUnityLog の方で拾う</summary>
    internal static void Offer(string body)
    {
        if (!collecting || body == null || !body.Contains("Exception", StringComparison.Ordinal)) return;
        lock (rawLock)
            if (raw.Count < MaxWaiting) raw.Add((DateTime.Now, body));
    }

    static bool hooked;
    // il2cpp へ渡した関数が回収されないように持っておく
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
            // メインスレッドの分だけを受ける (ほかのスレッドから来る物で il2cpp の物を触らない)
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
            // 同じ例外は起動して 1 回だけ (行そのものは本編のログとして毎回残り、時刻と回数はそちらで分かる)
            if (!string.IsNullOrWhiteSpace(stack) && tracedHere.Count < 200 && tracedHere.Add(body))
                Logger.Warn($"本編の例外の起きた場所: {Summarize(body, 12)}", "UnityException", false);
            Offer(body);
        }
        catch { }
    }

    // ===== まとめる =====

    static readonly Regex Noise = new(@" ?\[0x[0-9a-fA-F]+\] in <[^>]*>:0| \(at <[^>]*>:0\)|^\s*at ", RegexOptions.Compiled);
    static readonly Regex Wrapper = new(@"^(Exception: )?Il2CppInterop\.Runtime\.Il2CppException: ", RegexOptions.Compiled);
    // Logger の行の頭 "[時刻][タグ](同じ例外を前回から N 回省略) "
    static readonly Regex Head = new(@"^\[[0-9:.]+\](\[[^\]]*\])+(\(同じ例外を[^)]*\) )?", RegexOptions.Compiled);
    static readonly Regex WindowsPath = new(@"[A-Za-z]:[\\/][^\r\n:*?""<>|]*[\\/]", RegexOptions.Compiled);
    static readonly Regex FriendCode = new(@"\b[A-Za-z]{3,}#\d{4}\b", RegexOptions.Compiled);
    static readonly Regex Puid = new(@"\b[0-9a-f]{32}\b", RegexOptions.Compiled);

    /// <summary>例外の 1 行目と、呼び出しの先頭の frames 段。パスなどは伏せる</summary>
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
            // 同じ例外の文が中身として繰り返される行と、どの例外にも付く受け渡しの段は要らない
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

    // 本編の読み込みの終わりで毎試合出る例外。MOD なしのクライアントでも同じ物が出て、表示にも影響が無いので送らない (公式鯖・Android の端末 2 台で確認)
    static readonly string[] Harmless = { "HatParent.UpdateMaterial ()", "VisorLayer.UpdateMaterial ()" };

    static bool IsHarmless(string text)
    {
        // 起きた場所 (呼び出しの一番上) だけを見る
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

    // ===== 送る (クライアント) =====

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
        // 前の部屋で起きた物を、次の部屋のホストへ送らない
        if (client.GameId != roomId) { Clear(); roomId = client.GameId; }
        int game = GameSession.Current?.Id ?? 0;
        if (game != 0 && game != gameId)
        {
            gameId = game;
            seen.Clear();
            sentInGame = 0;
            // 前の試合で本数の上限に掛かって残った物は、次の試合の枠を使って送らない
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
                // 送る所の失敗を自分で拾って送り直すのを繰り返さない
                Clear();
                Logger.Warn($"例外を知らせられなかった: {ex.Message}", Tag);
            }
        }
    }

    // ===== 受ける (ホスト) =====

    static readonly Dictionary<int, (int Game, int Count)> received = new();

    /// <summary>握手の済んだクライアントから届いた例外をログに書く。壊れた物・多すぎる物は捨てる</summary>
    internal static void Receive(PlayerControl pc, MessageReader reader)
    {
        try
        {
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !pc || !ModClientSync.IsPeer(pc.OwnerId)) return;
            int game = GameSession.Current?.Id ?? 0;
            received.TryGetValue(pc.OwnerId, out var count);
            if (count.Game != game) count = (game, 0);
            // 送る側の上限は試合ごとなので、ロビーの分を足しても超えない数で止める
            if (count.Count >= MaxPerGame * 2) return;
            received[pc.OwnerId] = (game, count.Count + 1);

            int age = reader.ReadPackedInt32();
            string scene = Clean(reader.ReadString(), 20).Replace("\n", " ");
            string text = Clean(reader.ReadString(), MaxTextBytes);
            // 届いた文でログの行を偽れないよう、どの行にも印を付ける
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
