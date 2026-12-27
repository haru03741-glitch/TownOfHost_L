using System.Collections.Generic;
using System.Linq;

using TownOfHostL.Core;
using TownOfHostL.Core.Win;
using TownOfHostL.Modules;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Options;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.AddOns.Hamo;

/// <summary>ほかのインポスターと互いに仲間だと分からない</summary>
public sealed class OneWolfAddOn : HamoAddOn
{
    private enum Mode { NoChange, Guard, Remove, GuardAndRemove }
    private static readonly string[] Modes = { "OneWolf.NoChange", "OneWolf.Guard", "OneWolf.Remove", "OneWolf.GuardAndRemove" };
    private OptionItem optionKilled, optionKills;
    public OneWolfAddOn() : base(CustomRoles.OneWolf, AddOnGroup.Impostor, "#ff1919") { }
    protected override IntegerValueRule CountRule => new(1, 3, 1);
    protected override bool ByTeam => false;
    protected override bool CanHave(PlayerControl pc) => pc.Is(CustomRoleTypes.Impostor) && !pc.GetCustomRole().IsLoneImpostor();
    protected override void SetupOwnOptions()
    {
        optionKilled = Choice("OneWolfImpostorKillMe", Modes, (int)Mode.Remove);
        optionKills = Choice("OneWolfMeCanKillImpostor", Modes, (int)Mode.Remove);
    }
    protected override void OnGiven(byte playerId) => CustomRoleManager.AddKillGuard(5, Guard);

    /// <summary>この 2 人は、インポスター同士でも仲間として見えないか</summary>
    public bool Separates(PlayerControl a, PlayerControl b)
        => InUse && a != null && b != null && a.PlayerId != b.PlayerId && (Has(a) || Has(b));

    private Mode ModeOf(PlayerControl killer, PlayerControl target, out PlayerControl wolf)
    {
        wolf = null;
        if (!killer.Is(CustomRoleTypes.Impostor) || !target.Is(CustomRoleTypes.Impostor)) return Mode.NoChange;
        wolf = Has(killer) ? killer : Has(target) ? target : null;
        return wolf == null ? Mode.NoChange : (Mode)(wolf == killer ? optionKills : optionKilled).GetValue();
    }
    private bool Guard(MurderInfo info)
    {
        var mode = ModeOf(info.AttemptKiller, info.AttemptTarget, out var wolf);
        if (mode is not (Mode.Guard or Mode.GuardAndRemove)) return false;
        if (mode == Mode.GuardAndRemove) Remove(wolf);
        info.GuardPower = System.Math.Max(1, info.KillPower);
        return true;
    }
    public void OnMurder(PlayerControl killer, PlayerControl target)
    {
        if (InUse && ModeOf(killer, target, out var wolf) == Mode.Remove) Remove(wolf);
    }
    private void Remove(PlayerControl wolf)
    {
        Take(wolf.PlayerId);
        _ = new LateTask(() =>
        {
            if (wolf == null || !GameStates.IsInTask || MeetingStates.MeetingCalled) return;
            if (wolf.IsAlive()) RoleView.ApplyBasisChange(wolf);
            Utils.NotifyRoles(ForceLoop: true);
        }, 0.5f, "OneWolf.Remove");
    }
}

public sealed class SlowStarterAddOn : HamoAddOn
{
    private OptionItem optionImpostors, optionDay;
    public SlowStarterAddOn() : base(CustomRoles.SlowStarter, AddOnGroup.Impostor, "#ff00ff", "Ｓs") { }
    protected override IntegerValueRule CountRule => new(1, 3, 1);
    protected override bool ByTeam => false;
    protected override bool CanHave(PlayerControl pc) => pc.Is(CustomRoleTypes.Impostor) && !pc.Is(CustomRoles.Mafia);
    protected override void SetupOwnOptions()
    {
        optionImpostors = Int("MafiaCanKillImpostorCount", 1, 3, 2, OptionFormat.Players);
        optionDay = Int("MafiaCanKillDay", 0, 30, 0, OptionFormat.day, zeroIsOff: true);
    }
    public bool Blocks(PlayerControl pc)
    {
        if (!InUse || !Has(pc)) return false;
        if (optionDay.GetInt() is > 0 and var day && MeetingStates.Day >= day) return false;
        return Main.AllAlivePlayerControls.Count(p => p.Is(CustomRoleTypes.Impostor)) > optionImpostors.GetInt();
    }
    public override void OnAliveChanged()
    {
        if (!InUse || !Playing) return;
        foreach (var pc in Holders.Where(p => p.IsAlive() && !Blocks(p))) PlayerGameOptionsSender.SetDirty(pc.PlayerId);
    }
}

