using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL;

public class ObjectOptionitem : TextOptionItem
{
    public bool IsHedderObject;
    public string ClickActionkey;
    public Func<string> ValueOverride;
    public ObjectOptionitem SetValueOverride(Func<string> value) { ValueOverride = value; return this; }

    public ObjectOptionitem(string name, bool isHeader, string clickAction, TabGroup tab)
        : base(name, 0, tab, false)
    {
        IsHedderObject = isHeader;
        ClickActionkey = clickAction;
    }
    public static ObjectOptionitem Create(string name, bool isHeader, string clickAction, TabGroup tab)
        => new(name, isHeader, clickAction, tab);
    public static ObjectOptionitem Create(SimpleRoleInfo roleInfo, Enum name, bool isHeader, string clickAction, OptionItem parent = null)
        => Create(roleInfo, name.ToString(), isHeader, clickAction, parent);
    public static ObjectOptionitem Create(SimpleRoleInfo roleInfo, string name, bool isHeader, string clickAction, OptionItem parent = null)
    {
        var opt = new ObjectOptionitem(name, isHeader, clickAction, roleInfo.Tab);
        opt.SetParent(parent ?? roleInfo.RoleOption);
        return opt;
    }
    public override bool GetBool() => ParentOn;
    public override string GetString() => ValueOverride != null ? ValueOverride() : base.GetString();
}

public partial class FilterOptionItem : StringOptionItem
{
    public List<CustomRoles> Sele;
    public Func<CustomRoles[]> NotAssin;
    public List<FilterOptionItem> Linked;
    public static void Link(params FilterOptionItem[] items)
    {
        var list = new List<FilterOptionItem>(items);
        foreach (var i in items) i.Linked = list;
    }
    public static void LinkCollapsed(string joiner, string hintKey, params FilterOptionItem[] items)
    {
        Link(items);
        foreach (var i in items)
        {
            i.LinkJoiner = joiner;
            i.PickHintKey = hintKey;
        }
        for (int i = 1; i < items.Length; i++) items[i].SetHidden(true);
    }
    public string LinkJoiner;
    public string PickHintKey;
    public string LinkedDisplay(int max = int.MaxValue)
    {
        if (Linked == null) return GetSingle();
        var parts = new List<string>();
        if (Linked.Count <= 2)
        {
            foreach (var o in Linked) parts.Add(o.GetSingle());
            return string.Join(LinkJoiner ?? " / ", parts);
        }
        bool ordered = LinkJoiner == " → ";
        if (ordered) parts.Add(Linked[0].GetSingle());
        for (int i = ordered ? 1 : 0; i < Linked.Count; i++)
            if (Linked[i].GetRole() != CustomRoles.NotAssigned) parts.Add(Linked[i].GetSingle());
        if (parts.Count == 0) return GetSingle();
        if (ordered && parts.Count == 1) parts.Add(Translator.GetString("Unsettled"));
        string more = "";
        if (parts.Count > max)
        {
            more = " " + string.Format(Translator.GetString("RolePick.More"), parts.Count - max);
            parts.RemoveRange(max, parts.Count - max);
        }
        if (ordered) return parts[0] + " → " + string.Join(", ", parts.GetRange(1, parts.Count - 1)) + more;
        return string.Join(LinkJoiner ?? " / ", parts) + more;
    }
    string GetSingle()
    {
        var role = GetRole();
        return role is CustomRoles.NotAssigned ? Translator.GetString("Unsettled") : Utils.GetRoleColorAndName(role);
    }
    public (bool impostor, bool madmate, bool crewmate, bool neutral, bool addon) roles;

