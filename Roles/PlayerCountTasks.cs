using System.Collections.Generic;
using UnityEngine;

namespace TownOfHostL.Roles;

public static class PlayerCountTasks
{
    public static OptionItem Enabled;
    public static OptionItem EditPlayers;
    static readonly Dictionary<int, (OptionItem common, OptionItem longTasks, OptionItem shortTasks)> table = new();

    public static bool IsOn => Enabled != null && Enabled.GetBool() && Options.CurrentGameMode == CustomGameMode.Standard;

    public static void SetupOptionItem()
    {
        table.Clear();
        Enabled = BooleanOptionItem.Create("PlayerCountTasks", false, TabGroup.ModMainSettings, false)
            .SetColor(Palette.LightBlue);
        EditPlayers = IntegerOptionItem.Create("PlayerCountTasks.Edit", new(PlayerCountComposition.MinPlayers, PlayerCountComposition.MaxPlayers, 1),
                PlayerCountComposition.MinPlayers, TabGroup.ModMainSettings, false)
            .SetParent(Enabled)
            .SetValueFormat(OptionFormat.Players);
        for (int n = PlayerCountComposition.MinPlayers; n <= PlayerCountComposition.MaxPlayers; n++)
        {
            var count = n;
            OptionItem Make(string kind, int max, int def)
            {
                var o = IntegerOptionItem.Create($"PlayerCountTasks.{kind}", new(0, max, 1), def, TabGroup.ModMainSettings, false).KeepRule()
                    .SetParent(Enabled)
                    .SetKeyName($"PlayerCountTasks.{count}.{kind}")
                    .SetValueFormat(OptionFormat.Pieces)
                    .SetEnabled(() => EditPlayers.GetInt() == count);
                o.ReplacementDictionary = new() { { "%n%", count.ToString() } };
                return o;
            }
            table[n] = (Make("Common", 4, 1), Make("Long", 15, 1), Make("Short", 23, 2));
        }
    }

    public static (int common, int longTasks, int shortTasks) Get(int players)
    {
        var n = Mathf.Clamp(players, PlayerCountComposition.MinPlayers, PlayerCountComposition.MaxPlayers);
        if (!table.TryGetValue(n, out var o)) return (Main.NormalOptions.NumCommonTasks, Main.NormalOptions.NumLongTasks, Main.NormalOptions.NumShortTasks);
        return (o.common.GetInt(), o.longTasks.GetInt(), o.shortTasks.GetInt());
    }

    public static void Apply()
    {
        if (!IsOn || Main.NormalOptions == null) return;
        var players = PlayerCountComposition.CountedPlayers;
        var (common, longTasks, shortTasks) = Get(players);
        if (common + longTasks + shortTasks <= 0) shortTasks = 1;
        Main.NormalOptions.NumCommonTasks = common;
        Main.NormalOptions.NumLongTasks = longTasks;
        Main.NormalOptions.NumShortTasks = shortTasks;
        Logger.Info($"人数ごとのタスク数 ({players} 人): 通常 {common}・ロング {longTasks}・ショート {shortTasks}", "PlayerCountTasks");
    }

    public static void FollowPlayerCount()
    {
        if (EditPlayers == null || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameData.Instance) return;
        var n = Mathf.Clamp(PlayerCountComposition.CountedPlayers, PlayerCountComposition.MinPlayers, PlayerCountComposition.MaxPlayers);
        if (EditPlayers.GetInt() == n) return;
        EditPlayers.SetValue(n - PlayerCountComposition.MinPlayers);
    }
}
