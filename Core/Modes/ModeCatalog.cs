using System.Collections.Generic;
using UnityEngine;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Core.Modes;

public static class ModeCatalog
{
    public static readonly StandardMode Standard = new();
    public static readonly CatchCatMode CatchCat = new();
    public static readonly VanillaHideAndSeekMode Vanilla = new();
    public static readonly TaskBattleMode TaskBattle = new();
    public static readonly SuddenDeathMode SuddenDeath = new();
    public static readonly SnowMountainMode SnowMountain = new();

    public static GameMode Current
    {
        get
        {
            if (VanillaHideAndSeek.IsSuspended || VanillaHideAndSeek.IsClientMode && GameOptionsManager.Instance?.currentGameMode == AmongUs.GameOptions.GameModes.HideNSeek) return Vanilla;
            return Options.CurrentGameMode switch
            {
                CustomGameMode.CatchCat => CatchCat,
                CustomGameMode.TaskBattle => TaskBattle,
                CustomGameMode.SuddenDeath => SuddenDeath,
                CustomGameMode.SnowMountain => SnowMountain,
                _ => Standard,
            };
        }
    }

    /// 通常の試合か本編のかくれんぼ (TOHL の特別なモードではない)。
    public static bool IsPlain => Current is StandardMode or VanillaHideAndSeekMode;

    public static bool IsCatchCat => Current is CatchCatMode;

    public static bool IsShown(this OptionItem option)
    {
        if (option.IsHidden || !(option.EnabledCondition?.Invoke() ?? true)) return false;
        var mode = Current;
        return mode.ShowsOption(option) && mode.HasTopics(option.AllTopics);
    }
}

public sealed class StandardMode : GameMode
{
    public override CustomGameMode Id => CustomGameMode.Standard;
}

public sealed class CatchCatMode : GameMode
{
    public override CustomGameMode Id => CustomGameMode.CatchCat;

    public override bool UsesStandardRoles => false;
    public override bool AllowsDoorSabotage => false;
    public override bool AllowsSabotage => false;
    public override bool AllowsReport(PlayerControl reporter, NetworkedPlayerInfo target)
        => target == null || !TownOfHostL.CatchCat.Option.IgnoreReport.GetBool();
    public override bool KillsOnColorChange => true;

    public override void SelectRoles() => CatchCatRoleAssign.Assign();

    public override (string Key, Color Color)? Label => ("CatchCat", Color.gray);
}

public sealed class VanillaHideAndSeekMode : GameMode
{
    public override CustomGameMode Id => CustomGameMode.VanillaHideAndSeek;
    public override PatchBundles LiveBundles => PatchBundles.Core | PatchBundles.Settings | PatchBundles.Host | PatchBundles.VanillaHideAndSeek;
    public override bool UsesStandardRoles => false;
    public override bool HasMeetings => false;
    public override bool AllowsSabotage => false;
    public override bool AllowsDoorSabotage => false;
    public override bool ShowsOption(OptionItem option)
        => option.GameMode == Id || !option.NeedsRoles && (option.WorksInAnyMode || option.GameMode == CustomGameMode.All);
    public override bool TryRunCommand(PlayerControl player, string[] args) => VanillaHnsCommands.TryRun(player, args);
    public override (string Key, Color Color)? Label => ("VanillaHideAndSeekLabel", Color.cyan);
}
