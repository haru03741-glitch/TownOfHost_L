using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using InnerNet;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// モデレーターとミニモデレーターの名簿。ホストが選んだ人は、ホストと同じ一部のコマンド (ChatCommand.ForModerator) をチャットから使える。
/// どのコマンドを使えるかは、モデレーターとミニモデレーターで別々にホストが設定で決める (ChatCommandTable.SetupCustomOption)。
/// 名簿は TOHL_DATA/Moderators.txt に「フレンドコードか PUID,名前」を 1 行ずつ持つ。ミニモデレーターは行の頭に mini: を付ける。どちらで書いても、入室した人のどちらかに合えば当てる。
/// </summary>
/// <remarks>モデレーターに一部のコマンドを渡す仕組みは EndlessHostRoles (Modules/BanManager.cs Moderators.txt・Command.UsageLevels) と TownOfHost-Pko (satokazoku/TownOfHost-Pko@c14672aa Modules/Moderator.cs・TownOfHost-hamo rar006/TownOfHost-hamo@f7b00a9e 経由) を元にした。</remarks>
public static class Moderators
{
    const string ListPath = "./TOHL_DATA/Moderators.txt";

    /// <summary>None &lt; Mini &lt; Full の順に強い</summary>
    public enum Level { None, Mini, Full }

    const string MiniHead = "mini:";

    // 名簿の鍵 (フレンドコードか PUID) → 名前と強さ。読むのは初回と書き換えた時だけ
    static Dictionary<string, (string name, Level level)> list;

    static Dictionary<string, (string name, Level level)> List
    {
        get
        {
            if (list != null) return list;
            list = new(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(ListPath))
                    foreach (var raw in File.ReadAllLines(ListPath))
                    {
                        var line = raw.Trim();
                        if (line.Length == 0 || line.StartsWith('#')) continue;
                        var level = line.StartsWith(MiniHead, StringComparison.OrdinalIgnoreCase) ? Level.Mini : Level.Full;
                        if (level == Level.Mini) line = line[MiniHead.Length..];
                        var comma = line.IndexOf(',');
                        var key = (comma < 0 ? line : line[..comma]).Trim();
                        if (key.Length > 0) list[key] = (comma < 0 ? "" : line[(comma + 1)..].Trim(), level);
                    }
            }
            catch (Exception ex) { Logger.Exception(ex, nameof(Moderators)); }
            return list;
        }
    }

    static void Save()
    {
        try
        {
            Directory.CreateDirectory("TOHL_DATA");
            File.WriteAllLines(ListPath, List.Select(kv => $"{(kv.Value.level == Level.Mini ? MiniHead : "")}{kv.Key},{kv.Value.name}"));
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

    /// <summary>モデレーターかミニモデレーターか</summary>
    public static bool Is(PlayerControl pc) => LevelOf(pc) != Level.None;

    /// <summary>by が target を追い出したり黙らせたりできないか (自分と、自分と同じか上の人は止められる。ホストは誰にでも使える)</summary>
    public static bool Guards(PlayerControl target, PlayerControl by)
        => by != null && !by.AmOwner && (target == by || LevelOf(target) >= LevelOf(by) && Is(target));

    /// <summary>名簿の強さを決める (None = 外す)</summary>
    public static void Set(PlayerControl pc, Level level)
    {
        var client = pc?.GetClient();
        var keys = Keys(client).ToArray();
        if (keys.Length == 0) return;
        var before = LevelOf(client);
        foreach (var k in keys) List.Remove(k);
        // フレンドコードがあればそれで、無ければ PUID で持つ
        if (level != Level.None) List[keys[0]] = (Modules.DevTag.Strip(client.PlayerName) ?? "", level);
        Save();
        var name = pc.GetPlainName() ?? client.PlayerName;
        Utils.SendMessageAutoSplit(string.Format(GetString(level switch
        {
            Level.Full => "Moderator.Added",
            Level.Mini => "Moderator.MiniAdded",
            _ => before == Level.Mini ? "Moderator.MiniRemoved" : "Moderator.Removed",
        }), name), true);
    }

    /// <summary>操作盤のボタン: 無し → ミニ → モデレーター → 無し</summary>
    public static void Cycle(PlayerControl pc) => Set(pc, LevelOf(pc) switch { Level.None => Level.Mini, Level.Mini => Level.Full, _ => Level.None });

    /// <summary>/mod &lt;ID&gt;: モデレーターにする / 外す。ID が無ければ今いる人を出す</summary>
    public static void Command(ChatCommandContext c) => Command(c, Level.Full);
    /// <summary>/minimod &lt;ID&gt;: ミニモデレーターにする / 外す</summary>
    public static void MiniCommand(ChatCommandContext c) => Command(c, Level.Mini);

    static void Command(ChatCommandContext c, Level level)
    {
        if (c.Args.Length > 1 && byte.TryParse(c.Args[1], out var id) && Utils.GetPlayerById(id) is { } target && !target.AmOwner)
        {
            Set(target, LevelOf(target) == level ? Level.None : level);
            return;
        }
        var now = Main.AllPlayerControls.Where(Is).Select(pc => (LevelOf(pc) == Level.Full ? "★" : "☆") + pc.GetPlainName()).ToArray();
        HostNote.Post(
            GetString("Moderator.Usage") + "\n" + (now.Length > 0 ? string.Join(", ", now) : GetString("Moderator.None")));
    }
}
