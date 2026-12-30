using System;
using System.Linq;
using UnityEngine;
using Hazel;
using AmongUs.GameOptions;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Core;

public abstract class RoleBase : IDisposable
{
    public PlayerControl Player { get; private set; }
    public bool UsedAbilityButton { get; private set; }
    public void MarkAbilityButtonUsed()
    {
        if (UsedAbilityButton) return;
        UsedAbilityButton = true;
        if (Player != null && MeetingStates.Day > 1) Utils.NotifyRoles(SpecifySeer: Player);
    }
    protected bool HidesUsage(bool isForHud) => !isForHud && UsedAbilityButton && MeetingStates.Day > 1;
    public readonly PlayerState MyState;
    public readonly TaskState MyTaskState;
    protected Func<HasTask> hasTasks;
    public HasTask HasTasks => hasTasks.Invoke();
    public bool IsTaskFinished => MyTaskState.IsTaskFinished;
    public bool HasAbility { get; protected set; }
    public RoleBase(
        SimpleRoleInfo roleInfo,
        PlayerControl player,
        Func<HasTask> hasTasks = null,
        bool? hasAbility = null
    )
    {
        Player = player;
        this.hasTasks = hasTasks ?? (roleInfo.CustomRoleType == CustomRoleTypes.Crewmate ? () => HasTask.True : () => HasTask.False);
        HasAbility = hasAbility ?? roleInfo.BaseRoleType.Invoke() is
            RoleTypes.Shapeshifter or
            RoleTypes.Phantom or
            RoleTypes.Engineer or
            RoleTypes.Scientist or
            RoleTypes.Tracker or
            RoleTypes.GuardianAngel or
            RoleTypes.CrewmateGhost or
            RoleTypes.ImpostorGhost;

        MyState = PlayerState.GetByPlayerId(player.PlayerId);
        MyTaskState = MyState.GetTaskState();

        CustomRoleManager.AllActiveRoles.Add(Player.PlayerId, this);
    }
#pragma warning disable CA1816
    public void Dispose()
    {
        // 後始末の例外で登録が残ると、同じ人の次の役職が作れなくなる (AllActiveRoles.Add が重複で落ちる)
        var playerId = Player.PlayerId;
        IsGone = true;
        TownOfHostL.Modules.RoleMerge.Detach(playerId);
        try { OnDestroy(); }
        catch (Exception ex) { Logger.Exception(ex, $"{GetType().Name}.OnDestroy {playerId}"); }
        Holdings.Release($"{GetType().Name} {playerId}");
        DoubleTrigger.Forget(playerId);
        CustomRoleManager.AllActiveRoles.Remove(playerId);
        Player = null;
    }
#pragma warning restore CA1816
    private RoleHoldings holdings;
    protected RoleHoldings Holdings => holdings ??= new(this);
    public bool IsGone { get; private set; }
    protected static void DestroyInnerRole(RoleBase inner)
    {
        if (inner == null || inner.IsGone) return;
        inner.IsGone = true;
        try { inner.OnDestroy(); }
        catch (Exception ex) { Logger.Exception(ex, $"{inner.GetType().Name}.OnDestroy (inner)"); }
        inner.Holdings.Release($"{inner.GetType().Name} (inner)");
    }
    internal static RoleBase MakeExtra(SimpleRoleInfo roleInfo, PlayerControl player)
    {
        CustomRoleManager.AllActiveRoles.Remove(player.PlayerId, out var main);
        try { return roleInfo.CreateInstance(player); }
        finally
        {
            CustomRoleManager.AllActiveRoles.Remove(player.PlayerId);
            if (main != null) CustomRoleManager.AllActiveRoles[player.PlayerId] = main;
        }
    }
    internal static void DropExtra(RoleBase role) => DestroyInnerRole(role);
    protected LateTask After(Action action, float seconds, string name = "", LateTaskUntil until = LateTaskUntil.RoleGone,
        [System.Runtime.CompilerServices.CallerFilePath] string callerFile = "", [System.Runtime.CompilerServices.CallerLineNumber] int callerLine = 0)
        => new(action, seconds, name, this, until, callerFile, callerLine);
    protected RoleBase CreateInnerRole(SimpleRoleInfo roleInfo)
    {
        CustomRoleManager.AllActiveRoles.Remove(Player.PlayerId);
        try { return roleInfo.CreateInstance(Player); }
        finally { CustomRoleManager.AllActiveRoles[Player.PlayerId] = this; }
    }
    public bool Is(PlayerControl player)
    {
        return player.PlayerId == Player.PlayerId;
    }
    public virtual void Add()
    { }
    public virtual void OnDestroy()
    { }
    public virtual bool CanUseAbilityButton() => true;
    public virtual void ApplyGameOptions(IGameOptions opt)
    { }

