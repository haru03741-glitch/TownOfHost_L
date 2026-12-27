using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class GuestRename
{
    private const int MaxVisible = 10;
    private static readonly Dictionary<int, string> Names = new();

    private static readonly char[] Opens = { '(', '（', '[' };
    private static readonly char[] Closes = { ')', '）', ']' };

    private static readonly HashSet<string> Simple = new(StringComparer.OrdinalIgnoreCase) { "b", "i", "u", "s" };

    public static string FromBrackets(string s)
    {
        if (string.IsNullOrEmpty(s) || s.IndexOfAny(Opens) < 0) return s ?? "";
        var sb = new StringBuilder(s.Length + 8);
        for (int i = 0; i < s.Length; i++)
        {
            int kind = Array.IndexOf(Opens, s[i]);
            int end = kind >= 0 ? s.IndexOf(Closes[kind], i + 1) : -1;
            if (end < 0) { sb.Append(s[i]); continue; }
            string body = s.Substring(i + 1, end - i - 1).Trim();
            string tag = Convert(body, s, end + 1);
            if (tag == null) { sb.Append(s[i]); continue; }
            sb.Append(tag);
            i = end;
        }
        return sb.ToString();
    }

    private static string Convert(string body, string rest, int from)
    {
        if (body.Length == 0) return null;
        bool close = body[0] == '/';
        string b = close ? body[1..].Trim() : body;
        if (Simple.Contains(b))
        {
            string l = b.ToLowerInvariant();
            if (close) return $"</{l}>";
            return rest.IndexOf("/" + l, from, StringComparison.OrdinalIgnoreCase) >= 0 ? $"<{l}>" : null;
        }
        if (close && (b.Length == 0 || b.Equals("color", StringComparison.OrdinalIgnoreCase) || IsColor(b))) return "</color>";
        if (!close && IsColor(b)) return $"<color={(IsBareHex(b) ? "#" + b : b)}>";
        return null;
    }

    private static bool IsBareHex(string v) => v.Length == 6 && v.All(Uri.IsHexDigit);

    private static bool IsColor(string v)
    {
        if (IsBareHex(v)) return true;
        if (v.Length < 2) return false;
        if (v[0] == '#') return v.Skip(1).All(Uri.IsHexDigit) && v.Length is 4 or 5 or 7 or 9;
        return RichText.Name($"<color={v}>x</color>") != "x";
    }

    public static string HostName(ChatCommandContext c) => FromBrackets(string.Join(" ", c.Args.Skip(1)).Trim());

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
        Logger.Info($"プレイヤーの名前を変えました: {pc.PlayerId} → \"{name}\"", nameof(GuestRename));
        pc.RpcSetName(name);
        Reply(string.Format(GetString("Rename.Done"), name), to);
    }

    private static void Reply(string text, byte to) => Utils.SendMessage(text, to);

    public static void Restore(PlayerControl pc, ref string name)
    {
        if (pc != null && Names.TryGetValue(pc.OwnerId, out var saved)) name = saved;
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
    class ForgetOnJoinPatch
    {
        public static void Postfix()
        {
            if (RoomChange.IsNew) Names.Clear();
        }
    }
}
