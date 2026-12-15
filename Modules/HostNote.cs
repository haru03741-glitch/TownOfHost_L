// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Menu/ChatNotes.cs (GPL-3.0)
using System.Collections.Generic;
using HarmonyLib;

namespace TownOfHostL.Modules;

/// <summary>
/// 自分の画面だけに出す返事 (コマンドの結果など) をチャット欄に足す。
/// チャット欄が隠れている間 (部屋に着いた直後・試合の読み込み中・操作盤のボタンから呼んだ時など) に足すと
/// 本編の表示の処理が途中で止まるので、欄が出るまで溜めておく
/// </summary>
public static class HostNote
{
    // 役職の説明の札は 1 つで何通にもなるので、溜める数は多めに
    private const int MaxPending = 40;
    // name が null なら自分の名前のまま足す。null でなければシステムメッセージとして、名前を見出しに替えて足す
    private static readonly List<(string name, string text)> pending = new();

    /// <summary>部屋に入った時に呼ぶ (前の部屋で出せなかった返事を次の部屋で出さない)</summary>
    public static void Reset() => pending.Clear();

    public static void Post(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        Enqueue((null, text));
    }

    /// <summary>
    /// システムメッセージ (ホストが送る返事と同じ見た目) を自分の画面だけに足す。ホストでなくても出せる。
    /// title は送り主の名前の所に出す字 (本文を名前に入れる形なら本文そのもの)
    /// </summary>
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
        // ホストの返事を手元に出す時 (ChatUpdatePatch) と同じく、名前を見出しに替え、生きている扱いで左寄せに足して戻す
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

    // 部屋に入るたびに捨てる。部屋に入る処理の本体は通常モードの束にあり、本編のかくれんぼの間は外れるので、ここで別に受ける
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
    static class GameJoinedPatch
    {
        public static void Postfix() => Reset();
    }

    // 本編のかくれんぼの間 (通常モードの束を外す) にも返事を出すので、どのモードでも当てる
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    static class HudUpdatePatch
    {
        public static void Postfix()
        {
            if (pending.Count == 0 || !Visible(out var chat)) return;
            // 先に取り出して空にする (足す途中で例外が出ても、毎フレーム同じ物を足し直さない)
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