    public virtual bool OnCheckMurderAsTarget(MurderInfo info) => true;
    public virtual bool OnCheckPressAsTarget(MurderInfo info) => true;

    public virtual void OnMurderPlayerAsTarget(MurderInfo info)
    { }

    public virtual bool CanDesyncShapeshift => false;

    public virtual bool OnCheckShapeshift(PlayerControl target, ref bool animate) => true;

    public virtual void OnShapeshift(PlayerControl target)
    { }

    public virtual bool OnCheckVanish(ref float killCooldown, ref bool canResetAbilityCooldown) => true;

    public virtual void OnFixedUpdate(PlayerControl player)
    { }

    public virtual void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    { }

    public virtual void OnRevived() { }

    /// <returns>falseを返すとベントから追い出されます</returns>
    public virtual bool OnEnterVent(PlayerPhysics physics, int ventId) => true;

    public virtual void OnStartMeeting()
    { }

    public virtual bool CheckVoteAsVoter(PlayerControl votedFor) => true;

    public virtual (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional) => (null, null, true);

    public virtual void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    { }

    public virtual void AfterMeetingTasks()
    { }

    public virtual bool OnCompleteTask() => true;

    public virtual bool IsClumsy => false;
    public virtual bool CountsForGameEnd => true;
    public virtual bool IsInfoPoor => false;
    public virtual bool RevengesOnExile => false;
    public virtual bool CanRevengeOn(PlayerControl candidate) => true;
    public virtual bool? PicksRevengeTarget(PlayerControl candidate) => null;
    public virtual bool KnowsRoleColorOf(PlayerControl target, bool isMeeting) => false;
    public virtual bool KnowsRoleOf(PlayerControl seen, bool isMeeting) => false;
    public virtual bool ShowsRoleTo(PlayerControl seer, bool isMeeting) => false;
    public virtual bool HidesNameColorInMeeting(PlayerControl target) => false;
    public virtual bool ShowsRoleColorToAll(bool isMeeting) => false;
    public virtual bool SeesNamesInMushroomMixup => false;
    public virtual bool ShowsTaskProgressToAll => false;
    public virtual bool KeepsOwnNameInSyncColorMeeting => false;

    public virtual bool OnInvokeSabotage(SystemTypes systemType) => true;

    public virtual bool OnSabotage(PlayerControl player, SystemTypes systemType) => true;

    public virtual bool NeedsSeenNames => false;

    public virtual bool WinsWithBaseTeam => true;


