using System.Linq;
using System.Text;
using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using static TownOfHostL.Modules.SelfVoteManager;
using Hazel;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Madmate;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Inspector : PortedRole, ISelfVoter, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Inspector),
            player => new Inspector(player),
            CustomRoles.Inspector,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 32100,
            SetupOptionItem,
            "Is",
            "#977b48"
        );
    public Inspector(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        Awakened = !OptAwakening.GetBool();
        Max = OptionMaximum.GetInt();
        Votemode = (AbilityVoteMode)OptionVoteMode.GetValue();
        IsSetRect = OptionSetRect.GetBool();
        rectdeathreason = OptionDeathReason.GetFloat();
        rectkillercolor = OptionKillerColor.GetFloat();
        recttargetteam = OptionTargetTeam.GetFloat();
        rectkillerrole = OptionKillerRole.GetFloat();
        rectdeathtimer = OptionDeathTimer.GetFloat();
        recttargetroom = OptionTargetroom.GetFloat();
        count = 0;
        TargetPlayerId = byte.MaxValue;
        Isdie = false;
        deadtimer = 0;
        killer = byte.MaxValue;
        IsAbilityUseVote = OptionAbilityUseVote.GetBool();
    }
    bool Awakened;
    static OptionItem OptionMaximum;
    static OptionItem OptAwakening;
    static OptionItem OptAwakeningTaskcount;
    static OptionItem OptionVoteMode;
    static OptionItem OptionAbilityUseVote; static bool IsAbilityUseVote;
    static OptionItem OptionSetRect; static bool IsSetRect;
    static OptionItem OptionDeathReason; static float rectdeathreason;
    static OptionItem OptionKillerColor; static float rectkillercolor;
    static OptionItem OptionTargetTeam; static float recttargetteam;
    static OptionItem OptionKillerRole; static float rectkillerrole;
    static OptionItem OptionDeathTimer; static float rectdeathtimer;
    static OptionItem OptionTargetroom; static float recttargetroom;
    public AbilityVoteMode Votemode;
    static int Max;
    int count;
    byte TargetPlayerId;
    float deadtimer;
    bool Isdie;
    byte killer;

    enum OptionName
    {
        InspectVoteMode, AbilityUseVote,
        InspectSetRect,
        InspectDeathReason,
        InspectColor,
        InspectTargetTeam,
        InspectKillerRole,
        InspectDeathTimer,
        InspectTargetRoom
    }

    enum Infom
    {
        DeathReason,
        Color,
        TargetTeam,
        KillerRole,
        DeathTimer,
        TargetRoom,
    }
    private static void SetupOptionItem()
    {
        OptionMaximum = IntegerOptionItem.Create(RoleInfo, GeneralOption.OptionCount, new(1, 99, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptionVoteMode = StringOptionItem.Create(RoleInfo, OptionName.InspectVoteMode, EnumHelper.GetAllNames<AbilityVoteMode>(), 1, false);
        OptionAbilityUseVote = BooleanOptionItem.Create(RoleInfo, OptionName.AbilityUseVote, false, false);
        OptionSetRect = BooleanOptionItem.Create(RoleInfo, OptionName.InspectSetRect, false, false);
        OptionDeathReason = FloatOptionItem.Create(RoleInfo, OptionName.InspectDeathReason, new(0, 100, 5), 100, false, OptionSetRect).SetValueFormat(OptionFormat.Percent);
        OptionKillerColor = FloatOptionItem.Create(RoleInfo, OptionName.InspectColor, new(0, 100, 5), 100, false, OptionSetRect).SetValueFormat(OptionFormat.Percent);
        OptionTargetTeam = FloatOptionItem.Create(RoleInfo, OptionName.InspectTargetTeam, new(0, 100, 5), 100, false, OptionSetRect).SetValueFormat(OptionFormat.Percent);
        OptionKillerRole = FloatOptionItem.Create(RoleInfo, OptionName.InspectKillerRole, new(0, 100, 5), 100, false, OptionSetRect).SetValueFormat(OptionFormat.Percent);
        OptionDeathTimer = FloatOptionItem.Create(RoleInfo, OptionName.InspectDeathTimer, new(0, 100, 5), 100, false, OptionSetRect).SetValueFormat(OptionFormat.Percent);
        OptionTargetroom = FloatOptionItem.Create(RoleInfo, OptionName.InspectTargetRoom, new(0, 100, 5), 100, false, OptionSetRect).SetValueFormat(OptionFormat.Percent);
        OptAwakening = BooleanOptionItem.Create(RoleInfo, GeneralOption.TaskAwakening, false, false);
        OptAwakeningTaskcount = IntegerOptionItem.Create(RoleInfo, GeneralOption.AwakeningTaskcount, new(1, 255, 1), 5, false, OptAwakening);
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (Isdie)
        {
            deadtimer += Time.fixedDeltaTime;
            return;
        }
        if (!player.IsAlive() || !AmongUsClient.Instance.AmHost || TargetPlayerId is byte.MaxValue) return;

        var target = Utils.GetPlayerById(TargetPlayerId);
        if (target.IsAlive()) return;

        if (PlayerState.GetByPlayerId(TargetPlayerId).DeathReason is CustomDeathReason.Disconnected)
        {
            TargetPlayerId = byte.MaxValue;
            return;
        }

        Isdie = true;
    }
    public override CustomRoles Misidentify() => Awakened ? CustomRoles.NotAssigned : CustomRoles.Crewmate;
    public override bool OnCompleteTask()
    {
        if (MyTaskState.HasCompletedEnoughCountOfTasks(OptAwakeningTaskcount.GetValue()))
        {
            if (Awakened == false)
                SendRoleInfoNextMeeting(Player.PlayerId);
            Awakened = true;
        }
        return true;
    }
    public override string GetProgressText(bool comms = false) => Utils.ColorString(Max <= count ? Color.gray : Color.cyan, $"({Max - count})");
    public override void OnStartMeeting()
    {
        if (Balancer.Id != byte.MaxValue)
            killer = byte.MaxValue;

        if (AmongUsClient.Instance.AmHost && Isdie)
        {
            PlayerState targetstate = TargetPlayerId.GetPlayerState();
            StringBuilder sb = new();
            killer = targetstate.GetRealKiller();
            {
                var type = (Infom)IRandom.Instance.Next(EnumHelper.GetAllValues<Infom>().Count());
                if (IsSetRect)
                {
                    var all = rectdeathreason + rectkillercolor + recttargetteam + rectkillerrole + rectdeathtimer + recttargetroom;
                    var chance = IRandom.Instance.Next((int)all);

                    if (chance <= rectdeathreason) { type = Infom.DeathReason; }
                    else if (chance <= rectdeathreason + rectkillercolor) { type = Infom.Color; }
                    else if (chance <= rectdeathreason + rectkillercolor + recttargetteam) { type = Infom.TargetTeam; }
                    else if (chance <= rectdeathreason + rectkillercolor + recttargetteam + rectkillerrole) { type = Infom.KillerRole; }
                    else if (chance <= rectdeathreason + rectkillercolor + recttargetteam + rectkillerrole + rectdeathtimer) { type = Infom.DeathTimer; }
                    else { type = Infom.TargetRoom; }
                }

                switch (type)
                {
                    case Infom.Color:
                        if (Camouflage.PlayerSkins.TryGetValue(targetstate.RealKiller.Item2, out var cos))
                        {
                            var lightName = "";
                            if (cos.ColorId is 0 or 1 or 2 or 6 or 8 or 9 or 12 or 15 or 16)
                            {
                                lightName = Palette.GetColorName((int)6);
                            }
                            else lightName = Palette.GetColorName((int)7);

                            sb.AppendFormat(GetString("Inspector.InfoColor"), TargetPlayerId.ColoredName(), lightName);
                        }
                        break;
                    case Infom.DeathReason:
                        sb.AppendFormat(GetString("Inspector.InfoDeathReason"), TargetPlayerId.ColoredName(), GetString($"DeathReason.{targetstate.DeathReason.Key()}"));
                        break;
                    case Infom.DeathTimer:
                        sb.AppendFormat(GetString("Inspector.InfoTimer"), TargetPlayerId.ColoredName(), (int)deadtimer);
                        break;
                    case Infom.KillerRole:
                        sb.AppendFormat(GetString("Inspector.InfoRole"), TargetPlayerId.ColoredName(), RoleText.GetRoleNameText(targetstate.RealKiller.Item2, showSubRole: false));
                        break;
                    case Infom.TargetTeam:
                        string str = "";
                        switch (targetstate.GetNowMainRole().GetCustomRoleTypes())
                        {
                            case CustomRoleTypes.Crewmate:
                                str = Utils.GetRoleColorAndName(CustomRoles.Crewmate);
                                break;
                            case CustomRoleTypes.Impostor:
                                str = Utils.GetRoleColorAndName(CustomRoles.Impostor);
                                break;
                            case CustomRoleTypes.Madmate:
                                str = Utils.GetRoleColorAndName(CustomRoles.Madmate);
                                break;
                            case CustomRoleTypes.Neutral:
                                str = Utils.ColorString(StringHelper.CodeColor("#758593"), GetString("Neutral"));
                                break;
                        }
                        sb.AppendFormat(GetString("Inspector.InfoTeam"), TargetPlayerId.ColoredName(), str);
                        break;
                    case Infom.TargetRoom:
                        if (targetstate.KillRoom is "")
                        {
                            sb.AppendFormat(GetString("Inspector.InfoDeathReason"), TargetPlayerId.ColoredName(), GetString($"DeathReason.{targetstate.DeathReason.Key()}"));
                            break;
                        }
                        sb.AppendFormat(GetString("Inspector.InfoRoom"), TargetPlayerId.ColoredName(), targetstate.KillRoom);
                        break;
                    default:
                        sb.Append("???");
                        break;
                }
                Logger.Info($"{Player.Data.PlainName()} => {type}", "Inspector");
                After(() =>
                    Utils.SendMessage(sb.ToString(), Player.PlayerId, $"<{RoleInfo.RoleColorCode}>{GetString("Inspector.Title")}</color>")
                    , 3, "InspectorSend");
            }
        }
        deadtimer = 0;
        Isdie = false;
        TargetPlayerId = byte.MaxValue;
    }
    bool ISelfVoter.CanUseVoted() => Canuseability() && Max > count && TargetPlayerId is byte.MaxValue && Awakened && !IsAbilityUseVote;
    GavelState IGavelUser.Gavel => new(Max > count && TargetPlayerId is byte.MaxValue && Awakened, Left: Max - count, Spent: TargetPlayerId is not byte.MaxValue);
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Canuseability()) return true;
        if (Max > count && Is(voter) && TargetPlayerId is byte.MaxValue && Awakened)
        {
            var target = Utils.GetPlayerById(votedForId);
            if (Votemode == AbilityVoteMode.NomalVote)
            {
                if (Player.PlayerId == votedForId || votedForId == SkipId) return true;
                Inspect(votedForId);
                return IsAbilityUseVote;
            }
            else
            {
                if (CheckSelfVoteMode(Player, votedForId, out var status))
                {
                    if (status is VoteStatus.Self)
                        Utils.SendMessage(string.Format(GetString("SkillMode"), GetString("Mode.Inspect"), GetString("Vote.Inspect")) + GetString("VoteSkillMode"), Player.PlayerId);
                    if (status is VoteStatus.Skip)
                        Utils.SendMessage(GetString("VoteSkillFin"), Player.PlayerId);
                    if (status is VoteStatus.Vote)
                        Inspect(votedForId);
                    SetMode(Player, status is VoteStatus.Self);
                    return IsAbilityUseVote && status is VoteStatus.Vote;
                }
            }
        }
        return true;
    }

    public void Inspect(byte votedForId)
    {
        var target = Utils.GetPlayerById(votedForId);
        if (!target.IsAlive()) return;
        if (target.GetRoleClass() is MadPsycho ms)
        {
            ms.Psycho(Player, 1, true);
            return;
        }
        count++;
        TargetPlayerId = votedForId;
        Utils.SendMessage(string.Format(GetString("Skill.Inspector"), votedForId.ColoredName()), Player.PlayerId);
        Logger.Info($"Player: {Player.name},Target: {target.name}, count: {count}", "Inspector");
    }

    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (exiled is null || exiled?.PlayerId == byte.MaxValue) return;
    }
}
