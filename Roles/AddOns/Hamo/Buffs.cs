using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Core;
using TownOfHostL.Modules;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.AddOns.Hamo;

public sealed class SpeedingAddOn : HamoAddOn
{
    public SpeedingAddOn() : base(CustomRoles.Speeding, AddOnGroup.Buff, "#33ccff", "∈") { }
    protected override void SetupOwnOptions() => AddOnValues.SetupShared(Role);
    protected override void OnGiven(byte playerId)
    {
        PlayerSpeed.Add(playerId, nameof(CustomRoles.Speeding), AddOnValues.Of(Utils.GetPlayerById(playerId), Role, AddOnValues.Speed)?.GetFloat() ?? 0.5f);
        PlayerGameOptionsSender.SetDirty(playerId);
    }
}

/// <summary>ドアを開けると、その部屋のドアを全部開ける (DoorsSystemTypePatch から)</summary>
public sealed class OpenerAddOn : HamoAddOn
{
    public OpenerAddOn() : base(CustomRoles.Opener, AddOnGroup.Buff, "#007bbb", "п") { }
}

public sealed class MoonAddOn : HamoAddOn
{
    public MoonAddOn() : base(CustomRoles.Moon, AddOnGroup.Buff, "#ffff33", "э") { }
    protected override bool CanHave(PlayerControl pc) => !pc.Is(CustomRoleTypes.Impostor);
    protected override void ApplyOptions(PlayerControl pc, IGameOptions opt)
    {
        // 停電の間、本編の客は視界を 1/5 にする。ライティングが同じ事をする人には重ねない
        if (!Utils.IsActive(SystemTypes.Electrical) || (pc.Is(CustomRoles.AddLight) && AddLight.DisableLightOut)) return;
        opt.SetFloat(FloatOptionNames.CrewLightMod, opt.GetFloat(FloatOptionNames.CrewLightMod) * 5f);
    }
}

/// <summary>キルの力が 2 になり、ふつうの守りを破る (CustomRoleManager.OnCheckMurder から)</summary>
public sealed class PowerfulAddOn : HamoAddOn
{
    public PowerfulAddOn() : base(CustomRoles.Powerful, AddOnGroup.Buff, "#f08e39", "∠") { }
    protected override bool CanHave(PlayerControl pc) => IsKiller(pc);
}

public sealed class MagicHandAddOn : HamoAddOn
{
    private OptionItem optionDistance;
    public MagicHandAddOn() : base(CustomRoles.MagicHand, AddOnGroup.Buff, "#dea785", "ж") { }
    protected override bool CanHave(PlayerControl pc) => IsKiller(pc);
    protected override void SetupOwnOptions()
        => optionDistance = Choice("KillRenge", new[] { "KDShort", "KDMidium", "KDLong" }, 2);
    protected override void ApplyOptions(PlayerControl pc, IGameOptions opt) => opt.SetInt(Int32OptionNames.KillDistance, optionDistance.GetValue());
}

/// <summary>死ぬと、死因が全員に見える (KnowDeathReason から)</summary>
public sealed class MedicalrecordAddOn : HamoAddOn
{
    public MedicalrecordAddOn() : base(CustomRoles.Medicalrecord, AddOnGroup.Buff, "#8D9BA6", "Ｍ") { }
}

public sealed class SerialAddOn : HamoAddOn
{
    private OptionItem optionCooldown;
    public SerialAddOn() : base(CustomRoles.Serial, AddOnGroup.Buff, "#ff1919", "∂") { }
    protected override bool CanHave(PlayerControl pc) => IsKiller(pc);
    protected override void SetupOwnOptions() => optionCooldown = Float("KillCooldown", new(0f, 180f, 0.5f), 25f, OptionFormat.Seconds);
    public void AdjustKillCooldown(PlayerControl pc)
    {
        if (Has(pc)) Main.AllPlayerKillCooldown[pc.PlayerId] = Mathf.Min(Main.AllPlayerKillCooldown[pc.PlayerId], optionCooldown.GetFloat());
    }
}

/// <summary>キルクールが短い代わりに、キルできる時に誰かと一緒にいすぎると勝手にキルする</summary>
public sealed class BerserkerAddOn : HamoAddOn
{
    private const float Interval = 0.2f;
    private OptionItem optionCooldown, optionTime, optionAccumulate;
    private readonly Dictionary<(byte killer, byte target), float> together = new();
    private readonly Dictionary<byte, float> readyAt = new();
    private readonly Dictionary<byte, float> nextCheck = new();

