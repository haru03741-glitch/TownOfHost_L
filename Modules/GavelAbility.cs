using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class GavelAbility
{
    private const float Locked = 100f;

    private static readonly Dictionary<Type, OptionItem> options = new();
    private static readonly HashSet<Type> replaced = new();
    private static byte casting = byte.MaxValue;
    private static readonly Dictionary<byte, float> shownRequirement = new();

    [GameModuleInitializer]
    public static void Init() => shownRequirement.Clear();

    public static void Forget() => options.Clear();

    public static void CreateOption(SimpleRoleInfo info)
    {
        var type = info?.ClassType;
        if (type == null || !typeof(IGavelUser).IsAssignableFrom(type)) return;
        if (options.ContainsKey(type) || !Options.CustomRoleSpawnChances.TryGetValue(info.RoleName, out var spawn)) return;
        options[type] = BooleanOptionItem.Create("BaseRoleJudge", true, info.Tab, false).SetParent(spawn);
        if (typeof(IGavelInMeeting).IsAssignableFrom(type) || !replaced.Add(type)) return;
        var own = info.BaseRoleType;
        info.BaseRoleType = () => IsSet(type) ? RoleTypes.Judge : own();
    }

    private static bool IsSet(Type type) => options.TryGetValue(type, out var option) && option.GetValue() != 0;

    public static bool IsSet(CustomRoles role) => role.GetRoleInfo()?.ClassType is { } type && IsSet(type);

    private static bool Wants(PlayerControl pc)
        => pc.RoleAs<IGavelUser>() is not (null or IGavelInMeeting) && pc.GetScreenRole().GetRoleInfo()?.BaseRoleType?.Invoke() == RoleTypes.Judge;

    public static RoleTypes View(PlayerControl pc, RoleTypes role)
    {
        if (role != RoleTypes.Crewmate || !pc || !pc.IsAlive()) return role;
        return Wants(pc) && pc.RoleAs<IGavelUser>().Gavel.Left > 0 ? RoleTypes.Judge : role;
    }

    public static bool IsOn(PlayerControl pc)
        => pc && pc.RoleAs<IGavelUser>() is { } user && (user is IGavelInMeeting ? RoleView.Screen(pc, pc) : RoleView.Living(pc, pc)) == RoleTypes.Judge;

    private static bool WantsInMeeting(PlayerControl pc)
        => pc.RoleAs<IGavelUser>() is IGavelInMeeting and RoleBase role && IsSet(role.GetType()) && pc.GetRoleClass()?.DisplayedRole == null;

    public static bool Active(PlayerControl pc) => IsOn(pc) && !Utils.IsActive(SystemTypes.Comms);

    public static bool ReplacesVote(RoleBase role, PlayerControl voter)
        => role is IGavelUser { KeepsSelfVote: false } && role.Player.PlayerId == voter.PlayerId
        && Roles.Crewmate.Balancer.Id == byte.MaxValue && Active(voter);

    public static bool IsCasting(byte playerId) => casting == playerId;

    public static void ApplyGameOptions(PlayerControl pc)
    {
        if (pc.RoleAs<IGavelUser>() is not { } user || !(Wants(pc) || WantsInMeeting(pc))) return;
        AURoleOptions.JudgeTaskRequirementPercentage = Requirement(pc, user);
    }

    private static int TasksLeft(PlayerControl pc, GavelState state)
    {
        var tasks = pc.GetPlayerTaskState();
        return state.Tasks <= 0 || tasks == null || tasks.HasCompletedEnoughCountOfTasks(state.Tasks) ? 0
            : Math.Min(state.Tasks, tasks.AllTasksCount) - tasks.CompletedTasksCount;
    }

    private static float Requirement(PlayerControl pc, IGavelUser user)
    {
        var state = user.Gavel;
        if (TasksLeft(pc, state) > 0)
            return Mathf.Min(100f, Mathf.Floor(state.Tasks * 100f / Mathf.Max(1, pc.GetPlayerTaskState().AllTasksCount)));
        return state.Left <= 0 || (!state.Ready && !state.Spent && state.Why != null) ? Locked : 0f;
    }

    public static void Refresh(PlayerControl pc)
    {
        if (!AmongUsClient.Instance.AmHost || !pc || !pc.IsAlive() || pc.RoleAs<IGavelUser>() is not { } user) return;
        if (WantsInMeeting(pc))
        {
            RefreshInMeeting(pc, user);
            return;
        }
        if (!Wants(pc)) return;
        if (GameStates.IsInTask && !GameStates.IsMeeting && RoleView.Living(pc, pc) == RoleTypes.Crewmate)
            RoleView.SendIfChanged(pc, pc, RoleTypes.Crewmate);
        pc.MarkDirtySettings();
    }

    // 会議中だけジャッジに見せる。投票の締めの暗転対策より前に必ず RestoreAll で戻す (戻さないと本人の画面のキル役の数がずれて暗転する)
    private static void RefreshInMeeting(PlayerControl pc, IGavelUser user)
    {
        if (!MeetingHud.Instance || MeetingHud.Instance.state is MeetingHud.MeetingStates.Results or MeetingHud.MeetingStates.Proceeding) return;
        if (!IsOn(pc) && Problem(pc, user.Gavel) == null)
        {
            pc.SyncSettings();
            RoleView.Send(pc, pc, RoleTypes.Judge, transient: true);
            Utils.NotifyRoles(SpecifySeer: pc);
        }
        else pc.MarkDirtySettings();
    }

    public static void BeforeMeeting()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        GameStates.AlreadyDied |= !Utils.IsAllAlive;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc.RoleAs<IGavelUser>() is not { } user) continue;
            if (IsOn(pc) && user is not IGavelInMeeting)
            {
                float now = Requirement(pc, user);
                if (shownRequirement.TryGetValue(pc.PlayerId, out var shown) && shown == now) continue;
                shownRequirement[pc.PlayerId] = now;
                pc.SyncSettings();
                RoleView.Send(pc, pc, RoleTypes.Judge);
                continue;
            }
            if (!WantsInMeeting(pc) || IsOn(pc) || Problem(pc, user.Gavel) != null) continue;
            if (Main.CheckShapeshift.TryGetValue(pc.PlayerId, out var shifted) && shifted) continue;
            pc.SyncSettings();
            RoleView.Send(pc, pc, RoleTypes.Judge, transient: true);
        }
    }

    private static void Restore(PlayerControl pc)
    {
        var role = RoleView.Living(pc, pc);
        if (pc.IsAlive() && role != RoleTypes.Judge && RoleView.Screen(pc, pc) == RoleTypes.Judge) RoleView.Send(pc, pc, role);
    }

    public static void RestoreAll()
    {
        foreach (var pc in Main.AllPlayerControls)
            if (pc.RoleAs<IGavelUser>() is IGavelInMeeting) Restore(pc);
    }

    public static void OnMeetingStart()
    {
        RefreshAll();
        _ = new LateTask(RefreshAll, 2.5f, "GavelRefresh");
    }

    private static void RefreshAll()
    {
        if (!GameStates.IsMeeting) return;
        foreach (var pc in Main.AllAlivePlayerControls) Refresh(pc);
    }

    public static void AfterMeeting(PlayerControl pc)
    {
        if (!IsOn(pc) || pc.RoleAs<IGavelUser>().Gavel.Left > 0) return;
        shownRequirement.Remove(pc.PlayerId);
        RoleView.SendIfChanged(pc, pc, RoleTypes.Crewmate);
    }

    private static string Problem(PlayerControl pc, GavelState state)
    {
        if (!SelfVoteManager.Canuseability() || Roles.Crewmate.Reversal.IsAnyReversalMeeting()) return GetString("GavelNoMeeting");
        if (TasksLeft(pc, state) is > 0 and var left) return string.Format(GetString("GavelNeedTasks"), left);
        if (state.Ready) return null;
        if (state.Why != null) return state.Why;
        return GetString(state.Left <= 0 ? "GavelNoUses" : state.Spent ? "GavelSpent" : "GavelNotReady");
    }

    private static bool OutsideBalance(PlayerControl target)
        => Roles.Crewmate.Balancer.Id != byte.MaxValue && target.PlayerId != Roles.Crewmate.Balancer.target1 && target.PlayerId != Roles.Crewmate.Balancer.target2;

    public static void Press(MeetingHud meetingHud, PlayerControl user, PlayerControl target, IGavelUser role)
    {
        _ = new LateTask(() =>
        {
            if (!meetingHud || !user || !target || meetingHud.state is MeetingHud.MeetingStates.Results or MeetingHud.MeetingStates.Proceeding) return;
            meetingHud.RpcClearVote(user.PlayerId);
            if (!user.IsAlive()) return;
            var problem = target.IsAlive() && user.PlayerId != target.PlayerId && !OutsideBalance(target) ? Problem(user, role.Gavel) : GetString("GavelBadTarget");
            Logger.Info($"{user.GetNameWithRole()} => {target.GetNameWithRole()} {problem ?? "ok"}", "Gavel");
            if (problem != null)
            {
                Utils.SendMessage(problem, user.PlayerId);
                return;
            }
            bool votes = role.OnGavel(target);
            SelfVoteManager.SetMode(user, false);
            if (votes && user.IsAlive() && target.IsAlive() && meetingHud && meetingHud.state is not (MeetingHud.MeetingStates.Results or MeetingHud.MeetingStates.Proceeding))
            {
                casting = user.PlayerId;
                try { meetingHud.CastVote(user.PlayerId, target.PlayerId); }
                finally { casting = byte.MaxValue; }
            }
            Refresh(user);
            Utils.NotifyRoles(SpecifySeer: user);
        }, 0.1f, "Gavel");
    }

    public static bool VoteFor(RoleBase role, byte targetId)
    {
        SelfVoteManager.SetMode(role.Player, true);
        return role.CheckAnyVote(targetId, role.Player);
    }

    public static bool VoteSelf(RoleBase role)
    {
        SelfVoteManager.SetMode(role.Player, false);
        role.CheckAnyVote(role.Player.PlayerId, role.Player);
        return false;
    }

    public static string Swap(PlayerControl seer, string text, bool isMeeting)
    {
        if (string.IsNullOrEmpty(text) || !isMeeting || !Active(seer)) return text;
        foreach (var line in GetString("GavelSwap").Split('\n'))
            if (line.Split('|') is [{ Length: > 0 } from, var to]) text = text.Replace(from, to);
        return text;
    }

    public static string Hint(PlayerControl seer, bool isForMeeting, string shown)
    {
        if (!isForMeeting || !seer.IsAlive() || !Active(seer) || seer.RoleAs<IGavelUser>() is not { } user) return "";
        var suffix = Swap(seer, seer.GetRoleClass()?.GetSuffix(seer, seer, true) + seer.Extra()?.GetSuffix(seer, seer, true), true);
        if ((shown + suffix).Contains(GetString("GavelWord"))) return "";
        if (Problem(seer, user.Gavel) != null) return "";
        return GetString("GavelHint").Color(Utils.GetRoleColor(seer.GetScreenRole()));
    }

    public static string BaseText(CustomRoles role)
        => IsSet(role) && typeof(IGavelInMeeting).IsAssignableFrom(role.GetRoleInfo().ClassType) ? GetString("GavelInMeetingBase") : "";

    public static string InfoLine(CustomRoles role) => IsSet(role) ? "\n" + GetString("GavelInfoLine") : "";
}
