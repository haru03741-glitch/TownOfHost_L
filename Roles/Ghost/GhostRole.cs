using System;
using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using UnityEngine;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.Ghost;

/// <remarks>TownOfHost-hamo (rar006/TownOfHost-hamo Roles/Ghost) から移した</remarks>
public abstract class GhostRole
{
    public readonly CustomRoles Role;
    public readonly AddOnInfo Info;
    private readonly CustomRoleTypes team;
    private readonly float defaultCooldown;
    private readonly bool canBeMadmate;
    private OptionItem optionCooldown, optionMadmate;

    public virtual RoleTypes Body => RoleTypes.GuardianAngel;
    protected virtual bool HasCooldown => true;
    protected virtual IntegerValueRule CountRule => null;

    protected GhostRole(CustomRoles role, string color, CustomRoleTypes team, bool canBeMadmate, float cooldown = 25f, RoleFlags flags = RoleFlags.None)
    {
        Role = role;
        this.team = team;
        this.canBeMadmate = canBeMadmate;
        defaultCooldown = cooldown;
        Info = new AddOnInfo(role, AddOnGroup.Ghost, color,
            setupOptions: SetupOptions,
            applyGameOptions: (pc, _) => { if (!pc.IsAlive()) ApplyCooldown(pc); },
            flags: flags | RoleFlags.FirstWriteAddOn);
    }

    protected virtual void ApplyCooldown(PlayerControl pc) => AURoleOptions.GuardianAngelCooldown = Mathf.Max(0.1f, Cooldown(pc));

    protected virtual float Cooldown(PlayerControl pc) => optionCooldown?.GetFloat() ?? 25f;

    private void SetupOptions()
    {
        SetupRoleOptions(TabGroup.GhostRoles, Role, CountRule);
        if (HasCooldown)
            optionCooldown = FloatOptionItem.Create("Cooldown", new(0f, 180f, 0.5f), defaultCooldown, TabGroup.GhostRoles, false)
                .SetParent(Parent).SetValueFormat(OptionFormat.Seconds);
        SetupOwnOptions();
        if (canBeMadmate) optionMadmate = Bool("AssgingMadmate", false);
    }

    protected virtual void SetupOwnOptions() { }

    protected OptionItem Parent => CustomRoleSpawnChances[Role];
    protected OptionItem Bool(string name, bool def) => BooleanOptionItem.Create(name, def, TabGroup.GhostRoles, false).SetParent(Parent);
    protected OptionItem Int(string name, int min, int max, int def)
        => IntegerOptionItem.Create(name, new(min, max, 1), def, TabGroup.GhostRoles, false).SetParent(Parent);
    protected OptionItem Float(string name, FloatValueRule rule, float def, OptionFormat format)
        => FloatOptionItem.Create(name, rule, def, TabGroup.GhostRoles, false).SetParent(Parent).SetValueFormat(format);

    public virtual bool Suits(PlayerControl pc)
        => pc.Is(team) || (optionMadmate?.GetBool() == true && pc.Is(CustomRoleTypes.Madmate));

    public virtual void Init() { }
    public virtual void OnMeetingStart() { }
    public virtual void OnLost(byte playerId) { }

    public virtual void Use(PlayerControl ghost, PlayerControl target) { }

    protected bool Has(PlayerControl pc) => pc != null && pc.Is(Role);

    protected void ShowCount(Func<byte, (int left, int max)> count)
        => CustomRoleManager.MarkOthers.Add((seer, seen, _) => // 役職が外れても残す: 幽霊役職は試合の間ずっと見張る (次の試合の始めにまとめて消える)
        {
            if ((seen != null && seen.PlayerId != seer.PlayerId) || !Has(seer)) return "";
            var (left, max) = count(seer.PlayerId);
            return Utils.ColorString(Utils.GetRoleColor(Role), $" ({left}/{max})");
        });
}
