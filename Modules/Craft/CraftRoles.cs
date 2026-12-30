using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AmongUs.GameOptions;
using TownOfHostL.Core.Win;
using TownOfHostL.Roles;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public enum CraftPower
{
    None, Kill, Punish, SeeRole, SeeTeam, GuardOther, GuardSelf, Haste, Freeze, SlowAll, Dark, WarpVent, Swap, FindAll, FindBody, EraseBody, Repair, Meeting, ExtraVote, KillReady,
}

public enum CraftWhen
{
    Phantom, Pet, Vent, Task, AllTasks, Kill, Round, Vote, Died,
}

public sealed class CraftPowerSet
{
    private readonly OptionItem power, when, cooldown, uses, seconds;
    private readonly CraftPower[] powers;
    private readonly CraftWhen[] whens;

    public CraftPowerSet(OptionItem parent, string key, int n, CustomRoleTypes team, TabGroup tab)
    {
        bool imp = team == CustomRoleTypes.Impostor;
        powers = Enum.GetValues<CraftPower>().Where(p => !imp || p != CraftPower.Punish).ToArray();
        whens = Enum.GetValues<CraftWhen>().Where(w => imp ? w is not (CraftWhen.Task or CraftWhen.AllTasks) : w != CraftWhen.Phantom).ToArray();
        key += $"Power{n}.";
        power = Craft.Choice("CraftPower", powers.Select(p => "CraftPower." + p).ToArray(), 0, parent, key + "Power", tab);
        power.SetOptionName(() => string.Format(GetString("CraftPower"), n));
        when = Craft.Choice("CraftWhen", whens.Select(w => "CraftWhen." + w).ToArray(), 0, power, key + "When", tab);
        cooldown = Craft.Number("CraftPowerCooldown", 0, 180, 30, power, key + "Cooldown", tab).SetValueFormat(OptionFormat.Seconds);
        uses = Craft.Number("CraftPowerUses", 0, 99, 0, power, key + "Uses", tab).SetValueFormat(OptionFormat.Times).SetZeroNotation(OptionZeroNotation.Infinity);
        seconds = Craft.Number("CraftPowerSeconds", 1, 120, 10, power, key + "Seconds", tab).SetValueFormat(OptionFormat.Seconds);
    }

    public CraftPower Power => powers[Math.Clamp(power.GetValue(), 0, powers.Length - 1)];
    public CraftWhen When => whens[Math.Clamp(when.GetValue(), 0, whens.Length - 1)];
    public bool Uses(CraftWhen w) => Power != CraftPower.None && When == w;
    public int Cooldown => cooldown.GetInt();
    public int MaxUses => uses.GetInt();
    public int Seconds => seconds.GetInt();
    public static bool HasCooldown(CraftWhen w) => w is CraftWhen.Phantom or CraftWhen.Pet or CraftWhen.Vent;
    public static bool HasSeconds(CraftPower p) => p is CraftPower.GuardSelf or CraftPower.Haste or CraftPower.Freeze or CraftPower.SlowAll or CraftPower.Dark or CraftPower.FindAll;
    public string Name => GetString("CraftPower." + Power);
    public string Line => string.Format(GetString("CraftPower.Line"), GetString("CraftWhen." + When), Name);

    public string About
    {
        get
        {
            var tail = new List<string>();
            if (HasSeconds(Power)) tail.Add(string.Format(GetString("CraftPower.Lasts"), Seconds));
            if (HasCooldown(When) && Cooldown > 0) tail.Add(string.Format(GetString("CraftPower.Wait"), Cooldown));
            if (MaxUses > 0) tail.Add(string.Format(GetString("CraftPower.Limit"), MaxUses));
            return Line + (tail.Count > 0 ? string.Format(GetString("CraftPower.Tail"), string.Join(GetString("CraftPower.Join"), tail)) : "") + "\n　" + GetString("CraftPower." + Power + ".Note");
        }
    }
}

public sealed class CraftSlot
{
    public readonly int N;
    public readonly CustomRoles Role;
    public readonly CustomRoleTypes Team;
    public SimpleRoleInfo Info;
    public readonly CraftPowerSet[] Powers = new CraftPowerSet[2];
    public Tuning Tuning;
    public OptionItem Color;
    private OptionItem canKill, killCooldown, killLimit, misfire, canVent, sabotage, impVision, shield, flash, reason, hidden, knowImps, tasks, winLast, winAlive, winExile, winTasks, winKills;