/// <summary>名前の色で、クルーだと全員に分かる</summary>
public sealed class SymbolAddOn : HamoAddOn
{
    private const string NameColor = "#ffe066";
    public SymbolAddOn() : base(CustomRoles.Symbol, AddOnGroup.Crewmate, NameColor, "☆") { }
    protected override bool ByTeam => false;
    protected override bool CanHave(PlayerControl pc) => pc.Is(CustomRoleTypes.Crewmate);
    protected override void OnGiven(byte playerId)
    {
        CustomRoleManager.NameColorOthers.Add(ColorOf);
        CustomRoleManager.EveryoneNeedsSeenNamesOthers.Add(Anyone);
    }
    private static bool Anyone() => true;
    private string ColorOf(PlayerControl seer, PlayerControl seen, string color) => Has(seen) && seer.PlayerId != seen.PlayerId ? NameColor : color;
}

/// <summary>人が減って最後に残ったクルーに付き、しばらくキルを 1 度守る</summary>
public sealed class LastCrewmateAddOn : HamoAddOn
{
    private OptionItem optionAlive, optionTurns;
    private int givenDay;
    private bool given, used;
    public LastCrewmateAddOn() : base(CustomRoles.LastCrewmate, AddOnGroup.Crewmate, "#66ccff", "L") { }
    protected override IntegerValueRule CountRule => new(1, 1, 1);
    protected override bool ByTeam => false;
    protected override void SetupOwnOptions()
    {
        optionAlive = Int("LastCrewmateThresholdAliveCount", 1, 15, 3, OptionFormat.Players);
        optionTurns = Int("LastCrewmateProtectTurns", 1, 10, 2, OptionFormat.Turns);
    }
    protected override void Init() => given = used = false;
    public override void Assign(List<PlayerControl> players) { }
    public override void OnAliveChanged()
    {
        if (given || !Playing || !Role.IsPresent() || Main.AllAlivePlayerControls.Count() > optionAlive.GetInt()) return;
        var crew = Main.AllAlivePlayerControls.Where(pc => pc.Is(CustomRoleTypes.Crewmate)).Take(2).ToList();
        if (crew.Count != 1) return;
        given = true;
        givenDay = MeetingStates.Day;
        CustomRoleManager.AddKillGuard(95, Guard);
        GiveNow(crew[0]);
    }
    private bool Guard(MurderInfo info)
    {
        if (used || info.KillPower > 1 || !Has(info.AttemptTarget) || MeetingStates.Day >= givenDay + optionTurns.GetInt()) return false;
        used = true;
        info.GuardPower = 1;
        return true;
    }
}

