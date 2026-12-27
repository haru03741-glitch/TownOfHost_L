using System.Collections.Generic;
using UnityEngine;

namespace TownOfHostL.Core.Modes;

public abstract class GameMode
{
    public abstract CustomGameMode Id { get; }

    public virtual PatchBundles LiveBundles => PatchBundles.Core | PatchBundles.Settings | PatchBundles.Host | PatchBundles.Standard;

    public virtual bool UsesStandardRoles => true;

    public virtual bool AllowsDoorSabotage => true;
    public virtual bool AllowsSabotage => true;
    public virtual bool AllowsReport(PlayerControl reporter, NetworkedPlayerInfo target) => true;
    public virtual bool HasMeetings => true;
    public virtual bool KillsOnColorChange => false;

    public virtual bool ShowsOption(OptionItem option)
        => option.GameMode == CustomGameMode.All || option.GameMode == Id;

    public bool HasTopics(OptionTopic topics)
    {
        if (topics == OptionTopic.None) return true;
        if ((topics & OptionTopic.Meeting) != 0 && !HasMeetings) return false;
        if ((topics & OptionTopic.Sabotage) != 0 && !AllowsSabotage) return false;
        if ((topics & OptionTopic.DoorSabotage) != 0 && !AllowsDoorSabotage) return false;
        if ((topics & OptionTopic.AnySabotage) != 0 && !AllowsSabotage && !AllowsDoorSabotage) return false;
        return true;
    }

    public virtual void SelectRoles() { }

    public virtual List<PlayerControl> ResolveOutroWinners(List<PlayerControl> winners) => winners;

    public virtual bool TryRunCommand(PlayerControl player, string[] args) => false;

    public virtual (string Key, Color Color)? Label => null;
}
