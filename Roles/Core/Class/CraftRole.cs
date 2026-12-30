using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles;

public class CraftRole : RoleBase, IUsePetButton, IAdditionalWinner, IKillFlashSeeable, IDeathReasonSeeable
{
    public static readonly SimpleRoleInfo RoleInfo = CraftRoles.Register();

    private const float Reach = 2.2f, HasteRate = 1.5f, SlowRate = 0.5f;

    private sealed class State
    {
        public CraftPowerSet Set;
        public float Left;
        public int Used, Shown;
        public bool Spent => Set.MaxUses > 0 && Used >= Set.MaxUses;
    }

    protected readonly CraftSlot Slot;
    private readonly State[] powers;
    private readonly HashSet<byte> knownRoles = new(), knownTeams = new(), arrows = new();
    private readonly List<(float at, Action end)> running = new();
    private readonly List<(State power, byte target)> afterMeeting = new();
    private static readonly Dictionary<byte, byte> guarded = new();
    private int shield, bonusVotes;
    private float guardUntil;
    private bool votedThisMeeting;
    private Vector3? bodyAt;
    protected int Kills;
    protected bool KeepKillCooldown;

    public CraftRole(CraftSlot slot, PlayerControl player)
        : base(slot.Info, player, () => slot.HasTasks ? slot.Team == CustomRoleTypes.Crewmate ? HasTask.True : HasTask.ForRecompute : HasTask.False)
    {
        Slot = slot;
        powers = slot.Powers.Where(p => p.Power != CraftPower.None).Select(p => new State { Set = p, Left = p.Cooldown }).ToArray();
        shield = slot.Shield;
    }

    [Attributes.GameModuleInitializer]
    public static void Init() => guarded.Clear();

    public override void Add()
    {
        Slot.Tuning.Start(Player.PlayerId, "CraftRole");
        if (powers.Any(p => p.Set.Power == CraftPower.GuardOther)) CustomRoleManager.AddKillGuard(50, TryGuardOther);
    }

    private static bool TryGuardOther(MurderInfo info)
    {
        if (!guarded.Remove(info.AttemptTarget.PlayerId)) return false;
        info.GuardPower = Math.Max(1, info.KillPower);
        return true;
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(Slot.ImpostorVision);
        if (Slot.CanKill) return;
        var vent = powers.FirstOrDefault(p => p.Set.When == CraftWhen.Vent);
        AURoleOptions.EngineerCooldown = vent != null ? Mathf.Max(0f, vent.Set.Cooldown) : 0f;
        AURoleOptions.EngineerInVentMaxTime = 0f;
    }

    bool IUsePetButton.UsesPet => Uses(CraftWhen.Pet);
    string IUsePetButton.PetButtonText => NameFor(CraftWhen.Pet);
    void IUsePetButton.OnPet() => Fire(CraftWhen.Pet, null);

    private bool Uses(CraftWhen when) => powers.Any(p => p.Set.When == when);
    protected string NameFor(CraftWhen when) => powers.FirstOrDefault(p => p.Set.When == when)?.Set.Name;
    protected bool CanFire(CraftWhen when) => powers.Any(p => p.Set.When == when && !p.Spent);
    protected float CooldownFor(CraftWhen when) => powers.Where(p => p.Set.When == when && !p.Spent).Select(p => (float)p.Set.Cooldown).DefaultIfEmpty(200f).Min();

