using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using HarmonyLib;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// サイト (toh-l.nkzk.win) で試合を見返すリプレイを、ホストの手元で記録する。
/// ・タスクの間は 0.25 秒ごとに全員の位置 (と死んだ・ベントの中・抜けた) を控える
/// ・キル・会議 (通報した人と死体)・投票・会議のチャット (/ で始まるコマンドは控えない) を時刻つきで控える
/// ・試合の終わりに、役職の勝ち負けと同じ鯖へ gzip にして送る (RoleStatsUpload の後)。
///   鯖は、サイトのアカウントに結んだ人が 1 人もいなければ捨て、残した物も参加した (結んだ) 人にだけ見せ、30 日で消す
/// </summary>
public static class ReplayRecorder
{
    private const string Tag = "Replay";
    const float Interval = 0.25f;
    const int MaxFrames = 4 * 60 * 40;   // 40 分まで
    const int MaxChat = 1500;
    const int MaxEvents = 2000;

    sealed class Slot { public byte Id; public string Name; public int Color; }

    static readonly List<Slot> slots = new();
    static readonly MemoryStream frames = new();
    static BinaryWriter frameWriter;
    static int frameCount;
    static readonly List<Dictionary<string, object>> events = new();
    static readonly List<Dictionary<string, object>> chat = new();
    static readonly HashSet<byte> killed = new();
    static float startTime, nextFrame;
    static bool active;

    static float Now => Time.realtimeSinceStartup - startTime;
    static double T => Math.Round(Now, 2);

    [GameModuleInitializer]
    public static void OnGameStart()
    {
        slots.Clear();
        frames.SetLength(0);
        frameWriter = new BinaryWriter(frames);
        frameCount = 0;
        events.Clear();
        chat.Clear();
        killed.Clear();
        startTime = Time.realtimeSinceStartup;
        nextFrame = 0;
        active = AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost && BugReport.SendsToDeveloper;
    }

