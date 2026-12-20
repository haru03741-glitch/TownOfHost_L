using System.Collections.Generic;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

// 伴走者: 会議中に自投票で伴走のモードに入り、1 人に投票して「伴走する相手」を決める (次の会議まで)。
// タスク中、伴走者が相手のそばにいる間に相手がキルされそうになると、伴走者がキルを止める (キルした人のキルクールは最初から)。
// 止められるのは 1 試合に決めた回数まで。自分は守られない。止めた時、伴走者には「守った」とだけ出る (設定で、キルした人の名前も出せる)。
public sealed class RunningMate : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(RunningMate),
            player => new RunningMate(player),
            CustomRoles.RunningMate,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewL + 1000,
            SetupOptionItem,
            "rm",
            "#5fc7b4"
        );

    public RunningMate(PlayerControl player)
    : base(RoleInfo, player)
    {
        guardsLeft = OptionGuards.GetInt();
        all.Add(this);
        CustomRoleManager.AddKillGuard(250, TryGuard);
    }

    private static OptionItem OptionGuards, OptionRange, OptionKnowKiller;
    private enum OptionName { RunningMateGuards, RunningMateRange, RunningMateKnowKiller }
    private static float Range => OptionRange?.GetFloat() ?? 2f;

    private static void SetupOptionItem()
    {
        OptionGuards = IntegerOptionItem.Create(RoleInfo, OptionName.RunningMateGuards, new(1, 10, 1), 2, false)
            .SetValueFormat(OptionFormat.Times);
        OptionRange = FloatOptionItem.Create(RoleInfo, OptionName.RunningMateRange, new(0.5f, 5f, 0.25f), 2f, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionKnowKiller = BooleanOptionItem.Create(RoleInfo, OptionName.RunningMateKnowKiller, false, false);
    }

    private static readonly List<RunningMate> all = new();
    [GameModuleInitializer]
    public static void Init() => all.Clear();
    public override void OnDestroy() => all.Remove(this);

    private int guardsLeft;
    private byte partner = byte.MaxValue;

    private bool CanPick => Player.IsAlive() && guardsLeft > 0 && SelfVoteManager.Canuseability();

    // 伴走の相手は次の会議まで。会議が始まったら外す
    public override void OnStartMeeting() => partner = byte.MaxValue;

    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !CanPick) return true;
        var pick = SelfVoteManager.SelfVotePick(Player, votedForId, "RunningMateMode", "RunningMateVote");
        if (pick == SelfVoteManager.PickResult.Cancel) return false;
        if (pick == SelfVoteManager.PickResult.Pass) return true;
        var target = Utils.GetPlayerById(votedForId);
        if (target == null || !target.IsAlive() || target.PlayerId == Player.PlayerId)
        {
            SelfVoteManager.SetMode(Player, true);
            return false;
        }
        partner = target.PlayerId;
        Utils.SendMessage(string.Format(GetString("RunningMatePicked"), target.ColoredName()), Player.PlayerId,
            Utils.ColorString(RoleInfo.RoleColor, GetString("RunningMate")));
        Logger.Info($"{Player.GetNameWithRole()}: {target.GetNameWithRole()} に伴走する", nameof(RunningMate));
        Utils.NotifyRoles(SpecifySeer: Player, ForceLoop: false);
        return false;
    }

    // キルのガード: 狙われた人に、そばで伴走している伴走者がいれば止める
    private static bool TryGuard(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;
        if (info.IsMeeting || killer.PlayerId == target.PlayerId) return false;
        foreach (var rm in all)
        {
            if (rm.partner != target.PlayerId || rm.guardsLeft <= 0 || !rm.Player.IsAlive() || rm.Player.PlayerId == killer.PlayerId) continue;
            if (Vector2.Distance(rm.Player.GetTruePosition(), target.GetTruePosition()) > Range) continue;
            rm.guardsLeft--;
            killer.RpcProtectedMurderPlayer(target);
            info.CanKill = false;
            killer.SetKillCooldown();
            Logger.Info($"{rm.Player.GetNameWithRole()} が {target.GetNameWithRole()} を {killer.GetNameWithRole()} から守った (残り {rm.guardsLeft})", nameof(RunningMate));
            Utils.AddGameLog("RunningMate", $"{rm.Player.ColoredName()} が {target.ColoredName()} を守った");
            var text = OptionKnowKiller.GetBool()
                ? string.Format(GetString("RunningMateGuardedBy"), target.ColoredName(), killer.ColoredName())
                : string.Format(GetString("RunningMateGuarded"), target.ColoredName());
            rm.guardedText = text;
            RPC.PlaySound(rm.Player.PlayerId, Sounds.TaskComplete);
            Utils.NotifyRoles(SpecifySeer: rm.Player);
            return true;
        }
        return false;
    }

    // 守った知らせは、会議が明けるまで名前の下に出す
    private string guardedText = "";
    public override void AfterMeetingTasks() => guardedText = "";

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!Is(seer) || !Is(seen)) return "";
        if (isForMeeting) return CanPick ? GetString("RunningMateSuffix").Color(RoleInfo.RoleColor) : "";
        var p = partner != byte.MaxValue ? Utils.GetPlayerById(partner) : null;
        var line = p != null && p.IsAlive() ? string.Format(GetString("RunningMateNow"), p.GetRealName()) : "";
        if (guardedText != "") line = (line == "" ? "" : line + "\n") + guardedText;
        return line.Color(RoleInfo.RoleColor);
    }

    public override int? UsesRemaining => guardsLeft;
    public override bool StealOneUse()
    {
        if (guardsLeft <= 0) return false;
        guardsLeft--;
        return true;
    }
    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(guardsLeft > 0 ? RoleInfo.RoleColor : Color.gray, $"({guardsLeft})");
}