    public BerserkerAddOn() : base(CustomRoles.BerserkerAddon, AddOnGroup.Buff, "#ff1919", "Bk") { }
    protected override bool CanHave(PlayerControl pc) => IsKiller(pc);
    protected override void SetupOwnOptions()
    {
        optionCooldown = Float("BerserkerKillCooldown", new(2.5f, 60f, 2.5f), 15f, OptionFormat.Seconds);
        optionTime = Float("BerserkerAutoKillTime", new(0f, 30f, 1f), 10f, OptionFormat.Seconds);
        optionAccumulate = Bool("BerserkerAccumulate", false);
    }
    protected override void Init() => Clear();
    private void Clear()
    {
        together.Clear();
        readyAt.Clear();
        nextCheck.Clear();
    }
    protected override void OnGiven(byte playerId) => CustomRoleManager.OnFixedUpdateOthers.Add(Tick);
    public override void OnMeetingStart()
    {
        readyAt.Clear();
        if (!optionAccumulate.GetBool()) together.Clear();
    }
    public void AdjustKillCooldown(PlayerControl pc)
    {
        if (Has(pc)) Main.AllPlayerKillCooldown[pc.PlayerId] = optionCooldown.GetFloat();
    }
    public void OnKill(byte killerId)
    {
        if (!InUse) return;
        foreach (var key in together.Keys.Where(k => k.killer == killerId).ToList()) together.Remove(key);
        readyAt.Remove(killerId);
    }

    private void Tick(PlayerControl killer)
    {
        if (!AmongUsClient.Instance.AmHost || !Playing || killer == null || !Has(killer)) return;
        var id = killer.PlayerId;
        var now = Time.time;
        if (now < nextCheck.GetValueOrDefault(id)) return;
        nextCheck[id] = now + Interval;
        if (!killer.IsAlive() || killer.inVent || !killer.CanUseKillButton()) return;
        if (!readyAt.TryGetValue(id, out var ready))
            readyAt[id] = ready = now + Main.AllPlayerKillCooldown.GetValueOrDefault(id, optionCooldown.GetFloat());
        if (now < ready) return;

        var distance = NormalGameOptionsV12.KillDistances[Mathf.Clamp(Main.RealOptionsData.GetInt(Int32OptionNames.KillDistance), 0, 2)];
        foreach (var target in Main.AllAlivePlayerControls.ToArray())
        {
            if (target.PlayerId == id || target.inVent || (IsImpostorSide(killer) && target.Is(CustomRoleTypes.Impostor))) continue;
            var key = (id, target.PlayerId);
            if (Vector2.Distance(killer.GetTruePosition(), target.GetTruePosition()) > distance)
            {
                if (!optionAccumulate.GetBool()) together.Remove(key);
                continue;
            }
            together[key] = together.GetValueOrDefault(key) + Interval;
            if (together[key] < optionTime.GetFloat()) continue;
            together.Remove(key);
            readyAt.Remove(id);
            Logger.Info($"{killer.GetNameWithRole()} が {target.GetNameWithRole()} を勝手にキル", "BerserkerAddon");
            CustomRoleManager.OnCheckMurder(killer, target);
            return;
        }
    }
}

/// <summary>人が多いか日が浅いうちは、キルを守る</summary>
public sealed class AbsorbAddOn : HamoAddOn
{
    private OptionItem optionGuards, optionDay, optionPlayers;
    private readonly Dictionary<byte, int> left = new();
    public AbsorbAddOn() : base(CustomRoles.Absorb, AddOnGroup.Buff, "#434981", "Г") { }
    protected override void SetupOwnOptions()
    {
        optionGuards = Int("AddGuardCount", 1, 10, 1, OptionFormat.Times);
        optionDay = Int("AbsorbDisableDay", 0, 30, 3, OptionFormat.day, zeroIsOff: true);
        optionPlayers = Int("AbsorbDisablePlayerCount", 0, 15, 6, OptionFormat.Players, zeroIsOff: true);
    }
    protected override void Init() => left.Clear();
    protected override void OnGiven(byte playerId)
    {
        left.TryAdd(playerId, optionGuards.GetInt());
        CustomRoleManager.AddKillGuard(90, Guard);
    }
    private bool Guard(MurderInfo info)
    {
        var target = info.AttemptTarget;
        if (info.KillPower > 1 || !Has(target) || left.GetValueOrDefault(target.PlayerId) <= 0) return false;
        bool works = (optionPlayers.GetInt() > 0 && Main.AllAlivePlayerControls.Count() > optionPlayers.GetInt())
            || (optionDay.GetInt() > 0 && MeetingStates.Day < optionDay.GetInt());
        if (!works) return false;
        left[target.PlayerId]--;
        info.GuardPower = 1;
        return true;
    }
}

