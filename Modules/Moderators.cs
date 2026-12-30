using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using InnerNet;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <remarks>モデレーターに一部のコマンドを渡す仕組みは EndlessHostRoles (Modules/BanManager.cs Moderators.txt・Command.UsageLevels) と TownOfHost-Pko (satokazoku/TownOfHost-Pko@c14672aa Modules/Moderator.cs・TownOfHost-hamo rar006/TownOfHost-hamo@f7b00a9e 経由) を元にした。</remarks>
public static class Moderators
{
    const string ListPath = "./TOHL_DATA/Moderators.txt";

    public enum Level { None, Mini, Full }

    const string MiniHead = "mini:";

    static Dictionary<string, (string name, Level level)> list;
    static readonly List<string> comments = new();
    static bool unreadable;

    static Dictionary<string, (string name, Level level)> List
    {
        get
        {
            if (list != null) return list;
            list = new(StringComparer.OrdinalIgnoreCase);
            comments.Clear();
            unreadable = false;
            try
            {
                if (File.Exists(ListPath))
                    foreach (var raw in File.ReadAllLines(ListPath))
                    {
                        var line = raw.Trim();
                        if (line.Length == 0) continue;
                        if (line.StartsWith('#')) { comments.Add(raw); continue; }
                        var level = line.StartsWith(MiniHead, StringComparison.OrdinalIgnoreCase) ? Level.Mini : Level.Full;
                        if (level == Level.Mini) line = line[MiniHead.Length..];
                        var comma = line.IndexOf(',');
                        var key = (comma < 0 ? line : line[..comma]).Trim();
                        if (key.Length > 0) list[key] = (comma < 0 ? "" : line[(comma + 1)..].Trim(), level);
                    }
            }
            catch (Exception ex) { unreadable = true; Logger.Exception(ex, nameof(Moderators)); }
            return list;
        }
    }

    static void Save()
    {
        try
        {
            var lines = List.Select(kv => $"{(kv.Value.level == Level.Mini ? MiniHead : "")}{kv.Key},{kv.Value.name}").ToList();
            // 読めなかった時に上書きすると、元の一覧が消える
            if (unreadable) { Logger.Warn("モデレーターの一覧を読めていないので、保存しません", nameof(Moderators)); return; }
            Directory.CreateDirectory("TOHL_DATA");
            File.WriteAllLines(ListPath, comments.Concat(lines));
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(Moderators)); }
    }

    static IEnumerable<string> Keys(ClientData client)
    {
        if (client == null) yield break;
        if (!string.IsNullOrWhiteSpace(client.FriendCode)) yield return client.FriendCode.Trim();
        if (!string.IsNullOrWhiteSpace(client.ProductUserId)) yield return client.ProductUserId.Trim();
    }

    public static Level LevelOf(ClientData client)
    {
        var level = Level.None;
        foreach (var key in Keys(client))
            if (List.TryGetValue(key, out var found) && found.level > level) level = found.level;
        return level;
    }

    public static Level LevelOf(PlayerControl pc) => pc == null || pc.AmOwner ? Level.None : LevelOf(pc.GetClient());

    public static bool Is(PlayerControl pc) => LevelOf(pc) != Level.None;

    public static bool Guards(PlayerControl target, PlayerControl by)
        => by != null && !by.AmOwner && (target == by || LevelOf(target) >= LevelOf(by) && Is(target));

    public static void Set(PlayerControl pc, Level level)
    {
        var client = pc?.GetClient();
        var keys = Keys(client).ToArray();
        if (keys.Length == 0) return;
        var before = LevelOf(client);
        foreach (var k in keys) List.Remove(k);
        if (level != Level.None) List[keys[0]] = (Modules.DevTag.Strip(client.PlayerName) ?? "", level);
        Save();
        Net.RemoteSettings.CheckSoon();
        var name = pc.GetPlainName() ?? client.PlayerName;
        Utils.SendMessageAutoSplit(string.Format(GetString(level switch
        {
            Level.Full => "Moderator.Added",
            Level.Mini => "Moderator.MiniAdded",
            _ => before == Level.Mini ? "Moderator.MiniRemoved" : "Moderator.Removed",
        }), name), true);
    }

    public static void Cycle(PlayerControl pc) => Set(pc, LevelOf(pc) switch { Level.None => Level.Mini, Level.Mini => Level.Full, _ => Level.None });

    public static void Command(ChatCommandContext c) => Command(c, Level.Full);
    public static void MiniCommand(ChatCommandContext c) => Command(c, Level.Mini);

    static void Command(ChatCommandContext c, Level level)
    {
        if (c.Args.Length > 1 && byte.TryParse(c.Args[1], out var id) && Utils.GetPlayerById(id) is { } target && !target.AmOwner)
        {
            if (c.Player != null && !c.Player.AmOwner && (LevelOf(c.Player) != Level.Full || target == c.Player || LevelOf(target) == Level.Full))
            {
                HostNote.Post(GetString("Message.CommandRestricted"));
                return;
            }
            Set(target, LevelOf(target) == level ? Level.None : level);
            return;
        }
        var now = Main.AllPlayerControls.Where(Is).Select(pc => (LevelOf(pc) == Level.Full ? "★" : "☆") + pc.GetPlainName()).ToArray();
        HostNote.Post(
            GetString("Moderator.Usage") + "\n" + (now.Length > 0 ? string.Join(", ", now) : GetString("Moderator.None")));
    }
}
