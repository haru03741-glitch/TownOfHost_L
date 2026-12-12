using System;
using System.Linq;
using TownOfHostL.SettingsUI;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// プリセットの説明文。説明文はプリセットのファイル (TOHL_DATA/Presets/名前.txt) の「#desc=」の行に入れるので、書き出し・コードで渡しても付いていく
/// (古い版は # の行を読み飛ばす)。プリセットの頁の「説明文」の欄に書いて保存するか、/pdesc 名前 文 で付ける。
/// 設定「プリセットを読み込んだ時に説明文をチャットに出す」(PresetDescriptionOnChange) が ON なら、ロビーでプリセットを読み込んだ時に全員へ出す。
/// 続けて読み込んだ時は、最後の物だけを出す
/// </summary>
public static class PresetDescription
{
    const string Tag = "PresetDescription";
    public const int MaxLength = 300;
    static int announceSerial;

    static bool On => Options.PresetDescriptionOnChange?.GetBool() != false;

    /// <summary>プリセットを読み込んだ時 (PresetStore.Load)。ロビーのホストだけ、少し待ってから全員へ出す</summary>
    public static void OnLoaded(string name)
    {
        try
        {
            if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost || !GameStates.IsLobby || PlayerControl.LocalPlayer == null) return;
            if (!On || string.IsNullOrWhiteSpace(PresetStore.Description(name))) return;
            var serial = ++announceSerial;
            _ = new LateTask(() =>
            {
                if (serial != announceSerial || !GameStates.IsLobby || !On) return;
                Announce(name, byte.MaxValue);
            }, 1f, "PresetDescription");
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
    }

    static void Announce(string name, byte to)
    {
        var text = PresetStore.Description(name);
        if (string.IsNullOrWhiteSpace(text)) return;
        var title = $"<#7fdcff>📘 {string.Format(GetString("PresetDescription.Header"), name)}</color>";
        Utils.SendMessageAutoSplit($"<size=90%>{text}</size>", true, title, to);
        Logger.Info($"プリセット {name} の説明文を出した", Tag);
    }

    static string FindName(string word)
    {
        if (string.IsNullOrWhiteSpace(word)) return null;
        var names = PresetStore.Names();
        return names.FirstOrDefault(n => n == word)
            ?? names.FirstOrDefault(n => string.Equals(n, word, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// /pdesc 名前: その説明文を見る。/pdesc 名前 文: 説明文を付ける。/pdesc 名前 clear: 消す。/pdesc 名前 show: 全員に出す。
    /// 引数なしは、プリセットごとの説明文の一覧
    /// </summary>
    public static void Command(ChatCommandContext c)
    {
        void Reply(string text)
        {
            if (c.Player == null || c.Player.AmOwner) HostNote.Post(text);
            else Utils.SendMessageAutoSplit(text, true, sendTo: c.Player.PlayerId);
        }
        var names = PresetStore.Names();
        if (c.Args.Length < 2)
        {
            if (names.Count == 0) { Reply(GetString("PresetDescription.NoPresets")); return; }
            var sb = new System.Text.StringBuilder(GetString("PresetDescription.Usage")).Append('\n');
            foreach (var n in names)
            {
                var d = PresetStore.Description(n);
                sb.Append("\n<b>").Append(n).Append("</b>: ").Append(d == "" ? GetString("PresetDescription.Empty") : d.Replace("\n", " "));
            }
            Reply(sb.ToString());
            return;
        }
        var name = FindName(c.Arg(1));
        if (name == null) { Reply(string.Format(GetString("PresetDescription.NoPreset"), c.Arg(1))); return; }
        var rest = string.Join(" ", c.Args.Skip(2)).Trim();
        if (rest == "")
        {
            var cur = PresetStore.Description(name);
            Reply(cur == "" ? string.Format(GetString("PresetDescription.None"), name)
                : $"{string.Format(GetString("PresetDescription.Header"), name)}\n{cur}");
            return;
        }
        switch (rest.ToLowerInvariant())
        {
            case "clear" or "delete" or "消す" or "削除":
                Reply(PresetStore.SetDescription(name, "") ? string.Format(GetString("PresetDescription.Cleared"), name) : GetString("PresetDescription.Failed"));
                PresetPage.RefreshFromOutside();
                return;
            case "show" or "出す":
                if (PresetStore.Description(name) == "") { Reply(string.Format(GetString("PresetDescription.None"), name)); return; }
                Announce(name, byte.MaxValue);
                return;
        }
        // 「\n」と書いた所は改行にする
        var text = rest.Replace("\\n", "\n");
        if (text.Length > MaxLength) text = text[..MaxLength];
        if (!PresetStore.SetDescription(name, text)) { Reply(GetString("PresetDescription.Failed")); return; }
        PresetPage.RefreshFromOutside();
        Reply(string.Format(GetString("PresetDescription.Saved"), name) + "\n" + text);
    }
}
