using TownOfHostL.Modules;
using System;
using System.Linq;
using System.Collections.Generic;
using HarmonyLib;
using Hazel;
using Il2CppSystem.Text;

using AmongUs.GameOptions;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Impostor;
using TownOfHostL.Roles.Neutral;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.AddOns;

using TownOfHostL.Core.Modes;
using TownOfHostL.Roles.AddOns.Hamo;

namespace TownOfHostL.Roles.Core;

public static partial class CustomRoleManager
{
    public static Type[] AllRolesClassType;
    // CustomRolesHelper の static 初期化は RoleCatalog 経由でここを引くので、この初期化から CustomRolesHelper を読まない
    public static Dictionary<CustomRoles, SimpleRoleInfo> AllRolesInfo = new();
    public static Dictionary<byte, RoleBase> AllActiveRoles = new(15);

    public static SimpleRoleInfo GetRoleInfo(this CustomRoles role) => AllRolesInfo.TryGetValue(role, out var info) ? info : null;
    public static RoleBase GetRoleClass(this PlayerControl player) => GetByPlayerId(player.PlayerId);
    public static RoleBase GetByPlayerId(byte playerId)
        => AllActiveRoles.TryGetValue(playerId, out var roleBase) && !HamoAddOns.Amnesia.Forgets(playerId) ? roleBase : null;
    public static void Do<T>(this List<T> list, Action<T> action) => list.ToArray().Do(action);
    public static Dictionary<byte, MurderInfo> CheckMurderInfos = new();
    public static bool OnCheckMurder(PlayerControl attemptKiller, PlayerControl attemptTarget, bool killerMyselfInvoke = false)
        => OnCheckMurder(attemptKiller, attemptTarget, attemptKiller, attemptTarget, killerMyselfInvoke);
    public static bool OnCheckMurder(
        PlayerControl attemptKiller, PlayerControl attemptTarget,
        PlayerControl appearanceKiller, PlayerControl appearanceTarget,
        bool killerMyselfInvoke = false)
        => OnCheckMurder(attemptKiller, attemptTarget, appearanceKiller, appearanceTarget, killerMyselfInvoke, false, 1, CustomDeathReason.Kill);
    public static bool OnCheckMurder(
        PlayerControl attemptKiller, PlayerControl attemptTarget,
        PlayerControl appearanceKiller, PlayerControl appearanceTarget,
        bool? force, bool? DontRoleAbility = false, int Killpower = 1,
        CustomDeathReason deathReason = CustomDeathReason.Kill, bool noBody = false)
    {
        if (TaskTurnFortune.TryHandleKill(attemptKiller, attemptTarget)) return false;
        var killerMyselfInvoke = force == true;
        if (Killpower == 1 && !killerMyselfInvoke && (HamoAddOns.Powerful.Has(attemptKiller) || HamoAddOns.LastNeutral.GivesPower(attemptKiller))) Killpower = 2;
        Logger.Info($"Attempt  :{attemptKiller.GetNameWithRole()} => {attemptTarget.GetNameWithRole()}", "CheckMurder");
        if (appearanceKiller != attemptKiller || appearanceTarget != attemptTarget)
            Logger.Info($"Apperance:{appearanceKiller.GetNameWithRole()} => {appearanceTarget.GetNameWithRole()}", "CheckMurder");

        var info = new MurderInfo(attemptKiller, attemptTarget, appearanceKiller, appearanceTarget, DontRoleAbility, Killpower, 0, deathReason);
        var guardianGuarded = false;

        appearanceKiller.ResetKillCooldown();

        if (!CheckMurderPatch.CheckForInvalidMurdering(info, killerMyselfInvoke)) return false;

        if (!SuddenDeath.Active && attemptKiller.GetCustomRole().IsImpostor() && attemptTarget.GetCustomRole().IsImpostor()
            && !attemptKiller.IsLoneImpostor() && !attemptTarget.IsLoneImpostor()
            && attemptKiller.GetRoleClass() is not ITeammateKiller { CanKillTeammates: true }) return false;
        if (SuddenDeath.BlocksKill(attemptKiller, attemptTarget) || RoleMoves.StopsKill(attemptKiller, attemptTarget)) return false;
        if (IsKillBlocked(attemptKiller)) return false;

        var killerRole = attemptKiller.GetRoleClass() is IKiller ? attemptKiller.GetRoleClass() : attemptKiller.Extra() ?? attemptKiller.GetRoleClass();

        if (!FirstTurnMeeting.AllowKill(info, deathReason)) return false;

        if (!killerMyselfInvoke && killerRole is IKiller && TownOfHostL.Roles.Impostor.Thief.StolenAbility.TryConsume(attemptKiller, "キル"))
        {
            attemptKiller.SetKillCooldown();
            return false;
        }

        if (killerRole is IKiller killer)
        {
            var doubleTriggerHandled = false;
            if (killer.IsKiller)
            {
                if (killerRole is Impostor.EarnestWolf earnestWolf && earnestWolf.OnCheckMurderAsEarnestWolf(info)) return true;
                if (!killerMyselfInvoke && info.DontRoleAbility is not true
                    && attemptTarget.GetRoleClass() is RoleBase pressed && !pressed.OnCheckPressAsTarget(info))
                {
                    killer.OnCheckMurderDontKill(info);
                    return false;
                }
                if (!killerMyselfInvoke && !killer.OnCheckMurderBeforeGuards(info)) return false;
                doubleTriggerHandled = DoubleTrigger.OnCheckMurderAsKiller(info);
                if (doubleTriggerHandled && !info.DoKill) return false;
                if (!CheckGuards(info, out guardianGuarded))
                {
                    killer.OnCheckMurderDontKill(info);
                    return false;
                }
            }
            else doubleTriggerHandled = DoubleTrigger.OnCheckMurderAsKiller(info);
            if (!doubleTriggerHandled && !killerMyselfInvoke)
            {
                killer.OnCheckMurderAsKiller(info);
                if (attemptKiller.Extra() is IKiller other && other != killer && info.DoKill && info.CanKill) other.OnCheckMurderAsKiller(info);
            }
            if (killer.IsKiller && ResolveGuard(info, guardianGuarded))
            {
                killer.OnCheckMurderDontKill(info);
                return false;
            }
        }
        else if (killerMyselfInvoke)
        {
            if (!CheckGuards(info, out guardianGuarded) || ResolveGuard(info, guardianGuarded)) return false;
        }
        if (ModeCatalog.IsCatchCat)
        {
            CatchCat.LeaderPlayer.OnCheckMurder(info);
            CatchCat.CatPlayer.OnCheckMurder(info);
        }

        if (info.CanKill && info.DoKill)
        {
            CheckMurderInfos[appearanceKiller.PlayerId] = info;
            if (!info.IsFakeSuicide) CheckMurderPatch.RevealVisualRoleBeforeMurder(appearanceKiller, appearanceTarget);
            if (!noBody)
            {
                TownOfHostL.Roles.Ghost.GhostNoiseSender.BeforeMurder(appearanceTarget);
                foreach (var before in BeforeMurderOthers)
                {
                    try { before(appearanceTarget); }
                    catch (Exception ex) { Logger.Exception(ex, "BeforeMurderOthers"); }
                }
            }
            bool killerIsViper = appearanceKiller.Is(RoleTypes.Viper);
            if (killerIsViper)
            {
                var capKiller = appearanceKiller;
                var capTarget = appearanceTarget;
                _ = new LateTask(() =>
                {
                    if (capKiller == null || capTarget == null) return;
                    if (!capKiller.IsAlive() || capTarget.Data == null || capTarget.Data.Disconnected || !capTarget.IsAlive())
                    {
                        if (capKiller.IsAlive() && capTarget.Data != null) capKiller.RpcFailedMurderPlayer(capTarget);
                        return;
                    }
                    Kill.Send(capKiller, capTarget, dissolveBody: false, noBody: false);
                }, 0.2f, "ViperMurderDelay");
            }
            else
            {
                var withoutBody = noBody && appearanceTarget == attemptTarget;
                var dissolveBody = !withoutBody && attemptKiller.RoleAs<IDissolvingKiller>() is IDissolvingKiller dissolver && dissolver.DissolvesBody(appearanceTarget);
                Kill.Send(appearanceKiller, appearanceTarget, dissolveBody, withoutBody);
            }
            return true;
        }
        else
        {
            if (!info.CanKill) Logger.Info($"{appearanceTarget.GetNameWithRole()}をキル出来ない。", "CheckMurder");
            if (!info.DoKill) Logger.Info($"{appearanceKiller.GetNameWithRole()}はキルしない。", "CheckMurder");
            return false;
        }
    }
    public static void OnMurderPlayer(PlayerControl appearanceKiller, PlayerControl appearanceTarget)
    {
        if (CheckMurderInfos.TryGetValue(appearanceKiller.PlayerId, out var info))
        {
            CheckMurderInfos.Remove(appearanceKiller.PlayerId);
            if (info.AppearanceTarget != appearanceTarget)
            {
                Logger.Info($"古い MurderInfo を捨てる: {info.AppearanceTarget?.PlayerId} ≠ {appearanceTarget?.PlayerId}", "OnMurderPlayer");
                info = null;
            }
        }
        if (info == null)
        {
            //CheckMurderを経由していない場合はappearanceで処理
            info = new MurderInfo(appearanceKiller, appearanceTarget, appearanceKiller, appearanceTarget);
        }

        (var attemptKiller, var attemptTarget) = info.AttemptTuple;

        Logger.Info($"Real Killer={attemptKiller.GetNameWithRole()}", "MurderPlayer");
        if (appearanceKiller != appearanceTarget) PhantomButton.OnKill(appearanceKiller);

        try { (attemptKiller.RoleAs<IKiller>())?.OnMurderPlayerAsKiller(info); }
        catch (Exception ex) { Logger.Exception(ex, "OnMurderPlayerAsKiller"); }

        try { if (attemptKiller.Extra() is IKiller other && attemptKiller.GetRoleClass() is IKiller) other.OnMurderPlayerAsKiller(info); }
        catch (Exception ex) { Logger.Exception(ex, "OnMurderPlayerAsKiller"); }
        try { attemptTarget.Extra()?.OnMurderPlayerAsTarget(info); }
        catch (Exception ex) { Logger.Exception(ex, "OnMurderPlayerAsTarget"); }
        try { attemptTarget.GetRoleClass()?.OnMurderPlayerAsTarget(info); }
        catch (Exception ex) { Logger.Exception(ex, "OnMurderPlayerAsTarget"); }

        foreach (var onMurderPlayer in OnMurderPlayerOthers.ToArray())
        {
            try { onMurderPlayer(info); }
            catch (Exception ex) { Logger.Exception(ex, "OnMurderPlayerOthers"); }
        }

        if (!info.IsMeeting) TargetDeadArrow.UpdateDeadBody();
        VentEnterTask.TaskWinCountAllComplete(attemptTarget.PlayerId);

        var targetState = PlayerState.GetByPlayerId(attemptTarget.PlayerId);
        attemptTarget.SetRealKiller(attemptKiller, true);

        targetState?.SetDead(info.DeathReason, keepExisting: true);

        Utils.CountAlivePlayers(true);

        if (attemptKiller != attemptTarget && !info.IsMeeting)
        {
            Modules.AddonRules.Fire("kill", attemptKiller, attemptTarget);
        }
        Utils.TargetDies(info);
                
        if (!AmongUsClient.Instance.IsGameOver)
        {
            Utils.SyncAllSettings();
            Utils.NotifyRoles();
        }
    }
    public static HashSet<Action<MurderInfo>> OnMurderPlayerOthers = new();