/// <summary>1 度だけキルを耐え、決めたターンの会議の後に死ぬ。ほかの守りを使い切ってから働く</summary>
public sealed class ToughGuyAddOn : HamoAddOn
{
    private OptionItem optionTurns, optionNotify;
    private readonly Dictionary<byte, int> guardedDay = new();
    private readonly HashSet<byte> done = new(), toTell = new();
    public ToughGuyAddOn() : base(CustomRoles.ToughGuy, AddOnGroup.Buff, "#c08a4a", "Tg") { }
    protected override void SetupOwnOptions()
    {
        optionTurns = Int("ToughGuyTurns", 0, 99, 1, OptionFormat.Turns);
        optionNotify = Bool("ToughGuyNotify", true);
    }
    protected override void Init()
    {
        guardedDay.Clear();
        done.Clear();
        toTell.Clear();
    }
    protected override void OnGiven(byte playerId) => CustomRoleManager.AddKillGuard(110, Guard);
    private bool Guard(MurderInfo info)
    {
        var target = info.AttemptTarget;
        if (info.KillPower > 1 || !Has(target) || !done.Add(target.PlayerId)) return false;
        guardedDay[target.PlayerId] = MeetingStates.Day;
        if (optionNotify.GetBool()) toTell.Add(target.PlayerId);
        info.GuardPower = 1;
        return true;
    }
    public override void OnMeetingStart()
    {
        foreach (var id in toTell) Announce(Translator.GetString("ToughGuyGuardedMessage"), id);
        toTell.Clear();
        foreach (var (id, day) in guardedDay.ToList())
        {
            if (MeetingStates.Day - day + 1 < Mathf.Max(1, optionTurns.GetInt())) continue;
            guardedDay.Remove(id);
            if (Utils.GetPlayerById(id).IsAlive()) MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Suicide, id);
        }
    }
}

/// <summary>キルされても死なずに、別の役職に変わる。気付くまで本人には知らせない</summary>
public sealed class DamudoAddOn : HamoAddOn
{
    private OptionItem optionAction, optionKillKiller, optionKillDelay, optionAware, optionAwareTask, optionAwareKill, optionAwareTurn;
    private readonly HashSet<byte> aware = new(), revealed = new();
    private readonly HashSet<(byte seer, byte seen)> knows = new();
    public DamudoAddOn() : base(CustomRoles.Damudo, AddOnGroup.Buff, "#cccccc", "◈") { }
    protected override bool Unaware => true;
    protected override void SetupOwnOptions()
    {
        optionAction = Choice("DamudoCurseAction", new[] { "Damudo.CurseImpostor", "Damudo.CurseMadmate", "Damudo.CurseTakeKillerRole" }, 0);
        optionKillKiller = Bool("DamudoCurseKillKiller", false);
        optionKillDelay = Float("DamudoCurseKillDelay", new(0f, 20f, 2.5f), 0f, OptionFormat.Seconds, optionKillKiller);
        optionAware = Bool("DamudoCanAwareness", false);
        optionAwareTask = Int("DamudoAwarenessTask", 0, 15, 0, under: optionAware, zeroIsOff: true);
        optionAwareKill = Int("DamudoAwarenessKill", 0, 14, 0, under: optionAware, zeroIsOff: true);
        optionAwareTurn = Int("DamudoAwarenessTurn", 0, 15, 0, OptionFormat.Turns, optionAware, zeroIsOff: true);
    }
    protected override void Init()
    {
        aware.Clear();
        revealed.Clear();
        knows.Clear();
    }
    protected override void OnGiven(byte playerId)
    {
        CustomRoleManager.AddKillGuard(105, Guard);
        CustomRoleManager.MarkOthers.Add(Mark);
        CustomRoleManager.EveryoneNeedsSeenNamesOthers.Add(AnyRevealed);
    }
    private bool AnyRevealed() => revealed.Count > 0;
    private string Mark(PlayerControl seer, PlayerControl seen, bool isMeeting) => revealed.Contains((seen ?? seer).PlayerId) ? Colored("◈") : "";
    /// <summary>キルした人には、変わった後の役職が見える</summary>
    public bool ShowsRole(PlayerControl seer, PlayerControl seen) => InUse && knows.Contains((seer.PlayerId, seen.PlayerId)) && seer.GetCountTypes() == seen.GetCountTypes();

