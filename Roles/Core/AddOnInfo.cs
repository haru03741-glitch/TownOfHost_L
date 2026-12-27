using System;
using AmongUs.GameOptions;

namespace TownOfHostL.Roles.Core;

public enum AddOnGroup
{
    None,
    Impostor,
    Crewmate,
    Neutral,
    Buff,
    Debuff,
    Ghost,
}

public sealed class AddOnInfo
{
    public readonly CustomRoles Role;
    public readonly AddOnGroup Group;
    public readonly string ColorCode;
    public readonly RoleFlags Flags;
    private readonly string markText;
    private string mark;
    public readonly Action SetupOptions;
    public readonly Action<byte> OnAdd;
    public readonly Action<PlayerControl, IGameOptions> ApplyGameOptions;
    public readonly AddOnWin Win;
    public readonly string ChatCommand;
    public readonly bool AssignAtRandom;
    public readonly CustomRoles StandsFor;
    public readonly Func<PlayerControl, PlayerControl, bool, string> GetSuffix;
    public readonly string PrefixKey;

    public AddOnInfo(
        CustomRoles role,
        AddOnGroup group,
        string colorCode,
        string markText = null,
        Action setupOptions = null,
        Action<byte> onAdd = null,
        Action<PlayerControl, IGameOptions> applyGameOptions = null,
        RoleFlags flags = RoleFlags.None,
        AddOnWin win = null,
        string chatCommand = null,
        bool assignAtRandom = false,
        CustomRoles standsFor = CustomRoles.NotAssigned,
        Func<PlayerControl, PlayerControl, bool, string> getSuffix = null,
        string prefixKey = null)
    {
        Role = role;
        Group = group;
        ColorCode = colorCode;
        this.markText = markText;
        SetupOptions = setupOptions;
        OnAdd = onAdd;
        ApplyGameOptions = applyGameOptions;
        Win = win;
        ChatCommand = chatCommand;
        AssignAtRandom = assignAtRandom;
        StandsFor = standsFor;
        GetSuffix = getSuffix;
        PrefixKey = prefixKey;
        Flags = flags | group switch
        {
            AddOnGroup.Buff => RoleFlags.BuffAddOn,
            AddOnGroup.Debuff => RoleFlags.DebuffAddOn,
            AddOnGroup.Impostor or AddOnGroup.Crewmate or AddOnGroup.Neutral or AddOnGroup.Ghost => RoleFlags.OtherAddOn,
            _ => RoleFlags.None,
        };
    }

    public string Mark => markText == null ? null : mark ??= Utils.ColorString(Utils.GetRoleColor(Role), markText);
}