    protected bool Fire(CraftWhen when, PlayerControl given)
    {
        if (!AmongUsClient.Instance.AmHost || GameEndChecker.EndingStarted) return false;
        bool any = false;
        foreach (var p in powers)
        {
            if (p.Set.When != when || p.Spent || when is CraftWhen.Pet or CraftWhen.Vent && p.Left > 0f) continue;
            bool done;
            try { done = Do(p, given, when); }
            catch (Exception e) { Logger.Exception(e, "CraftRole"); continue; }
            Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} {when} {p.Set.Power} {(done ? "ok" : "相手なし")}", "CraftRole");
            if (!done) continue;
            any = true;
            p.Used++;
            p.Left = p.Set.Cooldown;
        }
        if (any)
        {
            if (when is CraftWhen.Phantom or CraftWhen.Pet or CraftWhen.Vent) RPC.PlaySound(Player.PlayerId, Sounds.TaskComplete);
            Utils.NotifyRoles(SpecifySeer: Player);
        }
        return any;
    }

    private bool SameSide(PlayerControl other) => Slot.Team switch
    {
        CustomRoleTypes.Crewmate => other.Is(CustomRoleTypes.Crewmate),
        CustomRoleTypes.Neutral => false,
        _ => other.Is(CustomRoleTypes.Impostor) || other.Is(CustomRoleTypes.Madmate),
    };

    private bool Fits(CraftPower power, PlayerControl pc) => power switch
    {
        CraftPower.Kill => !(Slot.IsImpostor && pc.Is(CustomRoleTypes.Impostor)),
        CraftPower.SeeRole => !knownRoles.Contains(pc.PlayerId),
        CraftPower.SeeTeam => !knownTeams.Contains(pc.PlayerId),
        CraftPower.GuardOther => !guarded.ContainsKey(pc.PlayerId),
        _ => true,
    };

    private IEnumerable<PlayerControl> Others() => Main.AllAlivePlayerControls.Where(p => p.PlayerId != Player.PlayerId && !TownOfHostL.Core.CustomNetObject.Is(p) && !TempGhost.IsGhost(p));

    private PlayerControl Pick(CraftPower power, PlayerControl given, CraftWhen when)
    {
        if (given != null) return given.IsAlive() && given.PlayerId != Player.PlayerId && Fits(power, given) ? given : null;
        var all = Others().Where(p => Fits(power, p)).ToList();
        if (when is CraftWhen.Task or CraftWhen.AllTasks or CraftWhen.Round) return all.Count > 0 ? all[IRandom.Instance.Next(all.Count)] : null;
        var from = Player.GetTruePosition();
        return all.Where(p => !p.inVent && !p.onLadder && !p.inMovingPlat)
            .Select(p => (p, at: p.GetTruePosition()))
            .Where(p => Vector2.Distance(from, p.at) <= Reach && (when == CraftWhen.Vent || !PhysicsHelpers.AnyNonTriggersBetween(from, (p.at - from).normalized, Vector2.Distance(from, p.at), Constants.ShipAndObjectsMask)))
            .OrderBy(p => Vector2.Distance(from, p.at)).Select(p => p.p).FirstOrDefault();
    }

    private static bool WorksInMeeting(CraftPower p) => p is CraftPower.Kill or CraftPower.Punish or CraftPower.SeeRole or CraftPower.SeeTeam or CraftPower.GuardOther or CraftPower.ExtraVote;

    private bool Do(State p, PlayerControl given, CraftWhen when)
    {
        var power = p.Set.Power;
        bool meeting = GameStates.IsMeeting;
        if (meeting && !WorksInMeeting(power))
        {
            if (power == CraftPower.Meeting) return false;
            afterMeeting.Add((p, given ? given.PlayerId : byte.MaxValue));
            return true;
        }
        PlayerControl target = null;
        if (power is CraftPower.Kill or CraftPower.Punish or CraftPower.SeeRole or CraftPower.SeeTeam or CraftPower.GuardOther or CraftPower.Freeze)
        {
            target = Pick(power, given, when);
            if (target == null) return false;
        }
        switch (power)
        {
            case CraftPower.Kill: return KillBy(target, meeting);
            case CraftPower.Punish:
                if (!SameSide(target)) return KillBy(target, meeting);
                PlayerState.GetByPlayerId(Player.PlayerId).DeathReason = CustomDeathReason.Misfire;
                if (meeting) MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Misfire, Player.PlayerId);
                else Kill.Suicide(Player);
                return true;
            case CraftPower.SeeRole:
                knownRoles.Add(target.PlayerId);
                if (meeting) Utils.SendMessage(string.Format(GetString("CraftRole.SawRole"), target.ColoredName(), Utils.GetRoleColorAndName(target.GetCustomRole())), Player.PlayerId);
                return true;
            case CraftPower.SeeTeam:
                knownTeams.Add(target.PlayerId);
                if (meeting) Utils.SendMessage(string.Format(GetString("CraftRole.SawTeam"), target.ColoredName(), TeamName(target)), Player.PlayerId);
                return true;
            case CraftPower.GuardOther:
                guarded[target.PlayerId] = Player.PlayerId;
                return true;
            case CraftPower.GuardSelf:
                guardUntil = Time.time + p.Set.Seconds;
                return true;
            case CraftPower.Haste:
                Speed(new[] { Player }, HasteRate, p.Set.Seconds);
                return true;
            case CraftPower.Freeze:
                Speed(new[] { target }, 0f, p.Set.Seconds);
                return true;
            case CraftPower.SlowAll:
                Speed(Others().Where(o => !(Slot.IsImpostor && o.Is(CustomRoleTypes.Impostor))).ToArray(), SlowRate, p.Set.Seconds);
                return true;
            case CraftPower.Dark:
                Darken(Others().Where(o => !(Slot.IsImpostor && o.Is(CustomRoleTypes.Impostor))).ToArray(), p.Set.Seconds);
                return true;
            case CraftPower.WarpVent: return Warp(when, ToVent);
            case CraftPower.Swap: return Warp(when, SwapPlace);
            case CraftPower.FindAll:
                foreach (var o in Others())
                {
                    arrows.Add(o.PlayerId);
                    TargetArrow.Add(Player.PlayerId, o.PlayerId);
                }
                Until(p.Set.Seconds, ClearArrows);
                return true;
            case CraftPower.FindBody:
                if (DeadBodyEraser.FindNearestBody(Player.GetTruePosition(), 999f) is not { } found) return false;
                ClearBody();
                bodyAt = found.transform.position;
                GetArrow.Add(Player.PlayerId, bodyAt.Value);
                return true;
            case CraftPower.EraseBody:
                if (DeadBodyEraser.FindNearestBody(Player.GetTruePosition(), Reach) is not { } body) return false;
                DeadBodyEraser.Erase(body.ParentId);
                return true;
            case CraftPower.Repair: return RepairAll();
            case CraftPower.Meeting:
                if (!Player.IsAlive()) return false;
                After(() => { if (Player.IsAlive() && GameStates.IsInTask && !GameStates.IsMeeting) ReportDeadBodyPatch.ExReportDeadBody(Player, null, false); }, 0.3f, "CraftRole.Meeting");
                return true;
            case CraftPower.ExtraVote:
                bonusVotes++;
                return true;
            case CraftPower.KillReady:
                if (this is not IKiller) return false;
                KeepKillCooldown = true;
                After(() => { if (Player.IsAlive() && !GameStates.IsMeeting) Player.SetKillCooldown(0.1f, ForceProtect: true); }, when == CraftWhen.Kill ? 0.4f : 0.1f, "CraftRole.KillReady");
                return true;
        }
        return false;
    }

    private bool KillBy(PlayerControl target, bool meeting)
    {
        if (meeting)
        {
            target.SetRealKiller(Player);
            MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Kill, target.PlayerId);
            return true;
        }
        if (Player.IsAlive()) return Kill.Attempt(Player, target);
        target.SetRealKiller(Player);
        PlayerState.GetByPlayerId(target.PlayerId).DeathReason = CustomDeathReason.Revenge;
        return Kill.Suicide(target);
    }

    private static string TeamName(PlayerControl pc) => TeamColor(pc) is var c ? $"<color={c}>{GetString("CustomRoleTypes." + pc.GetCustomRole().GetCustomRoleTypes())}</color>" : "";
    private static string TeamColor(PlayerControl pc) => pc.GetCustomRole().GetCustomRoleTypes() switch
    {
        CustomRoleTypes.Impostor => "#ff1919",
        CustomRoleTypes.Madmate => "#ff7f50",
        CustomRoleTypes.Neutral => "#ffe14d",
        _ => "#8cffff",
    };

    private void Until(float seconds, Action end) => running.Add((Time.time + seconds, end));

    private void Speed(PlayerControl[] who, float rate, float seconds)
    {
        var key = $"CraftRole.{Player.PlayerId}.{rate}";
        foreach (var pc in who)
        {
            if (rate <= 0f) Holdings.Freeze(pc.PlayerId, key);
            else Holdings.MultiplySpeed(pc.PlayerId, key, rate);
            pc.MarkDirtySettings();
        }
        Until(seconds, () =>
        {
            foreach (var pc in who)
            {
                if (!pc) continue;
                Holdings.RemoveSpeed(pc.PlayerId, key);
                pc.MarkDirtySettings();
            }
        });
    }

    private void Darken(PlayerControl[] who, float seconds)
    {
        void Set(bool dark)
        {
            foreach (var pc in who)
            {
                if (!pc || PlayerState.GetByPlayerId(pc.PlayerId) is not { } state) continue;
                state.IsBlackOut = dark;
                pc.MarkDirtySettings();
            }
        }
        Set(true);
        Until(seconds, () => Set(false));
    }

    private bool Warp(CraftWhen when, Action move)
    {
        if (!Player.IsAlive()) return false;
        if (when != CraftWhen.Vent && !Player.inVent)
        {
            if (Player.onLadder || Player.inMovingPlat) return false;
            move();
            return true;
        }
        After(() =>
        {
            if (!Player.IsAlive() || GameStates.IsMeeting) return;
            if (Player.inVent) Player.MyPhysics.RpcBootFromVent(Vent.currentVent != null && Player.AmOwner ? Vent.currentVent.Id : NearestVent().Id);
            After(() => { if (Player.IsAlive() && !GameStates.IsMeeting) move(); }, 0.6f, "CraftRole.Warp", LateTaskUntil.Death | LateTaskUntil.Meeting);
        }, 0.5f, "CraftRole.LeaveVent", LateTaskUntil.Death | LateTaskUntil.Meeting);
        return true;
    }

    private Vent NearestVent() => ShipStatus.Instance.AllVents.OrderBy(v => Vector2.Distance(v.transform.position, Player.GetTruePosition())).First();

    private void ToVent()
    {
        var vents = ShipStatus.Instance.AllVents;
        if (vents.Length > 0) Player.RpcSnapTo((Vector2)vents[IRandom.Instance.Next(vents.Length)].transform.position + new Vector2(0f, 0.3636f), force: true);
    }

    private void SwapPlace()
    {
        var all = Others().Where(p => !p.inVent && !p.walkingToVent && !p.onLadder && !p.inMovingPlat).ToList();
        if (all.Count == 0) return;
        var other = all[IRandom.Instance.Next(all.Count)];
        Vector2 mine = Player.transform.position, theirs = other.transform.position;
        Player.RpcSnapTo(theirs, force: true);
        other.RpcSnapTo(mine, force: true);
    }

    private bool RepairAll()
    {
        var ship = ShipStatus.Instance;
        bool any = false;
        void Fix(SystemTypes type, params int[] amounts)
        {
            if (!ship.Systems.ContainsKey(type) || !Utils.IsActive(type)) return;
            foreach (int a in amounts) ship.UpdateSystem(type, Player, (byte)a);
            any = true;
        }
        Fix(SystemTypes.Reactor, ReactorSystemType.ClearCountdown);
        Fix(SystemTypes.Laboratory, ReactorSystemType.ClearCountdown);
        Fix(SystemTypes.LifeSupp, LifeSuppSystemType.ClearCountdown);
        Fix(SystemTypes.HeliSabotage, (int)HeliSabotageSystem.Tags.FixBit, (int)HeliSabotageSystem.Tags.FixBit | 1);
        if (ship.Systems.ContainsKey(SystemTypes.Comms))
        {
            if (ship.Systems[SystemTypes.Comms].TryCast<HqHudSystemType>() != null) Fix(SystemTypes.Comms, (int)HqHudSystemType.Tags.FixBit, (int)HqHudSystemType.Tags.FixBit | 1);
            else Fix(SystemTypes.Comms, 0);
        }
        if (ship.Systems.ContainsKey(SystemTypes.Electrical) && Utils.IsActive(SystemTypes.Electrical) && ship.Systems[SystemTypes.Electrical].TryCast<SwitchSystem>() is { } lights)
        {
            lights.ActualSwitches = lights.ExpectedSwitches;
            lights.IsDirty = true;
            any = true;
        }
        return any;
    }

    private void ClearArrows()
    {
        foreach (var id in arrows) TargetArrow.Remove(Player.PlayerId, id);
        arrows.Clear();
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    private void ClearBody()
    {
        if (bodyAt.HasValue) GetArrow.Remove(Player.PlayerId, bodyAt.Value);
        bodyAt = null;
    }

    private void EndAll()
    {
        var all = running.ToArray();
        running.Clear();
        foreach (var (_, end) in all) end();
        guardUntil = 0f;
        ClearBody();
    }

    public override void OnDestroy() => EndAll();

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        for (int i = running.Count - 1; i >= 0; i--)
        {
            if (Time.time < running[i].at) continue;
            var end = running[i].end;
            running.RemoveAt(i);
            end();
        }
        if (!Player.IsAlive() || !GameStates.IsInTask || GameStates.IsMeeting || GameStates.Intro) return;
        bool show = false;
        foreach (var p in powers)
        {
            if (p.Left <= 0f || p.Spent || p.Set.When is not (CraftWhen.Pet or CraftWhen.Vent)) continue;
            p.Left -= Time.fixedDeltaTime;
            int now = Seconds(p);
            if (now == p.Shown || now > 5 && now % 5 != 0) continue;
            p.Shown = now;
            show = true;
        }
        if (show && !Player.AmOwner) Utils.NotifyRoles(SpecifySeer: Player);
    }

    private static int Seconds(State p) => Math.Max(0, (int)Math.Ceiling(p.Left));

    public override void OnSpawn(bool initialState = false) => After(StartRound, 1f, "CraftRole.Round", LateTaskUntil.Death | LateTaskUntil.Meeting);

    private void StartRound()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || !GameStates.IsInTask) return;
        var waiting = afterMeeting.ToArray();
        afterMeeting.Clear();
        foreach (var (p, id) in waiting)
        {
            var target = id == byte.MaxValue ? null : Utils.GetPlayerById(id);
            try { Do(p, target && target.IsAlive() ? target : null, CraftWhen.Vote); }
            catch (Exception e) { Logger.Exception(e, "CraftRole"); }
        }
        if (Uses(CraftWhen.Round)) Fire(CraftWhen.Round, null);
        else if (waiting.Length > 0) Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target) => EndAll();

    public override void OnStartMeeting()
    {
        EndAll();
        votedThisMeeting = false;
    }

    public override void AfterMeetingTasks()
    {
        bonusVotes = 0;
        if (powers.Any(p => p.Set.Power == CraftPower.GuardOther))
            foreach (var id in guarded.Where(g => g.Value == Player.PlayerId).Select(g => g.Key).ToArray()) guarded.Remove(id);
        foreach (var p in powers) p.Left = p.Set.Cooldown;
    }

    public override bool OnEnterVent(PlayerPhysics physics, int ventId)
    {
        if (Is(physics.myPlayer) && Uses(CraftWhen.Vent)) Fire(CraftWhen.Vent, null);
        return true;
    }

    public override bool OnCompleteTask()
    {
        if (!Player.IsAlive()) return true;
        Fire(CraftWhen.Task, null);
        if (!IsTaskFinished) return true;
        Fire(CraftWhen.AllTasks, null);
        if (Slot.WinsByTasks) Win();
        return true;
    }

    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || votedThisMeeting || votedForId == Player.PlayerId || !Uses(CraftWhen.Vote) || !SelfVoteManager.Canuseability()) return true;
        var target = Utils.GetPlayerById(votedForId);
        if (target == null || !target.IsAlive()) return true;
        votedThisMeeting = true;
        Fire(CraftWhen.Vote, target);
        return true;
    }

    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        var (to, votes, cast) = base.ModifyVote(voterId, sourceVotedForId, isIntentional);
        if (voterId == Player.PlayerId && bonusVotes > 0) votes = (votes ?? 1) + bonusVotes;
        return (to, votes, cast);
    }

    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        if (info.IsSuicide || info.GuardPower >= info.KillPower) return true;
        if (Time.time < guardUntil) info.GuardPower = Math.Max(1, info.KillPower);
        else if (shield > 0)
        {
            shield--;
            info.GuardPower = Math.Max(1, info.KillPower);
        }
        return true;
    }

    public override void OnMurderPlayerAsTarget(MurderInfo info)
    {
        var killer = info.AttemptKiller;
        if (info.IsSuicide || !Uses(CraftWhen.Died) || killer == null || killer.PlayerId == Player.PlayerId) return;
        After(() => { if (GameStates.IsInTask && !GameStates.IsMeeting) Fire(CraftWhen.Died, killer); }, 0.4f, "CraftRole.Died");
    }

    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (!AmongUsClient.Instance.AmHost || !Slot.WinsByExile || Player.PlayerId != exiled.PlayerId) return;
        if (CustomWinnerHolder.ResetAndSetAndChWinner((CustomWinner)Slot.Role, exiled.PlayerId)) DecidedWinner = true;
    }

    protected void Win()
    {
        if (AmongUsClient.Instance.AmHost && CustomWinnerHolder.ResetAndSetAndChWinner((CustomWinner)Slot.Role, Player.PlayerId)) CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);
    }

    public bool CheckWin(ref CustomRoles winnerRole) => Slot.WinsAlive && Player.IsAlive();
    public bool CheckKillFlash(MurderInfo info) => Slot.SeesFlash;
    public bool CheckSeeDeathReason(PlayerControl seen) => Slot.SeesReason;

    public override CustomRoles TellResults(PlayerControl seer) => Slot.Hidden ? CustomRoles.Crewmate : CustomRoles.NotAssigned;
    public override bool KnowsRoleOf(PlayerControl seen, bool isMeeting) => knownRoles.Contains(seen.PlayerId);
    public override bool KnowsRoleColorOf(PlayerControl target, bool isMeeting) => Slot.KnowsImpostors && target.Is(CustomRoleTypes.Impostor);

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        return Is(seer) && knownTeams.Contains(seen.PlayerId) && !knownRoles.Contains(seen.PlayerId) ? $"<color={TeamColor(seen)}>◆</color>" : "";
    }

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen)) return "";
        var text = string.Concat(arrows.Where(id => Utils.GetPlayerById(id).IsAlive()).Select(id => Utils.ColorString(Main.PlayerColors.TryGetValue(id, out var c) ? (Color)c : Color.white, TargetArrow.GetArrows(seer, id))));
        if (bodyAt.HasValue) text += Utils.ColorString(Color.gray, GetArrow.GetArrows(seer, bodyAt.Value));
        return text;
    }

    public override string GetProgressText(bool comms = false)
    {
        var text = "";
        if (this is IKiller && Slot.KillLimit > 0) text += $"({Math.Max(0, Slot.KillLimit - Kills)})";
        if (Slot.WinKills > 0) text += $"[{Kills}/{Slot.WinKills}]";
        foreach (var p in powers)
        {
            var parts = new List<string>();
            if (p.Set.MaxUses > 0) parts.Add(string.Format(GetString("CraftRole.UsesLeft"), Math.Max(0, p.Set.MaxUses - p.Used)));
            if (!p.Spent && p.Set.When is CraftWhen.Pet or CraftWhen.Vent && !GameStates.IsMeeting && Player.IsAlive()) parts.Add(Seconds(p) > 0 ? $"{Seconds(p)}s" : "OK");
            if (parts.Count > 0) text += Utils.ColorString(p.Spent ? Color.gray : Slot.Info.RoleColor, $"({string.Join(" ", parts)})");
        }
        return text;
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || !Is(seen) || !Player.IsAlive() || HidesUsage(isForHud)) return "";
        var lines = powers.Where(p => !p.Spent && (isForMeeting ? p.Set.When == CraftWhen.Vote && !votedThisMeeting : p.Set.When is CraftWhen.Phantom or CraftWhen.Pet or CraftWhen.Vent)).Select(p => p.Set.Line).ToArray();
        if (lines.Length == 0) return "";
        var text = $"<color={Slot.Code}>{string.Join("\n", lines)}</color>";
        return isForHud ? text : $"<size=50%>{text}</size>";
    }
}

