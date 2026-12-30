using System;
using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Modules.GuestMods;

/// MOD の役職 1 人分。L が配る合図を、その MOD の形で渡して答えを返す
public abstract class GuestInstance
{
    public virtual void Add() { }
    public virtual void Remove() { }
    public virtual void FixedUpdate(PlayerControl player) { }
    public virtual void ApplyOptions(IGameOptions opt) { }
    public virtual bool CanUseKillButton => false;
    public virtual bool CanVent => false;
    public virtual bool CanSabotage => false;
    public virtual float KillCooldown => Options.DefaultKillCooldown;
    /// true = 殺してよい。false = 殺さない (自分で殺した時も false)
    public virtual bool CheckKill(MurderInfo info) => true;
    public virtual void Killed(MurderInfo info) { }
    public virtual bool Attacked(MurderInfo info) => true;
    public virtual void Died(MurderInfo info) { }
    public virtual bool CheckShapeshift(PlayerControl target, ref bool animate) => true;
    public virtual void Shapeshifted(PlayerControl target) { }
    public virtual bool CheckVanish(ref float killCooldown, ref bool resetAbility) => true;
    public virtual bool UsesPet => false;
    public virtual void Pet() { }
    public virtual bool EnterVent(PlayerPhysics physics, int vent) => true;
    public virtual void Report(PlayerControl reporter, NetworkedPlayerInfo target) { }
    public virtual void MeetingStart() { }
    public virtual void AfterMeeting() { }
    public virtual bool TaskDone(PlayerControl player) => true;
    public virtual bool Vote(PlayerControl target) => true;
    public virtual string Progress(bool comms) => "";
    public virtual string Mark(PlayerControl seer, PlayerControl seen, bool meeting) => "";
    public virtual string Lower(PlayerControl seer, PlayerControl seen, bool meeting, bool hud) => "";
    public virtual string Suffix(PlayerControl seer, PlayerControl seen, bool meeting) => "";
}

public class GuestRole : RoleBase, IUsePetButton
{
    private readonly GuestMod mod;
    protected readonly GuestInstance Inner;
    private readonly string name;

    public GuestRole(SimpleRoleInfo info, PlayerControl player, GuestMod mod, Func<PlayerControl, GuestInstance> create)
        : base(info, player, info.IsDesyncImpostor ? () => HasTask.False : null)
    {
        this.mod = mod;
        name = info.RoleName.Key();
        mod.Start();
        Inner = create(player);
        Holdings.SubscribeShared<Action<PlayerControl>>(CustomRoleManager.OnFixedUpdateOthers, GuestHub.Tick);
    }

    protected T Ask<T>(Func<T> call, T fallback, string what)
    {
        if (!mod.Started) return fallback;
        try
        {
            mod.Mirror();
            var answer = call();
            mod.PullWinner();
            return answer;
        }
        catch (Exception e) { GuestHub.Failed(name + "." + what, e); return fallback; }
    }
    protected void Tell(Action call, string what) => Ask(() => { call(); return true; }, true, what);

