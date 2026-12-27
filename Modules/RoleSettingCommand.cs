using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Core.Modes;
using TownOfHostL.Roles.Core;
using TownOfHostL.SettingsUI;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// /rs 役職 …: 役職の ON/OFF と細かい設定を、番号で見て変える (ロビーだけ。ホストと、使わせているモデレーター)。
/// ・/rs シェリフ → 設定の一覧 (番号つき)　・/rs シェリフ on / off / 50 → 出現率　・/rs シェリフ 3 25 → 3 番を 25 に
/// </summary>
public static class RoleSettingCommand
{
    public static void Command(ChatCommandContext c)
    {
        var by = c.Player;
        void Reply(string text)
        {
            if (by == null || by.AmOwner) HostNote.Post(text);
            else Utils.SendMessageAutoSplit(text, true, sendTo: by.PlayerId);
        }

        var words = SettingCommand.Words(c.Args.Skip(1).ToArray());
        if (words.Length == 0) { Reply(GetString("RoleSetting.Usage")); return; }

        // 「役職 番号 値」→「役職 値」→「役職」の順に読む (役職の名前に数字や空白が入っていてもよいように)
        if (words.Length >= 3 && int.TryParse(words[^2], out int number) && Find(words[..^2]) is [var one])
        {
            var rows = RowsOf(one);
            if (number < 1 || number > rows.Count) { Reply(string.Format(GetString("RoleSetting.NoNumber"), rows.Count)); return; }
            Set(rows[number - 1], words[^1]);
            return;
        }
        if (words.Length >= 2 && Find(words[..^1]) is [var role])
        {
            var spawn = Options.CustomRoleSpawnChances[role];
            var value = words[^1].TrimEnd('%', '％');
            if (SettingCommand.OnOff(SettingsSearch.Normalize(value)) is bool on && value is not ("0" or "1")) value = on ? (spawn.GetInt() > 0 ? spawn.GetInt().ToString() : "100") : "0";
            if (int.TryParse(value, out _)) { Set(spawn, value); return; }
        }
        var found = Find(words);
        if (found.Count == 0) Reply(GetString(ChatCommands.FindRoles(string.Join(" ", words)).Count > 0 ? "RoleSetting.OtherMode" : "Message.HelpRoleNone"));
        else if (found.Count > 1) Reply(string.Format(GetString("Message.RoleAmbiguous"), string.Join(" ", words), ChatCommands.RoleCandidates(found)));
        else Reply(List(found[0]));

        void Set(OptionItem option, string value)
        {
            if (!GameStates.IsLobby) { Reply(GetString("ChangeSetting.LobbyOnly")); return; }
            if (option.IsFixValue || !SettingCommand.TryParseValue(option, value, out var index))
            {
                Reply(string.Format(GetString("ChangeSetting.BadValue"), SettingCommand.Path(option), option.IsFixValue ? option.GetString() : SettingCommand.Choices(option)));
                return;
            }
            option.SetValue(index);
            var who = by == null || by.AmOwner ? "" : $" ({by.GetPlainName()})";
            Utils.SendMessageAutoSplit(string.Format(GetString("ChangeSetting.Done"), SettingCommand.Path(option), SettingCommand.Plain(option.GetString())) + who, true);
            Logger.Info($"{option.Key} = {option.GetString()}{who}", "RoleSetting");
        }
    }

    private static List<CustomRoles> Find(string[] words)
        => ChatCommands.FindRoles(string.Join(" ", words)).Where(r => Options.CustomRoleSpawnChances.TryGetValue(r, out var o) && o.IsShown()).ToList();

    // 出現率と、その下で今出ている設定 (画面に並ぶ順)
    private static List<OptionItem> RowsOf(CustomRoles role)
    {
        var rows = new List<OptionItem>();
        void Add(OptionItem option)
        {
            if (option is not TextOptionItem) rows.Add(option);
            foreach (var child in option.Children ?? new()) if (MenuOpt.IsEnabled(child)) Add(child);
        }
        Add(Options.CustomRoleSpawnChances[role]);
        return rows;
    }

    private static string List(CustomRoles role)
    {
        var root = Options.CustomRoleSpawnChances[role];
        var name = Utils.GetRoleName(role);
        var lines = RowsOf(role).Select((o, i) =>
        {
            int depth = 0;
            for (var p = o.Parent; p != null && p != root; p = p.Parent) depth++;
            var label = o == root ? GetString("RoleSetting.Chance") : SettingCommand.PlainName(o);
            return $"{new string('　', depth)}{i + 1}. {label} = <b>{SettingCommand.Plain(o.GetString())}</b>";
        });
        return $"<b>{Utils.ColorString(Utils.GetRoleColor(role), name)}</b>\n{string.Join("\n", lines)}\n<size=80%>{string.Format(GetString("RoleSetting.Tip"), name)}</size>";
    }
}
