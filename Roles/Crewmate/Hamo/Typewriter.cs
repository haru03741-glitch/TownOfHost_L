using System.Collections.Generic;
using AmongUs.GameOptions;
using Hazel;
using HarmonyLib;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Crewmate;

// From: TownOfHost_hamo
public sealed class Typewriter : PortedRole, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Typewriter),
            player => new Typewriter(player),
            CustomRoles.Typewriter,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 39500,
            SetupOptionItem,
            "twr",
            "#00FFE4"
        );

    public Typewriter(PlayerControl player) : base(RoleInfo, player)
    {
        needTurnsToWin = OptionWinNeedsTurns.GetBool();
        turnsNeeded = OptionTurnsNeeded.GetInt();
        forceExileVotes = OptionForceExileVotes.GetInt();
    }

    static OptionItem OptionWinNeedsTurns;
    static OptionItem OptionTurnsNeeded;
    static OptionItem OptionForceExileVotes;
    private static Options.OverrideTasksData Tasks;

    enum OptionName
    {
        TypewriterWinNeedsTurns,
        TypewriterTurnsNeeded,
        TypewriterForceExileVotes,
    }

    private readonly bool needTurnsToWin;
    private readonly int turnsNeeded;
    private readonly int forceExileVotes;

    private int currentMeetingChatCount;
    private int lastMeetingChatCount;
    private int meetingsPassed;

    static void SetupOptionItem()
    {
        OptionWinNeedsTurns = BooleanOptionItem.Create(RoleInfo, OptionName.TypewriterWinNeedsTurns, true, false);
        OptionTurnsNeeded = IntegerOptionItem.Create(RoleInfo, OptionName.TypewriterTurnsNeeded,
            new(1, 99, 1), 4, false)
            .SetValueFormat(OptionFormat.Times)
            .SetParent(OptionWinNeedsTurns);
        OptionForceExileVotes = IntegerOptionItem.Create(RoleInfo, OptionName.TypewriterForceExileVotes,
            new(1, 15, 1), 4, false)
            .SetValueFormat(OptionFormat.Votes);
        SoloWinOption.Create(RoleInfo, defo: 40);
        Tasks = Options.OverrideTasksData.Create(RoleInfo, RoleInfo.RoleName, tasks: (false, 4, 3, 4));
    }

    protected override void OnChat() => currentMeetingChatCount++;

    public override void OnStartMeeting()
    {
        if (!AmongUsClient.Instance.AmHost) return;

        meetingsPassed++;

        if (lastMeetingChatCount >= 0 && meetingsPassed > 1)
        {
            Utils.SendMessage(
                string.Format(GetString("Typewriter.ChatCountAnnounce"), lastMeetingChatCount));
        }
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;

        lastMeetingChatCount = currentMeetingChatCount;
        currentMeetingChatCount = 0;

        Utils.AddGameLog("Typewriter",
            string.Format(GetString("Typewriter.LogChats"), Player.ColoredName(), lastMeetingChatCount));
    }

    public override bool VotingResults(ref NetworkedPlayerInfo Exiled, ref bool IsTie, Dictionary<byte, int> vote, byte[] mostVotedPlayers, bool ClearAndExile)
    {
        if (!Player.IsAlive()) return false;
        if (!vote.TryGetValue(Player.PlayerId, out var votesAgainstMe)) return false;
        if (votesAgainstMe < forceExileVotes) return false;

        Exiled = GameData.Instance.GetPlayerById(Player.PlayerId);
        IsTie = false;

        Utils.AddGameLog("Typewriter",
            string.Format(GetString("Typewriter.LogExiled"), Player.ColoredName(), votesAgainstMe));

        return true;
    }

    public bool CheckWin(ref CustomRoles winnerRole)
    {
        if (Player?.IsAlive() != true) return false;
        if (!needTurnsToWin) return false;
        if (meetingsPassed < turnsNeeded) return false;

        winnerRole = CustomRoles.Typewriter;
        if (CustomWinnerHolder.WinnerTeam != CustomWinner.Crewmate)
            CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Typewriter, Player.PlayerId, true);

        return true;
    }
}