/// <summary>死ぬと、次の会議で別のクルーへ移る</summary>
public sealed class InheritanceAddOn : HamoAddOn
{
    private OptionItem optionKill, optionExile, optionNotify, optionVisible;
    private readonly HashSet<byte> passed = new();
    public InheritanceAddOn() : base(CustomRoles.Inheritance, AddOnGroup.Crewmate, "#cccccc", "I", RoleFlags.NeedsSeenNames) { }
    protected override bool ByTeam => false;
    protected override bool CanHave(PlayerControl pc) => pc.Is(CustomRoleTypes.Crewmate);
    protected override void SetupOwnOptions()
    {
        optionKill = Bool("InheritanceTransferOnKill", true);
        optionExile = Bool("InheritanceTransferOnExile", true);
        optionNotify = Bool("InheritanceNotifyExistence", true);
        optionVisible = Bool("InheritanceVisibleToAll", true);
    }
    protected override void Init() => passed.Clear();
    protected override void OnGiven(byte playerId)
    {
        CustomRoleManager.MarkOthers.Add(Mark);
        CustomRoleManager.EveryoneNeedsSeenNamesOthers.Add(AllSee);
    }
    private bool AllSee() => optionVisible.GetBool();
    // 自分の印は属性の表示で付くので、他の人の分だけ
    private string Mark(PlayerControl seer, PlayerControl seen, bool isMeeting)
        => optionVisible.GetBool() && seen != null && seen.PlayerId != seer.PlayerId && Has(seen) ? Colored("I") : "";
    public override void OnMeetingStart()
    {
        if (!InUse) return;
        foreach (var source in Holders.Where(pc => !pc.IsAlive() && passed.Add(pc.PlayerId)))
        {
            var reason = PlayerState.GetByPlayerId(source.PlayerId).DeathReason;
            if (reason == CustomDeathReason.Disconnected || !(reason == CustomDeathReason.Vote ? optionExile : optionKill).GetBool()) continue;
            var next = Main.AllAlivePlayerControls.Where(pc => pc.Is(CustomRoleTypes.Crewmate) && !Has(pc)).ToList();
            if (next.Count == 0) continue;
            var heir = next[IRandom.Instance.Next(next.Count)];
            heir.RpcSetCustomRole(Role);
            Utils.AddGameLog("Inheritance", string.Format(GetString("Inheritance.log"), source.ColoredName(), heir.ColoredName()));
        }
        if (optionNotify.GetBool() && Holders.Any(pc => pc.IsAlive())) Announce(GetString("InheritanceNotification"));
    }
}

/// <summary>自分以外のクルーがいなくなると勝つクルー。クルー陣営の勝ちには入らない</summary>
public sealed class MurderAddOn : HamoAddOn
{
    private OptionItem optionAlive, optionReflect, optionTask;
    public MurderAddOn() : base(CustomRoles.Murder, AddOnGroup.Crewmate, "#FF1919", "Md", RoleFlags.NoTeamWin | RoleFlags.TasksNotCountedForWin) { }
    protected override bool ByTeam => false;
    protected override bool CanHave(PlayerControl pc) => pc.Is(CustomRoleTypes.Crewmate) && !pc.Is(CustomRoles.King) && !pc.Is(CustomRoles.Walkure);
    protected override void SetupOwnOptions()
    {
        optionAlive = Bool("MurderNeedAlive", false);
        optionReflect = Bool("MurderReflectSheriff", false);
        optionTask = Bool("MurderWinOnTask", false);
    }
    protected override void OnGiven(byte playerId) => CustomRoleManager.AddKillGuard(20, Reflect);
    private bool Reflect(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;
        if (!Has(target) || !optionReflect.GetBool() || !killer.GetCustomRole().ToString().Contains("Sheriff")) return false;
        info.CanKill = false;
        PlayerState.GetByPlayerId(killer.PlayerId).DeathReason = CustomDeathReason.Revenge;
        _ = new LateTask(() => { if (killer.IsAlive() && GameStates.IsInTask) Kill.Suicide(killer); }, 0.05f, "Murder.Reflect");
        return true;
    }
    public override void CheckWin(GameOverReason reason)
    {
        foreach (var pc in Holders)
        {
            bool alone = !Main.AllAlivePlayerControls.Any(p => p.PlayerId != pc.PlayerId && p.Is(CustomRoleTypes.Crewmate));
            if ((alone && (!optionAlive.GetBool() || pc.IsAlive())) || (optionTask.GetBool() && reason == GameOverReason.CrewmatesByTask)) Win(pc);
            else Lose(pc);
        }
    }
}

