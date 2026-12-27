using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Roles.Core;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class FreeRules
{
    public const int Slots = 12;
    private const TabGroup Tab = TabGroup.ModMainSettings;

    private static readonly string[] Whens = { "always", "start", "round", "meeting", "timer", "alive", "kill", "death", "exile", "task", "alltask", "vent", "pet", "sabotage", "shake", "still", "touch", "key", "exitvent" };
    private static readonly string[] Whos = { "all", "self", "other", "one", "one_other", "others", "near", "imp", "mad", "crew", "neu", "dead", "one_dead" };
    private static readonly string[] Dos =
    {
        "none", "speed", "vision", "killcd", "kcd", "stop", "nokill", "shield", "novent", "nosab", "noreport", "nobutton", "votes",
        "warp", "goto", "shuffle", "pull", "swap", "attr", "unattr", "role", "kill", "revive",
        "lights", "comms", "critical", "fix", "meeting", "win_crew", "win_imp", "draw", "ability",
    };
    private static readonly string[] States = { "any", "sab", "nosab", "dark" };
    private static readonly string[] Teams = { "any", "imp", "mad", "crew", "neu" };
    private static readonly string[] Notifies = { "off", "all", "who" };
    private static readonly string[] Rooms =
    {
        "Cafeteria", "Admin", "MedBay", "Electrical", "Storage", "Security", "Reactor", "Communications", "Laboratory",
        "Weapons", "O2", "Office", "Greenhouse", "Cockpit", "Kitchen", "Records", "Lookout", "Bonfire",
    };
    public static readonly HashSet<string> NoTarget = new() { "lights", "comms", "critical", "fix", "win_crew", "win_imp", "draw" };
    private static readonly HashSet<string> HasSelf = new() { "kill", "death", "exile", "task", "alltask", "vent", "pet", "sabotage", "shake", "still", "touch", "key", "exitvent" };
    private static readonly HashSet<string> NeedsSelf = new() { "self", "one_other", "others", "near" };

    private sealed class StepOpt
    {
        public OptionItem Do, Who, Rate, Votes, Shield, Seconds, Room, Lasts;
        public FilterOptionItem Role, Attr, Only;
        public string DoId => Dos[Do.GetValue()];
    }

    private sealed class Slot
    {
        public int No;
        public OptionItem On, Sample, When, Every, AliveAt, Notify, More, State, AliveMax, AliveMin, DayMin, DayMax, TaskMin, Percent, Uses, Cooldown, Delay, IfTeam;
        public FilterOptionItem IfRole;
        public readonly StepOpt[] Steps = new StepOpt[2];
        public string WhenId => Whens[When.GetValue()];
        public bool Custom => Sample.GetValue() == 0;
    }

    private static OptionItem optionUse, optionShow;
    private static readonly List<Slot> slots = new();

    public static bool On => optionUse?.GetBool() == true;

    public static void SetupCustomOption()
    {
        TextOptionItem.Create("Head.FreeRules", Tab).SetColorcode("#ffb15e").SetGameMode(CustomGameMode.Standard);
        optionUse = BooleanOptionItem.Create("FreeRules", false, Tab, false).SetColorcode("#ffb15e").SetGameMode(CustomGameMode.Standard);
        optionShow = BooleanOptionItem.Create("FreeRulesShow", true, Tab, false).SetParent(optionUse).SetGameMode(CustomGameMode.Standard);
        slots.Clear();
        for (int i = 1; i <= Slots; i++) slots.Add(MakeSlot(i));
    }

    private static OptionItem Put(OptionItem o, OptionItem parent, Func<bool> shown = null, string key = null)
    {
        o.SetParent(parent).SetGameMode(CustomGameMode.Standard);
        if (shown != null) o.SetEnabled(shown);
        if (key != null) o.SetKeyName(key);
        return o;
    }
    private static OptionItem Pick(string name, string[] ids, int def, string prefix) => StringOptionItem.Create(name, ids.Select(i => $"FreeRule.{prefix}.{i}").ToArray(), def, Tab, false);
    private static OptionItem Int(string name, int min, int max, int step, int def, OptionFormat format, bool zeroOff = false)
        => IntegerOptionItem.Create(name, new(min, max, step), def, Tab, false).SetValueFormat(format).SetZeroNotation(zeroOff ? OptionZeroNotation.Hyphen : OptionZeroNotation.None);
    private static OptionItem Kept(string name, int min, int max, int def, OptionFormat format)
        => IntegerOptionItem.Create(name, new(min, max, 1), def, Tab, false).KeepRule().SetValueFormat(format);
    private static OptionItem Sec(string name, float def, OptionZeroNotation zero) => FloatOptionItem.Create(name, new(0f, 560f, 0.5f), def, Tab, false).SetValueFormat(OptionFormat.Seconds).SetZeroNotation(zero);

    private static Slot MakeSlot(int no)
    {
        var s = new Slot { No = no };
        s.On = Put(BooleanOptionItem.Create("FreeRule", false, Tab, false), optionUse, () => no <= 3 || slots[no - 2].On.IsOn || s.On.IsOn, "Rule" + no)
            .SetOptionName(() => TitleOf(s)).SetColorcode("#ffd9a8");
        s.Sample = Put(StringOptionItem.Create("FreeRuleSample", Enumerable.Range(0, Samples.Length + 1).Select(i => "FreeRule.Sample." + i).ToArray(), 0, Tab, false), s.On);
        s.When = Put(Pick("FreeRuleWhen", Whens, 0, "When"), s.On, () => s.Custom);
        s.Every = Put(Kept("FreeRuleEvery", 10, 560, 30, OptionFormat.Seconds), s.On, () => s.Custom && s.WhenId == "timer");
        s.AliveAt = Put(Int("FreeRuleAliveAt", 1, 15, 1, 5, OptionFormat.Players), s.On, () => s.Custom && s.WhenId == "alive");
        s.Steps[0] = MakeStep(s, 0);
        s.Steps[1] = MakeStep(s, 1);

        s.More = Put(BooleanOptionItem.Create("FreeRuleMore", false, Tab, false), s.On, () => s.Custom);
        Func<bool> once = () => s.WhenId != "always", byOne = () => HasSelf.Contains(s.WhenId);
        s.State = Put(Pick("FreeRuleState", States, 0, "State"), s.More);
        s.AliveMax = Put(Int("FreeRuleAliveMax", 0, 15, 1, 0, OptionFormat.Players, true), s.More, () => s.WhenId != "alive");
        s.AliveMin = Put(Int("FreeRuleAliveMin", 0, 15, 1, 0, OptionFormat.Players, true), s.More);
        s.DayMin = Put(Int("FreeRuleDayMin", 0, 30, 1, 0, OptionFormat.day, true), s.More);
        s.DayMax = Put(Int("FreeRuleDayMax", 0, 30, 1, 0, OptionFormat.day, true), s.More);
        s.TaskMin = Put(Int("FreeRuleTaskMin", 0, 100, 5, 0, OptionFormat.Percent, true), s.More);
        s.IfTeam = Put(Pick("FreeRuleIfTeam", Teams, 0, "Team"), s.More, byOne);
        s.IfRole = new FilterOptionItem("FreeRuleIfRole", 0, Tab, false, true, true, true, true, true);
        Put(s.IfRole, s.More, byOne);
        s.Percent = Put(Int("FreeRulePercent", 0, 100, 5, 100, OptionFormat.Percent), s.More, once);
        s.Uses = Put(Int("FreeRuleUses", 0, 30, 1, 0, OptionFormat.Times).SetZeroNotation(OptionZeroNotation.Infinity), s.More, () => once() && s.WhenId != "alive");
        s.Cooldown = Put(Sec("FreeRuleCooldown", 0f, OptionZeroNotation.Hyphen), s.More, () => once() && s.WhenId != "alive");
        s.Delay = Put(Sec("FreeRuleDelay", 0f, OptionZeroNotation.Hyphen), s.More, once);

        s.Notify = Put(Pick("FreeRuleNotify", Notifies, 0, "Notify"), s.On);
        return s;
    }

    private static StepOpt MakeStep(Slot slot, int index)
    {
        var o = new StepOpt();
        string key = "Do" + (index + 1);
        o.Do = Put(Pick("FreeRuleDo", Dos, index == 0 ? 1 : 0, "Do"), slot.On, () => slot.Custom, key).SetOptionName(() => GetString("FreeRuleDo" + (index + 1)));
        Func<bool> Is(params string[] ids) => () => ids.Contains(o.DoId);
        var who = index == 0 ? Whos : Whos.Prepend("same").ToArray();
        o.Who = Put(Pick("FreeRuleWho", who, 0, "Who"), o.Do, () => !NoTarget.Contains(o.DoId));
        o.Rate = Put(FloatOptionItem.Create("FreeRuleRate", new(0f, 5f, 0.05f), 1.5f, Tab, false).SetValueFormat(OptionFormat.Multiplier), o.Do, Is("speed", "vision", "killcd"));
        o.Votes = Put(Kept("FreeRuleVotes", 0, 20, 2, OptionFormat.Votes), o.Do, Is("votes"));
        o.Shield = Put(Int("FreeRuleShield", 0, 20, 1, 1, OptionFormat.Times).SetZeroNotation(OptionZeroNotation.Infinity), o.Do, Is("shield"));
        o.Seconds = Put(Sec("FreeRuleSeconds", 10f, OptionZeroNotation.None), o.Do, Is("kcd"));
        o.Room = Put(StringOptionItem.Create("FreeRuleRoom", Rooms, 0, Tab, false), o.Do, Is("goto"));
        o.Role = new FilterOptionItem("FreeRuleRole", 0, Tab, false, true, true, true, true, false);
        Put(o.Role, o.Do, Is("role"));
        o.Attr = new FilterOptionItem("FreeRuleAttr", 0, Tab, false, false, false, false, false, true);
        Put(o.Attr, o.Do, Is("attr", "unattr"));
        o.Only = new FilterOptionItem("FreeRuleOnly", 0, Tab, false, true, true, true, true, true);
        Put(o.Only, o.Do, () => !NoTarget.Contains(o.DoId) && (index == 0 || o.Who.GetValue() != 0));
        o.Lasts = Put(Sec("FreeRuleLasts", 0f, OptionZeroNotation.Infinity), o.Do, () => slot.WhenId != "always" && AddonRules.Lasting.Contains(o.DoId));
        return o;
    }

    private static Addons.Part P(string when, params Addons.Step[] steps)
    {
        var p = new Addons.Part { Kind = "rule", When = when, Free = true };
        p.Steps.AddRange(steps);
        return p;
    }
    private static Addons.Step D(string who, string what, float number = 0f, float lasts = 0f) => new() { Who = who, Do = what, Number = number, Lasts = lasts };

    private static readonly Func<Addons.Part>[] Samples =
    {
        () => Limit(P("always", D("all", "speed", 1.5f)), aliveMax: 5),
        () => P("kill", D("self", "speed", 0.6f, 10f)),
        () => P("round", D("all", "warp")),
        () => P("alltask", D("self", "votes", 2f)),
        () => Every(P("timer", D("all", "shuffle")), 60f),
        () => P("death", D("other", "novent", 0f, 20f)),
        () => P("always", D("all", "vision", 0.5f)),
        () => Limit(P("always", D("all", "shield")), dayMax: 1),
        () => P("exile", D("", "lights")),
        () => Limit(P("always", D("all", "nobutton")), aliveMax: 4),
        () => P("vent", D("self", "warp")),
        () => Limit(P("pet", D("self", "speed", 1.5f, 5f)), cooldown: 30f),
        () => P("sabotage", D("self", "nosab", 0f, 60f)),
        () => Limit(P("alltask", D("one_dead", "revive")), uses: 1),
    };

    private static Addons.Part Limit(Addons.Part p, int aliveMax = 99, int dayMax = 999, float cooldown = 0f, int uses = 0)
    {
        (p.AliveMax, p.DayMax, p.Cooldown, p.Uses) = (aliveMax, dayMax, cooldown, uses);
        return p;
    }
    private static Addons.Part Every(Addons.Part p, float seconds)
    {
        p.Seconds = seconds;
        return p;
    }

    public static List<Addons.Part> Build()
        => !On ? new() : slots.Where(s => s.On.GetBool()).Select(PartOf).Where(p => Problem(p).Length == 0).ToList();

    private static int OrMax(int v, int max) => v is <= 0 or >= 9999 ? max : v;

    private static Addons.Part PartOf(Slot s)
    {
        Addons.Part p;
        if (!s.Custom) p = Samples[Math.Clamp(s.Sample.GetValue() - 1, 0, Samples.Length - 1)]();
        else
        {
            p = P(s.WhenId);
            if (p.When == "timer") p.Seconds = s.Every.GetInt();
            if (p.When == "alive") (p.AliveMax, p.Uses) = (s.AliveAt.GetInt(), 1);
            if (s.More.GetBool())
            {
                bool self = HasSelf.Contains(p.When);
                if (s.State.GetValue() > 0) p.State = States[s.State.GetValue()];
                if (p.When != "alive") p.AliveMax = OrMax(s.AliveMax.GetInt(), 99);
                p.AliveMin = s.AliveMin.GetInt();
                p.DayMin = s.DayMin.GetInt();
                p.DayMax = OrMax(s.DayMax.GetInt(), 999);
                p.TaskMin = s.TaskMin.GetInt();
                if (self && s.IfTeam.GetValue() > 0) p.IfTeam = Teams[s.IfTeam.GetValue()];
                if (self) p.IfRole = NameOf(s.IfRole);
                if (p.When != "always")
                {
                    p.Percent = s.Percent.GetInt();
                    p.Delay = s.Delay.GetFloat() >= 9999f ? 0f : s.Delay.GetFloat();
                    if (p.When != "alive")
                    {
                        p.Uses = OrMax(s.Uses.GetInt(), 0);
                        p.Cooldown = s.Cooldown.GetFloat();
                    }
                }
            }
            for (int i = 0; i < s.Steps.Length; i++) if (StepOf(s.Steps[i], i) is { } step) p.Steps.Add(step);
            if (p.Steps.Count > 0 && p.Steps[0].Who == "same") p.Steps[0].Who = "all";
            if (p.Steps.Count > 1 && p.Steps[1].Who == "same" && NoTarget.Contains(p.Steps[0].Do)) p.Steps[1].Who = HasSelf.Contains(p.When) ? "self" : "all";
        }
        p.Slot = s.No;
        if (s.Notify.GetValue() > 0) p.Notify = Notifies[s.Notify.GetValue()];
        return p;
    }

    private static string NameOf(FilterOptionItem o) => o.GetRole() is var r && r != CustomRoles.NotAssigned ? r.ToString() : "";

    private static Addons.Step StepOf(StepOpt o, int index)
    {
        var what = o.DoId;
        if (what == "none") return null;
        var s = new Addons.Step { Do = what };
        if (!NoTarget.Contains(what))
        {
            int who = o.Who.GetValue();
            s.Who = index == 0 ? Whos[who] : who == 0 ? "same" : Whos[who - 1];
            if (s.Who != "same") s.OnlyRole = NameOf(o.Only);
        }
        s.Lasts = o.Lasts.GetFloat();
        switch (what)
        {
            case "speed" or "vision" or "killcd": s.Number = Mathf.Max(o.Rate.GetFloat(), what == "vision" ? 0f : 0.1f); break;
            case "votes": s.Number = Math.Min(o.Votes.GetInt(), 20); break;
            case "shield": s.Number = o.Shield.GetInt() >= 9999 ? 0 : o.Shield.GetInt(); break;
            case "kcd": s.Number = Mathf.Min(o.Seconds.GetFloat(), 560f); break;
            case "goto": s.Value = Rooms[o.Room.GetValue()]; break;
            case "role": s.Role = NameOf(o.Role); break;
            case "attr" or "unattr": s.Role = NameOf(o.Attr); break;
        }
        return s;
    }

    private static string TitleOf(Slot s)
    {
        var name = string.Format(GetString("FreeRule"), s.No);
        if (!s.On.IsOn) return name;
        var part = PartOf(s);
        var problem = Problem(part);
        return $"{name}: {Describe(part)}" + (problem.Length > 0 ? $" <color=#ff8a80>({problem})</color>" : "");
    }

    private static string Problem(Addons.Part p)
    {
        if (p.Steps.Count == 0) return GetString("FreeRule.Problem.NoDo");
        bool self = HasSelf.Contains(p.When);
        foreach (var s in p.Steps)
        {
            if (s.Do is "role" or "attr" or "unattr" && s.Role.Length == 0) return GetString("FreeRule.Problem.NoRole");
            if (!self && (s.Who is "self" or "near" || s.Do is "pull" or "swap")) return GetString("FreeRule.Problem.NoSelf");
            if (s.Who == "other" && p.When is not ("kill" or "death" or "touch")) return GetString("FreeRule.Problem.NoOther");
        }
        return "";
    }

    private static string RoleText(string key) => Addons.TryRole(key, out var r) ? GetString(r.ToString()) : "?";

    public static string Describe(Addons.Part p)
    {
        string F(string key, object v) => string.Format(GetString("FreeRule.Text." + key), v);
        var head = p.When switch
        {
            "timer" => F("Every", Math.Max(p.Seconds, 10f)),
            "alive" => F("AliveAt", p.AliveMax),
            _ => GetString("FreeRule.When." + p.When),
        };
        var ifs = new List<string>();
        if (p.IfTeam.Length > 0) ifs.Add(F("By", GetString("FreeRule.Team." + p.IfTeam)));
        if (p.IfRole.Length > 0) ifs.Add(F("By", RoleText(p.IfRole)));
        if (p.State.Length > 0) ifs.Add(GetString("FreeRule.State." + p.State));
        if (p.When != "alive" && p.AliveMax < 99) ifs.Add(F("AliveMax", p.AliveMax));
        if (p.AliveMin > 0) ifs.Add(F("AliveMin", p.AliveMin));
        if (p.DayMin > 0) ifs.Add(F("DayMin", p.DayMin));
        if (p.DayMax < 999) ifs.Add(F("DayMax", p.DayMax));
        if (p.TaskMin > 0) ifs.Add(F("TaskMin", p.TaskMin));
        if (p.Percent < 100) ifs.Add(F("Percent", p.Percent));
        if (p.When != "alive" && p.Uses > 0) ifs.Add(F("Uses", p.Uses));
        if (p.Cooldown > 0f) ifs.Add(F("Cooldown", p.Cooldown >= 9999f ? "∞" : p.Cooldown));
        if (p.Delay > 0f) ifs.Add(F("Delay", p.Delay));
        if (ifs.Count > 0) head += $" ({string.Join(GetString("FreeRule.Text.Comma"), ifs)})";
        return $"{head} → {string.Join(GetString("FreeRule.Text.And"), p.Steps.Select(s => StepText(p, s)))}";
    }

    private static string StepText(Addons.Part p, Addons.Step s)
    {
        string N(OptionFormat f, float v) => string.Format(GetString(f == OptionFormat.Multiplier ? "FreeRule.Text.Times" : "Format." + f), v.ToString("0.##"));
        var text = GetString("FreeRule.Do." + s.Do);
        text += s.Do switch
        {
            "speed" or "vision" or "killcd" => " " + N(OptionFormat.Multiplier, s.Number),
            "votes" => " " + N(OptionFormat.Votes, s.Number),
            "shield" when s.Number > 0f => " " + N(OptionFormat.Times, s.Number),
            "kcd" => " " + N(OptionFormat.Seconds, s.Number),
            "goto" => $" ({GetString(s.Value)})",
            "role" or "attr" or "unattr" => $" ({(s.Role.Length > 0 ? RoleText(s.Role) : "?")})",
            _ => "",
        };
        if (p.When != "always" && s.Lasts > 0f && s.Lasts < 9999f && AddonRules.Lasting.Contains(s.Do)) text += $" ({N(OptionFormat.Seconds, s.Lasts)})";
        if (s.Who.Length == 0 || s.Who == "same") return text;
        var who = GetString("FreeRule.Who." + s.Who);
        if (s.OnlyRole.Length > 0) who = s.Who == "all" ? RoleText(s.OnlyRole) : string.Format(GetString("FreeRule.Text.Only"), who, RoleText(s.OnlyRole));
        return string.Format(GetString("FreeRule.Text.To"), who, text);
    }

    public static string ListText()
    {
        if (!On || !optionShow.GetBool() || Options.CurrentGameMode != CustomGameMode.Standard) return "";
        return string.Join("\n", Build().Select(p => "・" + Describe(p)));
    }
}