    private static Action<PlayerControl>[] fixedUpdateBuffer = new Action<PlayerControl>[8];
    public static void OnFixedUpdate(PlayerControl player)
    {
        if (GameStates.IsInTask)
        {
            player.GetRoleClass()?.OnFixedUpdate(player);
            player.Extra()?.OnFixedUpdate(player);
            if (player.AmOwner)
            {
                PortedRole.TickAll();
                RoleEvolve.Tick();
            }
            RoomTaskAssign.OnFixedUpdate(player);
            int n = OnFixedUpdateOthers.Count;
            if (n == 0) return;
            if (fixedUpdateBuffer.Length < n) fixedUpdateBuffer = new Action<PlayerControl>[n];
            OnFixedUpdateOthers.CopyTo(fixedUpdateBuffer);
            for (int i = 0; i < n; i++)
            {
                try { fixedUpdateBuffer[i](player); }
                catch (Exception ex) { Logger.Exception(ex, "OnFixedUpdateOthers"); }
            }
        }
    }
    public static HashSet<Action<PlayerControl>> OnFixedUpdateOthers = new();

    public static bool OnSabotage(PlayerControl player, SystemTypes systemType)
    {
        bool cancel = false;
        foreach (var roleClass in RoleMerge.All)
        {
            try
            {
                if (!roleClass.OnSabotage(player, systemType))
                {
                    cancel = true;
                }
            }
            catch (Exception ex) { Logger.Exception(ex, "OnSabotage"); }
        }
        return !cancel;
    }
    [GameModuleInitializer(InitializePriority.VeryHigh)]
    public static void Initialize()
    {
        AllRolesInfo.Do(kvp => kvp.Value.IsEnable = kvp.Key.IsEnable());
        AllActiveRoles.Clear();
        ClearOthers();
        CoLog.Reset();
        GmAutoPossessTiming.Reset();
        GmAutoPossessPatch.ResetLatch();
    }
    private static void ClearOthers()
    {
        MarkOthers.Clear();
        LowerOthers.Clear();
        SuffixOthers.Clear();
        NameColorOthers.Clear();
        KillBlockersOthers.Clear();
        TaskExemptionsOthers.Clear();
        EveryoneNeedsSeenNamesOthers.Clear();
        KillGuardsOthers.Clear();
        OnPlayerDeadOthers.Clear();
        OnPlayerRevivedOthers.Clear();
        CheckMurderInfos.Clear();
        OnMurderPlayerOthers.Clear();
        OnFixedUpdateOthers.Clear();
        OnEnterVentOthers.Clear();
        GameEndCountAdjustersOthers.Clear();
        InstantWinsOthers.Clear();
        BeforeMurderOthers.Clear();
        GameEndByCountHoldersOthers.Clear();
        TaskWinBlockersOthers.Clear();
        RoleHoldings.ResetShared();
    }
    public static void CreateInstance()
    {
        foreach (var pc in Main.AllPlayerControls)
        {
            try { CreateInstance(pc.GetCustomRole(), pc); }
            catch (Exception ex) { Logger.Exception(ex, $"CreateInstance {pc?.PlayerId}"); }
        }
    }
    public static void CreateInstance(CustomRoles role, PlayerControl player)
    {
        if (AllRolesInfo.TryGetValue(role, out var roleInfo))
        {
            var roleClass = roleInfo.CreateInstance(player);
            roleClass.Add();
            if (Main.introDestroyed && GameStates.IsInGame && roleClass != null)
            {
                roleClass.OnAddedMidGame();
                if (roleClass is TownOfHostL.Roles.Core.Interfaces.IUsePetButton { UsesPet: true }) TownOfHostL.Modules.PetAbility.EnsurePet(player);
            }
            if (roleClass is TownOfHostL.Roles.Core.Interfaces.ISelfVoter selfVoter) selfVoter.AddSelfVoter(player);
            if (roleClass is TownOfHostL.Roles.Core.Interfaces.IRoomTasker roomTasker) roomTasker.AddRoomTaker(player.PlayerId);
        }
        RoleMerge.Attach(player, role);
        if (player.Data.Role.Role == RoleTypes.Shapeshifter)
        {
            Main.CheckShapeshift.TryAdd(player.PlayerId, false);
        }
    }
    public static void SubRoleAdd(byte playerId, CustomRoles subRole)
        => AddOnList.Get(subRole)?.OnAdd?.Invoke(playerId);
    public static HashSet<Func<PlayerControl, PlayerControl, bool, string>> MarkOthers = new();
    public static HashSet<Func<PlayerControl, PlayerControl, bool, bool, string>> LowerOthers = new();
    public static HashSet<Func<PlayerControl, PlayerControl, bool, string>> SuffixOthers = new();
    public static string GetMarkOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        if (MarkOthers.Count == 0) return "";
        var sb = new StringBuilder(100);
        foreach (var marker in MarkOthers)
        {
            try { sb.Append(marker(seer, seen, isForMeeting)); }
            catch (Exception ex) { Logger.Exception(ex, "MarkOthers"); }
        }
        return sb.ToString();
    }
    public static string GetLowerTextOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        if (LowerOthers.Count == 0) return "";
        var sb = new System.Text.StringBuilder(100);
        foreach (var lower in LowerOthers)
        {
            try { TownOfHostL.Core.NameParts.AppendLine(sb, lower(seer, seen, isForMeeting, isForHud)); }
            catch (Exception ex) { Logger.Exception(ex, "LowerOthers"); }
        }
        return sb.ToString();
    }
    public static string GetSuffixOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        if (SuffixOthers.Count == 0) return "";
        var sb = new StringBuilder(100);
        foreach (var suffix in SuffixOthers)
        {
            try { sb.Append(suffix(seer, seen, isForMeeting)); }
            catch (Exception ex) { Logger.Exception(ex, "SuffixOthers"); }
        }
        return sb.ToString();
    }
    public static HashSet<Func<PlayerControl, PlayerControl, string, string>> NameColorOthers = new();
    public static HashSet<Func<PlayerControl, bool>> KillBlockersOthers = new();

    private static bool IsKillBlocked(PlayerControl killer)
    {
        foreach (var isBlocked in KillBlockersOthers)
        {
            try { if (isBlocked(killer)) return true; }
            catch (Exception ex) { Logger.Exception(ex, "KillBlocker"); }
        }
        return false;
    }

    public static bool AllowsDecoyKill(PlayerControl killer, PlayerControl target)
    {
        var info = new MurderInfo(killer, target, killer, target, false, 1, 0, CustomDeathReason.Kill);
        killer.ResetKillCooldown();
        return CheckMurderPatch.CheckForInvalidMurdering(info, false) && !IsKillBlocked(killer) && FirstTurnMeeting.AllowKill(info, CustomDeathReason.Kill);
    }
    public static HashSet<Func<NetworkedPlayerInfo, bool>> TaskExemptionsOthers = new();
    public static HashSet<Func<bool>> EveryoneNeedsSeenNamesOthers = new();
    private static readonly List<(int Order, Func<MurderInfo, bool> TryGuard)> KillGuardsOthers = new();
    public static void AddKillGuard(int order, Func<MurderInfo, bool> tryGuard)
    {
        if (KillGuardsOthers.Exists(g => g.TryGuard == tryGuard)) return;
        var index = KillGuardsOthers.FindIndex(g => g.Order > order);
        KillGuardsOthers.Insert(index < 0 ? KillGuardsOthers.Count : index, (order, tryGuard));
    }
    public static HashSet<Action<byte, CustomDeathReason>> OnPlayerDeadOthers = new();
    public static HashSet<Action<byte>> OnPlayerRevivedOthers = new();
    public static HashSet<Func<PlayerPhysics, int, bool>> OnEnterVentOthers = new();
    public static HashSet<Action<TownOfHostL.Core.Win.GameEndCounts>> GameEndCountAdjustersOthers = new();
    public static HashSet<Func<TownOfHostL.Core.Win.GameEndCounts, bool>> InstantWinsOthers = new();
    public static HashSet<Action<PlayerControl>> BeforeMurderOthers = new();
    public static HashSet<Func<bool>> GameEndByCountHoldersOthers = new();
    public static HashSet<Func<bool>> TaskWinBlockersOthers = new();
    public static byte ExileWrapUpPlayerId { get; private set; } = byte.MaxValue;
    public static void SetDeadByExile(byte playerId)
    {
        var state = PlayerState.GetByPlayerId(playerId);
        if (state == null) return;
        ExileWrapUpPlayerId = playerId;
        try { state.SetDead(CustomDeathReason.Vote, keepExisting: true); }
        finally { ExileWrapUpPlayerId = byte.MaxValue; }
    }
    public static void NotifyPlayerDead(byte playerId, CustomDeathReason reason)
    {
        foreach (var onDead in OnPlayerDeadOthers.ToArray())
        {
            try { onDead(playerId, reason); }
            catch (Exception ex) { Logger.Exception(ex, "OnPlayerDeadOthers"); }
        }
        if (!GameStates.IsInGame || Utils.GetPlayerById(playerId) is not PlayerControl player) return;
        var killer = PlayerState.GetByPlayerId(playerId)?.RealKiller;
        Modules.AddonRules.Fire("death", player, killer is { } k && k.Item1 != DateTime.MinValue && k.Item2 != playerId ? Utils.GetPlayerById(k.Item2) : null);
        if (reason == CustomDeathReason.Vote) Modules.AddonRules.Fire("exile", player);
        foreach (var role in RoleMerge.All)
        {
            try { role.OnPlayerDead(player); }
            catch (Exception ex) { Logger.Exception(ex, "OnPlayerDead"); }
        }
    }
    public static void NotifyPlayerLeft(byte playerId)
    {
        foreach (var role in RoleMerge.All)
        {
            try { role.OnPlayerLeft(playerId); }
            catch (Exception ex) { Logger.Exception(ex, "OnPlayerLeft"); }
        }
    }
    public static void NotifyPlayerRevived(byte playerId)
    {
        if (OnPlayerRevivedOthers.Count == 0) return;
        foreach (var onRevived in OnPlayerRevivedOthers.ToArray())
        {
            try { onRevived(playerId); }
            catch (Exception ex) { Logger.Exception(ex, "OnPlayerRevivedOthers"); }
        }
    }
    internal static bool CheckGuards(MurderInfo info, out bool guardianGuarded)
    {
        guardianGuarded = false;
        var attemptTarget = info.AttemptTarget;
        if (TryKillGuards(info)) { }
        else if (attemptTarget.GetRoleClass() is RoleBase targetRole && info.DontRoleAbility is not true)
        {
            if (!targetRole.OnCheckMurderAsTarget(info)) return false;
            if (attemptTarget.Extra() is { } second && !second.OnCheckMurderAsTarget(info)) return false;
        }
        if (info.CanKill && info.KillPower > info.GuardPower && TownOfHostL.Roles.Crewmate.Guardian.FindGuardianFor(attemptTarget.PlayerId) != null)
        {
            info.GuardPower = 1;
            guardianGuarded = true;
        }
        return true;
    }
    internal static bool ResolveGuard(MurderInfo info, bool guardianGuarded)
    {
        if (!info.CheckHasGuard()) return false;
        var (attemptKiller, attemptTarget) = info.AttemptTuple;
        info.IsGuard = true;
        info.CanKill = false;
        HamoAddOns.Surrender.OnGuarded(attemptKiller, attemptTarget);
        if (guardianGuarded)
        {
            var guardian = TownOfHostL.Roles.Crewmate.Guardian.FindGuardianFor(attemptTarget.PlayerId);
            guardian?.Sacrifice(attemptTarget);
            Utils.AddGameLog("Guardian", attemptTarget.ColoredName() + ":  " + string.Format(Translator.GetString("GuardMaster.Guard"), attemptKiller.ColoredName()));
        }
        attemptKiller.RpcProtectedMurderPlayer(attemptTarget);
        if (Options.GuardShieldArt.GetBool()) TownOfHostL.Core.RoleFx.Shield(attemptTarget.transform.position, attemptTarget.PlayerId);
        Utils.NotifyRoles();
        return true;
    }
    private static bool TryKillGuards(MurderInfo info)
    {
        foreach (var (_, tryGuard) in KillGuardsOthers)
        {
            bool guarded;
            try { guarded = tryGuard(info); }
            catch (Exception ex) { Logger.Exception(ex, "KillGuard"); guarded = false; }
            if (guarded) return true;
        }
        return false;
    }
    public static string ApplyNameColorOthers(PlayerControl seer, PlayerControl seen, string colorCode)
    {
        foreach (var overrideColor in NameColorOthers)
        {
            try { colorCode = overrideColor(seer, seen, colorCode); }
            catch (Exception ex) { Logger.Exception(ex, "NameColorOthers"); }
        }
        return colorCode;
    }
    public static void Dispose()
    {
        Logger.Info($"Dispose ActiveRoles", "CustomRoleManager");
        ClearOthers();

        AllActiveRoles.Values.ToArray().Do(roleClass => roleClass.Dispose());
    }
}
public class MurderInfo
{
    public PlayerControl AttemptKiller { get; }
    public PlayerControl AttemptTarget { get; }
    public PlayerControl AppearanceKiller { get; set; }
    public PlayerControl AppearanceTarget { get; set; }