/// <summary>クルーが減ると 1 人に付くゲッサー。決めた数を当てないと勝てない</summary>
public sealed class BetrayGuesserAddOn : HamoAddOn
{
    private OptionItem optionWinDead, optionExile, optionDeath, optionGuess, optionChance, optionNeed;
    private readonly Dictionary<byte, int> hits = new();
    private bool tried;
    public BetrayGuesserAddOn() : base(CustomRoles.BetrayGuesser, AddOnGroup.Crewmate, "#99CC66", "Btg", RoleFlags.TasksNotCountedForWin) { }
    protected override IntegerValueRule CountRule => new(1, 1, 1);
    protected override bool ByTeam => false;
    protected override void SetupOwnOptions()
    {
        optionWinDead = Bool("BetrayGuesserWinWhenDead", true);
        optionExile = Int("BetrayGuesserExileCount", 0, 15, 2, OptionFormat.Players, zeroIsOff: true);
        optionDeath = Int("BetrayGuesserDeathCount", 0, 15, 4, OptionFormat.Players, zeroIsOff: true);
        optionGuess = Int("BetrayGuesserGuessCount", 0, 15, 2, OptionFormat.Times);
        optionChance = IntegerOptionItem.Create("BetrayGuesserGiveChance", new(0, 100, 10), 50, TabGroup.Addons, false).SetParent(Parent).SetValueFormat(OptionFormat.Percent);
        optionNeed = Int("BetrayGuesserNeedSuccess", 0, 15, 1, OptionFormat.Players);
    }
    protected override void Init()
    {
        hits.Clear();
        tried = false;
    }
    public int GuessLimit => optionGuess.GetInt();
    public void OnGuessed(PlayerControl pc)
    {
        if (Has(pc)) hits[pc.PlayerId] = hits.GetValueOrDefault(pc.PlayerId) + 1;
    }
    public override void Assign(List<PlayerControl> players) { }
    public override void AfterMeeting(int endedDay)
    {
        if (tried || !Role.IsEnable()) return;
        int exiled = 0, died = 0;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.IsAlive() || !pc.Is(CustomRoleTypes.Crewmate)) continue;
            if (PlayerState.GetByPlayerId(pc.PlayerId).DeathReason == CustomDeathReason.Vote) exiled++;
            else died++;
        }
        if (!(optionExile.GetInt() > 0 && exiled >= optionExile.GetInt()) && !(optionDeath.GetInt() > 0 && died >= optionDeath.GetInt())) return;
        // 条件を満たした時に 1 回だけ引く
        tried = true;
        if (IRandom.Instance.Next(100) >= optionChance.GetInt()) return;
        var list = Main.AllAlivePlayerControls.Where(pc => pc.Is(CustomRoleTypes.Crewmate) && !pc.Is(CustomRoles.King) && !pc.Is(CustomRoles.Walkure) && !pc.Is(CustomRoles.Guesser)).ToList();
        if (list.Count == 0) return;
        var chosen = list[IRandom.Instance.Next(list.Count)];
        GiveNow(chosen);
        Utils.SendMessage(GetString("BetrayGuesserGiven"), chosen.PlayerId, Title);
    }
    public override void CheckWin(GameOverReason reason)
    {
        foreach (var pc in Holders)
        {
            if (hits.GetValueOrDefault(pc.PlayerId) >= optionNeed.GetInt() && (pc.IsAlive() || optionWinDead.GetBool())) Win(pc);
            else Lose(pc);
        }
    }
}