    public virtual void OverrideDisplayRoleNameAsSeen(PlayerControl seer, bool isMeeting, ref TownOfHostL.Core.RoleNameView view)
    { }
    public virtual void OverrideDisplayRoleNameAsSeer(PlayerControl seen, bool isMeeting, ref TownOfHostL.Core.RoleNameView view)
    { }
    public virtual void OverrideShowMainRoleText(ref Color roleColor, ref string roleText)
    { }
    public virtual CustomRoles? DisplayedRole => null;
    public void ApplyShownMainRole(ref Color roleColor, ref string roleText)
    {
        if (DisplayedRole is CustomRoles shown)
        {
            roleColor = Utils.GetRoleColor(shown);
            roleText = Utils.GetRoleName(shown);
        }
        OverrideShowMainRoleText(ref roleColor, ref roleText);
    }
    public virtual string GetRoleKey(bool infoLong) => null;
    public virtual void OverrideProgressTextAsSeer(PlayerControl seen, ref bool enabled, ref string text)
    { }
    public virtual string GetProgressText(bool comms = false) => "";
    public virtual int? UsesRemaining => null;
    public virtual bool StealOneUse() => false;
    public virtual bool UsesOnKillButton => !HasAbility;
    public virtual bool UsesOnPetButton => this is Interfaces.IUsePetButton { UsesPet: true } && !HasAbility;
    public virtual string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false) => "";
    public virtual string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false) => "";
    public virtual string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false) => "";

    public virtual string GetAbilityButtonText() => DefaultAbilityButtonText(Player.Data.Role.Role) ?? "Invalid";

    public static string DefaultAbilityButtonText(RoleTypes role)
    {
        StringNames? str = role switch
        {
            RoleTypes.Engineer => StringNames.VentAbility,
            RoleTypes.Scientist => StringNames.VitalsAbility,
            RoleTypes.Tracker => StringNames.TrackerAbility,
            RoleTypes.Shapeshifter => StringNames.ShapeshiftAbility,
            RoleTypes.Phantom => StringNames.PhantomAbility,
            RoleTypes.GuardianAngel => StringNames.ProtectAbility,
            RoleTypes.ImpostorGhost or RoleTypes.CrewmateGhost => StringNames.HauntAbilityName,
            _ => null
        };
        return str.HasValue ? GetString(str.Value) : null;
    }

    protected static AudioClip GetIntroSound(RoleTypes roleType)
    {
        foreach (var role in RoleManager.Instance.AllRoles)
        {
            if (role.Role == roleType)
            {
                return role.IntroSound;
            }
        }
        return null;
    }

    public virtual bool CallJudgeVote(PlayerControl voter, PlayerControl votefor, ref byte ExilePlayerid) => false;

    public virtual void OnAddedMidGame() { }
    public virtual void OnIntroEnd() { }
    public virtual void OnShowRole(IntroCutscene intro) { }
    public virtual void OnSpawn(bool initialState = false) { }
    public virtual void OnPlayerDead(PlayerControl player) { }
    public virtual void OnAfterMeetingDeath(CustomDeathReason reason) { }
    public virtual void OnPlayerLeft(byte playerId) { }
    public virtual void CheckWinner(GameOverReason reason) { }

    public virtual bool CanClickUseVentButton => true;
    public virtual bool CanVentMoving(PlayerPhysics physics, int ventId) => true;
    public virtual void OnVentilationSystemUpdate(PlayerControl user, VentilationSystem.Operation operation, int ventId) { }

    public virtual void OnFixSabotage(PlayerControl player, SystemTypes systemType, byte amount) { }
    public virtual void AfterSabotage(SystemTypes systemType) { }

    public virtual bool CanTask() => Utils.HasTasks(PlayerControl.LocalPlayer.Data, false);

    public virtual string MeetingAddMessage() => "";
    public virtual bool CheckAnyVote(byte votedForId, PlayerControl voter) => true;
    public virtual bool VotingResults(ref NetworkedPlayerInfo exiled, ref bool isTie, System.Collections.Generic.Dictionary<byte, int> vote, byte[] mostVotedPlayers, bool clearAndExile) => false;
    public virtual bool CancelReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target, ref DontReportReason reason) => false;
    public virtual RoleTypes? AfterMeetingRole => null;
    public virtual RoleTypes? CurrentSelfRole => null;

    public virtual CustomRoles TellResults(PlayerControl seer) => CustomRoles.NotAssigned;
    public virtual void OverrideProgressTextAsSeen(PlayerControl seer, ref bool enabled, ref string text) { }

    public enum DontReportReason
    {
        None,
        wait,
        NonReport,
        Transparent,
        CantUseButton,
        Eat,
        Other,
        Impostor,
        Jiangshi,
    }

    protected enum GeneralOption
    {
        Cooldown,
        KillCooldown,
        CanVent,
        ImpostorVision,
        CanUseSabotage,
        CanCreateMadmate,
        VentCooldown,
        VentMaxTime,
        TaskTrigger,
        CanCreateSideKick,
        Duration,
        cantaskcount,
        MeetingMaxTime,
        PlayShapeAnimate,
        TaskAwakening,
        AwakeningTaskcount,
        AbilityAwakening,
        OptionCount,
        EngineerInVentCooldown,
        CanUseActiveComms,
    }
}