    public override void Add() => Tell(Inner.Add, "Add");
    public override void OnDestroy() => Tell(Inner.Remove, "Remove");
    public override void OnFixedUpdate(PlayerControl player) => Tell(() => Inner.FixedUpdate(player), "FixedUpdate");
    public override void ApplyGameOptions(IGameOptions opt) => Tell(() => Inner.ApplyOptions(opt), "ApplyOptions");
    public override bool OnCheckMurderAsTarget(MurderInfo info) => Ask(() => Inner.Attacked(info), true, "Attacked");
    public override void OnMurderPlayerAsTarget(MurderInfo info) => Tell(() => Inner.Died(info), "Died");
    public override bool OnCheckShapeshift(PlayerControl target, ref bool animate)
    {
        bool shown = animate;
        var ok = Ask(() => Inner.CheckShapeshift(target, ref shown), true, "CheckShapeshift");
        animate = shown;
        return ok;
    }
    public override void OnShapeshift(PlayerControl target) => Tell(() => Inner.Shapeshifted(target), "Shapeshifted");
    public override bool OnCheckVanish(ref float killCooldown, ref bool canResetAbilityCooldown)
    {
        var (kill, reset) = (killCooldown, canResetAbilityCooldown);
        var ok = Ask(() => Inner.CheckVanish(ref kill, ref reset), true, "CheckVanish");
        (killCooldown, canResetAbilityCooldown) = (kill, reset);
        return ok;
    }
    bool IUsePetButton.UsesPet => Ask(() => Inner.UsesPet, false, "UsesPet");
    public void OnPet() => Tell(Inner.Pet, "Pet");
    public override bool OnEnterVent(PlayerPhysics physics, int ventId) => Ask(() => Inner.EnterVent(physics, ventId), true, "EnterVent");
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target) => Tell(() => Inner.Report(reporter, target), "Report");
    public override void OnStartMeeting() => Tell(Inner.MeetingStart, "MeetingStart");
    public override void AfterMeetingTasks() => Tell(Inner.AfterMeeting, "AfterMeeting");
    public override bool OnCompleteTask() => Ask(() => Inner.TaskDone(Player), true, "TaskDone");
    public override bool CheckVoteAsVoter(PlayerControl votedFor) => Ask(() => Inner.Vote(votedFor), true, "Vote");
    public override string GetProgressText(bool comms = false) => Ask(() => Inner.Progress(comms), "", "Progress");
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false) => Ask(() => Inner.Mark(seer, seen ?? seer, isForMeeting), "", "Mark");
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false) => Ask(() => Inner.Lower(seer, seen ?? seer, isForMeeting, isForHud), "", "Lower");
    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false) => Ask(() => Inner.Suffix(seer, seen ?? seer, isForMeeting), "", "Suffix");

    // キルを持つ役職の答え。IKiller を名乗るかは役職の種類で決まるので、下の 2 つの型が使う
    protected bool AskCanKill() => Ask(() => Inner.CanUseKillButton, false, "CanKill");
    protected float AskCooldown() => Ask(() => Inner.KillCooldown, Options.DefaultKillCooldown, "KillCooldown");
    protected bool AskVent() => Ask(() => Inner.CanVent, false, "CanVent");
    protected bool AskSabotage() => Ask(() => Inner.CanSabotage, false, "CanSabotage");
    protected void AskKill(MurderInfo info)
    {
        var target = info.AttemptTarget;
        bool ok = Ask(() => Inner.CheckKill(info), true, "CheckKill");
        // MOD が自分で殺した後に L がもう 1 度殺さない
        if (!ok || !target.IsAlive()) info.DoKill = false;
        GuestHub.Said($"{name}: キルの確認 {info.AttemptKiller.PlayerId} -> {target.PlayerId} = {info.DoKill && info.CanKill}");
    }
    protected void TellKilled(MurderInfo info)
    {
        mod.KillTimerSet(info.AttemptKiller.PlayerId, -1f);
        Tell(() => Inner.Killed(info), "Killed");
    }
}

public sealed class GuestKiller : GuestRole, IKiller
{
    public GuestKiller(SimpleRoleInfo info, PlayerControl player, GuestMod mod, Func<PlayerControl, GuestInstance> create) : base(info, player, mod, create) { }
    public bool CanUseKillButton() => AskCanKill();
    public float CalculateKillCooldown() => AskCooldown();
    public bool CanUseImpostorVentButton() => AskVent();
    public bool CanUseSabotageButton() => AskSabotage();
    public void OnCheckMurderAsKiller(MurderInfo info) => AskKill(info);
    public void OnMurderPlayerAsKiller(MurderInfo info) => TellKilled(info);
}

public sealed class GuestImpostor : GuestRole, IImpostor
{
    public GuestImpostor(SimpleRoleInfo info, PlayerControl player, GuestMod mod, Func<PlayerControl, GuestInstance> create) : base(info, player, mod, create) { }
    public bool CanUseKillButton() => AskCanKill();
    public float CalculateKillCooldown() => AskCooldown();
    public bool CanUseImpostorVentButton() => AskVent();
    public bool CanUseSabotageButton() => AskSabotage();
    public void OnCheckMurderAsKiller(MurderInfo info) => AskKill(info);
    public void OnMurderPlayerAsKiller(MurderInfo info) => TellKilled(info);
}