/// <summary>第三陣営が 1 人だけになると付く</summary>
public sealed class LastNeutralAddOn : HamoAddOn
{
    private OptionItem optionCooldownMode, optionCooldown, optionOpportunist, optionCrewWin, optionTaskWin, optionPowerful;
    private byte holder = byte.MaxValue;
    public LastNeutralAddOn() : base(CustomRoles.LastNeutral, AddOnGroup.Neutral, "#cccccc", flags: RoleFlags.FirstWriteAddOn, prefixKey: "Last-") { }
    protected override IntegerValueRule CountRule => new(1, 1, 1);
    protected override bool ByTeam => false;
    protected override void SetupOwnOptions()
    {
        optionCooldownMode = Choice("Givekillcoondown", new[] { "ColoredOff", "AllGiveKillCoolShort", "ColoredOn" }, 2);
        optionCooldown = Float("KillCooldown", new(0f, 180f, 0.5f), 15f, OptionFormat.Seconds, optionCooldownMode);
        optionOpportunist = Bool("GiveOpportunist", false);
        optionCrewWin = Bool("LastNeutralCanCrewWin", false, optionOpportunist);
        optionTaskWin = Bool("LastNeutralCantaskWin", false, optionOpportunist);
        optionPowerful = Bool("GivePowerful", false);
        SetUpAddOnOptions(Role, TabGroup.Addons);
    }
    protected override void Init() => holder = byte.MaxValue;
    public override void Assign(List<PlayerControl> players) { }
    public bool GivesPower(PlayerControl pc) => InUse && pc.PlayerId == holder && optionPowerful.GetBool();
    public override void OnAliveChanged()
    {
        if (holder != byte.MaxValue || !Playing || !Role.IsPresent()) return;
        var neutrals = Main.AllAlivePlayerControls.Where(pc => pc.Is(CustomRoleTypes.Neutral)).Take(2).ToList();
        if (neutrals.Count != 1) return;
        var pc = neutrals[0];
        holder = pc.PlayerId;
        pc.RpcSetCustomRole(Role);
        if (AddOnBuffAssign[Role].GetBool() || AddOnDebuffAssign[Role].GetBool())
            foreach (var addOn in AddOnList.All.Select(a => a.Role))
            {
                if (!RoleSet.Has(addOn) || !AddOnRoleOptions.TryGetValue((Role, addOn), out var option) || !option.GetBool()) continue;
                AddOnValues.NoteGranted(pc.PlayerId, addOn, pc.Is(addOn));
                pc.RpcSetCustomRole(addOn);
            }
        pc.ResetKillCooldown();
        pc.SyncSettings();
        Utils.NotifyRoles();
    }
    public void AdjustKillCooldown(PlayerControl pc)
    {
        if (!InUse || pc.PlayerId != holder || optionCooldownMode.GetValue() == 0) return;
        var own = optionCooldown.GetFloat();
        if (optionCooldownMode.GetValue() == 2 || own < Main.AllPlayerKillCooldown[holder]) Main.AllPlayerKillCooldown[holder] = own;
    }
    public override void CheckWin(GameOverReason reason)
    {
        if (!InUse || !optionOpportunist.GetBool() || Utils.GetPlayerById(holder) is not { } pc || !pc.IsAlive() || pc.IsLovers()) return;
        if (reason == GameOverReason.CrewmatesByTask && !optionTaskWin.GetBool()) return;
        if (reason == GameOverReason.CrewmatesByVote && !optionCrewWin.GetBool()) return;
        Win(pc);
    }
}

/// <summary>途中の会議の後に付き、クルー以外の陣営が勝つと勝つ</summary>
public sealed class AmanojakuAddOn : HamoAddOn
{
    private OptionItem optionDay, optionSurvive, optionLights, optionComms;
    private readonly Dictionary<CustomWinner, OptionItem> winners = new();
    private bool assigned;
    public AmanojakuAddOn() : base(CustomRoles.Amanojaku, AddOnGroup.Neutral, "#005243", "Ａ", RoleFlags.NoTeamWin | RoleFlags.TasksNotCountedForWin) { }
    protected override void SetupOwnOptions()
    {
        optionDay = Int("AmanojakuAssingDay", 0, 99, 4, OptionFormat.day);
        optionSurvive = Bool("AmanojakuSurvivetoWin", true);
        optionLights = Bool("MadmateCanFixLightsOut", true);
        optionComms = Bool("MadmateCanFixComms", true);
        // 選んだ陣営が勝った時だけ勝つ。オンの役職の分だけ画面に出す
        AddWinner(CustomWinner.Impostor, CustomRoles.Impostor, null);
        foreach (var role in SoloWinOption.AllData.Keys.OrderBy(r => (int)r))
            if (role.IsNeutral()) AddWinner((CustomWinner)role, role, () => role.IsEnable());
    }
    private void AddWinner(CustomWinner winner, CustomRoles role, System.Func<bool> shown)
    {
        var o = Bool("AmanojakuCanwin", true).SetKeyName($"AmanojakuCanwin{role}");
        o.ReplacementDictionary = new() { { "%winner%", Utils.ColorString(Utils.GetRoleColor(role), Utils.GetRoleName(role)) } };
        if (shown != null) o.SetEnabled(shown);
        winners[winner] = o;
    }
    protected override void Init() => assigned = false;
    protected override bool CanHave(PlayerControl pc)
        => !pc.IsLovers() && !IsImpostorSide(pc) && !pc.Is(CustomRoles.Murder) && !pc.Is(CustomRoles.BetrayGuesser) && !(pc.GetRoleClass() is IKiller { CanKill: true } && pc.Is(CustomRoleTypes.Neutral));
    public override void Assign(List<PlayerControl> players)
    {
        if (optionDay.GetInt() > 0) return;
        assigned = true;
        base.Assign(players);
    }
    public override void AfterMeeting(int endedDay)
    {
        if (assigned || endedDay < optionDay.GetInt()) return;
        assigned = true;
        base.Assign(Main.AllAlivePlayerControls.Where(pc => !pc.GetCustomRole().IsSpectator()).ToList());
        if (InUse) Utils.NotifyRoles(ForceLoop: true);
    }
    public bool CanFixLights(PlayerControl pc) => !InUse || optionLights.GetBool() || !Has(pc);
    public bool CanFixComms(PlayerControl pc) => !InUse || optionComms.GetBool() || !Has(pc);
    public override void CheckWin(GameOverReason reason)
    {
        foreach (var pc in Holders)
        {
            if (pc.IsLovers()) continue;
            if (reason is GameOverReason.CrewmatesByTask or GameOverReason.CrewmatesByVote || CustomWinnerHolder.WinnerTeam == CustomWinner.Crewmate
                || (!pc.IsAlive() && optionSurvive.GetBool())) Lose(pc);
            else if (winners.TryGetValue(CustomWinnerHolder.WinnerTeam, out var on) && on.GetBool()) Win(pc);
        }
    }
}