public sealed class CraftKiller : CraftRole, IKiller
{
    public CraftKiller(CraftSlot slot, PlayerControl player) : base(slot, player) { }

    public float CalculateKillCooldown() => CanUseKillButton() ? Slot.KillCooldown : 0f;
    public bool CanUseKillButton() => Player.IsAlive() && (Slot.KillLimit <= 0 || Kills < Slot.KillLimit);
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => Slot.CanVent;

    public bool OnCheckMurderBeforeGuards(MurderInfo info)
    {
        if (info.IsSuicide) return true;
        if (!CanUseKillButton()) return false;
        if (!Slot.Misfires || !info.AttemptTarget.Is(CustomRoleTypes.Crewmate)) return true;
        PlayerState.GetByPlayerId(Player.PlayerId).DeathReason = CustomDeathReason.Misfire;
        Kill.Suicide(Player);
        return false;
    }

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (info.IsSuicide) return;
        Kills++;
        Player.ResetKillCooldown();
        Fire(CraftWhen.Kill, null);
        if (Slot.WinKills > 0 && Kills >= Slot.WinKills) Win();
        Utils.NotifyRoles(SpecifySeer: Player);
    }
}

public class CraftImpostor : CraftRole, IImpostor
{
    public CraftImpostor(CraftSlot slot, PlayerControl player) : base(slot, player) { }

