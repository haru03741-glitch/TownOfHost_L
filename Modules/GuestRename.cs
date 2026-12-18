using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// /rn で名前を変える。本編の入力欄は &lt; &gt; を打てないので、[red]名前[/red] のような [ ] の書き方も受け付け、ホストがタグに直す。
/// 客の名前は許すタグ (<see cref="RichText"/>) だけに整え、見える字の長さと、他の人と同じ名前でないかを見てから、ホストが全員へ配る。
/// 試合の後にロビーへ戻ると客は本編の名前を送り直すので、部屋にいる間は覚えておき、その時に付け直す
/// </summary>
public static class GuestRename
{
    private const int MaxVisible = 10; // 本編の名前の入力欄と同じ長さ
    private static readonly Dictionary<int, string> Names = new(); // clientId → 変えた名前

    private static readonly HashSet<string> Simple = new(StringComparer.OrdinalIgnoreCase) { "b", "i", "u", "s" };

    /// <summary>[red] [#ff0000] [b] [/red] [/] などを &lt;…&gt; に直す。それ以外の [ ] はそのまま</summary>
    public static string FromBrackets(string s)
    {
        if (string.IsNullOrEmpty(s) || s.IndexOf('[') < 0) return s ?? "";
        var sb = new StringBuilder(s.Length + 8);
        for (int i = 0; i < s.Length; i++)
        {
            int end = s[i] == '[' ? s.IndexOf(']', i + 1) : -1;
            if (end < 0) { sb.Append(s[i]); continue; }
            string body = s.Substring(i + 1, end - i - 1).Trim();
            string tag = Convert(body);
            if (tag == null) { sb.Append(s[i]); continue; }
            sb.Append(tag);
            i = end;
        }
        return sb.ToString();
    }

    private static string Convert(string body)
    {
        if (body.Length == 0) return null;
        bool close = body[0] == '/';
        string b = close ? body[1..].Trim() : body;
        if (Simple.Contains(b)) return close ? $"</{b.ToLowerInvariant()}>" : $"<{b.ToLowerInvariant()}>";
        if (close && (b.Length == 0 || b.Equals("color", StringComparison.OrdinalIgnoreCase) || IsColor(b))) return "</color>";
        if (!close && IsColor(b)) return $"<color={b}>";
        return null;
    }

    // RichText が色として受ける値か (色の名前か #hex)。中身の確かめは RichText がもう一度する
    private static bool IsColor(string v)
    {
        if (v.Length < 2) return false;
        if (v[0] == '#') return v.Skip(1).All(Uri.IsHexDigit) && v.Length is 4 or 5 or 7 or 9;
        return RichText.Name($"<color={v}>x</color>") != "x";
    }

    /// <summary>ホストが自分に付ける名前。ホストの名前は今まで通りタグを絞らない ([ ] の書き方だけ直す)</summary>
    public static string HostName(ChatCommandContext c) => FromBrackets(string.Join(" ", c.Args.Skip(1)).Trim());

    /// <summary>客が /rn を送った時 (ホストの側)</summary>
    public static void Remote(ChatCommandContext c)
    {
        var pc = c.Player;
        if (pc == null || pc.Data == null) return;
        byte to = pc.PlayerId;
        if (!GameStates.IsLobby || AmongUsClient.Instance.IsGameStarted) { Reply(GetString("Rename.LobbyOnly"), to); return; }
        string name = RichText.Name(FromBrackets(string.Join(" ", c.Args.Skip(1))));
        string plain = RichText.Visible(name).Trim();
        if (plain.Length is < 1 or > MaxVisible || name.Length > RichText.MaxNameRaw)
        {
            Reply(string.Format(GetString("Rename.BadLength"), MaxVisible), to);
            return;
        }
        // 色だけ違う同じ字もなりすましになるので、見える字で比べる
        foreach (var other in Main.AllPlayerControls)
        {
            if (other == null || other == pc || other.Data == null) continue;
            var otherName = other.GetPlainName();
            if (otherName != null && string.Equals(RichText.Visible(otherName).Trim(), plain, StringComparison.OrdinalIgnoreCase))
            {
                Reply(GetString("Rename.Taken"), to);
                return;
            }
        }
        Names[pc.OwnerId] = name;
        Logger.Info($"客の名前を変えました: {pc.PlayerId} → \"{name}\"", nameof(GuestRename));
        // 開発者の目印や二つ名は DevTag.UpdateGuests がこの後に付け直す
        pc.RpcSetName(name);
        Reply(string.Format(GetString("Rename.Done"), name), to);
    }

    private static void Reply(string text, byte to) => Utils.SendMessage(text, to);

    /// <summary>客が名前を送り直した時 (ロビーへ戻った時など)、変えた名前があればそれにする</summary>
    public static void Restore(PlayerControl pc, ref string name)
    {
        if (pc != null && Names.TryGetValue(pc.OwnerId, out var saved)) name = saved;
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
    class ForgetOnJoinPatch
    {
        // 部屋を移ったら、前の部屋の名前は使わない (clientId は部屋ごとに振られる)
        public static void Postfix() => Names.Clear();
    }
}