    public bool CanKill = true;
    public bool DoKill = true;
    public bool IsAccident = false;

    public (PlayerControl killer, PlayerControl target) AttemptTuple => (AttemptKiller, AttemptTarget);
    public (PlayerControl killer, PlayerControl target) AppearanceTuple => (AppearanceKiller, AppearanceTarget);
    public bool IsSuicide => AttemptKiller.PlayerId == AttemptTarget.PlayerId;
    public bool IsFakeSuicide => AppearanceKiller.PlayerId == AppearanceTarget.PlayerId;
    public bool IsMeeting => GameStates.IsMeeting;
    public bool IsGuard = false;
    public int KillPower = 1;
    public int GuardPower = 0;
    public bool? DontRoleAbility = false;
    public UnityEngine.Vector2 killerpos;
    public CustomDeathReason DeathReason;
    public bool CheckHasGuard() => KillPower <= GuardPower;
    public bool IsCanKilling => !CheckHasGuard() && !IsSuicide && !IsFakeSuicide && DoKill && CanKill && !IsAccident;
    public MurderInfo(PlayerControl attemptKiller, PlayerControl attemptTarget, PlayerControl appearanceKiller, PlayerControl appearancetarget, bool? DontRoleAbility = false, int Killpower = 1, int guardpower = 0, CustomDeathReason deathReason = CustomDeathReason.Kill)
    {
        AttemptKiller = attemptKiller;
        AttemptTarget = attemptTarget;
        AppearanceKiller = appearanceKiller;
        AppearanceTarget = appearancetarget;
        this.DontRoleAbility = DontRoleAbility;
        killerpos = appearanceKiller.transform.position;
        KillPower = Killpower;
        GuardPower = guardpower;
        DeathReason = deathReason;
    }
}