    public float CalculateKillCooldown() => CanUseKillButton() ? Slot.KillCooldown : 0f;
    public bool CanUseKillButton() => Player.IsAlive() && (Slot.KillLimit <= 0 || Kills < Slot.KillLimit);
    public bool CanUseSabotageButton() => Slot.CanSabotage;
    public bool CanUseImpostorVentButton() => Slot.CanVent;

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (info.IsSuicide) return;
        Kills++;
        Player.ResetKillCooldown();
        Fire(CraftWhen.Kill, null);
        Utils.NotifyRoles(SpecifySeer: Player);
    }
}

public sealed class CraftPhantom : CraftImpostor, IUsePhantomButton
{
    public CraftPhantom(CraftSlot slot, PlayerControl player) : base(slot, player) { }

    bool IUsePhantomButton.IsPhantomRole => CanFire(CraftWhen.Phantom);
    bool IUsePhantomButton.IsresetAfterKill => false;

    public override void ApplyGameOptions(IGameOptions opt)
    {
        base.ApplyGameOptions(opt);
        AURoleOptions.PhantomCooldown = CooldownFor(CraftWhen.Phantom);
    }

    public override bool CanUseAbilityButton() => CanFire(CraftWhen.Phantom);
    public override string GetAbilityButtonText() => NameFor(CraftWhen.Phantom) ?? base.GetAbilityButtonText();

    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        KeepKillCooldown = false;
        bool done = Fire(CraftWhen.Phantom, null);
        AdjustKillCooldown = !KeepKillCooldown;
        ResetCooldown = done;
        KeepKillCooldown = false;
        if (done) Player.MarkDirtySettings();
    }
}