    public FilterOptionItem(string name, int defaultValue, TabGroup tab, bool isSingleValue, bool imp = false, bool mad = false, bool crew = false, bool neu = false, bool addon = false, Func<CustomRoles[]> notassing = null)
        : base(name, defaultValue, tab, isSingleValue, SharedNames)
    {
        Sele = SharedRoles;
        NotAssin = notassing;
        roles = (imp, mad, crew, neu, addon);
    }
    static List<CustomRoles> sharedRoles;
    static string[] sharedNames;
    static int sharedVersion = -1;
    static List<CustomRoles> SharedRoles { get { Share(); return sharedRoles; } }
    static string[] SharedNames { get { Share(); return sharedNames; } }
    static void Share()
    {
        if (sharedVersion == RoleIds.Version) return;
        sharedVersion = RoleIds.Version;
        sharedRoles = BuildRoles();
        sharedNames = sharedRoles.Select(r => r.Key()).ToArray();
    }
    static List<CustomRoles> BuildRoles()
    {
        var list = new List<CustomRoles> { CustomRoles.NotAssigned };
        list.AddRange(RoleIds.All.Where(r => r.IsStandardMain() && r is not CustomRoles.GM));
        list.AddRange(RoleIds.All.Where(r => r.IsAttribute()));
        return list;
    }
    public static FilterOptionItem Create(SimpleRoleInfo roleInfo, Enum name, int defaultIndex, bool isSingleValue, OptionItem parent = null, bool imp = false, bool mad = false, bool crew = false, bool neu = false, bool addon = false, Func<CustomRoles[]> notassing = null)
        => Create(roleInfo, name.ToString(), defaultIndex, isSingleValue, parent, imp, mad, crew, neu, addon, notassing);
    public static FilterOptionItem Create(SimpleRoleInfo roleInfo, string name, int defaultIndex, bool isSingleValue, OptionItem parent = null, bool imp = false, bool mad = false, bool crew = false, bool neu = false, bool addon = false, Func<CustomRoles[]> notassing = null)
    {
        var opt = new FilterOptionItem(name, defaultIndex, roleInfo.Tab, isSingleValue, imp, mad, crew, neu, addon, notassing);
        opt.SetParent(parent ?? roleInfo.RoleOption);
        return opt;
    }

    public bool IsSelectable(CustomRoles role)
    {
        if (role is CustomRoles.NotAssigned) return true;
        if (!RoleSet.Has(role)) return false;
        if ((NotAssin?.Invoke() ?? Array.Empty<CustomRoles>()).Contains(role)) return false;
        if (role.AliasOf() != CustomRoles.NotAssigned) return false;
        if (role.IsVanilla() && RoleIds.TryParse("Normal" + role.Key(), out var normal) && CustomRoleManager.AllRolesInfo.ContainsKey(normal)) return false;
        if (role.IsAttribute()) return roles.addon;
        if (!CustomRoleManager.AllRolesInfo.ContainsKey(role)) return false;
        return role.GetCustomRoleTypes() switch
        {
            CustomRoleTypes.Impostor => roles.impostor,
            CustomRoleTypes.Madmate => roles.madmate,
            CustomRoleTypes.Neutral => roles.neutral,
            _ => roles.crewmate,
        };
    }
    public override string GetString()
    {
        if (LinkJoiner != null && Linked != null && Linked.Count > 0 && Linked[0] == this)
        {
            if (Linked.TrueForAll(o => o.GetRole() is CustomRoles.NotAssigned)) return Translator.GetString("Unsettled");
            return LinkedDisplay(3);
        }
        var role = GetRole();
        return role is CustomRoles.NotAssigned ? Translator.GetString("Unsettled") : Utils.GetRoleColorAndName(role);
    }

    public string NameAt(int index) => index >= 0 && index < Selections.Length ? Selections[index] : Selections[0];
    public string NameByHash(uint hash) => Array.Find(Selections, n => SettingsUI.SettingCode.NameHash(n) == hash);
    public int Restore(int index, string name)
        => System.Math.Max(0, Array.IndexOf(Selections, name ?? (index >= 0 && index < OrderV108.Length ? OrderV108[index] : "")));

    public CustomRoles GetRole()
    {
        var index = Rule.GetValueByIndex(CurrentValue);
        return index >= 0 && index < Sele.Count && RoleSet.Has(Sele[index]) ? Sele[index] : CustomRoles.NotAssigned;
    }
    public void SetRoleValue(CustomRoles role)
    {
        var index = Sele.IndexOf(role);
        base.SetValue(index < 0 || !IsSelectable(role) ? 0 : index);
    }
    public override void SetValue(int value, bool doSync = true)
    {
        var current = GetValue();
        var step = value >= current ? 1 : -1;
        if (value == 0 && current == Sele.Count - 1) step = 1;
        var count = Sele.Count;
        var next = ((value % count) + count) % count;
        for (int i = 0; i < count && !IsSelectable(Sele[next]); i++)
            next = ((next + step) % count + count) % count;
        base.SetValue(next, doSync);
    }
}

public static class RoleNameReplacement
{
    public static Dictionary<string, string> Of(CustomRoles role)
        => new() { { "%role%", Utils.ColorString(Utils.GetRoleColor(role), Utils.GetRoleName(role)) } };
}

