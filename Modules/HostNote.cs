// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Menu/ChatNotes.cs (GPL-3.0)
using System.Collections.Generic;
using HarmonyLib;

namespace TownOfHostL.Modules;

public static class HostNote
{
    private const int MaxPending = 40;
    private static readonly List<(string name, string text)> pending = new();

    public static void Reset() => pending.Clear();

    public static void Post(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        Enqueue((null, text));
    }

    public static void PostSystem(string title, string text)
    {
        if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(text)) return;
        Enqueue((title ?? "", string.IsNullOrEmpty(text) ? "\n\n" : text));
    }

    private static void Enqueue((string name, string text) note)
    {
        if (pending.Count == 0 && TryAdd(note)) return;
        if (pending.Count >= MaxPending) pending.RemoveAt(0);
        pending.Add(note);
    }

    private static bool Visible(out ChatController chat)
    {
        chat = HudManager.InstanceExists ? HudManager.Instance.Chat : null;
        return chat != null && chat.gameObject.activeInHierarchy && PlayerControl.LocalPlayer != null;
    }

    private static bool TryAdd((string name, string text) note)
    {
        if (!Visible(out var chat)) return false;
        Add(chat, note);
        return true;
    }

    private static void Add(ChatController chat, (string name, string text) note)
    {
        var me = PlayerControl.LocalPlayer;
        if (note.name == null)
        {
            chat.AddChat(me, note.text);
            return;
        }
        var data = me.Data;
        var oldName = data != null ? data.PlayerName : me.name;
        bool wasDead = data != null && data.IsDead;
        me.SetName(note.name);
        if (wasDead) data.IsDead = false;
        TownOfHostL.ChatUpdatePatch.AddingSystem = true;
        try { chat.AddChat(me, note.text); }
        finally
        {
            TownOfHostL.ChatUpdatePatch.AddingSystem = false;
            if (wasDead) data.IsDead = true;
            me.SetName(oldName);
        }
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
    static class GameJoinedPatch
    {
        public static void Postfix() => Reset();
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    static class HudUpdatePatch
    {
        public static void Postfix()
        {
            if (pending.Count == 0 || !Visible(out var chat)) return;
            var notes = pending.ToArray();
            pending.Clear();
            foreach (var note in notes)
            {
                try { Add(chat, note); }
                catch (System.Exception e) { Logger.Warn($"返事を出せませんでした: {e.Message}", "HostNote"); }
            }
        }
    }
}
