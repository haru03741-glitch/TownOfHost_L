using UnityEngine;
using AmongUs.GameOptions;
using Hazel;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Modules;

namespace TownOfHostL.Roles.Crewmate;

public sealed class WhiteHacker : PortedRole, IGavelInMeeting
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(WhiteHacker),
            player => new WhiteHacker(player),
            CustomRoles.WhiteHacker,
            () => CanUseTrackAbility.GetBool() && !OptAwakening.GetBool() ? RoleTypes.Tracker : RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 37000,
            SetupOptionItem,
            "whk",
            "#efefef"
        );

    public WhiteHacker(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        cantaskcount = Optioncantaskcount.GetFloat();
        targetId = byte.MaxValue;
        Maximum = OptionMaximum.GetFloat();
        count = 0;
        Useing = false;
        NowTracker = false;
        Awakened = !OptAwakening.GetBool() || cantaskcount < 1;
    }

    private static OptionItem Optioncantaskcount;
    private static OptionItem OptionMaximum;
    static OptionItem CanUseTrackAbility;
    static OptionItem TrackerCooldown;
    static OptionItem TrackerDelay;
    static OptionItem TrackerDuration;
    static OptionItem OptAwakening;
    bool Awakened;
    private static float cantaskcount;
    private int targetId;
    static float Maximum;
    int count;
    bool Useing;
    bool NowTracker;
    enum Option
    {
        WhiteHackerTrackTimes,
        WhiteHackerCanUseTrackAbility
    }

    private static void SetupOptionItem()
    {
        Optioncantaskcount = IntegerOptionItem.Create(RoleInfo, GeneralOption.cantaskcount, new(0, 99, 1), 5, false);
        CanUseTrackAbility = BooleanOptionItem.Create(RoleInfo, Option.WhiteHackerCanUseTrackAbility, false, false);
        TrackerCooldown = FloatOptionItem.Create(RoleInfo, "TrackerCooldown", new(0f, 180f, 0.5f), 15f, false, CanUseTrackAbility)
        .SetValueFormat(OptionFormat.Seconds);
        TrackerDelay = FloatOptionItem.Create(RoleInfo, "TrackerDelay", new(0f, 180f, 0.5f), 5f, false, CanUseTrackAbility)
                .SetValueFormat(OptionFormat.Seconds);
        TrackerDuration = FloatOptionItem.Create(RoleInfo, "TrackerDuration", new(0f, 180f, 1f), 5f, false, CanUseTrackAbility)
                .SetValueFormat(OptionFormat.Seconds).SetZeroNotation(OptionZeroNotation.Infinity);
        OptionMaximum = IntegerOptionItem.Create(RoleInfo, Option.WhiteHackerTrackTimes, new(1, 99, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptAwakening = BooleanOptionItem.Create(RoleInfo, GeneralOption.AbilityAwakening, false, false);
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.TrackerCooldown = TrackerCooldown.GetFloat();
        AURoleOptions.TrackerDelay = TrackerDelay.GetFloat();
        AURoleOptions.TrackerDuration = TrackerDuration.GetFloat();
    }
    private bool IsTrackTarget(PlayerControl target)
    => (Player.IsAlive() && target.IsAlive() && !Is(target)) || targetId == target.PlayerId;
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting && Player.IsAlive() && Awakened && seer.PlayerId == seen.PlayerId && SelfVoteManager.Canuseability() && Maximum > count && MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount))
        {
            var mes = $"<color={RoleInfo.RoleColorCode}>{GetString("NomalVoteRoleInfoMeg")}</color>";
            return isForHud ? mes : $"<size=40%>{mes}</size>";
        }
        return "";
    }
    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        if (MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount) && Maximum > count && voterId == Player.PlayerId && !GavelAbility.Active(Player))
        {
            if (Player.PlayerId == sourceVotedForId || sourceVotedForId == 253)
            {
                targetId = byte.MaxValue;
            }
            else
            {
                Track(sourceVotedForId);
            }
        }
        return (null, null, true);
    }
    public override void AfterMeetingTasks()
    {
        if (Useing) return;
        targetId = 255;
    }
    private void Track(byte id)
    {
        count++;
        targetId = id;
        Useing = true;
        Utils.SendMessage(string.Format(GetString("Skill.WhiteHacker"), Utils.GetPlayerById(id).ColoredName(), Maximum - count), Player.PlayerId);
    }

    public override void OnReportDeadBody(PlayerControl _, NetworkedPlayerInfo __) => Useing = false;
    public override string GetSuffix(PlayerControl seer, PlayerControl seen, bool isForMeeting = false)
    {
        if (targetId == byte.MaxValue) return "";
        seen ??= seer;
        if (isForMeeting && targetId == seen.PlayerId && MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount))
        {
            var roomName = GetLastRoom(seen);
            return roomName.Length == 0 ? "" : $"<size=1.5>{roomName}</size>";
        }
        return "";
    }
    GavelState IGavelUser.Gavel => new(Maximum > count && !Useing, (int)cantaskcount, (int)Maximum - count, Useing);
    bool IGavelUser.OnGavel(PlayerControl target)
    {
        Track(target.PlayerId);
        return false;
    }
    public override string GetProgressText(bool comms = false) => Utils.ColorString(!MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount) ? Color.gray : Maximum <= count ? Color.gray : Color.cyan, $"({Maximum - count})");

    public string GetLastRoom(PlayerControl seen)
    {
        if (targetId == byte.MaxValue || !Player.IsAlive()) return "";
        if (!IsTrackTarget(seen) && targetId == seen.PlayerId) return "";
        var text = "";
        var room = PlayerState.GetByPlayerId(seen.PlayerId).LastRoom;
        if (room == null) text += Utils.ColorString(Color.gray, "@" + GetString("FailToTrack"));
        else
        {
            text += Utils.ColorString(Palette.LightBlue, "@" + GetString(room.RoomId.ToString()));
        }

        return text;
    }
    public override CustomRoles Misidentify() => Awakened ? CustomRoles.NotAssigned : CustomRoles.Crewmate;
    public override bool OnCompleteTask()
    {
        if (MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount))
        {
            if (Awakened == false)
                SendRoleInfoNextMeeting(Player.PlayerId);
            Awakened = true;
        }
        if (!NowTracker && Awakened && CanUseTrackAbility.GetBool() && Player.IsAlive())
        {
            if (AmongUsClient.Instance.AmHost)
                Player.RpcSetRole(RoleTypes.Tracker, true);
            NowTracker = true;
        }
        return true;
    }
    public override RoleTypes? AfterMeetingRole => NowTracker && Awakened && CanUseTrackAbility.GetBool() ? RoleTypes.Tracker : RoleTypes.Crewmate;

}