/// <summary>選んだ第三陣営が手を組み、誰かが勝つと全員が勝つ</summary>
public sealed class FactionAddOn : HamoAddOn
{
    private OptionItem optionSees, optionNoKill;
    private readonly Dictionary<CustomRoles, OptionItem> members = new();
    public FactionAddOn() : base(CustomRoles.Faction, AddOnGroup.Neutral, "#c6a768", "δ", RoleFlags.NeedsSeenNames) { }
    protected override IntegerValueRule CountRule => new(1, 1, 1);
    protected override bool ByTeam => false;
    protected override void SetupOwnOptions()
    {
        optionSees = Bool("CanSeeFactionMate", false);
        optionNoKill = Bool("CantKillFaction", false);
        foreach (var info in CustomRoleManager.AllRolesInfo.Values.OrderBy(i => i.ConfigId))
        {
            var role = info.RoleName;
            if (info.CustomRoleType != CustomRoleTypes.Neutral || role is CustomRoles.Madonna or CustomRoles.Cupid || role.IsDontShowOptionRole()) continue;
            var o = Bool("AssingroleType", SoloWinOption.AllData.ContainsKey(role)).SetKeyName($"Faction{role}").SetEnabled(() => role.IsEnable());
            o.ReplacementDictionary = new() { { "%roletype%", Utils.ColorString(Utils.GetRoleColor(role), Utils.GetRoleName(role)) } };
            members[role] = o;
        }
    }
    public override void Assign(List<PlayerControl> players)
    {
        if (!Role.IsPresent()) return;
        var list = players.Where(pc => pc.Is(CustomRoleTypes.Neutral) && !pc.IsLovers() && members.TryGetValue(pc.GetCustomRole(), out var on) && on.GetBool()).ToList();
        if (list.Count < 2) return;
        foreach (var pc in list) LAddOnAssign.Give(pc, Role, true);
        if (optionNoKill.GetBool()) CustomRoleManager.AddKillGuard(6, Guard);
        if (!optionSees.GetBool()) return;
        CustomRoleManager.MarkOthers.Add(Mark);
        CustomRoleManager.NameColorOthers.Add(ColorOf);
    }
    private bool Guard(MurderInfo info)
    {
        if (!Has(info.AttemptKiller) || !Has(info.AttemptTarget)) return false;
        info.GuardPower = System.Math.Max(1, info.KillPower);
        return true;
    }
    private bool AreMates(PlayerControl seer, PlayerControl seen) => seen != null && seer.PlayerId != seen.PlayerId && Has(seer) && Has(seen);
    private string Mark(PlayerControl seer, PlayerControl seen, bool isMeeting) => AreMates(seer, seen) ? Colored("δ") : "";
    private string ColorOf(PlayerControl seer, PlayerControl seen, string color) => AreMates(seer, seen) ? "#c6a768" : color;
    public override void CheckWin(GameOverReason reason)
    {
        if (!InUse || CustomWinnerHolder.WinnerTeam is CustomWinner.Default or CustomWinner.None or CustomWinner.Draw or CustomWinner.Crewmate or CustomWinner.Impostor) return;
        if (!Holders.Any(IsWinner)) return;
        foreach (var pc in Holders) if (!pc.IsLovers()) Win(pc);
    }
}