public enum CustomRoles
{
    NotAssigned = -1,

    Crewmate = 0,
    Impostor,
    Shapeshifter,
    Phantom,
    Viper,
    NormalImpostor,
    NormalShapeshifter,
    NormalPhantom,
    NormalViper,
    CustomImpostor, EvilWatcher,
    BountyHunter,
    FireWorks,
    Mafia,
    SerialKiller,
    ShapeMaster,
    Sniper,
    Vampire,
    Witch,
    Warlock,
    Mare,
    Penguin,
    Puppeteer,
    TimeThief,
    EvilTracker,
    Stealth,
    NekoKabocha,
    Insider,
    ShapeKiller = Insider + 8,
    EvilGuesser = ShapeKiller + 5,
    SelfBomber,
    Chaser = SelfBomber + 2,
    CharismaStar,
    EvilHacker,
    Madmate = EvilHacker + 3,
    MadGuardian,
    MadSnitch,
    MadSheriff,
    MadJester = MadSheriff + 4,
    MadProxy = MadJester + 3,
    SKMadmate = MadProxy + 2,
    Engineer,
    GuardianAngel,
    Scientist,
    Tracker,
    Noisemaker,
    Detective,
    Judge,
    NormalEngineer,
    NormalScientist,
    NormalTracker,
    NormalNoisemaker,
    NormalDetective,
    NormalJudge,
    CustomCrewmate, NiceWatcher,
    Bait,
    Lighter,
    Mayor,
    SabotageMaster,
    Sheriff,
    Snitch,
    SpeedBooster,
    Trapper,
    Dictator,
    Doctor,
    Seer,
    TimeManager,
    Bakery,
    Hunter = Bakery + 3,
    Express = Hunter + 3, Blinder = Express + 4,
    FortuneTeller,
    Psychic,
    Nimrod,
    Rabbit = Nimrod + 3,
    NiceGuesser = Rabbit + 2,
    Arsonist = NiceGuesser + 3,
    Egoist,
    Jester,
    Opportunist,
    SchrodingerCat,
    SchrodingerCatKiller,
    Terrorist,
    Executioner,
    Jackal, JSidekick,
    Workaholic = JSidekick + 3,
    DarkHide,
    Lawyer = DarkHide + 3,
    Pursuer,
    God = Pursuer + 2,