    public CraftSlot(int n, CustomRoleTypes team)
    {
        N = n;
        Team = team;
        Role = CustomRoles.CraftRole1 + (n - 1);
    }

    public bool IsImpostor => Team == CustomRoleTypes.Impostor;
    private static bool On(OptionItem o) => o != null && o.GetValue() != 0;
    public bool CanKill => IsImpostor || On(canKill);
    public float KillCooldown => killCooldown.GetInt();
    public int KillLimit => killLimit.GetInt();
    public bool Misfires => On(canKill) && On(misfire);
    public bool CanVent => On(canVent) || Uses(CraftWhen.Vent);
    public bool CanSabotage => On(sabotage);
    public bool ImpostorVision => On(impVision);
    public int Shield => shield.GetInt();
    public bool SeesFlash => On(flash);
    public bool SeesReason => On(reason);
    public bool Hidden => On(hidden);
    public bool KnowsImpostors => On(knowImps);
    public bool HasTasks => !CanKill && (Team == CustomRoleTypes.Crewmate || On(tasks));
    public bool WinsLast => On(canKill) && On(winLast);
    public bool WinsAlive => On(winAlive);
    public bool WinsByExile => On(winExile);
    public bool WinsByTasks => HasTasks && On(winTasks);
    public int WinKills => On(canKill) && winKills != null ? winKills.GetInt() : 0;
    public bool Uses(CraftWhen when) => Powers.Any(p => p.Uses(when));
    public bool Ready => Powers[0] != null;
    public string Code => Color != null ? Craft.Code(Color) : Info.RoleColorCode;

    private RoleTypes Base()
        => IsImpostor ? Uses(CraftWhen.Phantom) ? RoleTypes.Phantom : RoleTypes.Impostor
            : CanKill ? RoleTypes.Impostor : CanVent ? RoleTypes.Engineer : RoleTypes.Crewmate;

    public SimpleRoleInfo Register()
    {
        bool neutral = Team == CustomRoleTypes.Neutral;
        var count = CountTypes.CraftRole1 + (N - CraftRoles.FirstNeutral);
        return Info = SimpleRoleInfo.Create(
            IsImpostor ? typeof(CraftImpostor) : typeof(CraftRole),
            player => IsImpostor ? Uses(CraftWhen.Phantom) ? new CraftPhantom(this, player) : new CraftImpostor(this, player) : CanKill ? new CraftKiller(this, player) : new CraftRole(this, player),
            Role,
            () => Ready ? Base() : IsImpostor ? RoleTypes.Impostor : RoleTypes.Crewmate,
            Team,
            95000000 + N * 100,
            Setup,
            $"craft{N}",
            Team switch { CustomRoleTypes.Crewmate => "#8cffff", CustomRoleTypes.Neutral => "#ffe14d", _ => "#ff1919" },
            killingFaction: neutral ? new KillingFaction(count, (CustomWinner)Role, 9100 + N) : null);
    }