    private CustomRoles NewRole(PlayerControl killer) => optionAction.GetValue() switch
    {
        1 => CustomRoles.Madmate,
        // 1 人しかいない前提の役職や、途中から始められない役職は写さない (そのままキルを通す)
        2 => killer.GetCustomRole() switch
        {
            CustomRoles.CountKiller or CustomRoles.DoppelGanger or CustomRoles.GrimReaper or CustomRoles.Egoist or CustomRoles.Arsonist
                or CustomRoles.CurseMaker or CustomRoles.Missioneer or CustomRoles.Banker or CustomRoles.SchrodingerCat => CustomRoles.NotAssigned,
            var role => role,
        },
        _ => CustomRoles.Impostor,
    };

    private bool Guard(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;
        if (!Has(target) || killer.PlayerId == target.PlayerId) return false;
        var role = NewRole(killer);
        if (role == CustomRoles.NotAssigned) return false;
        info.CanKill = false;
        bool teamChanged = LAddOnAssign.TeamOf(target) != TeamOf(role);
        Take(target.PlayerId);
        aware.Remove(target.PlayerId);
        if (teamChanged) revealed.Add(target.PlayerId);
        knows.Add((killer.PlayerId, target.PlayerId));
        killer.RpcProtectedMurderPlayer(target);
        Utils.AddGameLog("Damudo", string.Format(Translator.GetString("DamudoLog"), target.ColoredName(), Utils.ColorString(Utils.GetRoleColor(role), Utils.GetRoleName(role))));
        // キルの処理が終わってから役職を替える
        _ = new LateTask(() => { if (target.IsAlive()) target.RpcChangeRole(role); }, 0.2f, "Damudo.Change");
        if (optionKillKiller.GetBool())
            _ = new LateTask(() => { if (GameStates.IsInTask && !MeetingStates.MeetingCalled && killer.IsAlive()) Kill.Suicide(killer); }, 0.3f + optionKillDelay.GetFloat(), "Damudo.Curse");
        return true;
    }
    private static int TeamOf(CustomRoles role) => role.IsImpostorTeam() ? 1 : role.IsNeutral() ? 2 : 0;

    public override void OnTask(PlayerControl pc) => CheckAware(pc);
    public void OnKill(PlayerControl pc) => CheckAware(pc);
    public override void OnMeetingStart() { foreach (var pc in Holders) CheckAware(pc); }
    private void CheckAware(PlayerControl pc)
    {
        if (!optionAware.GetBool() || !Has(pc) || !pc.IsAlive() || aware.Contains(pc.PlayerId)) return;
        var state = PlayerState.GetByPlayerId(pc.PlayerId);
        bool ok = (optionAwareTask.GetInt() is > 0 and var tasks && state.GetTaskState().CompletedTasksCount >= tasks)
            || (optionAwareKill.GetInt() is > 0 and var kills && state.GetKillCount(true) >= kills)
            || (optionAwareTurn.GetInt() is > 0 and var turns && MeetingStates.Day >= turns);
        if (!ok) return;
        aware.Add(pc.PlayerId);
        Utils.SendMessage(Translator.GetString("DamudoAwakened"), pc.PlayerId, Title);
    }
}

/// <summary>会議の後、会議の前にいた所から始まる</summary>
public sealed class AntiTeleporterAddOn : HamoAddOn
{
    private readonly Dictionary<byte, Vector2> positions = new();
    public AntiTeleporterAddOn() : base(CustomRoles.AntiTeleporter, AddOnGroup.Buff, "#793838", "＠") { }
    protected override void Init() => positions.Clear();
    public override void OnReport(PlayerControl reporter, NetworkedPlayerInfo body)
    {
        positions.Clear();
        foreach (var pc in Holders)
        {
            if (!pc.IsAlive() || pc.onLadder || pc.inMovingPlat || pc.MyPhysics.Animations.IsPlayingAnyLadderAnimation()) continue;
            positions[pc.PlayerId] = pc.GetTruePosition();
        }
    }
    public override void AfterMeeting(int endedDay)
    {
        // エアシップは、湧く所を選んだ後に戻す。選ばない人のために、後でもう一度見る
        if (positions.Count > 0) _ = new LateTask(() => { foreach (var id in positions.Keys.ToArray()) Return(id); }, GameMap.IsAirship ? 15f : 2.5f, "AntiTeleporter");
    }
    public void Return(byte playerId)
    {
        if (!positions.Remove(playerId, out var position) || !GameStates.IsInTask || MeetingStates.MeetingCalled) return;
        var pc = Utils.GetPlayerById(playerId);
        if (pc.IsAlive()) pc.RpcSnapTo(FindFree(position), force: true);
    }
    /// <summary>しまったドアの中などを避ける</summary>
    private static Vector2 FindFree(Vector2 at)
    {
        at += new Vector2(0f, 0.36f);
        if (IsFree(at)) return at;
        for (float r = 0.2f; r <= 0.8f; r += 0.2f)
            for (int i = 0; i < 8; i++)
            {
                var p = at + r * new Vector2(Mathf.Cos(i * Mathf.PI / 4f), Mathf.Sin(i * Mathf.PI / 4f));
                if (IsFree(p)) return p;
            }
        return at;
    }
    private static bool IsFree(Vector2 p) => Physics2D.OverlapCircle(p, 0.18f, Constants.ShipAndAllObjectsMask) == null;
}