/// <summary>双子・三つ子。互いに相手が分かり、設定で一緒に死んだり勝ったりする</summary>
public sealed class SiblingsAddOn : HamoAddOn
{
    private readonly int size;
    private readonly string followKey, winKey;
    private OptionItem optionMad, optionNeutral, optionFollow, optionWin;
    private readonly List<byte[]> groups = new();
    private readonly HashSet<byte[]> followed = new();
    public SiblingsAddOn(CustomRoles role, string color, int size, string followKey, string winKey)
        : base(role, AddOnGroup.Neutral, color, flags: RoleFlags.NeedsSeenNames | RoleFlags.FirstWriteAddOn)
    {
        this.size = size;
        this.followKey = followKey;
        this.winKey = winKey;
    }
    protected override IntegerValueRule CountRule => new(1, 15 / size, 1);
    protected override bool ByTeam => false;
    protected override void SetupOwnOptions()
    {
        optionMad = Bool("CanAssingMadmate", false);
        optionNeutral = Bool("CanAssingCantKillNeutral", false);
        optionFollow = Bool(followKey, false);
        optionWin = Bool(winKey, false);
    }
    protected override void Init()
    {
        groups.Clear();
        followed.Clear();
    }
    protected override bool CanHave(PlayerControl pc)
    {
        if (pc.Is(CustomRoles.BakeCat) || pc.Is(CustomRoleTypes.Impostor) || pc.Is(CustomRoles.Twins) || pc.Is(CustomRoles.Triplets)) return false;
        if (pc.Is(CustomRoleTypes.Madmate)) return optionMad.GetBool();
        return !pc.Is(CustomRoleTypes.Neutral) || (optionNeutral.GetBool() && pc.GetRoleClass() is not IKiller { CanKill: true });
    }
    public override void Assign(List<PlayerControl> players)
    {
        var list = players.Where(CanHave).OrderBy(_ => IRandom.Instance.Next(1 << 20)).ToList();
        for (int n = Role.GetRealCount(); n > 0 && list.Count >= size; n--)
        {
            var group = list.Take(size).ToList();
            list.RemoveRange(0, size);
            groups.Add(group.Select(pc => pc.PlayerId).ToArray());
            foreach (var pc in group) LAddOnAssign.Give(pc, Role, true);
        }
        if (groups.Count > 0) CustomRoleManager.MarkOthers.Add(Mark);
    }
    private string Mark(PlayerControl seer, PlayerControl seen, bool isMeeting)
    {
        if (seen == null || seen.PlayerId == seer.PlayerId || !Has(seen)) return "";
        bool mates = groups.Any(g => g.Contains(seer.PlayerId) && g.Contains(seen.PlayerId));
        return mates || !seer.IsAlive() ? Colored($"({Utils.GetRoleName(Role)})") : "";
    }
    public void Follow()
    {
        if (groups.Count == 0 || !AmongUsClient.Instance.AmHost || !optionFollow.GetBool() || !GameStates.IsInGame) return;
        foreach (var group in groups.ToArray())
        {
            // 双子は片方が、三つ子は 2 人が死んだら、残った 1 人が後を追う
            var fallen = group.Where(id => !Utils.GetPlayerById(id).IsAlive()).ToList();
            if (fallen.Count < size - 1 || !followed.Add(group)) continue;
            var dead = Utils.GetPlayerById(fallen[^1]);
            foreach (var pc in group.Select(id => Utils.GetPlayerById(id)))
            {
                if (!pc.IsAlive()) continue;
                if (dead != null) pc.SetRealKiller(dead);
                if (GameStates.IsMeeting || GameStates.InMeetingWindow) MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.FollowingSuicide, pc.PlayerId);
                else
                {
                    PlayerState.GetByPlayerId(pc.PlayerId).DeathReason = CustomDeathReason.FollowingSuicide;
                    Kill.Suicide(pc);
                }
            }
        }
    }
    public override void CheckWin(GameOverReason reason)
    {
        if (!InUse || !optionWin.GetBool()) return;
        foreach (var group in groups)
        {
            var pcs = group.Select(id => Utils.GetPlayerById(id)).Where(pc => pc != null).ToList();
            if (!pcs.Any(IsWinner)) continue;
            foreach (var pc in pcs) Win(pc);
        }
    }
}
