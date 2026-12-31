using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Insurer : RoleBase, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Insurer),
            player => new Insurer(player),
            CustomRoles.Insurer,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewL + 1600,
            SetupOptionItem,
            "ins",
            "#4FB3A5"
        );

    public Insurer(PlayerControl player)
    : base(RoleInfo, player)
    {
        usesLeft = OptionUses.GetInt();
    }

    private static OptionItem OptionUses;
    private static OptionItem OptionVotesPerPay;
    private static OptionItem OptionMaxVotes;
    private static OptionItem OptionAllowRepeat;
    private static OptionItem OptionNotifyTarget;
    private static OptionItem OptionNotifyAll;
    private static OptionItem OptionNeedTasks;
    private static OptionItem OptionTaskCount;
    private enum OptionName
    {
        InsurerUses,
        InsurerVotesPerPay,
        InsurerMaxVotes,
        InsurerAllowRepeat,
        InsurerNotifyTarget,
        InsurerNotifyAll,
        InsurerNeedTasks,
        InsurerTaskCount,
    }

    private static void SetupOptionItem()
    {
        OptionUses = IntegerOptionItem.Create(RoleInfo, OptionName.InsurerUses, new(1, 15, 1), 3, false)
            .SetValueFormat(OptionFormat.Times);
        OptionVotesPerPay = IntegerOptionItem.Create(RoleInfo, OptionName.InsurerVotesPerPay, new(1, 5, 1), 1, false)
            .SetValueFormat(OptionFormat.Votes);
        OptionMaxVotes = IntegerOptionItem.Create(RoleInfo, OptionName.InsurerMaxVotes, new(1, 15, 1), 3, false)
            .SetValueFormat(OptionFormat.Votes);
        OptionAllowRepeat = BooleanOptionItem.Create(RoleInfo, OptionName.InsurerAllowRepeat, false, false);
        OptionNotifyTarget = BooleanOptionItem.Create(RoleInfo, OptionName.InsurerNotifyTarget, false, false);
        OptionNotifyAll = BooleanOptionItem.Create(RoleInfo, OptionName.InsurerNotifyAll, true, false);
        OptionNeedTasks = BooleanOptionItem.Create(RoleInfo, OptionName.InsurerNeedTasks, false, false);
        OptionTaskCount = IntegerOptionItem.Create(RoleInfo, OptionName.InsurerTaskCount, new(1, 20, 1), 3, false, OptionNeedTasks)
            .SetValueFormat(OptionFormat.Pieces);
    }

    private const byte None = byte.MaxValue;
    private static int announcedDay = -1;
    [Attributes.GameModuleInitializer]
    public static void Init() => announcedDay = -1;

    private int usesLeft;
    private int extraVotes;
    private byte insured = None;
    private byte pickedThisMeeting = None;
    private byte pickedLastMeeting = None;
    private bool active;
    private bool insuredKilled;

    private static string Title => Utils.ColorString(RoleInfo.RoleColor, GetString("Insurer"));
    private void Tell(byte to, string text) => Utils.SendMessage(text, to, Title);

    private static int NeededTasks => OptionNeedTasks.GetBool() ? OptionTaskCount.GetInt() : 0;
    private bool CanInsure => Player.IsAlive() && usesLeft > 0 && pickedThisMeeting == None && SelfVoteManager.Canuseability()
        && (NeededTasks <= 0 || MyTaskState.HasCompletedEnoughCountOfTasks(NeededTasks));

    private void Clear()
    {
        insured = None;
        active = false;
        insuredKilled = false;
    }
    private void Cancel(string why)
    {
        Logger.Info($"{Player.GetNameWithRole()}: {Utils.GetPlayerById(insured)?.GetNameWithRole()} の保険が無効 ({why})", nameof(Insurer));
        Clear();
    }

    public override void OnStartMeeting()
    {
        if (!AmongUsClient.Instance.AmHost || (insured != None && !active)) return;
        pickedLastMeeting = pickedThisMeeting;
        pickedThisMeeting = None;
        if (insured == None) return;
        CheckInsured();
        if (insured == None) return;
        if (insuredKilled) Pay();
        else Cancel("ターン中にキルされなかった");
    }

    GavelState IGavelUser.Gavel => new(CanInsure, Tasks: NeededTasks, Left: usesLeft, Spent: pickedThisMeeting != None);
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !CanInsure) return true;
        var pick = SelfVoteManager.SelfVotePick(Player, votedForId, "InsurerMode", "InsurerVote");
        if (pick == SelfVoteManager.PickResult.Cancel) return false;
        if (pick == SelfVoteManager.PickResult.Pass) return true;
        var target = Utils.GetPlayerById(votedForId);
        var repeat = votedForId == pickedLastMeeting && !OptionAllowRepeat.GetBool();
        if (target == null || !target.IsAlive() || Is(target) || repeat)
        {
            SelfVoteManager.SetMode(Player, true);
            Tell(Player.PlayerId, GetString(repeat ? "InsurerRepeat" : "GavelBadTarget"));
            return false;
        }
        usesLeft--;
        Clear();
        insured = pickedThisMeeting = target.PlayerId;
        Logger.Info($"{Player.GetNameWithRole()}: {target.GetNameWithRole()} に保険をかけた (残り {usesLeft} 回)", nameof(Insurer));
        Tell(Player.PlayerId, string.Format(GetString("InsurerInsured"), target.ColoredName(), usesLeft));
        if (OptionNotifyTarget.GetBool()) Tell(target.PlayerId, GetString("InsurerNotice"));
        Utils.NotifyRoles(SpecifySeer: Player, ForceLoop: false);
        return false;
    }

    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        var (votedForId, numVotes, doVote) = base.ModifyVote(voterId, sourceVotedForId, isIntentional);
        if (voterId == Player.PlayerId && extraVotes > 0) numVotes = (numVotes ?? 1) + extraVotes;
        return (votedForId, numVotes, doVote);
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || insured == None || !GameStates.IsInTask || GameStates.CalledMeeting) return;
        if (!active)
        {
            if (ExileController.Instance || Balancer.Scheduled || Balancer.Id != None || Main.AfterMeetingDeathPlayers.Count > 0) return;
            if (Utils.GetPlayerById(insured) is not { } target || !target.IsAlive())
            {
                Cancel("会議で死亡・追放");
                return;
            }
            active = true;
        }
        CheckInsured();
    }

    private void CheckInsured()
    {
        if (!Player.IsAlive())
        {
            Cancel("保険屋が死亡");
            return;
        }
        if (!active || insuredKilled || !IsKilledByOther(insured)) return;
        insuredKilled = true;
        Logger.Info($"{Player.GetNameWithRole()}: 保険をかけた {Utils.GetPlayerById(insured)?.GetNameWithRole()} がキルされた", nameof(Insurer));
    }

    private static bool IsKilledByOther(byte id)
    {
        var state = PlayerState.GetByPlayerId(id);
        if (state == null || !state.IsDead) return false;
        if (state.DeathReason is CustomDeathReason.Suicide or CustomDeathReason.FollowingSuicide or CustomDeathReason.Revenge
            or CustomDeathReason.Misfire or CustomDeathReason.Fall or CustomDeathReason.Vote or CustomDeathReason.Disconnected) return false;
        var killer = state.GetRealKiller();
        return killer != None && killer != id;
    }

    private void Pay()
    {
        Clear();
        extraVotes = Mathf.Min(extraVotes + OptionVotesPerPay.GetInt(), OptionMaxVotes.GetInt());
        Logger.Info($"{Player.GetNameWithRole()}: 保険金が支払われた (増えた票 {extraVotes})", nameof(Insurer));
        var tellAll = OptionNotifyAll.GetBool() && MeetingStates.OncePerDay(ref announcedDay);
        var votes = extraVotes + 1;
        _ = After(() =>
        {
            if (!GameStates.IsMeeting) return;
            if (tellAll) Utils.SendMessage(GetString("InsurerPaidAll"), title: Title);
            if (Player.IsAlive()) Tell(Player.PlayerId, string.Format(GetString("InsurerPaid"), votes));
        }, 3f, "Insurer Paid");
    }

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        return insured != None && Is(seer) && seen.PlayerId == insured ? Utils.ColorString(RoleInfo.RoleColor, "保") : "";
    }

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || !Is(seen) || !CanInsure) return "";
        return GetString("InsurerSuffix").Color(RoleInfo.RoleColor);
    }

    public override int? UsesRemaining => usesLeft;
    public override bool StealOneUse()
    {
        if (usesLeft <= 0) return false;
        usesLeft--;
        return true;
    }
    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(usesLeft > 0 ? RoleInfo.RoleColor : Color.gray, $"({usesLeft})")
            + (extraVotes > 0 ? Utils.ColorString(RoleInfo.RoleColor, string.Format(GetString("InsurerExtra"), extraVotes)) : "");
}
