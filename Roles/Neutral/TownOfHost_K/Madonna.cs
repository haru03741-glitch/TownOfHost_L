using System.Linq;
using AmongUs.GameOptions;
using Epic.OnlineServices.Presence;
using Hazel;
using Il2CppSystem.Reflection;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Madmate;
using static TownOfHostL.Modules.SelfVoteManager;

namespace TownOfHostL.Roles.Neutral;

public sealed class Madonna : PortedRole, ISelfVoter
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Madonna),
            player => new Madonna(player),
            CustomRoles.Madonna,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 52800,
            SetupOptionItem,
            "Ma",
            "#f09199",
            introSound: () => GetIntroSound(RoleTypes.Scientist),
            assignInfo: new RoleAssignInfo(CustomRoles.Madonna, CustomRoleTypes.Neutral)
            {
                AssignCountRule = new(1, 1, 1)
            }
        );
    public Madonna(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.False
    )
    {
        limit = Optionlimit.GetInt();
        LoverChenge = ChangeRoles[OptionLoverChenge.GetValue()];
        IsKnowRole = MaLoversKnowRole.GetBool();
        IsNonLover = true;
        Vindictive = false;
        Breakup = false;
    }
    private static OptionItem Optionlimit;
    private static OptionItem OptionLoverChenge;
    public static CustomRoles LoverChenge;
    public static OptionItem MadonnaLoverAddwin;
    public static OptionItem MaLoversSolowin3players;
    static OptionItem MaLoversKnowRole;
    public static int limit;
    public static bool IsKnowRole;
    bool IsNonLover;
    bool Vindictive;
    bool Breakup;
    enum Option
    {
        Madonnalimit,
        MadonnaFallChenge,
        LoversRoleAddwin,
        LoverSoloWin3players
    }

    public static readonly CustomRoles[] ChangeRoles =
    {
        CustomRoles.Crewmate, CustomRoles.Jester, CustomRoles.Opportunist,CustomRoles.Madmate,CustomRoles.Monochromer
    };
    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, CustomRoles.MadonnaLovers, () => !MadonnaLoverAddwin.GetBool(), defo: 13);
        var cRolesString = ChangeRoles.Select(x => x.ToString()).ToArray();
        Optionlimit = IntegerOptionItem.Create(RoleInfo, Option.Madonnalimit, new(1, 10, 1), 3, false).SetValueFormat(OptionFormat.day);
        OptionLoverChenge = StringOptionItem.Create(RoleInfo, Option.MadonnaFallChenge, cRolesString, 4, false);
        MaLoversKnowRole = BooleanOptionItem.Create(RoleInfo, "LoversRole", false, false);
        MadonnaLoverAddwin = BooleanOptionItem.Create(RoleInfo, Option.LoversRoleAddwin, false, false);
        MaLoversSolowin3players = BooleanOptionItem.Create(RoleInfo, Option.LoverSoloWin3players, false, false);
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting && Player.IsAlive() && seer.PlayerId == seen.PlayerId && Canuseability() && IsNonLover)
        {
            var mes = $"<color={RoleInfo.RoleColorCode}>{GetString("SelfVoteRoleInfoMeg")}</color>";
            return isForHud ? mes : $"<size=40%>{mes}</size>";
        }
        return "";
    }
    bool ISelfVoter.CanUseVoted() => Canuseability() && !Player.Is(CustomRoles.MadonnaLovers) && IsNonLover;
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Canuseability()) return true;
        if (!Player.Is(CustomRoles.MadonnaLovers) && IsNonLover && Is(voter))
        {
            if (CheckSelfVoteMode(Player, votedForId, out var status))
            {
                if (status is VoteStatus.Self)
                    Utils.SendMessage(string.Format(GetString("SkillMode"), GetString("Mode.Madoonna"), GetString("Vote.Madonna")) + GetString("VoteSkillMode"), Player.PlayerId);
                if (status is VoteStatus.Skip)
                    Utils.SendMessage(GetString("VoteSkillFin"), Player.PlayerId);
                if (status is VoteStatus.Vote)
                    MadonnaL(votedForId);
                SetMode(Player, status is VoteStatus.Self);
                return false;
            }
        }
        return true;
    }
    public void MadonnaL(byte votedForId)
    {
        var target = Utils.GetPlayerById(votedForId);
        if (!target.IsAlive()) return;

        if (target.GetRoleClass() is MadPsycho ms)
        {
            ms.Psycho(Player, 1, true);
            return;
        }

        if (target.GetRoleClass() is Crewmate.Arcana && Crewmate.Arcana.ReflectAttributeGrantEnabled)
        {
            Crewmate.Arcana.ReflectKillAttributeGranter(Player, target);
            return;
        }

        if (!target.IsLovers() && !target.Is(CustomRoles.Vega) && !target.Is(CustomRoles.Altair))
                {
                    IsNonLover = false;
                    Logger.Info($"Player: {Player.name},Target: {target.name}", "Madonna");
                    Utils.SendMessage(string.Format(GetString("Skill.MadoonnaMyCollect"), target.ColoredName()) + GetString("VoteSkillFin"), Player.PlayerId);
                    Utils.SendMessage(string.Format(GetString("Skill.MadoonnaCollect"), Player.ColoredName()), target.PlayerId);
                    target.RpcChangeRole(CustomRoles.MadonnaLovers);
                    Player.RpcChangeRole(CustomRoles.MadonnaLovers);
                    Utils.AddGameLog($"Madonna", string.Format(GetString("Log.MadonnaCo"), Player.ColoredName(), target.ColoredName()));
                    target.RpcProtectedMurderPlayer();
                }
                else
                {
                    IsNonLover = false;
                    Vindictive = true;
                    Logger.Info($"Player: {Player.name},Target: {target.name}　相手がラバーズなので断わられた{LoverChenge}に役職変更。", "Madonna");
                    Utils.SendMessage(string.Format(GetString("Skill.MadoonnaMynotcollect"), target.ColoredName(), GetString($"{LoverChenge}")) + GetString("VoteSkillFin"), Player.PlayerId);
                    Utils.SendMessage(string.Format(GetString("Skill.MadonnaOneLoverNo"), Player.ColoredName()), target.PlayerId);

                    Utils.AddGameLog($"Madonna", string.Format(GetString("Log.MadoonaFa"), Player.ColoredName(), target.ColoredName()));
                    target.RpcProtectedMurderPlayer();
                }
    }
    public override void AfterMeetingTasks()
    {
        if (Player.Is(CustomRoles.MadonnaLovers))
        {
            Breakup = true;//リア充ならバクハフラグを立てる
        }
        else
            if (Player.IsAlive() && !Player.Is(CustomRoles.MadonnaLovers) && Breakup)
            {//生きててラバーズ状態が解消されててる状態なら実行
                Utils.SendMessage(string.Format(GetString("Skill.MadoonnaHAMETU"), GetString($"{LoverChenge}")), Player.PlayerId);
                Breakup = false;
                SendRoleInfoNextMeeting(Player.PlayerId);
                Player.RpcChangeRole(LoverChenge);
            }

        if (Vindictive)
        {
            Vindictive = false;
            Player.RpcChangeRole(LoverChenge);
        }
        else
            if (limit <= MeetingStates.Day && IsNonLover && Player.IsAlive())
            {
                Player.RpcExileV3(CustomDeathReason.etc, keepExisting: true);
                MyState.SetDead(CustomDeathReason.etc, keepExisting: true);
                MyState.DeathReason = CustomDeathReason.Suicide;
                ReportDeadBodyPatch.CannotReportByDeadBodyList.Remove(Player.PlayerId);
                Utils.AddGameLog($"Madonna", string.Format(GetString("log.AM"), (Utils.GetPlayerById(Player.PlayerId)).ColoredName()));
                Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()}は指定ターン経過したため自殺。", "Madonna");
            }
    }
    public override string GetProgressText(bool comms = false)
    {
        if (!Player.IsAlive() || !IsNonLover || Player.Is(CustomRoles.MadonnaLovers)) return "";

        return $" <color={(MeetingStates.Day == limit ? "#ff1919" : $"{RoleInfo.RoleColorCode}")}>({MeetingStates.Day}/{limit})</color>";
    }

    public override void CheckWinner(GameOverReason reason)
    {
        if (limit != Optionlimit.GetInt())
        {
        }
    }
}
