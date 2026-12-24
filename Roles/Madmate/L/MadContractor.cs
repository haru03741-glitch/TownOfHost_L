using System.Collections.Generic;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Madmate;

// マッド元締め: 会議で自分に投票してから誰かに投票すると、その人に懸賞金をかける。次のタスクターンにインポスターがその人をキルすると、
// 生きているインポスター全員のキルクールが、決めたターンの間だけ短くなる。
public sealed class MadContractor : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadContractor),
            player => new MadContractor(player),
            CustomRoles.MadContractor,
            () => OptionCanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.MadL + 800,
            SetupOptionItem,
            "mct",
            introSound: () => GetIntroSound(RoleTypes.Impostor),
            flags: RoleFlags.DontSelectLoyalty
        );

    public MadContractor(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.ForRecompute)
    {
        usesLeft = OptionUses.GetInt();
        Holdings.Subscribe(CustomRoleManager.OnMurderPlayerOthers, OnMurderOthers);
        Holdings.Subscribe(CustomRoleManager.MarkOthers, GetMarkOthers);
    }

    private static OptionItem OptionUses, OptionTasks, OptionSameTarget, OptionKeep, OptionReduce, OptionMin, OptionTurns, OptionTellTarget, OptionTellImpostor, OptionCanVent;
    private enum OptionName
    {
        MadContractorUses,
        MadContractorTasks,
        MadContractorSameTarget,
        MadContractorKeep,
        MadContractorReduce,
        MadContractorMin,
        MadContractorTurns,
        MadContractorTellTarget,
        MadContractorTellImpostor,
    }
    private static readonly string[] KeepModes = { "MadContractorKeep.Turn", "MadContractorKeep.Dead" };

    private static void SetupOptionItem()
    {
        OptionUses = IntegerOptionItem.Create(RoleInfo, OptionName.MadContractorUses, new(1, 15, 1), 3, false)
            .SetValueFormat(OptionFormat.Times);
        OptionTasks = IntegerOptionItem.Create(RoleInfo, OptionName.MadContractorTasks, new(0, 99, 1), 0, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionSameTarget = BooleanOptionItem.Create(RoleInfo, OptionName.MadContractorSameTarget, false, false);
        OptionKeep = StringOptionItem.Create(RoleInfo, OptionName.MadContractorKeep, KeepModes, 0, false);
        OptionReduce = FloatOptionItem.Create(RoleInfo, OptionName.MadContractorReduce, new(0.5f, 60f, 0.5f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionMin = FloatOptionItem.Create(RoleInfo, OptionName.MadContractorMin, new(0f, 60f, 0.5f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        // 0 = 試合の終わりまで
        OptionTurns = IntegerOptionItem.Create(RoleInfo, OptionName.MadContractorTurns, new(0, 15, 1), 2, false)
            .SetValueFormat(OptionFormat.Turns)
            .SetZeroNotation(OptionZeroNotation.Infinity);
        OptionTellTarget = BooleanOptionItem.Create(RoleInfo, OptionName.MadContractorTellTarget, true, false);
        OptionTellImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.MadContractorTellImpostor, true, false);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        Options.OverrideTasksData.Create(RoleInfo);
        Options.SetUpAddOnOptions(RoleInfo.RoleName, RoleInfo.Tab);
    }

    // ---- 短くなったキルクール (インポスター全員に効く。何回か成功すると重なる) ----
    private sealed class Reward
    {
        public float Seconds;
        /// <summary>残りのターンの数 (今のターンを含む)。0 は試合の終わりまで</summary>
        public int TurnsLeft;
    }
    private static readonly List<Reward> Rewards = new();
    [Attributes.GameModuleInitializer]
    public static void Init() => Rewards.Clear();

    /// <summary>ResetKillCooldown から呼ぶ。下限より短い時はそのまま</summary>
    public static void AdjustKillCooldown(PlayerControl player)
    {
        if (Rewards.Count == 0 || player == null || !player.Is(CustomRoleTypes.Impostor)) return;
        var now = Main.AllPlayerKillCooldown[player.PlayerId];
        var min = Mathf.Max(0.1f, OptionMin.GetFloat());
        if (now <= min) return;
        var cut = 0f;
        foreach (var r in Rewards) cut += r.Seconds;
        Main.AllPlayerKillCooldown[player.PlayerId] = Mathf.Max(min, now - cut);
    }

    /// <summary>会議が明けた時に 1 回呼ぶ (Utils.AfterMeetingTasks)</summary>
    public static void AfterMeeting()
    {
        if (Rewards.Count == 0) return;
        if (Rewards.RemoveAll(r => r.TurnsLeft > 0 && --r.TurnsLeft == 0) > 0) RefreshImpostors();
    }

    private static void RefreshImpostors()
    {
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (!pc.Is(CustomRoleTypes.Impostor)) continue;
            pc.ResetKillCooldown();
            pc.SyncSettings();
        }
    }

    // ---- 懸賞金 ----
    private const byte Nobody = byte.MaxValue;
    private int usesLeft;
    private int usedDay = -1;
    private byte target = Nobody, lastTarget = Nobody;

    private bool CanUse => Player.IsAlive() && usesLeft > 0 && usedDay != MeetingStates.Day
        && MyTaskState.HasCompletedEnoughCountOfTasks(OptionTasks.GetInt()) && SelfVoteManager.Canuseability();
    private static string Title => Utils.ColorString(RoleInfo.RoleColor, GetString("MadContractor"));

    public override CustomRoles TellResults(PlayerControl player) => Options.MadTellOpt();

    public override void OnStartMeeting()
    {
        if (OptionKeep.GetValue() == 0) target = Nobody;
    }

    public override void OnPlayerLeft(byte playerId)
    {
        if (playerId == target) target = Nobody;
    }

    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !CanUse) return true;
        var pick = SelfVoteManager.SelfVotePick(Player, votedForId, "MadContractorMode", "MadContractorVote");
        if (pick == SelfVoteManager.PickResult.Cancel) return false;
        if (pick == SelfVoteManager.PickResult.Pass) return true;
        var pc = Utils.GetPlayerById(votedForId);
        if (!pc.IsAlive() || (!OptionSameTarget.GetBool() && votedForId == lastTarget))
        {
            // 選べない相手の時は、モードのまま選び直させる
            SelfVoteManager.SetMode(Player, true);
            Utils.SendMessage(GetString("MadContractorCantTarget"), Player.PlayerId, Title);
            return false;
        }
        usesLeft--;
        usedDay = MeetingStates.Day;
        target = lastTarget = votedForId;
        Logger.Info($"{Player.GetNameWithRole()} が {pc.GetNameWithRole()} に懸賞金をかけた", nameof(MadContractor));
        Utils.AddGameLog(nameof(MadContractor), string.Format(GetString("MadContractorLog"), Player.ColoredName(), pc.ColoredName()));
        Utils.SendMessage(string.Format(GetString("MadContractorDone"), pc.ColoredName()), Player.PlayerId, Title);
        if (OptionTellTarget.GetBool()) Utils.SendMessage(GetString("MadContractorTold"), pc.PlayerId, Title);
        if (OptionTellImpostor.GetBool())
            foreach (var imp in Main.AllAlivePlayerControls)
                if (imp.Is(CustomRoleTypes.Impostor) && imp.PlayerId != votedForId)
                    Utils.SendMessage(string.Format(GetString("MadContractorToldImpostor"), pc.ColoredName(), OptionReduce.GetFloat()), imp.PlayerId, Title);
        Utils.NotifyRoles(ForceLoop: true);
        return false;
    }

    private void OnMurderOthers(MurderInfo info)
    {
        if (!AmongUsClient.Instance.AmHost || target == Nobody || info.AttemptTarget.PlayerId != target) return;
        target = Nobody;
        var killer = info.AttemptKiller;
        if (info.IsSuicide || info.IsMeeting || !killer.Is(CustomRoleTypes.Impostor)) return;

        Rewards.Add(new Reward { Seconds = OptionReduce.GetFloat(), TurnsLeft = OptionTurns.GetInt() });
        Logger.Info($"{killer.GetNameWithRole()} が懸賞金の相手をキルした (キルクール -{OptionReduce.GetFloat()} 秒)", nameof(MadContractor));
        Utils.AddGameLog(nameof(MadContractor), string.Format(GetString("MadContractorLogPaid"), killer.ColoredName(), info.AttemptTarget.ColoredName()));
        RoleHooks.MeetingStartMessages.Add((Player.PlayerId, string.Format(GetString("MadContractorPaid"), info.AttemptTarget.ColoredName()), Title));
        RefreshImpostors();
        // キルした人のクールはもう元の長さで始まっているので、短い長さで始め直す
        _ = After(() => { if (killer.IsAlive() && GameStates.IsInTask && !GameStates.IsMeeting) killer.SetKillCooldown(); }, 0.3f, "MadContractor.Paid");
    }

    // ---- 表示 ----
    private static string Coin => Utils.ColorString(new Color32(255, 204, 51, 255), "$");

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        return Is(seer) && target != Nobody && seen.PlayerId == target ? Coin : "";
    }

    private string GetMarkOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting)
    {
        seen ??= seer;
        if (target == Nobody || seen.PlayerId != target || seer.PlayerId == target || Is(seer)) return "";
        return OptionTellImpostor.GetBool() && seer.Is(CustomRoleTypes.Impostor) ? Coin : "";
    }

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || !Is(seen) || !CanUse) return "";
        return GetString("MadContractorSuffix").Color(RoleInfo.RoleColor);
    }

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(usesLeft > 0 ? RoleInfo.RoleColor : Color.gray, $"({usesLeft})");

    public override int? UsesRemaining => usesLeft;
    public override bool StealOneUse()
    {
        if (usesLeft <= 0) return false;
        usesLeft--;
        return true;
    }
}