    private void Setup()
    {
        var tab = Info.Tab;
        var parent = Info.RoleOption;
        var key = $"CraftRole{N}.";
        OptionItem Toggle(string name, OptionItem under = null, bool on = false) => Craft.Toggle(name, on, under ?? parent, key + name, tab);
        OptionItem Number(string name, int min, int max, int value, OptionFormat format, OptionItem under = null) => Craft.Number(name, min, max, value, under ?? parent, key + name, tab).SetValueFormat(format);

        bool imp = IsImpostor, neutral = Team == CustomRoleTypes.Neutral;
        Color = Craft.ColorOf("CraftRoleColor", (N * 5 + (imp || Team == CustomRoleTypes.Madmate ? 7 : 0)) % 12, parent, key + "Color", tab);
        Color.RegisterUpdateValueEvent((_, _) => CraftRoles.Recolor(this));
        for (int i = 0; i < Powers.Length; i++) Powers[i] = new CraftPowerSet(parent, key, i + 1, Team, tab);

        canKill = misfire = tasks = knowImps = sabotage = winLast = winAlive = winExile = winTasks = winKills = null;
        if (!imp) canKill = Toggle("CraftCanKill");
        killCooldown = Number("CraftKillCooldown", 0, 180, 30, OptionFormat.Seconds, canKill);
        killLimit = Number("CraftKillLimit", 0, 15, 0, OptionFormat.Times, canKill).SetZeroNotation(OptionZeroNotation.Infinity);
        if (Team == CustomRoleTypes.Crewmate) misfire = Toggle("CraftMisfire", canKill, true);
        canVent = Toggle("CraftCanVent", null, imp);
        if (imp) sabotage = Toggle("CraftSabotage", null, true);
        if (Team != CustomRoleTypes.Crewmate && !imp) tasks = Toggle("CraftTasks");
        if (neutral)
        {
            winAlive = Toggle("CraftWinAlive", null, true);
            winExile = Toggle("CraftWinExile");
            winTasks = Toggle("CraftWinTasks", tasks);
            winKills = Number("CraftWinKills", 0, 15, 0, OptionFormat.Players, canKill).SetZeroNotation(OptionZeroNotation.Off);
            winLast = Toggle("CraftWinLast", canKill, true);
        }
        if (Team == CustomRoleTypes.Madmate) knowImps = Toggle("CraftKnowImpostors");
        impVision = Toggle("CraftImpostorVision", null, imp);
        shield = Number("CraftShield", 0, 10, 0, OptionFormat.Times).SetZeroNotation(OptionZeroNotation.Off);
        flash = Toggle("CraftSeesFlash");
        reason = Toggle("CraftSeesReason");
        if (Team != CustomRoleTypes.Crewmate) hidden = Toggle("CraftHidden");
        Tuning = new Tuning(parent, key, tab, brief: true);
        if (!CanBeTasked) return;
        TownOfHostL.Options.OverrideTasksData.Create(Info, Team == CustomRoleTypes.Crewmate ? null : tasks);
    }

    private bool CanBeTasked => Team != CustomRoleTypes.Impostor;

    public void Prepare()
    {
        if (!Ready || Info == null) return;
        Info.IsDesyncImpostor = !IsImpostor && CanKill;
        Info.CountType = IsImpostor ? CountTypes.Impostor : WinsLast ? Info.KillingFaction.CountType : CountTypes.Crew;
        Info.SetIntro(null, Team == CustomRoleTypes.Crewmate && CanKill, false);
        Info.Flags = (Team == CustomRoleTypes.Neutral && CanKill ? RoleFlags.NeutralKiller : Team == CustomRoleTypes.Crewmate && CanKill ? RoleFlags.CrewKiller : RoleFlags.None)
            | (Team != CustomRoleTypes.Crewmate && !HasTasks ? RoleFlags.FakeTasksLabel : RoleFlags.None);
        Recolor();
    }

    public void Recolor()
    {
        Info.RoleColorCode = Code;
        if (Platform.HtmlColor.TryParse(Code, out var c)) Info.RoleColor = c;
        if (TownOfHostL.Options.CustomRoleSpawnChances.TryGetValue(Role, out var spawn)) spawn.SetColor(Info.RoleColor);
    }

    public string Short
    {
        get
        {
            var own = Craft.TextOf($"roleinfo{N}");
            if (own.Length > 0) return own;
            var lines = Powers.Where(p => p.Power != CraftPower.None).Select(p => p.Line).ToArray();
            return lines.Length > 0 ? string.Join(GetString("CraftPower.Join"), lines) : GetString("CraftRole.NoPower");
        }
    }

