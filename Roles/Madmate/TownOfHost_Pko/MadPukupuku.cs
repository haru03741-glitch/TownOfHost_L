using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Madmate;

/// <summary>追放された後にタスクを全部終えると、自分に投票した人を道連れにする</summary>
public sealed class MadPukupuku : PortedRole, IKillFlashSeeable, IDeathReasonSeeable, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadPukupuku),
            player => new MadPukupuku(player),
            CustomRoles.MadPukupuku,
            () => TaskRole,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 995100,
            SetupOptionItem,
            "mpk",
            isDesyncImpostor: true,
            introSound: () => GetIntroSound(RoleTypes.Shapeshifter)
        );
    public MadPukupuku(PlayerControl player) : base(RoleInfo, player, () => HasTask.ForRecompute) { }

    static OptionItem OptionCanVent;
    static OptionItem OptionRevengeImpostor;
    static OptionItem OptionNotify;
    static OptionItem OptionCanKill;
    static OptionItem OptionKillCooldown;
    static OptionItem OptionRevengeCount;
    static OptionItem OptionNewTasks;
    static OptionItem OptionNewTasksCount;
    enum OptionName
    {
        MadPukuPukuCanRevengeImpostor, MadPukuPukuNotify, MadPukuPukuCanKill, MadPukuPukuRevengeCount, MadPukuPukuSaihaifu, MadPukuPukuSaihaifuCount
    }
    static void SetupOptionItem()
    {
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        OptionRevengeImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.MadPukuPukuCanRevengeImpostor, false, false);
        OptionNotify = BooleanOptionItem.Create(RoleInfo, OptionName.MadPukuPukuNotify, false, false);
        OptionCanKill = BooleanOptionItem.Create(RoleInfo, OptionName.MadPukuPukuCanKill, false, false);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, OptionBaseCoolTime, 40f, false, OptionCanKill).SetValueFormat(OptionFormat.Seconds);
        OptionRevengeCount = IntegerOptionItem.Create(RoleInfo, OptionName.MadPukuPukuRevengeCount, new(1, 15, 1), 2, false).SetValueFormat(OptionFormat.Players);
        OptionNewTasks = BooleanOptionItem.Create(RoleInfo, OptionName.MadPukuPukuSaihaifu, true, false);
        OptionNewTasksCount = IntegerOptionItem.Create(RoleInfo, OptionName.MadPukuPukuSaihaifuCount, new(1, 14, 1), 1, false, OptionNewTasks).SetValueFormat(OptionFormat.Times);
        Options.OverrideTasksData.Create(RoleInfo, CustomRoles.MadPukupuku, tasks: (false, 3, 3, 5));
        RoleAddAddons.Create(RoleInfo, MadMate: true);
    }

    readonly HashSet<byte> voters = new();
    bool exiled;
    int newTasksGiven;

    static RoleTypes TaskRole => OptionCanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate;
    bool HasKill => OptionCanKill.GetBool() && IsTaskFinished && Player.IsAlive();
    public bool CheckKillFlash(MurderInfo info) => Options.MadmateCanSeeKillFlash.GetBool();
    public bool CheckSeeDeathReason(PlayerControl seen) => Options.MadmateCanSeeDeathReason.GetBool();
    public override CustomRoles TellResults(PlayerControl player) => Options.MadTellOpt();
    public bool CanKill => HasKill;
    public bool CanUseKillButton() => HasKill;
    public bool CanUseImpostorVentButton() => OptionCanVent.GetBool();
    public bool CanUseSabotageButton() => false;
    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();
    public override bool CanUseAbilityButton() => OptionCanVent.GetBool() && !HasKill;
    public override bool CanClickUseVentButton => OptionCanVent.GetBool();
    public override RoleTypes? CurrentSelfRole => HasKill ? RoleTypes.Impostor : TaskRole;
    public override RoleTypes? AfterMeetingRole => CurrentSelfRole;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = 0.1f;
        AURoleOptions.EngineerInVentMaxTime = 0f;
        opt.SetVision(false);
    }

    public override void OnExileWrapUp(NetworkedPlayerInfo exiledPlayer, ref bool DecidedWinner)
    {
        if (!AmongUsClient.Instance.AmHost || !exiledPlayer || exiledPlayer.PlayerId != Player.PlayerId) return;
        exiled = true;
        voters.Clear();
        foreach (var (voter, votedFor) in MeetingVoteManager.LastVotes)
            if (votedFor == Player.PlayerId && voter != Player.PlayerId) voters.Add(voter);
        if (OptionNotify.GetBool())
        {
            var ids = voters.ToArray();
            After(() =>
            {
                foreach (var id in ids) Utils.SendMessage(string.Format(GetString("MadPukuPukuNotifyText"), Player.ColoredName()), id);
            }, 1f, "MadPukupuku.Notify");
        }
        // 生きている間に全部終えていた時は、追放された後にもう一度やり直す
        if (IsTaskFinished) After(() => Player.GiveNewTasks(), 2f, "MadPukupuku.TasksAfterExile");
    }

    public override bool OnCompleteTask()
    {
        if (!AmongUsClient.Instance.AmHost || !IsTaskFinished) return true;
        if (Player.IsAlive())
        {
            if (!OptionCanKill.GetBool()) return true;
            RoleView.SendIfChanged(Player, Player, RoleTypes.Impostor);
            After(() => Player.SetKillCooldown(ForceProtect: true), 0.2f, "MadPukupuku.KillCooldown", LateTaskUntil.Death);
            return true;
        }
        if (exiled) After(Revenge, 0.1f, "MadPukupuku.Revenge");
        return true;
    }
    static bool IsTarget(byte id) => Utils.GetPlayerById(id) is { } pc && pc.IsAlive() && (!pc.Is(CustomRoleTypes.Impostor) || OptionRevengeImpostor.GetBool());
    void Revenge()
    {
        // 会議の間に終えた分は、会議が終わってから
        if (GameStates.IsMeeting || GameStates.ExiledAnimate || GameStates.CalledMeeting)
        {
            After(Revenge, 1f);
            return;
        }
        int rest = OptionRevengeCount.GetInt();
        foreach (var id in voters.Where(IsTarget).ToArray())
        {
            if (rest <= 0) break;
            var pc = Utils.GetPlayerById(id);
            // 死んだ人が起こす死なので、キルの判定 (生きているキラーだけが通る) は通さない
            PlayerState.GetByPlayerId(id).DeathReason = CustomDeathReason.Poisoned;
            pc.SetRealKiller(Player);
            Kill.Suicide(pc);
            voters.Remove(id);
            rest--;
        }
        if (!OptionNewTasks.GetBool() || newTasksGiven >= OptionNewTasksCount.GetInt() || !voters.Any(IsTarget)) return;
        newTasksGiven++;
        After(() => Player.GiveNewTasks(), 0.3f, "MadPukupuku.NewTasks");
    }

    // 追放した人には、設定で正体が分かる
    protected override void RoleNameAsSeen(PlayerControl seer, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
    {
        if (seer.PlayerId == Player.PlayerId || !exiled || !OptionNotify.GetBool() || !voters.Contains(seer.PlayerId)) return;
        enabled = true;
        addon = false;
    }
}
