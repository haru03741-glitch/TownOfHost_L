using System.Collections.Generic;
using TownOfHostL.Roles.Impostor;
using TownOfHostL.Roles.Madmate;
using static TownOfHostL.Modules.MeetingVoteManager;

namespace TownOfHostL.Modules
{
    public static class SelfVoteManager
    {
        public static byte SkipId = Skip;
        public static Dictionary<byte, bool> CheckVote = new();
        [Attributes.GameModuleInitializer]
        public static void Init()
        {
            CheckVote.Clear();
            RoomTaskAssign.AllRoomTasker.Clear();
        }
        public static void AddSelfVotes(PlayerControl player)
        {
            CheckVote.TryAdd(player.PlayerId, false);
        }

        public enum VoteStatus
        {
            Skip,
            Self,
            Vote,
        }
        public static bool CheckSelfVoteMode(PlayerControl player, byte id, out VoteStatus status)
        {
            Check(player);
            var mode = CheckVote[player.PlayerId];
            if (player.PlayerId == id)
            {
                status = VoteStatus.Self;
                CheckVote[player.PlayerId] = !mode;
                mode = !mode;
            }
            else if (Skip == id)
                status = VoteStatus.Skip;
            else
                status = VoteStatus.Vote;
            Logger.Info($"player: {Main.AllPlayerNames[player.PlayerId]} mode: {mode} status: {status}", "SelfVoteManager");
            return mode;
        }

        private static void Check(PlayerControl player)
        {
            if (!CheckVote.ContainsKey(player.PlayerId))
            {
                AddSelfVotes(player);
                Logger.Info($"×チェックに失敗 {player.PlayerId}を追加しました", "SelfVoteManager");
            }
        }

        public static void SetMode(PlayerControl player, bool mode)
            => CheckVote[player.PlayerId] = mode;

        public static bool Canuseability()
        {
            if (FirstTurnMeeting.CantAbilityNow) return false;
            if (MadAvenger.Skill) return false;
            if (Assassin.NowUse) return false;

            return true;
        }

        public enum PickResult
        {
            Pass,
            Cancel,
            Pick,
        }

        public static PickResult SelfVotePick(PlayerControl player, byte votedForId, string modeKey, string voteKey)
        {
            if (!CheckSelfVoteMode(player, votedForId, out var status)) return PickResult.Pass;
            switch (status)
            {
                case VoteStatus.Self:
                    Utils.SendMessage(string.Format(Translator.GetString("SkillMode"), Translator.GetString(modeKey), Translator.GetString(voteKey)) + Translator.GetString("VoteSkillMode"), player.PlayerId);
                    SetMode(player, true);
                    return PickResult.Cancel;
                case VoteStatus.Skip:
                    Utils.SendMessage(Translator.GetString("VoteSkillFin"), player.PlayerId);
                    SetMode(player, false);
                    return PickResult.Cancel;
                default:
                    SetMode(player, false);
                    return PickResult.Pick;
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
        [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
        static class ResetModePatch
        {
            public static void Prefix()
            {
                foreach (var id in new List<byte>(CheckVote.Keys)) CheckVote[id] = false;
            }
        }

        public enum AbilityVoteMode
        {
            NomalVote,
            SelfVote,
        }
    }
}