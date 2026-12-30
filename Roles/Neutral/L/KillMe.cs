using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

public sealed class KillMe : RoleBase, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(KillMe),
            player => new KillMe(player),
            CustomRoles.KillMe,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuL + 300,
            SetupOptionItem,
            "kme",
            "#ff6fa5"
        );

    public KillMe(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.False)
    {
    }

    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 35);
    }

    private byte chosen = byte.MaxValue;
    private bool pickedThisMeeting;

    public override CustomRoles TellResults(PlayerControl player) => CustomRoles.Crewmate;

    public override void OnStartMeeting() => pickedThisMeeting = false;

    GavelState IGavelUser.Gavel => new(!pickedThisMeeting, Spent: pickedThisMeeting);
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !Player.IsAlive() || pickedThisMeeting || !SelfVoteManager.Canuseability()) return true;
        var pick = SelfVoteManager.SelfVotePick(Player, votedForId, "Mode.KillMe", "Vote.KillMe");
        if (pick == SelfVoteManager.PickResult.Pass) return true;
        if (pick == SelfVoteManager.PickResult.Cancel) return false;
        var target = Utils.GetPlayerById(votedForId);
        if (target == null || !target.IsAlive() || Is(target)) return false;
        chosen = target.PlayerId;
        pickedThisMeeting = true;
        Logger.Info($"{Player.GetNameWithRole()} は {target.GetNameWithRole()} にキルされたい", nameof(KillMe));
        Utils.SendMessage(string.Format(GetString("KillMePicked"), target.GetRealName()), Player.PlayerId, Utils.ColorString(RoleInfo.RoleColor, GetString("KillMe")));
        Utils.SendMessage(GetString("KillMeWished"), target.PlayerId, Utils.ColorString(RoleInfo.RoleColor, GetString("KillMeWishedTitle")));
        return false;
    }

    public override void OnMurderPlayerAsTarget(MurderInfo info)
    {
        if (info.IsSuicide || chosen == byte.MaxValue) return;
        var killer = info.AttemptKiller;
        if (killer == null || killer.PlayerId != chosen) return;
        Logger.Info($"{Player.GetNameWithRole()} は望んだ相手 {killer.GetNameWithRole()} にキルされた", nameof(KillMe));
        if (CustomWinnerHolder.ResetAndSetAndChWinner((CustomWinner)CustomRoles.KillMe, Player.PlayerId))
        {
            CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);
            CustomWinnerHolder.CantWinPlayerIds.Remove(Player.PlayerId);
        }
    }

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!Is(seer) || seen.PlayerId != chosen) return "";
        return Utils.ColorString(RoleInfo.RoleColor, "♡");
    }

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || !Is(seen) || pickedThisMeeting || !Player.IsAlive()) return "";
        return GetString("KillMeVote").Color(RoleInfo.RoleColor);
    }
}
