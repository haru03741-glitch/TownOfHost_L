using System;
using System.Collections.Generic;
using HarmonyLib;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Roles;

public static class PlayerCountComposition
{
    public const int MinPlayers = 3;
    public const int MaxPlayers = 15;

    public static OptionItem Enabled;
    public static OptionItem EditPlayers;
    static readonly Dictionary<(int n, CustomRoleTypes type), (OptionItem min, OptionItem max)> table = new();

    public static bool IsOn => Enabled != null && Enabled.GetBool() && Options.CurrentGameMode == CustomGameMode.Standard && !TownOfHostL.Core.Modes.ModeCatalog.IsCatchCat;

    static readonly CustomRoleTypes[] Types = { CustomRoleTypes.Impostor, CustomRoleTypes.Madmate, CustomRoleTypes.Crewmate, CustomRoleTypes.Neutral };

    static (int min, int max) Default(int n, CustomRoleTypes type)
    {
        int v;
        switch (type)
        {
            case CustomRoleTypes.Impostor: v = n <= 6 ? 1 : n <= 10 ? 2 : 3; return (v, v);
            case CustomRoleTypes.Madmate: v = n >= 13 ? 2 : n >= 8 ? 1 : 0; return (v, v);
            case CustomRoleTypes.Neutral: v = n >= 11 ? 2 : n >= 6 ? 1 : 0; return (v, v);
            default: return (0, n - 1);
        }
    }

    public static void SetupOptionItem()
    {
        table.Clear();
        Enabled = BooleanOptionItem.Create("PlayerCountComposition", false, TabGroup.ModMainSettings, false)
            .SetColor(Palette.LightBlue);
        EditPlayers = IntegerOptionItem.Create("PlayerCountComposition.Edit", new(MinPlayers, MaxPlayers, 1), MinPlayers, TabGroup.ModMainSettings, false)
            .SetParent(Enabled)
            .SetValueFormat(OptionFormat.Players);
        for (int n = MinPlayers; n <= MaxPlayers; n++)
        {
            var count = n;
            foreach (var type in Types)
            {
                var rep = new Dictionary<string, string>
                {
                    { "%n%", n.ToString() },
                    { "%roleType%", Translator.GetString($"CustomRoleTypes.{type}") },
                };
                var max = type == CustomRoleTypes.Impostor ? Math.Max(1, n - 1) : n;
                var (dmin, dmax) = Default(n, type);
                OptionItem Make(string kind, int def)
                {
                    var o = IntegerOptionItem.Create($"PlayerCountComposition.{kind}", new(0, max, 1), Math.Min(def, max), TabGroup.ModMainSettings, false)
                        .SetParent(Enabled)
                        .SetKeyName($"PlayerCountComposition.{n}.{type}.{kind}")
                        .SetValueFormat(OptionFormat.Players)
                        .SetEnabled(() => EditPlayers.GetInt() == count);
                    o.ReplacementDictionary = new(rep);
                    return o;
                }
                var minOpt = Make("Min", dmin);
                var maxOpt = Make("Max", dmax);
                table[(n, type)] = (minOpt, maxOpt);
            }
        }
    }

    public static int CountedPlayers
    {
        get
        {
            if (!GameData.Instance) return 0;
            int n = GameData.Instance.PlayerCount;
            if (Options.EnableGM.GetBool() && n > 0) n--;
            return n;
        }
    }

    internal static (OptionItem min, OptionItem max)? OptionsOf(int players, CustomRoleTypes type) =>
        table.TryGetValue((players, type), out var o) ? o : null;

    public static (int min, int max) Get(int players, CustomRoleTypes type)
    {
        var n = Mathf.Clamp(players, MinPlayers, MaxPlayers);
        if (!table.TryGetValue((n, type), out var o)) return (0, 0);
        var min = o.min.GetInt();
        return (min, Math.Max(min, o.max.GetInt()));
    }

    public static void FollowPlayerCount()
    {
        PlayerCountTasks.FollowPlayerCount();
        if (EditPlayers == null || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameData.Instance) return;
        var n = Mathf.Clamp(CountedPlayers, MinPlayers, MaxPlayers);
        if (EditPlayers.GetInt() == n) return;
        EditPlayers.SetValue(n - MinPlayers);
    }

    static float nextFollowAt;
    static int lastCount = -1;
    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class FollowInLobbyPatch
    {
        public static void Postfix()
        {
            float now = Time.unscaledTime;
            if (now < nextFollowAt) return;
            nextFollowAt = now + 0.5f;
            if (!GameData.Instance) return;
            int count = CountedPlayers;
            if (count == lastCount) return;
            lastCount = count;
            FollowPlayerCount();
        }
    }

    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class LobbyStartPatch
    {
        public static void Postfix()
        {
            RoleAssignManager.ImpostorCountOverride = null;
            lastCount = -1;
        }
    }
}
