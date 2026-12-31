using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TownOfHostL.SettingsUI;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class PresetCommand
{
    public static void Command(ChatCommandContext c)
    {
        var word = string.Concat(c.Args.Skip(1)).Normalize(NormalizationForm.FormKC).Trim();
        if (word.Length == 0) { Reply(c.Player, List()); return; }
        if (Find(word) is not { } name) { Reply(c.Player, string.Format(GetString("Preset.NotFound"), word.RemoveHtmlTags()) + "\n" + List()); return; }
        Use(name, c.Player);
    }

    private static string List()
    {
        var names = PresetStore.Names();
        if (names.Count == 0) return GetString("PresetPage.NoSaved");
        var sb = new StringBuilder(GetString("Preset.ListTitle"));
        for (int i = 0; i < names.Count; i++)
        {
            sb.Append($"\n{i + 1}: {names[i]}");
            if (PresetStore.Matches(names[i])) sb.Append($" <color=#ffd84d>{GetString("PresetPage.Current")}</color>");
            else if (PackNeeds.MissingOf(names[i]) is { Length: > 0 } packs) sb.Append($" <color=#ffa05a>{string.Format(GetString("Preset.NeedsPack"), packs)}</color>");
            sb.Append(DescLine(names[i]));
        }
        return sb.Append('\n').Append(GetString("Preset.HowTo")).ToString();
    }

    public static string ShortDesc(string name)
    {
        var text = PresetStore.Description(name).RemoveHtmlTags().Replace('\n', ' ').Trim();
        return text.Length > MaxDesc ? text[..MaxDesc] + "…" : text;
    }
    private const int MaxDesc = 60;

    public static string DescLine(string name) => ShortDesc(name) is { Length: > 0 } text ? $"\n<size=75%>   {text}</size>" : "";

    public static string Find(string word)
    {
        var names = PresetStore.Names();
        if (names.FirstOrDefault(n => n.Equals(word, StringComparison.OrdinalIgnoreCase)) is { } same) return same;
        if (int.TryParse(word, out int at)) return at >= 1 && at <= names.Count ? names[at - 1] : null;
        var head = names.Where(n => n.StartsWith(word, StringComparison.OrdinalIgnoreCase)).ToList();
        return head.Count == 1 ? head[0] : null;
    }

    public static void Use(string name, PlayerControl by)
    {
        // 開始の秒読みの間は部屋の設定を差し替えない。秒読みが止まったら読み込む
        if (GameStates.IsLobby && GameStates.IsCountDown)
        {
            _ = new LateTask(() => { if (GameStates.IsLobby) Use(name, by); }, 1f, "PresetCommand.Use", true);
            return;
        }
        if (!SettingsPages.HostCanEdit()) { Reply(by, GetString("PresetPage.OnlyHost")); return; }
        bool other = by != null && !by.AmOwner;
        if (other) HostNote.Post(string.Format(GetString("Preset.ByModerator"), by.GetPlainName(), name));
        if (PackNeeds.MissingOf(name) is { Length: > 0 } packs)
        {
            var asked = PresetStore.LoadAsking(name, text => Reply(by, text), other);
            Reply(by, other ? string.Format(GetString("Preset.AskedHost"), name, packs) : asked);
            return;
        }
        Reply(by, PresetStore.Load(name));
        SettingsPages.RefreshAllSafe();
    }

    private static void Reply(PlayerControl by, string text)
    {
        if (by == null || by.AmOwner) HostNote.Post(text);
        else Utils.SendMessageAutoSplit(text, true, sendTo: by.PlayerId);
    }
}
