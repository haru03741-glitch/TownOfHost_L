using System;
using System.Linq;
using AmongUs.GameOptions;

using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Impostor;
using TownOfHostL.Roles.Crewmate;

namespace TownOfHostL.Modules
{
    public partial class MeetingTimeManager
    {
        private static int DiscussionTime;
        private static int VotingTime;
        private static int DefaultDiscussionTime;
        private static int DefaultVotingTime;

        private static bool FixedTimeMeeting;

        public static void VotingOnly(int time)
        {
            DiscussionTime = 0;
            VotingTime = time;
        }

        [GameModuleInitializer]
        public static void Init()
        {
            DefaultDiscussionTime = Main.RealOptionsData.GetInt(Int32OptionNames.DiscussionTime);
            DefaultVotingTime = Main.RealOptionsData.GetInt(Int32OptionNames.VotingTime);
            Logger.Info($"DefaultDiscussionTime:{DefaultDiscussionTime}, DefaultVotingTime{DefaultVotingTime}", "MeetingTimeManager.Init");
            ResetMeetingTime();
        }
        public static int CurrentDiscussionTime => DiscussionTime;
        public static int CurrentVotingTime => VotingTime;

        public static int AdjustDuringMeeting(int deltaSeconds, int maxTotal = 3600, int minTotal = 0, int minRemaining = 0)
        {
            if (!AmongUsClient.Instance.AmHost || deltaSeconds == 0) return 0;
            var meetingHud = MeetingHud.Instance;
            if (meetingHud == null || GameStates.ExiledAnimate) return 0;
            if (meetingHud.state is MeetingHud.MeetingStates.Results or MeetingHud.MeetingStates.Proceeding) return 0;
            if (VotingTime <= 0) return 0;

            float elapsedVoting = Math.Max(0f, meetingHud.discussionTimer - DiscussionTime);
            int next = VotingTime + deltaSeconds;
            if (deltaSeconds > 0)
                next = Math.Min(next, Math.Max(VotingTime, maxTotal - DiscussionTime));
            else
            {
                int floor = Math.Max(1, Math.Max(minTotal - DiscussionTime, (int)Math.Ceiling(elapsedVoting) + minRemaining));
                next = Math.Max(next, Math.Min(floor, VotingTime));
            }
            next = Math.Min(next, 3600);
            int moved = next - VotingTime;
            if (moved == 0) return 0;
            VotingTime = next;
            Logger.Info($"会議中に時間を {moved:+#;-#;0} 秒: DiscussionTime:{DiscussionTime}, VotingTime:{VotingTime}, 経過:{meetingHud.discussionTimer:0.0}", "MeetingTimeManager.AdjustDuringMeeting");
            PlayerGameOptionsSender.SetDirtyToAll();
            return moved;
        }

        public static void UseRoleAbility(PlayerControl player)
        {
            if (player == null) return;
            if (player.GetRoleClass() is IMeetingTimeActive active) active.UseMeetingTimeAbility();
            else Utils.SendMessage(Translator.GetString("MeetingTime.NoAbility"), player.PlayerId);
        }

        public static bool TryRoleAdjust(PlayerControl player, ref int remainingUses, int deltaSeconds, int maxTotal = 3600, int minTotal = 0, int minRemaining = 0)
        {
            if (player == null) return false;
            if (MeetingHud.Instance == null || GameStates.ExiledAnimate)
            {
                Utils.SendMessage(Translator.GetString("MeetingTime.NotInMeeting"), player.PlayerId);
                return false;
            }
            if (player.IsAlive() && remainingUses <= 0)
            {
                Utils.SendMessage(Translator.GetString("MeetingTime.NoUsesLeft"), player.PlayerId);
                return false;
            }
            if (!player.IsAlive() || !SelfVoteManager.Canuseability() || FixedTimeMeeting || VotingTime <= 0
                || MeetingHud.Instance.state is MeetingHud.MeetingStates.Results or MeetingHud.MeetingStates.Proceeding)
            {
                Utils.SendMessage(Translator.GetString("MeetingTime.CannotUse"), player.PlayerId);
                return false;
            }
            int moved = AdjustDuringMeeting(deltaSeconds, maxTotal, minTotal, minRemaining);
            if (moved == 0)
            {
                Utils.SendMessage(Translator.GetString("MeetingTime.AtLimit"), player.PlayerId);
                return false;
            }
            remainingUses--;
            Utils.SendMessage(string.Format(Translator.GetString(moved > 0 ? "MeetingTime.Extended" : "MeetingTime.Shortened"), Math.Abs(moved)));
            Utils.SendMessage(string.Format(Translator.GetString("MeetingTime.UsesLeft"), remainingUses), player.PlayerId);
            Logger.Info($"{player.GetNameWithRole()} が会議の時間を {moved:+#;-#;0} 秒 (残り {remainingUses} 回)", "MeetingTimeManager.TryRoleAdjust");
            return true;
        }

