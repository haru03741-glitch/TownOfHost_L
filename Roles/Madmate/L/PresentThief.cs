using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Impostor;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Madmate;

public sealed class PresentThief : RoleBase, IKillFlashSeeable, IDeathReasonSeeable, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(PresentThief),
            player => new PresentThief(player),
            CustomRoles.PresentThief,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.MadL + 500,
            SetupOptionItem,
            "pth",
            "#c8463c",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );

    public PresentThief(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.False)
    {
        usesLeft = OptionUses.GetInt();
        Holdings.Subscribe(CustomRoleManager.LowerOthers, GetLowerOthers);
    }

    private static OptionItem OptionTasks;
    private static OptionItem OptionUses;
    private static OptionItem OptionTakeProgress;
    private static OptionItem OptionNotify;
    private enum OptionName
    {
        PresentThiefTasks,
        PresentThiefUses,
        PresentThiefTakeProgress,
        PresentThiefNotify,
    }

    private int usesLeft;
    private byte target = byte.MaxValue;
    private bool abilityArmed;

    private static readonly Dictionary<byte, string> Stolen = new();
    [Attributes.GameModuleInitializer]
    public static void Init() => Stolen.Clear();

    private static void SetupOptionItem()
    {
        OptionTasks = IntegerOptionItem.Create(RoleInfo, OptionName.PresentThiefTasks, new(1, 5, 1), 2, false).KeepRule()
            .SetValueFormat(OptionFormat.Pieces);
        OptionUses = IntegerOptionItem.Create(RoleInfo, OptionName.PresentThiefUses, new(1, 3, 1), 2, false)
            .SetValueFormat(OptionFormat.Times);
        OptionTakeProgress = BooleanOptionItem.Create(RoleInfo, OptionName.PresentThiefTakeProgress, false, false);
        OptionNotify = BooleanOptionItem.Create(RoleInfo, OptionName.PresentThiefNotify, true, false);
        Options.SetUpAddOnOptions(RoleInfo.RoleName, RoleInfo.Tab);
    }

    public bool CheckKillFlash(MurderInfo info) => Options.MadmateCanSeeKillFlash.GetBool();
    public bool CheckSeeDeathReason(PlayerControl seen) => Options.MadmateCanSeeDeathReason.GetBool();
    public override CustomRoles TellResults(PlayerControl player) => Options.MadTellOpt();

    public override void OnStartMeeting()
    {
        target = byte.MaxValue;
        abilityArmed = false;
    }

    private bool CanSteal => Player.IsAlive() && usesLeft > 0 && target == byte.MaxValue;

    private static bool CanBeStolen(PlayerControl pc, out string why)
    {
        why = null;
        if (pc == null || !pc.IsAlive()) { why = "PresentThiefCantDead"; return false; }
        if (pc.Data == null || !Utils.HasTasks(pc.Data, false)) { why = "PresentThiefCantNoTask"; return false; }
        if (pc.GetPlayerTaskState().IsTaskFinished) { why = "PresentThiefCantFinished"; return false; }
        return true;
    }

    GavelState IGavelUser.Gavel => new(CanSteal, Left: usesLeft, Spent: target != byte.MaxValue);
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter)) return true;
        abilityArmed = false;
        if (!CanSteal || !SelfVoteManager.Canuseability()) return true;
        var pick = SelfVoteManager.SelfVotePick(Player, votedForId, "Mode.PresentThief", "Vote.PresentThief");
        if (pick == SelfVoteManager.PickResult.Pass) return true;
        if (pick == SelfVoteManager.PickResult.Cancel) return false;

        var pc = Utils.GetPlayerById(votedForId);
        string why = null;
        if (Is(pc) || !CanBeStolen(pc, out why))
        {
            Utils.SendMessage(GetString(why ?? "PresentThiefCantSelf"), Player.PlayerId, Utils.ColorString(RoleInfo.RoleColor, GetString("PresentThief")));
            SelfVoteManager.SetMode(Player, true);
            return false;
        }
        target = pc.PlayerId;
        usesLeft--;
        Logger.Info($"{Player.GetNameWithRole()} が {pc.GetNameWithRole()} のプレゼントを盗む", nameof(PresentThief));
        Utils.SendMessage(string.Format(GetString("PresentThiefPicked"), pc.GetRealName(), usesLeft), Player.PlayerId, Utils.ColorString(RoleInfo.RoleColor, GetString("PresentThief")));
        Utils.NotifyRoles(isForMeeting: true, SpecifySeer: Player);
        return false;
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost || target == byte.MaxValue) return;
        var pc = Utils.GetPlayerById(target);
        target = byte.MaxValue;
        if (!CanBeStolen(pc, out _)) return;

        var n = OptionTasks.GetInt();
        string msg;
        if (OptionTakeProgress.GetBool())
        {
            var took = ReplaceTasks(pc, n);
            if (took <= 0) return;
            msg = string.Format(GetString("PresentThiefStolenProgress"), took);
        }
        else
        {
            if (AddTasks(pc, n) <= 0) return;
            msg = string.Format(GetString("PresentThiefStolenTasks"), n);
        }
        if (!OptionNotify.GetBool()) return;
        _ = new LateTask(() =>
        {
            if (pc == null || !GameStates.IsInTask) return;
            Stolen[pc.PlayerId] = msg;
            Utils.NotifyRoles(SpecifySeer: pc);
        }, 2f, "PresentThief Notify");
        _ = new LateTask(() =>
        {
            if (!Stolen.Remove(pc.PlayerId)) return;
            if (pc != null && GameStates.IsInTask) Utils.NotifyRoles(SpecifySeer: pc);
        }, 10f, "PresentThief NotifyEnd");
    }

    public static string TestSteal(PlayerControl pc, int n, bool take)
    {
        Func<PlayerControl, PlayerControl, bool, bool, string> f = GetLowerOthers;
        if (!CustomRoleManager.LowerOthers.Contains(f)) CustomRoleManager.LowerOthers.Add(f); // 役職が外れても残す (確かめ用の命令だけで使う。同じ関数なので 2 回は足さない)
        var st = pc.GetPlayerTaskState();
        var before = $"{st.CompletedTasksCount}/{st.AllTasksCount}";
        var r = take ? ReplaceTasks(pc, n) : AddTasks(pc, n);
        var msg = string.Format(GetString(take ? "PresentThiefStolenProgress" : "PresentThiefStolenTasks"), r);
        Stolen[pc.PlayerId] = msg;
        Utils.NotifyRoles(SpecifySeer: pc);
        _ = new LateTask(() => { Stolen.Remove(pc.PlayerId); Utils.NotifyRoles(SpecifySeer: pc); }, 8f, "PresentThief TestEnd");
        return $"{before} -> {st.CompletedTasksCount}/{st.AllTasksCount} r={r}";
    }

    private static int AddTasks(PlayerControl pc, int n)
    {
        var ship = ShipStatus.Instance;
        if (ship == null || pc?.Data == null) return 0;
        var tasks = pc.Data.Tasks.ToArray();
        var types = tasks.Select(t => t.TypeId).ToList();
        var pool = ship.ShortTasks.Length > 0 ? ship.ShortTasks : ship.LongTasks;
        if (pool.Length == 0) return 0;
        n = System.Math.Min(n, byte.MaxValue - types.Count);
        if (n <= 0) return 0;
        for (int i = 0; i < n; i++)
        {
            var candidates = pool.Where(t => !types.Contains((byte)t.Index)).ToArray();
            if (candidates.Length == 0) candidates = pool;
            types.Add((byte)candidates[IRandom.Instance.Next(candidates.Length)].Index);
        }

        var keepCompleted = tasks.Select((t, i) => (t, i)).Where(x => x.t.Complete).Select(x => (uint)x.i).ToArray();
        var state = pc.GetPlayerTaskState();
        state.AllTasksCount += n;

        RpcSetTasksPatch.SkipPatch = true;
        try { pc.Data.RpcSetTasks(new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>(types.ToArray())); }
        finally { RpcSetTasksPatch.SkipPatch = false; }

        _ = new LateTask(() =>
        {
            if (pc == null || pc.Data == null) return;
            PlayerControlCompleteTaskPatch.Silent = true;
            try
            {
                foreach (var idx in keepCompleted)
                {
                    var info = pc.Data.FindTaskById(idx);
                    if (info != null && !info.Complete) pc.RpcCompleteTask(idx);
                }
            }
            finally { PlayerControlCompleteTaskPatch.Silent = false; }
            GameData.Instance.RecomputeTaskCounts();
            Utils.NotifyRoles();
        }, 1f, "PresentThief.ReCompleteTasks");

        Logger.Info($"{pc.GetNameWithRole()}: タスクを {n} 個足した ({state.CompletedTasksCount}/{state.AllTasksCount})", nameof(PresentThief));
        return n;
    }

    private static string GetLowerOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting, bool isForHud)
    {
        seen ??= seer;
        if (isForMeeting || seer != seen || !Stolen.TryGetValue(seer.PlayerId, out var msg)) return "";
        return Utils.ColorString(RoleInfo.RoleColor, msg);
    }

    public override int? UsesRemaining => usesLeft;
    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(usesLeft > 0 ? RoleInfo.RoleColor : Color.gray, $"({usesLeft})");

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || !Is(seen) || !Player.IsAlive()) return "";
        if (target != byte.MaxValue) return string.Format(GetString("PresentThiefTarget"), Utils.GetPlayerById(target)?.GetRealName() ?? "?").Color(RoleInfo.RoleColor);
        return usesLeft > 0 ? GetString("PresentThiefVote").Color(RoleInfo.RoleColor) : "";
    }

    private static int ReplaceTasks(PlayerControl pc, int num)

    {

        var ship = ShipStatus.Instance;

        if (ship == null) return 0;

        var tasks = pc.Data.Tasks.ToArray();

        var types = tasks.Select(t => t.TypeId).ToList();

        var replaced = new HashSet<uint>();



        foreach (var task in tasks.OrderBy(_ => IRandom.Instance.Next(int.MaxValue)))

        {

            if (replaced.Count >= num) break;

            if (!task.Complete) continue;



            NormalPlayerTask[] pool;

            if (ship.CommonTasks.Any(t => t.Index == task.TypeId)) pool = ship.CommonTasks;

            else if (ship.LongTasks.Any(t => t.Index == task.TypeId)) pool = ship.LongTasks;

            else if (ship.ShortTasks.Any(t => t.Index == task.TypeId)) pool = ship.ShortTasks;

            else continue;

            if (pool.Length == 0) continue;



            var candidates = pool.Where(t => !types.Contains((byte)t.Index)).ToArray();

            if (candidates.Length == 0) candidates = pool;

            var newType = (byte)candidates[IRandom.Instance.Next(candidates.Length)].Index;



            types[tasks.ToList().IndexOf(task)] = newType;

            replaced.Add(task.Id);

        }

        if (replaced.Count == 0) return 0;



        var keepCompleted = tasks

            .Select((t, i) => (t, i))

            .Where(x => x.t.Complete && !replaced.Contains(x.t.Id))

            .Select(x => (uint)x.i)

            .ToArray();



        var state = pc.GetPlayerTaskState();

        state.CompletedTasksCount = Mathf.Max(0, state.CompletedTasksCount - replaced.Count);



        RpcSetTasksPatch.SkipPatch = true;

        try { pc.Data.RpcSetTasks(new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>(types.ToArray())); }

        finally { RpcSetTasksPatch.SkipPatch = false; }



        _ = new LateTask(() =>

        {

            if (pc == null || pc.Data == null) return;

            PlayerControlCompleteTaskPatch.Silent = true;

            try

            {

                foreach (var idx in keepCompleted)

                {

                    var info = pc.Data.FindTaskById(idx);

                    if (info != null && !info.Complete) pc.RpcCompleteTask(idx);

                }

            }

            finally { PlayerControlCompleteTaskPatch.Silent = false; }

            GameData.Instance.RecomputeTaskCounts();

            Utils.NotifyRoles();

        }, 1f, "PresentThief.ReCompleteTasks");



        Logger.Info($"{pc.GetNameWithRole()}: {replaced.Count} 個のタスクを戻した", "PresentThief");

        return replaced.Count;

    }
}