    // TownOfHost-hamo から移植
    Evilgambler = God + 5, Samurai, HadouHo, Pusher, HateKiller, Framer, Surrogate, Maestro, TimeSleeper, Bomber,
    EvilLinker, Tairou, EvilBlender, Ballooner, AntiReporter, EvilAddoer, SlaveDriver, Assassin, EvilCommander,
    Magician, Evolver, Destroyer, Nova, Reloader, Whiteshark, Limiter,
    MadMagic, MadKaiser, MadAvenger, MadWorker, MadChanger,
    Sage, MeetingSheriff, Balancer, VillageChief, NiceHacker, Guardian, Walkure, King, Repeater, NiceWorkaholic,
    SheriffHadouHo, Analyzer, UltraStar, NiceAddoer, Merlin, Fanatic, Pukupuku,
    Spelunker, Tuna, Vulture, PavlovDog, PavlovOwner, PavlovDogImprint, JackalHadouHo, Tama, Onmyoji, Shikigami,
    Freeter, AntiHero, StandMaster, Stand, Zombie, JackalWolf, Eater, Spectre, SpectreFollower, SpectreImmoralist, PlagueDoctor, Muter, EvilBusker, Busker, JackalBusker,

    Dracula, SilentKiller, Stray, Hero, Sinner, Mourner, OverKiller, HomeSecurityGuard,
    TheFirstLittlePig, TheSecondLittlePig, TheThirdLittlePig,