/// <summary>インポスターとマッドメイトに 2 人以上で付き、互いに仲間だと分かる</summary>
public sealed class ConnectingAddOn : HamoAddOn
{
    public ConnectingAddOn() : base(CustomRoles.Connecting, AddOnGroup.Buff, "#96514d", "Ψ", RoleFlags.NeedsSeenNames) { }
    protected override IntegerValueRule CountRule => new(2, 15, 1);
    protected override int MinimumHolders => 2;
    protected override bool CanHave(PlayerControl pc) => IsImpostorSide(pc) || pc.Is(CustomRoles.WolfBoy);
    protected override void OnGiven(byte playerId) => CustomRoleManager.MarkOthers.Add(Mark);
    private string Mark(PlayerControl seer, PlayerControl seen, bool isMeeting)
    {
        if (seen == null || seen.PlayerId == seer.PlayerId || !seen.Is(Role)) return "";
        if (!seer.IsAlive()) return Colored("Ψ");
        // 狼少年は仲間ではないので、本人からも相手からも見えない
        return seer.Is(Role) && !seer.Is(CustomRoles.WolfBoy) && !seen.Is(CustomRoles.WolfBoy) ? Colored("Ψ") : "";
    }
}

public sealed class ComorbidityAddOn : HamoAddOn
{
    private OptionItem optionTurn;
    public ComorbidityAddOn() : base(CustomRoles.Comorbidity, AddOnGroup.Buff, "#54c7bd", "Cm") { }
    protected override void SetupOwnOptions() => optionTurn = Int("ComorbidityStartTurn", 1, 30, 4, OptionFormat.Turns);
    public override void CheckWin(GameOverReason reason)
    {
        if (MeetingStates.Day < optionTurn.GetInt()) return;
        foreach (var pc in Holders) if (pc.IsAlive()) Win(pc);
    }
}

/// <summary>決めた属性をまとめて付ける</summary>
public sealed class StackAddOn : HamoAddOn
{
    private const int Slots = 10;
    private readonly List<FilterOptionItem> addOns = new();
    public StackAddOn() : base(CustomRoles.Stack, AddOnGroup.Buff, "#b55f47", "Sk") { }
    protected override void SetupOwnOptions()
    {
        for (int i = 0; i < Slots; i++)
        {
            var o = new FilterOptionItem("StackAddons", 0, TabGroup.Addons, false, addon: true, notassing: NotGivable);
            o.SetParent(Parent);
            o.SetKeyName($"StackAddon{i}");
            addOns.Add(o);
        }
        FilterOptionItem.LinkCollapsed(", ", "StackAddons.Hint", addOns.ToArray());
    }
    private static CustomRoles[] notGivable;
    private static CustomRoles[] NotGivable()
        => notGivable ??= AddOnList.All.Where(a => a.Group is not (AddOnGroup.Buff or AddOnGroup.Debuff) || a.Role is CustomRoles.Stack or CustomRoles.Connecting
            or CustomRoles.Bipolar or CustomRoles.Exposure or CustomRoles.Mistletoe).Select(a => a.Role).ToArray();
    protected override void OnGiven(byte playerId)
    {
        var pc = Utils.GetPlayerById(playerId);
        if (pc == null) return;
        foreach (var addOn in addOns.Select(o => o.GetRole()).Where(r => r != CustomRoles.NotAssigned && !pc.Is(r)).Distinct())
        {
            if (System.Array.Find(HamoAddOns.All, a => a.Role == addOn) is { } hamo && !hamo.Suits(pc)) continue;
            PlayerState.GetByPlayerId(playerId).SetSubRole(addOn);
        }
    }
}
