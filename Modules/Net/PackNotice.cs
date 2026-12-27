using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Hazel;
using TownOfHostL.Core.Modes;
using TownOfHostL.SettingsUI;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules.Net;

public static class PackNotice
{
    private const string Tag = nameof(PackNotice);
    private const byte Needs = 0, Resend = 1;
    private const int MaxText = 700;
    private const float ListWait = 8f;

    private static readonly Dictionary<int, string> told = new();
    private static readonly HashSet<int> asked = new();
    private static float nextHost;
    private static int round;

    public static void PresetChanged() => round++;

    public static void Forget(int clientId) { told.Remove(clientId); asked.Remove(clientId); }

    private static void HostTick()
    {
        if (Time.realtimeSinceStartup < nextHost) return;
        nextHost = Time.realtimeSinceStartup + 1f;
        if (!ModClientSync.HasPeers) { told.Clear(); asked.Clear(); return; }
        foreach (var id in asked) if (ModClientSync.IsPeer(id)) ModClientSync.ResendOptions(id);
        asked.Clear();
        if (!GameStates.IsLobby) return;
        string used = null, all = null;
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            if (!pc || pc.AmOwner || !ModClientSync.IsPeer(pc.OwnerId)) continue;
            var text = round + ":" + (RemoteSettings.May(pc) ? all ??= PackNeeds.ForGuests(true) : used ??= PackNeeds.ForGuests(false));
            if (text.Length > MaxText || told.TryGetValue(pc.OwnerId, out var last) && last == text) continue;
            told[pc.OwnerId] = text;
            Send(Needs, pc.OwnerId, text);
        }
    }

    private static void Send(byte kind, int to, string text)
    {
        var w = AmongUsClient.Instance.StartRpcImmediately(PlayerControl.LocalPlayer.NetId, (byte)CustomRPC.PackNotice, SendOption.Reliable, to);
        w.Write(kind);
        if (kind == Needs) w.Write(text);
        AmongUsClient.Instance.FinishRpcImmediately(w);
    }

    internal static void Receive(PlayerControl from, MessageReader reader)
    {
        try
        {
            var client = AmongUsClient.Instance;
            if (!client || !from) return;
            byte kind = reader.ReadByte();
            if (client.AmHost)
            {
                if (kind == Resend && ModClientSync.IsPeer(from.OwnerId)) asked.Add(from.OwnerId);
                return;
            }
            if (kind != Needs || from.OwnerId != client.HostId || !ModClientSync.IsLinked) return;
            var text = reader.ReadString();
            int at = text.IndexOf(':');
            var preset = at < 0 ? "" : text[..at];
            text = text[(at + 1)..];
            if (preset != era) shown = "";
            era = preset;
            if (text == needs && shown.Length > 0) return;
            needs = text;
            since = Time.realtimeSinceStartup;
            Logger.Info($"この部屋で使うパック: {needs}", Tag);
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
    }

    private static string needs = "", shown = "", era = "";
    private static float since, nextClient, resendAt = -1f;
    private static readonly Queue<string> queue = new();
    private static readonly List<string> done = new(), failed = new();
    private static string getting, reason;
    private static bool cut, mine, warning;
    private static int total;

    public static void Reset()
    {
        needs = "";
        resendAt = -1f;
        told.Clear();
        asked.Clear();
        CloseBox();
    }

    public static void AskResend() => resendAt = Time.realtimeSinceStartup + 0.5f;

    private static bool Working => getting != null || queue.Count > 0;

    private static void ClientTick()
    {
        if (mine) { AskBox.Tick(); UiFx.Tick(); if (!AskBox.IsOpen) mine = warning = false; }
        if (Time.realtimeSinceStartup < nextClient) return;
        nextClient = Time.realtimeSinceStartup + 0.25f;
        if (resendAt >= 0f && Time.realtimeSinceStartup >= resendAt && !PackShop.Busy)
        {
            resendAt = -1f;
            if (ModClientSync.IsLinked) Send(Resend, AmongUsClient.Instance.HostId, null);
        }
        if (!LobbyBehaviour.Instance || GameStates.IsInGame)
        {
            if (getting != null) cut = true;
            CloseBox();
            return;
        }
        if (Working) { Download(); return; }
        if (needs.Length == 0 || !ModClientSync.IsLinked) return;
        var missing = PackNeeds.MissingFrom(needs);
        if (missing.Count == 0)
        {
            shown = "";
            if (warning) CloseBox();
            return;
        }
        float waited = Time.realtimeSinceStartup - since;
        if (waited < 2f) return;
        if (missing.Any(id => !PackShop.IsOfficial(id) && PackShop.Find(id) == null)) { PackShop.Refresh(); if (waited < ListWait) return; }
        var key = $"{AmongUsClient.Instance.GameId} {string.Join(",", missing)}";
        if (key == shown || !(warning && mine) && AlreadyShown(missing) || !CanShow()) return;
        shown = key;
        Warn(missing);
        warning = mine;
    }

    private static bool AlreadyShown(List<string> missing)
    {
        var room = $"{AmongUsClient.Instance.GameId} ";
        if (!shown.StartsWith(room, StringComparison.Ordinal)) return false;
        var before = shown[room.Length..].Split(',');
        return missing.All(before.Contains);
    }

    private static bool CanShow()
        => HudManager.InstanceExists && !Minigame.Instance && (!AskBox.IsOpen || warning && mine)
           && HudManager.Instance.Chat && !HudManager.Instance.Chat.IsOpenOrOpening;

    private static string Lines(IEnumerable<string> ids) => string.Join("\n", ids.Select(id => "・" + PackShop.NameOf(id)));

    private static readonly Color Go = new(0.13f, 0.42f, 0.24f), Quiet = new(0.24f, 0.24f, 0.27f);

    private static void Warn(List<string> missing)
    {
        Logger.Info($"この部屋で使うパックが入っていません: {string.Join(",", missing)}", Tag);
        var can = missing.Where(PackNeeds.CanGetPack).ToList();
        if (can.Count == 0)
        {
            Box("Packs.NeedTitle", string.Format(GetString("PackNotice.NoWay"), Lines(missing)), null, (GetString("PackNotice.Ok"), Quiet, () => { }));
            return;
        }
        long size = can.Sum(id => (long)PackShop.SizeOf(id));
        var lines = Lines(missing) + (size >= 100_000 ? "\n" + string.Format(GetString("Packs.NeedSize"), $"{size / 1048576f:0.#}") : "");
        Box("Packs.NeedTitle", string.Format(GetString("PackNotice.Body"), lines), Later, (GetString("PackNotice.Get"), Go, () => Start(can)), (GetString("PackNotice.Later"), Quiet, Later));
    }

    private static void Box(string title, string body, Action onCancel, params (string text, Color color, Action click)[] buttons)
    {
        warning = false;
        mine = AskBox.OpenOnHud(GetString(title), body, onCancel, buttons);
        if (!mine) HostNote.Post(body + "\n" + GetString("PackNotice.Hint"));
    }

    private static void CloseBox()
    {
        if (!mine) return;
        mine = warning = false;
        AskBox.Close();
    }

    private static void Later() => HostNote.Post(GetString("PackNotice.Hint"));

    public static void Command(ChatCommandContext c)
    {
        c.CancelText = "";
        if (Working) { HostNote.Post(GetString("Packs.NeedBusy")); return; }
        var can = needs.Length == 0 || !ModClientSync.IsLinked ? new() : PackNeeds.MissingFrom(needs).Where(PackNeeds.CanGetPack).ToList();
        if (can.Count == 0) { HostNote.Post(GetString("PackNotice.Nothing")); return; }
        if (!LobbyBehaviour.Instance || GameStates.IsInGame) { HostNote.Post(GetString("Packs.InGame")); return; }
        CloseBox();
        Start(can);
    }

    private static void Start(List<string> ids)
    {
        done.Clear();
        failed.Clear();
        queue.Clear();
        reason = null;
        getting = null;
        cut = false;
        foreach (var id in ids) queue.Enqueue(id);
        total = ids.Count;
        HostNote.Post(string.Format(GetString("Packs.Getting"), string.Join(GetString("Packs.NeedJoin"), ids.Select(PackShop.NameOf))));
    }

    private static void Download()
    {
        if (PackShop.Busy) return;
        if (getting != null)
        {
            var id = getting;
            if (Packs.IsLoaded(id)) done.Add(id);
            else if (cut) { cut = false; PackShop.Install(id); return; }
            else { failed.Add(id); reason = PackShop.Status; }
            getting = null;
        }
        if (queue.Count > 0)
        {
            getting = queue.Dequeue();
            if (CanShow() || mine)
                Box("PackNotice.GettingTitle", string.Format(GetString("PackNotice.Getting"), PackShop.NameOf(getting), done.Count + failed.Count + 1, total), null, (GetString("PackNotice.Hide"), Quiet, () => { }));
            PackShop.Install(getting);
            return;
        }
        var text = (done.Count > 0 ? string.Format(GetString("PackNotice.Added"), Lines(done)) : "")
            + (failed.Count > 0 ? (done.Count > 0 ? "\n\n" : "") + string.Format(GetString("PackNotice.Failed"), Lines(failed), reason) : "");
        Logger.Info($"入れた: {string.Join(",", done)} 入れられない: {string.Join(",", failed)} {reason}", Tag);
        if (failed.Count > 0 && ModClientSync.IsLinked) shown = $"{AmongUsClient.Instance.GameId} {string.Join(",", PackNeeds.MissingFrom(needs))}";
        if (mine) Box(failed.Count > 0 ? "PackNotice.FailedTitle" : "PackNotice.AddedTitle", text, null, (GetString("PackNotice.Ok"), Quiet, () => { }));
        else HostNote.Post(text);
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate)), PatchBundle(PatchBundles.Core)]
    private static class DrivePatch
    {
        public static void Postfix()
        {
            var client = AmongUsClient.Instance;
            if (!client || !PlayerControl.LocalPlayer) return;
            try
            {
                if (client.AmHost) HostTick();
                else ClientTick();
            }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }
}