    public string Long
    {
        get
        {
            var sb = new StringBuilder();
            void Add(string text) => sb.Append(sb.Length > 0 ? "\n" : "").Append(text);
            var own = Craft.TextOf($"roleinfo{N}");
            if (own.Length > 0) Add(own);
            for (int i = 0; i < Powers.Length; i++)
                if (Powers[i].Power != CraftPower.None) Add("・" + Powers[i].About);
            void Line(bool on, string key, params object[] args) { if (on) Add("・" + string.Format(GetString("CraftRole.Has." + key), args)); }
            Line(On(canKill) || IsImpostor, "Kill", KillCooldown);
            Line(CanKill && KillLimit > 0, "KillLimit", KillLimit);
            Line(Misfires, "Misfire");
            Line(CanVent, "Vent");
            Line(IsImpostor && !CanSabotage, "NoSabotage");
            Line(HasTasks && Team != CustomRoleTypes.Crewmate, "Tasks");
            Line(Team == CustomRoleTypes.Crewmate && !HasTasks, "NoTasks");
            Line(ImpostorVision && !IsImpostor, "Vision");
            Line(Shield > 0, "Shield", Shield);
            Line(SeesFlash, "Flash");
            Line(SeesReason, "Reason");
            Line(Hidden, "Hidden");
            Line(KnowsImpostors, "KnowImpostors");
            Line(WinsAlive, "WinAlive");
            Line(WinsByExile, "WinExile");
            Line(WinsByTasks, "WinTasks");
            Line(WinKills > 0, "WinKills", WinKills);
            Line(WinsLast, "WinLast");
            if (sb.Length == 0) Add(GetString("CraftRole.NoPower"));
            return sb.ToString();
        }
    }
}

public static class CraftRoles
{
    public const int PerTeam = 3, Count = PerTeam * 4, FirstNeutral = PerTeam * 3 + 1, MaxInfo = 60;
    private static readonly CustomRoleTypes[] Teams = { CustomRoleTypes.Crewmate, CustomRoleTypes.Impostor, CustomRoleTypes.Madmate, CustomRoleTypes.Neutral };
    private static readonly CraftSlot[] slots = Enumerable.Range(1, Count).Select(n => new CraftSlot(n, Teams[(n - 1) / PerTeam])).ToArray();
    private static readonly Dictionary<string, (CraftSlot slot, int part)> keys = MakeKeys();

    public static SimpleRoleInfo Register()
    {
        foreach (var slot in slots) slot.Register();
        return slots[0].Info;
    }

    private static Dictionary<string, (CraftSlot, int)> MakeKeys()
    {
        var map = new Dictionary<string, (CraftSlot, int)>();
        foreach (var s in slots)
        {
            map[s.Role.Key()] = (s, 0);
            map[s.Role.Key() + "Info"] = (s, 1);
            map[s.Role.Key() + "InfoLong"] = (s, 2);
        }
        return map;
    }

    public static bool Is(CustomRoles role) => role is >= CustomRoles.CraftRole1 and < CustomRoles.CraftRole1 + Count;
    public static CraftSlot Of(CustomRoles role) => Is(role) ? slots[role - CustomRoles.CraftRole1] : null;

    public static bool TryText(string key, out string text)
    {
        text = null;
        if (key == null || !key.StartsWith("CraftRole", StringComparison.Ordinal) || !keys.TryGetValue(key, out var k)) return false;
        if (k.part == 0)
        {
            if (!Craft.HasName("role", k.slot.N)) return false;
            text = Craft.NameOf("role", k.slot.N);
            return true;
        }
        if (!k.slot.Ready) return false;
        text = k.part == 1 ? k.slot.Short : k.slot.Long;
        return true;
    }

    public static Tuning TuningOf(PlayerControl pc) => Of(pc.GetCustomRole())?.Tuning;

    public static void Prepare()
    {
        foreach (var slot in slots) slot.Prepare();
    }

    public static void OnOptionsLoaded()
    {
        Prepare();
        Core.RoleCatalog.Build();
    }

    internal static void Recolor(CraftSlot slot)
    {
        if (!TownOfHostL.Options.IsLoaded || slot.Info == null) return;
        slot.Recolor();
        Core.RoleCatalog.Build();
        SettingsUI.RoleCatalog.Touch(slot.Role);
    }

    public static void Rename(CraftSlot slot, string kind, string text)
    {
        Craft.SetText(kind + slot.N, Craft.Clean(text, kind == "role" ? Craft.MaxName : MaxInfo));
        OnRenamed();
    }

    public static void OnRenamed()
    {
        ChatCommands.ForgetRoles();
        RoleDictionary.Forget();
        if (!GameStates.IsInGame) OnOptionsLoaded();
        foreach (var slot in slots) SettingsUI.RoleCatalog.Touch(slot.Role);
    }
}
