using AmongUs.GameOptions;

using System;

using System.Linq;

using System.Collections.Generic;



using TownOfHostL.Roles.Core;



using static TownOfHostL.Modules.SelfVoteManager;

using static TownOfHostL.Modules.MeetingVoteManager;

using static TownOfHostL.Modules.MeetingTimeManager;


using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;



namespace TownOfHostL.Roles.Crewmate;



public sealed class Balancer : RoleBase, ISelfVoter, IGavelUser

{

    // 役職の元: SuperNewRoles (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =

        SimpleRoleInfo.Create(
            typeof(Balancer),
            player => new Balancer(player),
            CustomRoles.Balancer,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 30700,
            SetupOptionItem,
            "bal",
            "#cff100",
            introSound: () => GetIntroSound(RoleTypes.Crewmate)
        );

    public Balancer(PlayerControl player)

    : base(

        RoleInfo,

        player

    )

    {

        meetingtime = OptionMeetingTime.GetInt();

        CanUseAllAlive = OptionCanUseAllAlive.GetBool();

        target1 = 255;

        target2 = 255;

        Target1 = 255;

        Target2 = 255;

        used = false;

        Id = 255;

        Holdings.Subscribe(CustomRoleManager.MarkOthers, OtherMark);

    }



    static OptionItem OptionMeetingTime;

    static OptionItem OptionCanUseAllAlive;

    public static OptionItem OptionCanMeetingAbility;

    public static byte target1 = 255, target2 = 255;

    public static byte Id = 255;

    public static int meetingtime;


    static bool CanUseAllAlive;

    byte Target1, Target2;
    public static byte[] MeetingTargets = System.Array.Empty<byte>();

    bool used;



    enum Option

    {

        BalancerMeetingTime,

        BalancerCanUseAllAlive,

        BalancerCanUseMeetingAbility

    }



    private static void SetupOptionItem()

    {

        OptionMeetingTime = IntegerOptionItem.Create(RoleInfo, Option.BalancerMeetingTime, new(15, 120, 1), 30, false)

            .SetValueFormat(OptionFormat.Seconds);

        OptionCanUseAllAlive = BooleanOptionItem.Create(RoleInfo, Option.BalancerCanUseAllAlive, false, false);

        OptionCanMeetingAbility = BooleanOptionItem.Create(RoleInfo, Option.BalancerCanUseMeetingAbility, false, false);

        SaruWarningOption.AddTo(RoleInfo);

    }



    private static void RestoreName(byte id)
    {
        var pc = Utils.GetPlayerById(id);
        if (pc == null || pc.Data == null) return;
        var name = GameStates.IsInGame ? TownOfHostL.Core.ChatSenderName.RestoreFor(pc)
            : Main.AllPlayerNames.TryGetValue(id, out var realName) ? realName : null;
        if (name != null) pc.RpcSetName(name);
    }
    public override void OnDestroy()

    {

        Id = byte.MaxValue;

        target1 = byte.MaxValue;

        target2 = byte.MaxValue;



        if (AmongUsClient.Instance.AmHost)

        {

            if (Target1 != byte.MaxValue && Target2 != byte.MaxValue)

            {

                RestoreName(Target1);

                RestoreName(Target2);

            }


        }

    }

    bool ISelfVoter.CanUseVoted() => Canuseability() && !used && Id is 255 && (!CanUseAllAlive || GameStates.AlreadyDied);