        public static void ApplyGameOptions(IGameOptions opt)
        {
            opt.SetInt(Int32OptionNames.DiscussionTime, DiscussionTime);
            opt.SetInt(Int32OptionNames.VotingTime, VotingTime);
        }
        private static void ResetMeetingTime()
        {
            FixedTimeMeeting = false;
            DiscussionTime = DefaultDiscussionTime;
            VotingTime = DefaultVotingTime;
        }
        public static void OnReportDeadBody()
        {
            FixedTimeMeeting = false;
            if (Roles.Crewmate.Balancer.Id != byte.MaxValue
                && Roles.Crewmate.Balancer.target1 != byte.MaxValue
                && Roles.Crewmate.Balancer.target2 != byte.MaxValue)
            {
                Roles.Crewmate.Balancer.Scheduled = false;
                VotingOnly(Roles.Crewmate.Balancer.meetingtime);
                FixedTimeMeeting = true;
                return;
            }
            if (Roles.Impostor.Assassin.InAssassinMeeting)
            {
                VotingOnly(Roles.Impostor.Assassin.OptionAssassinMeetingTime.GetInt());
                FixedTimeMeeting = true;
                return;
            }
            if (Roles.Crewmate.Reversal.IsAnyReversalMeeting())
            {
                VotingOnly(Roles.Crewmate.Reversal.GetMeetingSeconds());
                FixedTimeMeeting = true;
                return;
            }
            if (Options.AllAliveMeeting.GetBool() && Utils.IsAllAlive)
            {
                DiscussionTime = 0;
                VotingTime = Options.AllAliveMeetingTime.GetInt();
                Logger.Info($"DiscussionTime:{DiscussionTime}, VotingTime{VotingTime}", "MeetingTimeManager.OnReportDeadBody");
                return;
            }

            ResetMeetingTime();
            int BonusMeetingTime = 0;
            int MeetingTimeMin = 0;
            int MeetingTimeMax = 300;
            HamoMeeting.ApplyLimits(ref MeetingTimeMin, ref MeetingTimeMax);

            foreach (var role in CustomRoleManager.AllActiveRoles.Values.ToArray())
            {
                if (role is IMeetingTimeAlterable meetingTimeAlterable)
                {
                    if (role is TimeThief)
                    {
                        MeetingTimeMin = TimeThief.LowerLimitVotingTime;
                    }

                    if (role is TimeManager)
                    {
                        MeetingTimeMax = TimeManager.MeetingTimeLimit;
                    }

                    if (!role.Player.IsAlive() && meetingTimeAlterable.RevertOnDie)
                    {
                        continue;
                    }

                    int time;
                    try { time = meetingTimeAlterable.CalculateMeetingTimeDelta(); }
                    catch (Exception ex) { Logger.Exception(ex, "MeetingTimeManager"); continue; }
                    Logger.Info($"会議時間-{role.Player.GetNameWithRole()}: {time} s", "MeetingTimeManager.OnReportDeadBody");
                    BonusMeetingTime += time;
                }
            }

            int TotalMeetingTime = DiscussionTime + VotingTime;
            MeetingTimeMax = Math.Max(MeetingTimeMax, MeetingTimeMin);
            BonusMeetingTime = Math.Clamp(TotalMeetingTime + BonusMeetingTime, MeetingTimeMin, MeetingTimeMax) - TotalMeetingTime;
            if (BonusMeetingTime >= 0)
                VotingTime += BonusMeetingTime;
            else
            {
                DiscussionTime += BonusMeetingTime;
                if (DiscussionTime < 0)
                {
                    VotingTime += DiscussionTime;
                    DiscussionTime = 0;
                }
            }
            Logger.Info($"DiscussionTime:{DiscussionTime}, VotingTime{VotingTime}", "MeetingTimeManager.OnReportDeadBody");
        }
    }
}