    Berserker, Confiner, Kamikakushi, Dollmaster, Pacemaker, Truant, Gemini,
    Ghoul, EvilChainer, Ruiner, ParentWolf, ChildWolf, Sacrificer, TimeBomber,
    MadCorrode, MadCharisma, MadMayor, MadDevote, PresentThief,
    Antithesis, Melos, Yandere, Depraver, ShiftApprove, KillMe,
    LighthouseKeeper, Gambler, Drifter,
    Stargazer, Archivist, Thief, MadBanana, PoisonTaster,
    Signaler, GoPlayer, RunningMate, Stamper, Waymarker, StrayCat, Notary, Witness,
    NiceHypnotist, MadHypnotist, MovieDirector,
    MadContractor, TreasureHunter, Pacifist, NgWorder,

    // TownOfHost-hamo から戻した役職
    Null, RaccoonParent, RaccoonChild,
    DoubleKiller, Rocket, EvilMoving, Teleporter, Minimalist, Conjurer, Swooper, Spider,
    TeleportKiller, Notifier, Decrescendo, Curser, Alien, AlienHijack, SpeedStar, EvilTeller,
    ProgressKiller, Mole, Jumper, EarnestWolf, Amnesiac, Camouflager, ConnectSaver, EvilSatellite,
    ProBowler, EvilMaker, Eraser, QuickKiller, BorderKiller, Archer, UnFortuner,
    MassMurder, EvilStandMaster, BeginnerImpostor, Experiencer, Professional, VillainWolf,
    BlackVisioner, StepBomber, Infect, Survivor, HydeImp, Administer, ArchVillain,
    LonelyWolf, Clockworker, Abductor, Bloodlust, EvilButtoner, Slugger, Cleaner, Gimlet,
    BlackCat, BlackSanta, MadTeller, MadBait, MadReduced, MadTracker, MadSuicide, MadBetrayer,
    Nue, MadHacker, MadWare, MadPsycho, Hyde, MadCount, BlackMadMate, MadKind,
    MadScream, MadParasite, Infected, MadInvisible, MadSender, Santa, NiceTrapper, Moving,
    NiceTeleporter, MagicalGirl, SuspiciousTeller, NiceNekomata, Gasp, VentMaster,
    ToiletFan, TaskStar, PonkotuTeller, GuardMaster, ShrineMaiden, Comebacker, WhiteHacker, WolfBoy,
    InSender, Staff, Efficient, NiceLogger, NiceEraser, Android, AmateurTeller,
    Cakeshop, Snowman, Stolener, VentOpener, VentHunter, Walker, CandleLighter, Inspector,
    Fortuner, AllArounder, Observer, Satellite, Medium, NiceLinker, Apprentice,
    Milkman, Jailer, BoostLighter, Jizo, Jekyll, JekyllandHyde, Arcana,
    President, Locksmith, Coroner, Typewriter, Astel,
    LegendStar, Nautilus, Resulter, Corexis, Tomorrow, Reversal, Messenger, Fugitive,
    MemoryRestorer, Sender, Cupid, Autocrat, Suicider, Duelist, Remotekiller,
    Chef, JackalMafia, CountKiller, GrimReaper, Madonna, Jackaldoll, Monochromer, DoppelGanger,
    MassMedia, Chameleon, Banker, BakeCat, Emptiness, JackalAlien, CurseMaker, PhantomThief,
    Fox, Turncoat, SantaClaus, Missioneer, Strawdoll, SwitchSheriff, Fool, Chatter, BatGirl,
    Scratcher, Mermaid, Amateras, Ruler,
    Romeo, Juliet, FakeJester, Pharaoh, DarkSheriff, Monika, LoversBreaker,
    Connector, Sleeper, Daoshi, HathorSekhmet, Mario, Obolus, Flatfish, Lupin,
    Parity, Informant, LifeSaver, Driver, Braid,
    Abuser = Braid + 3, Victim, Trauma, Surmount, Catalyst, Conductor,