    GavelState IGavelUser.Gavel => new(((ISelfVoter)this).CanUseVoted(), Left: used ? 0 : 1, Why: !used && CanUseAllAlive && !GameStates.AlreadyDied ? GetString("GavelNeedDead") : null);
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)

    {

        if (!Canuseability()) return true;

        if (Id is not 255 && Id != Player.PlayerId) return true;

        if (Id is not 255)

        {

            if (votedForId == Target1 || votedForId == Target2)

                return true;

            return false;

        }



        if (voter.PlayerId != Player.PlayerId || used || (CanUseAllAlive && !GameStates.AlreadyDied))

            return true;



        if (CheckSelfVoteMode(Player, votedForId, out var status))

        {

            if (status is VoteStatus.Self)

            {

                Target1 = 255;

                Target2 = 255;

                Utils.SendMessage(string.Format(GetString("SkillMode"), GetString("Mode.Balancer"), GetString("Vote.Balancer")) + GetString("VoteSkillMode"), Player.PlayerId);

            }

            if (status is VoteStatus.Skip)

            {

                SetMode(Player, false);

                Utils.SendMessage(GetString("VoteSkillFin"), Player.PlayerId);

            }

            if (status is VoteStatus.Vote)

            {

                Vote();

            }

            return false;

        }

        else

        {

            if (votedForId == Player.PlayerId && ((Target1 != 255 && Target2 == 255) || (Target1 == 255 && Target2 != 255)))

            {

                Vote();

                return false;

            }

        }

        return true;



        void Vote()

        {

            if (Target1 == 255)

                Target1 = votedForId;

            else if (Target2 == 255)

                Target2 = votedForId;



            if (Target1 == Target2)

                Target2 = 255;



            var p1 = Utils.GetPlayerById(Target1);

            var p2 = Utils.GetPlayerById(Target2);



            if (!p1.IsAlive())

                Target1 = 255;

            if (!p2.IsAlive())

                Target2 = 255;



            if (Target1 != 255 || Target2 != 255)

            {

                var Nowtargetcount = (Target1 != 255 && Target2 != 255) ? GetString("TowPlayer") : GetString("OnePlayer");

                var sendtext = string.Format(GetString("Skill.Balancer"), Nowtargetcount, (Utils.GetPlayerById(votedForId)).ColoredName());

                Utils.SendMessage(sendtext, Player.PlayerId);

            }



            if (Target1 != 255 && Target2 != 255)

            {

                byte[] random_target = [Target1, Target2];

                random_target = [.. random_target.OrderBy(x => Guid.NewGuid())];

                Voteresult = "<color=#cff100>☆" + GetString("BalancerMeeting") + "☆</color>\n" + string.Format(GetString("BalancerMeetingInfo"), (Utils.GetPlayerById(random_target[0])).ColoredName(), (Utils.GetPlayerById(random_target[1])).ColoredName());

                used = true;

                target1 = Target1;

                target2 = Target2;



                ExileControllerWrapUpPatch.AntiBlackout_LastExiled = null;

                _ = new LateTask(() => Instance.ClearAndExiles([Target1, Target2], Skip), 0.3f, "");

            }

        }

    }



    public override bool VotingResults(ref NetworkedPlayerInfo Exiled, ref bool IsTie, Dictionary<byte, int> vote, byte[] mostVotedPlayers, bool ClearAndExile)

    {

        if (Id == 255 && Target1 != 255 && Target2 != 255) return true;



        if (Id != Player.PlayerId) return false;



        if (!ClearAndExile)

        {

            var d1 = Utils.GetPlayerById(Target1);

            var d2 = Utils.GetPlayerById(Target2);



            if (!d1.IsAlive() && !d2.IsAlive())

            {

                IsTie = true;

                Exiled = null;

                return true;

            }

            IsTie = false;

            if (!d1.IsAlive())

            {

                Exiled = d2.Data;

                vote[d2.PlayerId] = Utils.AllAlivePlayersCount;

                return true;

            }

            if (!d2.IsAlive())

            {

                Exiled = d1.Data;

                vote[d1.PlayerId] = Utils.AllAlivePlayersCount;

                return true;

            }

        }



        var rand = new Random();

        Dictionary<byte, int> data = new(2)

        {

            { Target1, 0 },

            { Target2, 0 }

        };



        foreach (var voteData in Instance.AllVotes)

        {

            var voted = voteData.Value;



            if (!Utils.GetPlayerById(voted.Voter).IsAlive()) continue;



            if (!voted.HasVoted && !ClearAndExile)

            {

                var id = rand.Next(0, 2) is 0 ? Target1 : Target2;

                Instance.SetVote(voted.Voter, id, isIntentional: false);

                data[id] += 1;

            }

            else if (voted.VotedFor is not NoVote && data.ContainsKey(voted.VotedFor))

            {

                data[voted.VotedFor] += voted.NumVotes;

            }

        }

        //暗転対策の追放リセット

        ExileControllerWrapUpPatch.AntiBlackout_LastExiled = null;



        var exileId = data.Where(kv => kv.Value == data.Values.Max())

                        .Select(kv => kv.Key)

                        .OrderBy(x => Guid.NewGuid())

                        .FirstOrDefault();

        Exiled = GameData.Instance.GetPlayerById(exileId);

        var ex = Utils.GetPlayerById(exileId);

        if (data.Values.Distinct().Count() == 1)

        {

            Exiled = null;

            var toExile = data.Keys.ToArray();

            bool Iscrew = false;

            bool winnoyatu = false;

            foreach (var playerId in toExile)

            {

                ex?.SetRealKiller(null);

                Iscrew |= Utils.GetPlayerById(playerId).GetCustomRole().IsCrewmate();

            }

            MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Vote, toExile);

            Voteresult = GetString("Balancer.Executad");

            Utils.AddGameLog($"Vote", GetString("Balancer.Executad"));





            foreach (var playerId in toExile)

            {

                CustomRoleManager.GetByPlayerId(playerId)?.OnExileWrapUp(Utils.GetPlayerInfoById(playerId), ref winnoyatu);

            }

        }

        else

        {


        }

        return true;

    }



    public void BalancerAfterMeetingTasks()

    {

        if (!AmongUsClient.Instance.AmHost) return;

        if (Id == 255 && Target1 != 255 && Target2 != 255)

        {

            Id = Player.PlayerId;
            Scheduled = true;

            var ran = IRandom.Instance.Next(0, 2);

            var oniku = Utils.GetPlayerById(ran == 0 ? Target1 : Target2) ?? PlayerControl.LocalPlayer;

            var reporter = Utils.GetPlayerById(ran == 0 ? Target2 : Target1) ?? PlayerControl.LocalPlayer;



            foreach (var pc in Main.AllPlayerControls.Where(pc => pc.PlayerId == Target1 || pc.PlayerId == Target2))

                pc.RpcSetName("<#ff1919>Ω<i><u>" + Utils.ColorString(RoleInfo.RoleColor, Main.AllPlayerNames[pc.PlayerId]) + "</u></i></color>");

            _ = new LateTask(() =>

            {

                _ = new LateTask(() => Utils.AllPlayerKillFlash(), 1f, "BMkillf");

                RestoreName(Target1);
                RestoreName(Target2);
                MeetingTargets = new[] { Target1, Target2 };
                ReportDeadBodyPatch.ExReportDeadBody(reporter, oniku.Data, false, "Balancer.meeting", Utils.GetRoleColorCode(CustomRoles.Balancer));
                _ = new LateTask(() => CancelIfNotOpened(0), 1f, "Balancer.CheckOpened");
            }, 2f, "BalanerMeeting");



            TownOfHostL.Modules.MeetingTimeManager.VotingOnly(meetingtime);



            _ = new LateTask(() =>

            {

                Utils.AddGameLog("Meeting", string.Format(GetString("BalancerMeetingInfo"), (Utils.GetPlayerById(Target1)).ColoredName(), (Utils.GetPlayerById(Target2)).ColoredName()).Split("\n")[0] + "</color>");

            }, 2.8f);



            return;

        }

    }

    public static string OtherMark(PlayerControl seer, PlayerControl seen, bool isForMeeting = false)

    {

        seen ??= seer;

        if (!isForMeeting) return "";

        if (Id == byte.MaxValue) return "";

        if (seen.PlayerId == target1 || seen.PlayerId == target2)

        {

            return "<#ff1919>Ω</color>";

        }

        return "";

    }

    public override void AfterMeetingTasks()

    {

        if (AmongUsClient.Instance.AmHost)

        {

            if (Id != Player.PlayerId)

                return;



            RestoreName(Target1);

            RestoreName(Target2);






            _ = new LateTask(() => Utils.NotifyRoles(ForceLoop: true, NoCache: true), Main.LagTime);

        }



        Id = 255;

        Target1 = 255;

        Target2 = 255;

        target1 = 255;

        target2 = 255;

        return;

    }

    static bool closedByTargetLoss;
    public static void CheckTargetLoss(MeetingHud meetingHud)
    {
        if (Id == byte.MaxValue) { closedByTargetLoss = false; return; }
        if (closedByTargetLoss || TownOfHostL.Modules.MeetingVoteManager.Instance == null) return;
        if (meetingHud.state is not (MeetingHud.MeetingStates.NotVoted or MeetingHud.MeetingStates.Voted)) return;
        if (Utils.GetPlayerById(target1).IsAlive() && Utils.GetPlayerById(target2).IsAlive()) return;
        closedByTargetLoss = true;
        TownOfHostL.Modules.MeetingVoteManager.Instance.EndMeeting(false);
    }
    static void CancelIfNotOpened(int tries, bool lastLooked = false)
    {
        if (!Scheduled || !GameStates.IsInGame) return;
        if (GameStates.IsMeeting || MeetingStates.MeetingCalled) return;
        if ((ExileController.Instance != null || TownOfHostL.Modules.Revive.HasHeldReport) && tries < 25)
        {
            _ = new LateTask(() => CancelIfNotOpened(tries + 1), 1f, "Balancer.CheckOpened");
            return;
        }
        if (!lastLooked)
        {
            _ = new LateTask(() => CancelIfNotOpened(tries + 1, true), 1f, "Balancer.CheckOpened");
            return;
        }
        Logger.Info("天秤会議が開かなかったので取りやめる", "Balancer");
        Scheduled = false;
        foreach (var role in CustomRoleManager.AllActiveRoles.Values)
        {
            if (role is not Balancer balancer) continue;
            if (balancer.Target1 != 255 && balancer.Target2 != 255) balancer.used = false;
            balancer.Target1 = 255;
            balancer.Target2 = 255;
        }
        AfterMeetingReset();
        Utils.AfterMeetingTasks();
        Utils.NotifyRoles(ForceLoop: true);
    }
    public override void OnStartMeeting()
    {
        if (Id != 255 || Scheduled) return;
        Target1 = 255;
        Target2 = 255;
        SetMode(Player, false);
    }
    public static bool Scheduled;
    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void InitStatic()
    {
        Scheduled = false;
        AfterMeetingReset();
    }
    public static void AfterMeetingReset()

    {

        Id = 255;

        target1 = 255;

        target2 = 255;

    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)

    {

        seen ??= seer;

        if (isForMeeting && Player.IsAlive() && (GameStates.AlreadyDied || !CanUseAllAlive) && seer.PlayerId == seen.PlayerId && Canuseability() && !used)

        {

            var mes = $"<color={RoleInfo.RoleColorCode}>{GetString("SelfVoteRoleInfoMeg")}</color>";

            return isForHud ? mes : $"<size=40%>{mes}</size>";

        }

        return "";

    }


}