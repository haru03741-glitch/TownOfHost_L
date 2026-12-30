using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Modules.SelfVoteManager;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Fugitive : PortedRole, ISelfVoter, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Fugitive),
            player => new Fugitive(player),
            CustomRoles.Fugitive,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 87300,
            SetupOptionItem,
            "fug",
            "#D9D9D9"
        );

    static OptionItem OptionSenseKill;
    enum OptionName { FugitiveSenseKill }
    static void SetupOptionItem()
    {
        OptionSenseKill = BooleanOptionItem.Create(RoleInfo, OptionName.FugitiveSenseKill, false, false);
    }

    public Fugitive(PlayerControl player) : base(RoleInfo, player)
    {
        pendingTarget = byte.MaxValue;
        fleeTarget = byte.MaxValue;
    }

    byte pendingTarget;
    byte fleeTarget;
    bool fleeToKiller;
    bool attackedWhileFleeing;

    public bool IsFleeing => fleeTarget != byte.MaxValue;

    static bool CanFleeTo(PlayerControl target)
        => target != null && target.IsAlive() && target.GetCustomRole() is not (CustomRoles.King or CustomRoles.Walkure or CustomRoles.Autocrat);

    GavelState IGavelUser.Gavel => new(Player.IsAlive());
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Canuseability() || voter.PlayerId != Player.PlayerId || !Player.IsAlive()) return true;
        if (CheckSelfVoteMode(Player, votedForId, out var status))
        {
            if (status is VoteStatus.Self)
                Utils.SendMessage(GetString("FugitiveSelectMode"), Player.PlayerId);
            if (status is VoteStatus.Skip)
                Utils.SendMessage(GetString("VoteSkillFin"), Player.PlayerId);
            if (status is VoteStatus.Vote)
            {
                var target = Utils.GetPlayerById(votedForId);
                if (!CanFleeTo(target)) Utils.SendMessage(GetString("FugitiveCantFlee"), Player.PlayerId);
                else
                {
                    pendingTarget = votedForId;
                    Utils.SendMessage(string.Format(GetString("FugitiveSelected"), target.Data?.PlayerName), Player.PlayerId);
                }
            }
            SetMode(Player, status is VoteStatus.Self);
            return false;
        }
        return true;
    }

    public override void OnStartMeeting()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (IsFleeing && fleeToKiller && Player.IsAlive())
        {
            MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Kill, Player.PlayerId);
        }
        if (IsFleeing && attackedWhileFleeing && OptionSenseKill.GetBool())
            After(() => Utils.SendMessage(GetString("FugitiveSensedKill"), Player.PlayerId), 3f, "Fugitive.Sense");
        fleeTarget = byte.MaxValue;
        fleeToKiller = false;
        attackedWhileFleeing = false;
        pendingTarget = byte.MaxValue;
    }

    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (!AmongUsClient.Instance.AmHost || pendingTarget == byte.MaxValue || !Player.IsAlive()) return;
        var target = Utils.GetPlayerById(pendingTarget);
        if ((exiled != null && exiled.PlayerId == pendingTarget) || !CanFleeTo(target))
        {
            pendingTarget = byte.MaxValue;
            return;
        }
        fleeTarget = pendingTarget;
        pendingTarget = byte.MaxValue;
        var role = target.GetCustomRole();
        fleeToKiller = !role.IsCrewmate() && !role.IsMadmate() && (target.GetRoleClass() is IKiller k ? k.CanUseKillButton() : role.IsImpostor());
    }

    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        if (!IsFleeing) return true;
        if (info.AttemptKiller != null && info.AttemptKiller.Is(CustomRoles.EarnestWolf)) return true;
        attackedWhileFleeing = true;
        info.AttemptKiller?.SetKillCooldown();
        return false;
    }

    protected override void OnTick(float seconds)
    {
        if (!IsFleeing || !Player.IsAlive()) return;
        var target = Utils.GetPlayerById(fleeTarget);
        if (target != null && target.IsAlive()) return;
        fleeTarget = byte.MaxValue;
        var state = PlayerState.GetByPlayerId(Player.PlayerId);
        if (state != null) state.DeathReason = CustomDeathReason.FollowingSuicide;
        Kill.Suicide(Player);
    }

    public override string GetProgressText(bool comms = false)
        => IsFleeing ? Utils.ColorString(RoleInfo.RoleColor, "⇒") : "";

}
