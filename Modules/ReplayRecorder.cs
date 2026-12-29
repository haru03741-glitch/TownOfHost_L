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

public static class ReplayRecorder
{
    private const string Tag = "Replay";
    const float Interval = 0.25f;
    const int MaxFrames = 4 * 60 * 40;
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
    static readonly Dictionary<byte, string> lastRole = new();
    static readonly List<Dictionary<string, object>> rooms = new();
    static float startTime, nextFrame, nextRoleCheck;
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
        lastRole.Clear();
        rooms.Clear();
        startTime = Time.realtimeSinceStartup;
        nextFrame = 0;
        nextRoleCheck = 0;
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
        if (frameCount == 0) CaptureRooms();
        frameWriter.Write((uint)(now * 1000));
        foreach (var s in slots)
        {
            var pc = Utils.GetPlayerById(s.Id);
            Vector2 pos = pc != null ? pc.transform.position : Vector2.zero;
            byte flags = 0;
            if (pc == null || pc.Data == null || pc.Data.Disconnected) flags |= 4;
            else
            {
                if (pc.Data.IsDead || !pc.IsAlive()) flags |= 1;
                if (pc.inVent) flags |= 2;
            }
            frameWriter.Write((short)Mathf.Clamp(Mathf.RoundToInt(pos.x * 100), short.MinValue, short.MaxValue));
            frameWriter.Write((short)Mathf.Clamp(Mathf.RoundToInt(pos.y * 100), short.MinValue, short.MaxValue));
            frameWriter.Write(flags);
        }
        frameCount++;
        if (now >= nextRoleCheck) { nextRoleCheck = now + 1f; CheckRoles(); }
    }

    static string RoleLabel(CustomRoles role)
    {
        var name = Translator.GetString(role.Key(), SupportedLangs.Japanese);
        if (string.IsNullOrWhiteSpace(name) || name.StartsWith('*')) name = Utils.GetRoleName(role);
        return (name ?? "").RemoveHtmlTags();
    }
    static string Hex(CustomRoles role) => "#" + TownOfHostL.Platform.HtmlColor.ToRgb(Utils.GetRoleColor(role));
    static string SubMark(CustomRoles sub) => sub switch
    {
        CustomRoles.Lovers => "♥",
        _ => "",
    };

    static void CheckRoles()
    {
        foreach (var sl in slots)
        {
            var state = PlayerState.GetByPlayerId(sl.Id);
            if (state == null) continue;
            var role = state.GetNowMainRole();
            if (role == CustomRoles.NotAssigned) continue;
            var subs = (state.SubRoles ?? new List<CustomRoles>()).Distinct().ToList();
            var sig = role.Key() + "|" + string.Join(",", subs);
            if (lastRole.TryGetValue(sl.Id, out var prev) && prev == sig) continue;
            bool first = prev == null;
            lastRole[sl.Id] = sig;
            AddEvent(new()
            {
                ["k"] = first ? "role0" : "role",
                ["p"] = (int)sl.Id,
                ["role"] = RoleLabel(role),
                ["rc"] = Hex(role),
                ["subs"] = subs.Select(x => new Dictionary<string, object> { ["n"] = RoleLabel(x), ["c"] = Hex(x), ["m"] = SubMark(x) }).ToList(),
            });
        }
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
        var e = new Dictionary<string, object> { ["k"] = "kill", ["by"] = (int)killer.PlayerId, ["to"] = (int)target.PlayerId, ["x"] = Math.Round(pos.x, 2), ["y"] = Math.Round(pos.y, 2) };
        var room = RoomAt(pos);
        if (room != null) e["room"] = room;
        var why = DeathLabel(PlayerState.GetByPlayerId(target.PlayerId));
        if (why != null) e["why"] = why;
        AddEvent(e);
    }

    static string DeathLabel(PlayerState state)
    {
        try
        {
            if (state == null || !state.IsDead) return null;
            var key = state.DeathReason.ToString();
            var name = Translator.GetString("DeathReason." + key, SupportedLangs.Japanese);
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith('*')) name = key;
            return name.RemoveHtmlTags();
        }
        catch (Exception ex) { Logger.Warn($"死因を調べられませんでした: {ex.Message}", Tag); return null; }
    }

    static string RoomLabel(SystemTypes id, SupportedLangs? lang = SupportedLangs.Japanese)
    {
        var name = lang is { } l ? Translator.GetString(id.ToString(), l) : Translator.GetString(id.ToString());
        if (string.IsNullOrWhiteSpace(name) || name.StartsWith('*'))
        {
            try { name = DestroyableSingleton<TranslationController>.Instance.GetString(id); } catch { name = id.ToString(); }
        }
        return (name ?? "").RemoveHtmlTags();
    }

    internal static string RoomAt(Vector2 pos, SupportedLangs? lang = SupportedLangs.Japanese)
    {
        try
        {
            var all = ShipStatus.Instance?.AllRooms;
            if (all == null) return null;
            var room = pos.GetPlainShipRoom();
            if (room != null && room.RoomId != SystemTypes.Hallway) return RoomLabel(room.RoomId, lang);
            PlainShipRoom nearest = null;
            float best = float.MaxValue;
            foreach (var r in all)
            {
                if (r == null || r.RoomId == SystemTypes.Hallway) continue;
                Vector2 c = r.roomArea != null ? r.roomArea.bounds.center : r.transform.position;
                var d = Vector2.Distance(pos, c);
                if (d < best) { best = d; nearest = r; }
            }
            return nearest == null ? null : RoomLabel(nearest.RoomId, lang) + (lang == SupportedLangs.Japanese ? "付近" : Translator.GetString("NearRoom"));
        }
        catch (Exception ex) { Logger.Warn($"部屋を調べられませんでした: {ex.Message}", Tag); return null; }
    }

    static void CaptureRooms()
    {
        rooms.Clear();
        try
        {
            var all = ShipStatus.Instance?.AllRooms;
            if (all == null) return;
            var seen = new HashSet<SystemTypes>();
            foreach (var r in all)
            {
                if (r == null || r.roomArea == null || r.RoomId == SystemTypes.Hallway || !seen.Add(r.RoomId)) continue;
                var c = r.roomArea.bounds.center;
                rooms.Add(new() { ["n"] = RoomLabel(r.RoomId), ["x"] = Math.Round(c.x, 2), ["y"] = Math.Round(c.y, 2) });
            }
        }
        catch (Exception ex) { Logger.Warn($"部屋の一覧を控えられませんでした: {ex.Message}", Tag); }
    }

    static void OnMeeting(PlayerControl reporter, NetworkedPlayerInfo body)
    {
        if (!active || reporter == null) return;
        CheckRoles();
        var e = new Dictionary<string, object> { ["k"] = "meet", ["by"] = (int)reporter.PlayerId };
        if (body != null) e["body"] = (int)body.PlayerId;
        AddEvent(e);
    }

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
            chat.Add(new() { ["t"] = T, ["p"] = (int)sender.PlayerId, ["m"] = text, ["d"] = sender.Data.IsDead || !sender.IsAlive() });
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
    }

    public static string Build(List<RoleStatsUpload.Entry> entries)
    {
        try
        {
            if (!active || frameCount == 0 || slots.Count == 0) return null;
            try { CheckRoles(); } catch (Exception ex) { Logger.Exception(ex, Tag); }
            active = false;
            var winners = CustomWinnerHolder.WinnerIds;
            var players = new List<Dictionary<string, object>>();
            foreach (var s in slots)
            {
                var state = PlayerState.GetByPlayerId(s.Id);
                var role = state?.GetNowMainRole() ?? CustomRoles.NotAssigned;
                var roleName = RoleLabel(role);
                var subs = (state?.SubRoles ?? new List<CustomRoles>()).Distinct().ToList();
                var color = s.Color >= 0 && s.Color < Palette.PlayerColors.Length ? (Color)Palette.PlayerColors[s.Color] : Color.white;
                players.Add(new()
                {
                    ["id"] = (int)s.Id,
                    ["name"] = s.Name,
                    ["color"] = "#" + TownOfHostL.Platform.HtmlColor.ToRgb(color),
                    ["role"] = roleName.RemoveHtmlTags(),
                    ["roleColor"] = "#" + TownOfHostL.Platform.HtmlColor.ToRgb(Utils.GetRoleColor(role)),
                    ["subs"] = subs.Select(x => new Dictionary<string, object> { ["n"] = RoleLabel(x), ["c"] = Hex(x), ["m"] = SubMark(x) }).ToList(),
                    ["win"] = winners.Contains(s.Id),
                });
                var death = DeathLabel(state);
                if (death != null)
                {
                    players[^1]["death"] = death;
                    if (state.RealKiller.Item1 != DateTime.MinValue && state.RealKiller.Item2 != byte.MaxValue && state.RealKiller.Item2 != s.Id)
                        players[^1]["killer"] = (int)state.RealKiller.Item2;
                }
            }
            var data = new Dictionary<string, object>
            {
                ["v"] = 2,
                ["map"] = (int)GameMap.Base,
                ["mirrored"] = GameMap.IsMirrored,
                ["winner"] = CustomWinnerHolder.WinnerTeam.ToString(),
                ["length"] = T,
                ["players"] = players,
                ["frameCount"] = frameCount,
                ["frames"] = Convert.ToBase64String(frames.ToArray()),
                ["events"] = events,
                ["chat"] = chat,
                ["rooms"] = rooms,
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
