using System.Collections.Generic;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Utils;
using static TownOfHostL.Utils;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

public sealed class Duelist : PortedRole, IAdditionalWinner, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Duelist),
            player => new Duelist(player),
            CustomRoles.Duelist,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 485300,
            SetupOptionItem,
            "dl",
            "#ff6347"
        );

    public Duelist(PlayerControl player)
        : base(RoleInfo, player, () => HasTask.True)
    {
        archenemyPlayerId = byte.MaxValue;
        hasChosenArchenemy = false;
        inSelectionMode = false;

        Duelists.Add(this);
        Holdings.Subscribe(CustomRoleManager.MarkOthers, GetMarkOthers);
    }

    public override void OnDestroy()
    {
        Duelists.Remove(this);
    }

    static OptionItem OptionMeetingLimit;
    public static int MeetingLimit;

    enum OptionName { DuelistMeetingLimit }

    static void SetupOptionItem()
    {
        OptionMeetingLimit = IntegerOptionItem.Create(
            RoleInfo, OptionName.DuelistMeetingLimit,
            new(1, 10, 1), 1, false)
            .SetValueFormat(OptionFormat.day);
    }

    private static readonly HashSet<Duelist> Duelists = new();

    byte archenemyPlayerId;
    bool hasChosenArchenemy;
    bool inSelectionMode;

    private PlayerControl Archenemy
        => archenemyPlayerId == byte.MaxValue ? null : GetPlayerById(archenemyPlayerId);

    public override void Add()
    {
        MeetingLimit = OptionMeetingLimit.GetInt();
    }

    public override void OnStartMeeting()
    {
        inSelectionMode = false;
    }

    GavelState IGavelUser.Gavel => new(!hasChosenArchenemy, Left: hasChosenArchenemy ? 0 : 1);
    bool IGavelUser.OnGavel(PlayerControl target)
    {
        inSelectionMode = true;
        CheckAnyVote(target.PlayerId, Player);
        return false;
    }
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !Player.IsAlive()) return true;

        if (hasChosenArchenemy) return true;

        if (!inSelectionMode)
        {
            if (votedForId == Player.PlayerId)
            {
                inSelectionMode = true;
                int left = MeetingLimit - MeetingStates.Day;
                string warn = left <= 0
                    ? $"<color=#ff1919>{GetString("Duelist.Expired")}</color>"
                    : string.Format(GetString("Duelist.TurnsLeft"), left);
                SendMessage(
                    $"<color={RoleInfo.RoleColorCode}>" +
                    $"{string.Format(GetString("Duelist.PickMode"), warn)}</color>",
                    Player.PlayerId);
                return false;
            }
            return true;
        }
        else
        {
            if (votedForId == Player.PlayerId || votedForId >= 253)
            {
                inSelectionMode = false;
                SendMessage(
                    $"<color={RoleInfo.RoleColorCode}>{GetString("Duelist.Canceled")}</color>",
                    Player.PlayerId);
                return false;
            }

            var target = GetPlayerById(votedForId);
            if (target == null || !target.IsAlive())
            {
                inSelectionMode = false;
                return false;
            }

            hasChosenArchenemy = true;
            archenemyPlayerId = votedForId;
            inSelectionMode = false;

            SendMessage(
                $"<color={RoleInfo.RoleColorCode}>{string.Format(GetString("Duelist.Picked"), target.Data.PlayerName)}</color>",
                Player.PlayerId);
            SendMessage(
                $"<color={RoleInfo.RoleColorCode}>{string.Format(GetString("Duelist.WasPicked"), Player.Data.PlayerName)}</color>",
                target.PlayerId);

            Utils.NotifyRoles();
            return false;
        }

    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (hasChosenArchenemy) return;
        if (!Player.IsAlive()) return;

        if (MeetingLimit > MeetingStates.Day) return;

        After(() =>
        {
            if (!Player.IsAlive()) return;
            var state = PlayerState.GetByPlayerId(Player.PlayerId);
            if (state != null) state.DeathReason = CustomDeathReason.Suicide;
            Player.SetRealKiller(Player);
            Kill.Suicide(Player);
            Utils.AddGameLog("Duelist",
                string.Format(GetString("Duelist.LogTimeout"), Player.ColoredName()));
        }, 0.1f, "Duelist.Suicide");
    }

    bool IAdditionalWinner.CheckWin(ref CustomRoles winnerRole)
    {
        if (archenemyPlayerId == byte.MaxValue) return false;
        var ae = Archenemy;
        return Player.IsAlive() && (ae == null || !ae.IsAlive());
    }

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!Is(seer) || archenemyPlayerId == byte.MaxValue) return "";
        if (seen.PlayerId == archenemyPlayerId)
            return ColorString(RoleInfo.RoleColor, "χ");
        return "";
    }

    public string GetMarkOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (archenemyPlayerId == byte.MaxValue) return "";
        if (seer.PlayerId == archenemyPlayerId && seen.PlayerId == Player.PlayerId)
            return ColorString(RoleInfo.RoleColor, "χ");
        return "";
    }

    public override string GetProgressText(bool comms = false)
    {
        if (!hasChosenArchenemy)
        {
            bool danger = MeetingStates.Day >= MeetingLimit;
            string c = danger ? "#ff1919" : RoleInfo.RoleColorCode;
            return $"<color={c}>({MeetingStates.Day}/{MeetingLimit})</color>";
        }
        if (archenemyPlayerId == byte.MaxValue)
            return $"<color=#888888>{GetString("Duelist.BlewUp")}</color>";

        var ae = Archenemy;
        bool dead = ae == null || !ae.IsAlive();
        return dead
            ? $"<color={RoleInfo.RoleColorCode}>{GetString("Duelist.EnemyDead")}</color>"
            : $"<color={RoleInfo.RoleColorCode}>{GetString("Duelist.EnemyAlive")}</color>";
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null,
        bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || seer.PlayerId != seen.PlayerId || !Player.IsAlive()) return "";

        string size = isForHud ? "" : "<size=60%>";
        string c = RoleInfo.RoleColorCode;

        if (!hasChosenArchenemy && isForMeeting)
        {
            if (!inSelectionMode)
            {
                int left = MeetingLimit - MeetingStates.Day;
                string warn = left <= 0
                    ? $"<color=#ff1919>{GetString("Duelist.Expired")}</color>"
                    : string.Format(GetString("Duelist.TurnsLeft"), left);
                return $"{size}<color={c}>{string.Format(GetString("Duelist.HowTo"), warn)}</color>";
            }
            else
            {
                return $"{size}<color={c}>{GetString("Duelist.Picking")}</color>";
            }
        }

        if (archenemyPlayerId == byte.MaxValue) return "";

        var ae = Archenemy;
        string name = ae?.Data?.PlayerName ?? "???";
        bool aeDead = ae == null || !ae.IsAlive();
        string status = aeDead ? "<color=#00ff88>†</color>" : $"<color=#ff4444>{GetString("Duelist.Alive")}</color>";
        return $"{size}<color={c}>{string.Format(GetString("Duelist.Enemy"), name, status)}</color>";
    }

}
