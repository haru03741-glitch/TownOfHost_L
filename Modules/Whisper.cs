// Based on the whisper (/w) of https://github.com/Gurge44/EndlessHostRoles and
// https://github.com/haru03741-glitch/More-Roles-Plus src/Commands/Whisper.cs (GPL-3.0)
using System.Linq;
using UnityEngine;

using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class Whisper
{
    public static OptionItem Enabled;
    public static OptionItem Announce;

    public static void SetupCustomOption()
    {
        Enabled = StringOptionItem.Create("Whisper", new string[] { "ColoredOff", "ColoredOn" }, 1, TabGroup.ModMainSettings, false)
            .SetColor(Color.cyan)
            .SetGameMode(CustomGameMode.All);
        Announce = StringOptionItem.Create("Whisper.Announce", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(Enabled)
            .SetGameMode(CustomGameMode.All);
    }

    private static string Title(string key, string name) => $"<color=#b48cff>{string.Format(GetString(key), name)}</color>";

    private static string NameOf(PlayerControl pc)
        => ChatPushOut.Escape(pc.GetPlainName() ?? "?");

    private static bool CanWhisper(PlayerControl from, PlayerControl to)
    {
        if (GameStates.IsLobby) return true;
        if (!GameStates.IsInGame) return false;
        bool fromAlive = from.IsAlive(), toAlive = to.IsAlive();
        if (!fromAlive && !toAlive) return true;
        return fromAlive && toAlive && GameStates.IsMeeting;
    }

    private static void Tell(PlayerControl to, string title, string text) => Utils.SendMessageAutoSplit(text, true, title, to.PlayerId);

    public static void Command(ChatCommandContext c)
    {
        var from = c.Player;
        if (from == null) return;
        string system = MessageStyle.DefaultTitle;
        if (!Enabled.GetBool())
        {
            Tell(from, system, GetString("Whisper.Disabled"));
            return;
        }
        if (c.Args.Length < 3)
        {
            Tell(from, system, $"{c.Args[0]} {GetString("CommandUsage.Whisper")}");
            return;
        }
        var arg = c.Args[1];
        var to = byte.TryParse(arg, out var id) ? Utils.GetPlayerById(id) : null;
        to ??= ChatCommands.FindPlayer(arg);
        if (to == null || to.Data == null || to.Data.Disconnected || to == from)
        {
            Tell(from, system, string.Format(GetString("Message.SelectRolesNoPlayer"), ChatPushOut.Escape(arg)));
            return;
        }
        if (!CanWhisper(from, to))
        {
            Tell(from, system, GetString("Whisper.NotNow"));
            return;
        }
        var text = ChatPushOut.Escape(string.Join(" ", c.Args.Skip(2)));
        Logger.Info($"耳打ち: {from.PlayerId} → {to.PlayerId}", "Whisper");
        using (Net.CensorSafe.PlayerWords())
        {
            Tell(to, Title("Whisper.From", NameOf(from)), text);
            Tell(from, Title("Whisper.To", NameOf(to)), text);
        }
        if (Announce.GetBool())
        {
            var announced = string.Format(GetString("Whisper.Announced"), NameOf(from), NameOf(to));
            ChatCommandTable.SendToSpeakerAudience(from, id => Utils.SendMessageAutoSplit(announced, true, sendTo: id));
        }
    }
}
