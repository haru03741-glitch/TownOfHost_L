using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Neutral;

public sealed class Nue : PortedRole, ISelfVoter, IKiller, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Nue),
            player => new Nue(player),
            CustomRoles.Nue,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 76900,
            NueSetUpOptionItem,
            "Nue",
            "#be7c35",
            true,
            tab: TabGroup.UnitRoles,
            assignInfo: new RoleAssignInfo(CustomRoles.Nue, CustomRoleTypes.Madmate)
            {
                AssignUnitRoles = [CustomRoles.Fool, CustomRoles.Nue]
            }
        );
    public Nue(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.ForRecompute
    )
    {
        nuekillcool = OptionNueKillcool.GetFloat();
        canseetaskcount = OptionNueCanSeeImpostorTaskcount.GetInt();
        canusevotecount = OptionNueCanUseVotecount.GetInt();
        suicidetime = OptionSuicidetime.GetFloat();

        Guessed = false;
        GuessedFool = false;
        IsKilled = false;
        IsSeeImpostor = false;
        SpFlug = false;

        MyTaskState.NeedTaskCount = canseetaskcount > 0 && canusevotecount < canseetaskcount ? canseetaskcount : canusevotecount;
    }
    static OptionItem OptionNueKillcool; static float nuekillcool;
    static OptionItem OptionNueCanSeeImpostorTaskcount; static int canseetaskcount;
    static OptionItem OptionNueCanUseVotecount; static int canusevotecount;
    static OptionItem OptionSuicidetime;
    float suicidetime;
    bool IsSeeImpostor;
    bool GuessedFool; bool Guessed; byte FoolId; bool IsKilled;
    enum OptionName
    {
        MadBetrayerImpostorRevealTaskcount,
        FoolAndNueCanUseVotecount,
        NueSuicidetimer
    }
    public static void NueSetUpOptionItem()
    {
        OptionNueKillcool = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, OptionBaseCoolTime, 20, false).SetValueFormat(OptionFormat.Seconds).SetInfo(Utils.GetRoleColorAndName(CustomRoles.Nue));
        OptionNueCanSeeImpostorTaskcount = IntegerOptionItem.Create(RoleInfo, OptionName.MadBetrayerImpostorRevealTaskcount, new(0, 99, 1), 3, false)
            .SetZeroNotation(OptionZeroNotation.Off).SetInfo(Utils.GetRoleColorAndName(CustomRoles.Nue));
        OptionNueCanUseVotecount = IntegerOptionItem.Create(RoleInfo, OptionName.FoolAndNueCanUseVotecount, new(0, 99, 1), 3, false).SetInfo(Utils.GetRoleColorAndName(CustomRoles.Nue));
        OptionSuicidetime = FloatOptionItem.Create(RoleInfo, OptionName.NueSuicidetimer, new(0.5f, 30, 0.5f), 5f, false).SetValueFormat(OptionFormat.Seconds).SetInfo(Utils.GetRoleColorAndName(CustomRoles.Nue));
        ObjectOptionitem.Create(RoleInfo, "NueSetting", true, null).SetColor(RoleInfo.RoleColor);
        Fool.FoolSetupOptionItem(RoleInfo);
    }
    public override void Add()
    {
        FoolId = Main.AllPlayerControls.Where(pc => pc.GetCustomRole() is CustomRoles.Fool).FirstOrDefault()?.PlayerId ?? byte.MaxValue;
    }

    GavelState IGavelUser.Gavel => new(!GuessedFool && !Guessed, canusevotecount, Guessed || GuessedFool ? 0 : 1);
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!SelfVoteManager.Canuseability()) return true;
        if (!GuessedFool && !Guessed && Is(voter) && MyTaskState.HasCompletedEnoughCountOfTasks(canusevotecount))
        {
            if (SelfVoteManager.CheckSelfVoteMode(Player, votedForId, out var status))
            {
                if (status is SelfVoteManager.VoteStatus.Self)
                    Utils.SendMessage(string.Format(GetString("SkillMode"), GetString("Mode.Guess"), GetString("Vote.Nue")) + GetString("VoteSkillMode"), Player.PlayerId);
                if (status is SelfVoteManager.VoteStatus.Skip)
                    Utils.SendMessage(GetString("VoteSkillFin"), Player.PlayerId);
                if (status is SelfVoteManager.VoteStatus.Vote)
                    TryGuessFool(votedForId);
                SelfVoteManager.SetMode(Player, status is SelfVoteManager.VoteStatus.Self);
                return false;
            }
        }
        return true;
    }
    void TryGuessFool(byte votedForId)
    {
        Guessed = true;

        if (FoolId == votedForId)
        {
            GuessedFool = true;
            MeetingKill(votedForId);
            _ = new LateTask(() =>
            {
                MeetingVoteManager.Instance.ClearAndExile(votedForId, 253);
            }, 3f, "Nue MeetingEnd", true);
        }
        else
        {
            MeetingKill(Player.PlayerId);
        }
    }
    void MeetingKill(byte targetId)
    {
        var target = Utils.GetPlayerById(targetId);
        var state = PlayerState.GetByPlayerId(targetId);
        target.RpcExileV3(CustomDeathReason.etc, keepExisting: true);
        state.DeathReason = targetId == Player.PlayerId ? CustomDeathReason.Misfire : CustomDeathReason.Kill;
        state.SetDead(CustomDeathReason.etc, keepExisting: true);
        var roomName = target.GetShipRoomName();

        Utils.AddGameLog($"Nue", $"{target.ColoredName()}(<b>{RoleText.GetRoleNameText(target.PlayerId, showSubRole: false)}</b>) [{Utils.GetVitalText(target.PlayerId, true)}]");

        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()}が({target.GetNameWithRole().RemoveHtmlTags()}を推測 {(target.PlayerId == Player.PlayerId ? "失敗" : "成功")}", "Nue");
        Utils.SendMessage(target.ColoredName() + GetString("Meetingkill"), title: GetString("MSKillTitle"));
        foreach (var go in Main.AllPlayerControls.Where(pc => pc != null && !pc.IsAlive()))
        {
            Utils.SendMessage(string.Format(GetString("NunGuess" + (targetId == Player.PlayerId ? "Fall" : "")), Player.ColoredName(), target.ColoredName()), go.PlayerId, GetString("RMSKillTitle"));
        }

        MeetingVoteManager.ResetVoteManager(target.PlayerId);
        Player.RpcMeetingKill(target);
    }
    public override RoleTypes? AfterMeetingRole => GuessedFool ? RoleTypes.Impostor : RoleTypes.Crewmate;

    float IKiller.CalculateKillCooldown() => nuekillcool;
    bool IKiller.CanUseSabotageButton() => false;
    bool IKiller.CanUseImpostorVentButton() => false;
    bool IKiller.CanUseKillButton() => GuessedFool;
    public override bool CanTask() => GuessedFool is false;

    void IKiller.OnCheckMurderAsKiller(MurderInfo info)
    {
        var (killer, target) = info.AppearanceTuple;

        if (IsKilled && info.IsCanKilling)
        {
            info.CanKill = false;
        }
        info.KillPower = 3;
    }

    void IKiller.OnMurderPlayerAsKiller(MurderInfo info)
    {
        var (killer, target) = info.AppearanceTuple;

        if (Is(killer) && info.IsCanKilling)
        {
            SpFlug = true;
            IsKilled = true;
        }
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (AmongUsClient.Instance.AmHost is false || !IsKilled || !Player.IsAlive()) return;

        suicidetime -= Time.fixedDeltaTime;
        if (suicidetime <= 0)
        {
            suicidetime = 999;
            MyState.DeathReason = CustomDeathReason.Suicide;
            Player.SetRealKiller(Player);
            Kill.Suicide(Player);
            _ = new LateTask(() => SpFlug = false, 2, "Resetflug", true);
        }
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (Player.IsAlive() && IsKilled)
        {
            suicidetime = 999;
            MyState.DeathReason = CustomDeathReason.Suicide;
            Player.SetRealKiller(Player);
            Kill.Suicide(Player);
            _ = new LateTask(() => SpFlug = false, 2, "Resetflug", true);
        }
    }

    public override bool OnCompleteTask()
    {
        if (MyTaskState.HasCompletedEnoughCountOfTasks(canseetaskcount) && canseetaskcount > 0)
        {
            IsSeeImpostor = true;
            _ = new LateTask(() => Utils.NotifyRoles(ForceLoop: true), Main.LagTime, "SendNotifyRole", true);
        }
        return true;
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        var seenrole = seen.GetCustomRole();
        if (Is(seer) && IsSeeImpostor && (seenrole.IsImpostor() || seenrole is CustomRoles.Egoist or CustomRoles.WolfBoy))
        {
            return "<#ff1919>★</color>";
        }
        return "";
    }
    public override void CheckWinner(GameOverReason reason)
    {
        if (SpFlug && Player.IsWinner(CustomWinner.Impostor))
        {
        }
    }
    bool SpFlug;
}