    // TOH-K・TOH-Pko に居て、L に無かった役職
    NoisePsychic, Shyboy, Gatekeeper, Sentry, Sweetgifter, Juggler, Predator, Siren, SmokeMaker, Soulbinder,
    SoulSlave, PokerFace, Betrayer, Dancer, Decolor, Frust, Huntman, DollBetrayer, Moira, Vanity, MadPukupuku,

    GM,

    Extra001 = 690, Extra002, Extra003, Extra004, Extra005, Extra006, Extra007, Extra008, Extra009, Extra010,
    Extra011, Extra012, Extra013, Extra014, Extra015, Extra016, Extra017, Extra018, Extra019, Extra020,
    Extra021, Extra022, Extra023, Extra024, Extra025, Extra026, Extra027, Extra028, Extra029, Extra030,
    Extra031, Extra032, Extra033, Extra034, Extra035, Extra036, Extra037, Extra038, Extra039, Extra040,
    Extra041, Extra042, Extra043, Extra044, Extra045, Extra046, Extra047, Extra048, Extra049, Extra050,
    Extra051, Extra052, Extra053, Extra054, Extra055, Extra056, Extra057, Extra058, Extra059, Extra060,
    Extra061, Extra062, Extra063, Extra064, Extra065, Extra066, Extra067, Extra068, Extra069, Extra070,
    Extra071, Extra072, Extra073, Extra074, Extra075, Extra076, Extra077, Extra078, Extra079, Extra080,
    Extra081, Extra082, Extra083, Extra084, Extra085, Extra086, Extra087, Extra088, Extra089, Extra090,
    Extra091, Extra092, Extra093, Extra094, Extra095, Extra096, Extra097, Extra098, Extra099, Extra100,
    Extra101, Extra102, Extra103, Extra104, Extra105, Extra106, Extra107, Extra108, Extra109, Extra110,
    Extra111, Extra112, Extra113, Extra114, Extra115, Extra116, Extra117, Extra118, Extra119, Extra120,
    Extra121, Extra122, Extra123, Extra124, Extra125, Extra126, Extra127, Extra128, Extra129, Extra130,
    Extra131, Extra132, Extra133, Extra134, Extra135, Extra136, Extra137, Extra138, Extra139, Extra140,
    Extra141, Extra142, Extra143, Extra144, Extra145, Extra146, Extra147, Extra148, Extra149, Extra150,
    Extra151, Extra152, Extra153, Extra154, Extra155, Extra156, Extra157, Extra158, Extra159, Extra160,
    Extra161, Extra162, Extra163, Extra164, Extra165, Extra166, Extra167, Extra168, Extra169, Extra170,
    Extra171, Extra172, Extra173, Extra174, Extra175, Extra176, Extra177, Extra178, Extra179, Extra180,
    Extra181, Extra182, Extra183, Extra184, Extra185, Extra186, Extra187, Extra188, Extra189, Extra190,
    Extra191, Extra192, Extra193, Extra194, Extra195, Extra196, Extra197, Extra198, Extra199, Extra200,
    CraftRole1, CraftRole2, CraftRole3, CraftRole4, CraftRole5, CraftRole6, CraftRole7, CraftRole8, CraftRole9, CraftRole10, CraftRole11, CraftRole12,
    MaxMain,