public class SoloWinOption
{
    public static Dictionary<CustomRoles, SoloWinOption> AllData = new();
    public CustomRoles Role { get; private set; }
    public OptionItem OptionWin;
    public SoloWinOption(TabGroup tab, CustomRoles role, CustomRoles roleName = CustomRoles.NotAssigned, int defo = 0, OptionItem parent = null)
    {
        Role = role;
        var rolename = roleName == CustomRoles.NotAssigned ? role : roleName;
        OptionWin = IntegerOptionItem.Create("SoloWinOption", new(0, 50, 1), defo, tab, false)
            .SetParent(parent ?? CustomRoleSpawnChances[role]);
        if (rolename != role) OptionWin.SetKeyName($"SoloWin{rolename.Key()}");
        OptionWin.ReplacementDictionary = RoleNameReplacement.Of(rolename);
        AllData.TryAdd(rolename, this);
    }
    public static SoloWinOption Create(TabGroup tab, CustomRoles role, int defo) => new(tab, role, defo: defo);
    public static SoloWinOption Create(SimpleRoleInfo roleInfo, CustomRoles rolename = CustomRoles.NotAssigned, Func<bool> show = null, int defo = 0)
        => new(roleInfo.Tab, roleInfo.RoleName, rolename, defo);
}

public class OverrideKilldistance
{
    public static Dictionary<CustomRoles, OverrideKilldistance> AllData = new();
    public OptionItem Killdistance;
    public enum KillDistance { KDShort, KDMidium, KDLong, KDRoom }
    public OverrideKilldistance(TabGroup tab, CustomRoles role)
    {
        Killdistance = StringOptionItem.Create("Killdistance", EnumHelper.GetAllNames<KillDistance>(), (int)KillDistance.KDRoom, tab, false)
            .SetParent(CustomRoleSpawnChances[role]);
        Killdistance.ReplacementDictionary = RoleNameReplacement.Of(role);
        AllData.TryAdd(role, this);
    }
    public static OverrideKilldistance Create(SimpleRoleInfo roleInfo, CustomRoles rolename = CustomRoles.NotAssigned)
        => new(roleInfo.Tab, roleInfo.RoleName);
    public static bool TryGet(CustomRoles role, out int distance)
    {
        distance = 0;
        if (!AllData.TryGetValue(role, out var data)) return false;
        distance = data.Killdistance.GetValue();
        return distance < (int)KillDistance.KDRoom;
    }
}

public static class RoleKillCooldown
{
    public static OptionItem Create(SimpleRoleInfo roleInfo)
        => FloatOptionItem.Create(roleInfo, "KillCooldown", new(0f, 180f, 0.5f), 0f, false).SetZeroNotation(OptionZeroNotation.Off).SetValueFormat(OptionFormat.Seconds);
    public static float Get(OptionItem option) => option?.GetFloat() is > 0f and var own ? own : DefaultKillCooldown;
}

public static class SaruWarningOption
{
    private static readonly Dictionary<CustomRoles, OptionItem> PerRoleOption = new();
    public static OptionItem AddTo(SimpleRoleInfo roleInfo)
    {
        var opt = BooleanOptionItem.Create("WarnNoSaru", false, roleInfo.Tab, false);
        opt.SetParent(roleInfo.RoleOption);
        PerRoleOption[roleInfo.RoleName] = opt;
        return opt;
    }
    public static bool ShouldWarn(CustomRoles role) => PerRoleOption.TryGetValue(role, out var opt) && opt.GetBool();
}

public class RoleAddAddons
{
    public static Dictionary<CustomRoles, RoleAddAddons> AllData = new();
    public CustomRoles Role { get; private set; }
    public OptionItem GiveAddons;
    readonly List<(CustomRoles addon, OptionItem option)> grants = new();

    public bool Gives(CustomRoles addon) => GiveAddons.GetBool() && RoleSet.Has(addon) && grants.Exists(g => g.addon == addon && g.option.GetBool());