    static void EnsureSlots()
    {
        if (slots.Count > 0) return;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc.Data == null || slots.Count >= 15) continue;
            var name = Main.AllPlayerNames != null && Main.AllPlayerNames.TryGetValue(pc.PlayerId, out var n) ? n : pc.Data.PlayerName;
            slots.Add(new Slot { Id = pc.PlayerId, Name = (name ?? "").RemoveHtmlTags(), Color = pc.Data.DefaultOutfit?.ColorId ?? 0 });
        }
    }

    static void Tick()
    {
        if (!active || !GameStates.IsInTask || frameCount >= MaxFrames) return;
        var now = Now;
        if (now < nextFrame) return;
        nextFrame = now + Interval;
        EnsureSlots();
        if (slots.Count == 0) return;
        // 1 こま: 時刻 (ミリ秒) と、人ごとに x・y (100 倍の整数) と印 (1 死んだ・2 ベントの中・4 抜けた)
        frameWriter.Write((uint)(now * 1000));
        foreach (var s in slots)
        {
            var pc = Utils.GetPlayerById(s.Id);
            Vector2 pos = pc != null ? pc.transform.position : Vector2.zero;
            byte flags = 0;
            if (pc == null || pc.Data == null || pc.Data.Disconnected) flags |= 4;
            else
            {
                if (pc.Data.IsDead) flags |= 1;
                if (pc.inVent) flags |= 2;
            }
            frameWriter.Write((short)Mathf.Clamp(Mathf.RoundToInt(pos.x * 100), short.MinValue, short.MaxValue));
            frameWriter.Write((short)Mathf.Clamp(Mathf.RoundToInt(pos.y * 100), short.MinValue, short.MaxValue));
            frameWriter.Write(flags);
        }
        frameCount++;
    }

    static void AddEvent(Dictionary<string, object> e)
    {
        if (!active || events.Count >= MaxEvents) return;
        e["t"] = T;
        events.Add(e);
    }

    static void OnKill(PlayerControl killer, PlayerControl target)
    {
        if (!active || killer == null || target == null || target.Data == null || !target.Data.IsDead || !killed.Add(target.PlayerId)) return;
        Vector2 pos = target.transform.position;
        AddEvent(new() { ["k"] = "kill", ["by"] = (int)killer.PlayerId, ["to"] = (int)target.PlayerId, ["x"] = Math.Round(pos.x, 2), ["y"] = Math.Round(pos.y, 2) });
    }

    static void OnMeeting(PlayerControl reporter, NetworkedPlayerInfo body)
    {
        if (!active || reporter == null) return;
        var e = new Dictionary<string, object> { ["k"] = "meet", ["by"] = (int)reporter.PlayerId };
        if (body != null) e["body"] = (int)body.PlayerId;
        AddEvent(e);
    }

    /// <summary>投票の結果 (MeetingVoteManager が結果を送る前に呼ぶ)</summary>
    public static void OnVotes(List<MeetingHud.VoterState> states, NetworkedPlayerInfo exiled, bool tie)
    {
        if (!active) return;
        var votes = new List<int[]>();
        if (states != null)
            foreach (var s in states) votes.Add(new[] { (int)s.VoterId, (int)s.VotedForId });
        var e = new Dictionary<string, object> { ["k"] = "vote", ["votes"] = votes, ["tie"] = tie };
        if (exiled != null) e["exiled"] = (int)exiled.PlayerId;
        AddEvent(e);
    }

    /// <summary>会議の間の書き込みを控える (ホストが受けた物と、ホストが打った物)</summary>
    public static void OnChat(PlayerControl sender, string text)
    {
        try
        {
            if (!active || sender == null || sender.Data == null || string.IsNullOrWhiteSpace(text) || chat.Count >= MaxChat) return;
            if (!GameStates.IsMeeting) return;
            text = text.Trim('\n', '\r', ' ');
            if (text.Length == 0 || text.StartsWith('/') || WebLink.IsSecret(text)) return;
            text = text.RemoveHtmlTags();
            if (text.Length > 120) text = text[..120];
            chat.Add(new() { ["t"] = T, ["p"] = (int)sender.PlayerId, ["m"] = text, ["d"] = sender.Data.IsDead });
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
    }

    /// <summary>試合の終わりに、送る中身 (gzip を base64 にした物) を作る。記録が無ければ null</summary>
    public static string Build(List<RoleStatsUpload.Entry> entries)
    {
        try
        {
            if (!active || frameCount == 0 || slots.Count == 0) return null;
            active = false;
            var winners = CustomWinnerHolder.WinnerIds;
            var players = new List<Dictionary<string, object>>();
            foreach (var s in slots)
            {
                var state = PlayerState.GetByPlayerId(s.Id);
                var role = state?.GetNowMainRole() ?? CustomRoles.NotAssigned;
                var key = role.ToString();
                var roleName = Translator.GetString(key, SupportedLangs.Japanese);
                if (string.IsNullOrWhiteSpace(roleName) || roleName.StartsWith('*')) roleName = Utils.GetRoleName(role);
                var color = s.Color >= 0 && s.Color < Palette.PlayerColors.Length ? (Color)Palette.PlayerColors[s.Color] : Color.white;
                players.Add(new()
                {
                    ["id"] = (int)s.Id,
                    ["name"] = s.Name,
                    ["color"] = "#" + ColorUtility.ToHtmlStringRGB(color),
                    ["role"] = roleName.RemoveHtmlTags(),
                    ["roleColor"] = "#" + ColorUtility.ToHtmlStringRGB(Utils.GetRoleColor(role)),
                    ["win"] = winners.Contains(s.Id),
                });
            }
            var data = new Dictionary<string, object>
            {
                ["v"] = 1,
                ["map"] = (int)GameMap.Base,
                ["mirrored"] = GameMap.IsMirrored,
                ["winner"] = CustomWinnerHolder.WinnerTeam.ToString(),
                ["length"] = T,
                ["players"] = players,
                ["frameCount"] = frameCount,
                ["frames"] = Convert.ToBase64String(frames.ToArray()),
                ["events"] = events,
                ["chat"] = chat,
            };
            var raw = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(data));
            using var ms = new MemoryStream();
            using (var gz = new GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, true)) gz.Write(raw, 0, raw.Length);
            Logger.Info($"リプレイ: {frameCount} こま・{events.Count} 件・チャット {chat.Count} 件 ({raw.Length / 1024} KB → {ms.Length / 1024} KB)", Tag);
            return Convert.ToBase64String(ms.ToArray());
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); return null; }
        finally
        {
            frames.SetLength(0);
            events.Clear();
            chat.Clear();
        }
    }

    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.FixedUpdate))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    class TickPatch
    {
        public static void Postfix()
        {
            try { Tick(); }
            catch (Exception ex) { active = false; Logger.Exception(ex, Tag); }
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.MurderPlayer))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    class KillPatch
    {
        public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
        {
            try { OnKill(__instance, target); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.StartMeeting))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    class MeetingPatch
    {
        public static void Prefix(PlayerControl __instance, [HarmonyArgument(0)] NetworkedPlayerInfo target)
        {
            try { OnMeeting(__instance, target); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }
}