    ONStart = 905,

    MaxON,

    HamoModeStart = 920,
    TaskPlayerB,
    MaxHamoMode,

    CCStart = 980,
    CCRedLeader,
    CCBlueLeader,
    CCYellowLeader,
    CCNoCat,
    CCRedCat,
    CCBlueCat,
    CCYellowCat,

    MaxCC,

    HASStart = 990,
    HASFox,
    HASTroll,
    HASPortalMaker,
    HASMimic,

    MaxHAS,

    StartAddon = 1000,
    LastImpostor,
    CompleteCrew,
    Lovers,
    Workhorse,

    AddWatch,
    AddLight,
    AddSeer,
    Autopsy,
    VIP,
    Revenger,
    Management,
    TieBreaker = Management + 2,
    Loyalty,
    PlusVote,
    Guarding,

    Sunglasses = Guarding + 4,
    Clumsy,
    InfoPoor,
    NonReport,

    Archenemy,
    Guesser = Archenemy + 2,
    Locker,
    MechanicalDeafness,
    Bipolar,
    Suspect,
    MagicBarrier,
    Exposure,
    Minimum,
    Mistletoe,
    BountyGuesser,
    MadonnaLovers,
    CupidLovers,
    Jiangshi,
    Arsene,

    Ghostbuttoner,
    GhostNoiseSender,
    GhostReseter,
    GhostRumour,
    GhostFloodlight,
    GhostSaboteur,
    GhostGuardianAngel,
    GhostInfluencer,
    AsistingAngel,
    DemonicTracker,
    DemonicCrusher,
    DemonicVenter,
    DemonicSupporter,

    OneWolf, SlowStarter,
    Symbol, LastCrewmate, Inheritance, Murder, BetrayGuesser,
    LastNeutral, Amanojaku, Faction, Twins, Triplets,
    RedLovers, YellowLovers, BlueLovers, GreenLovers, WhiteLovers, PurpleLovers, OneLove,
    Speeding, Opener, Moon, Powerful, MagicHand, Serial, BerserkerAddon, Absorb, ToughGuy, Damudo, AntiTeleporter, Connecting, Comorbidity, Stack,
    Amnesia, Notvoter, Elector, Securer, Sealer, Slacker, Water, Transparent, Reporting, SilverBuzzer, News, Notice, Surrender, Stamina, Jumbo, Surviving,
    Medicalrecord, Border,
    CraftAddOn1, CraftAddOn2, CraftAddOn3,

    MaxAddon,

    DummyNext = 10000,
}
public enum CustomRoleTypes
{
    Impostor,
    Madmate,
    Crewmate,
    Neutral,
    Unit
}
public enum HasTask
{
    True,
    False,
    ForRecompute
}