    static readonly (CustomRoles addon, string name, bool impostorOk)[] Addons =
    {
        (CustomRoles.Guesser, "GiveGuesser", true),
        (CustomRoles.AddWatch, "GiveWatching", true),
        (CustomRoles.PlusVote, "GivePlusVote", true),
        (CustomRoles.TieBreaker, "GiveTiebreaker", true),
        (CustomRoles.Autopsy, "GiveAutopsy", true),
        (CustomRoles.Revenger, "GiveRevenger", true),
        (CustomRoles.Guarding, "GiveGuarding", true),
        (CustomRoles.Management, "GiveManagement", true),
        (CustomRoles.AddSeer, "GiveSeeing", true),
        (CustomRoles.AddLight, "GiveLighting", false),
        (CustomRoles.InfoPoor, "GiveInfoPoor", true),
        (CustomRoles.NonReport, "GiveNonReport", true),
        (CustomRoles.Clumsy, "GiveClumsy", true),
        (CustomRoles.Sunglasses, "GiveSunglasses", true),
        (CustomRoles.Speeding, "GiveSpeeding", true),
        (CustomRoles.Opener, "GiveOpener", true),
        (CustomRoles.Moon, "GiveMoon", false),
        (CustomRoles.Notvoter, "GiveNotvoter", true),
        (CustomRoles.Elector, "GiveElector", true),
        (CustomRoles.Transparent, "GiveTransparent", true),
        (CustomRoles.Water, "GiveWater", true),
        (CustomRoles.Slacker, "GiveSlacker", true),
        (CustomRoles.Stamina, "GiveStamina", true),
        (CustomRoles.Jumbo, "GiveJumbo", true),
        (CustomRoles.Securer, "GiveSecurer", true),
        (CustomRoles.Sealer, "GiveSealer", true),
        (CustomRoles.SilverBuzzer, "GiveSilverBuzzer", true),
    };

    public RoleAddAddons(TabGroup tab, CustomRoles role, bool NeutralKiller = false, bool MadMate = false, bool DefaaultOn = false)
    {
        Role = role;
        var isImpostor = role.IsImpostor();
        GiveAddons = BooleanOptionItem.Create("addaddons", DefaaultOn || NeutralKiller, tab, false)
            .SetParent(CustomRoleSpawnChances[role]).SetValueFormat(OptionFormat.None);
        GiveAddons.ReplacementDictionary = RoleNameReplacement.Of(role);
        foreach (var (addon, name, impostorOk) in Addons)
        {
            if (!impostorOk && isImpostor) continue;
            var defo = addon switch
            {
                CustomRoles.AddLight => NeutralKiller,
                CustomRoles.Clumsy => MadMate,
                _ => false,
            };
            var give = BooleanOptionItem.Create(name, defo, tab, false).SetParent(GiveAddons).SetEnabled(() => RoleSet.Has(addon));
            grants.Add((addon, give));
            Roles.AddOns.AddOnValues.SetupForRole(role, addon, tab, give);
        }
        AllData.TryAdd(role, this);
    }
    public static RoleAddAddons Create(SimpleRoleInfo roleInfo, CustomRoles rolename = CustomRoles.NotAssigned, bool NeutralKiller = false, bool MadMate = false, bool DefaaultOn = false)
        => new(roleInfo.Tab, roleInfo.RoleName, NeutralKiller, MadMate, DefaaultOn);

    public IEnumerable<CustomRoles> GetGrantAddons()
        => GiveAddons.GetBool() ? grants.Where(g => RoleSet.Has(g.addon) && g.option.GetBool()).Select(g => g.addon) : Enumerable.Empty<CustomRoles>();

    public static void GrantAll()
    {
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.Is(CustomRoles.GM)) continue;
            if (!AllData.TryGetValue(pc.GetCustomRole(), out var data)) continue;
            if (pc.GetRoleClass() is Roles.Crewmate.Stolener { ICanUseaddon: false } or Roles.Madmate.MadWare { CanUseAddon: false }) continue;
            var state = PlayerState.GetByPlayerId(pc.PlayerId);
            foreach (var addon in data.GetGrantAddons())
            {
                bool had = state.SubRoles.Contains(addon);
                Roles.AddOns.AddOnValues.NoteGranted(pc.PlayerId, addon, had);
                if (had) continue;
                state.SetSubRole(addon);
                Logger.Info($"{pc.GetNameWithRole()} に {addon.Key()} を付与 (役職の属性設定)", "RoleAddAddons");
            }
        }
    }

    public static void GrantTo(PlayerControl pc, CustomRoles role)
    {
        if (pc == null || !AllData.TryGetValue(role, out var data)) return;
        foreach (var addon in data.GetGrantAddons())
            if (!pc.Is(addon)) pc.RpcSetCustomRole(addon);
    }
}

public static class GuessShield
{
    public enum Mode { None, Block, Reflect }
    public static readonly string[] Selections = { "GuessShieldNone", "GuessShieldBlock", "GuessShieldReflect" };
    public static Mode Of(PlayerControl target, PlayerControl killer)
    {
        var mode = Roles.Crewmate.Guardian.GuessShieldFor(target);
        if (mode != Mode.None || target.GetRoleClass() is not PortedRole role) return mode;
        return role.CheckGuess(killer) switch { null => Mode.Block, false => Mode.Reflect, _ => Mode.None };
    }
}
