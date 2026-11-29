using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Modules.Net;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;

// 抜け出し屋: 会議中に自分へ投票すると、自分だけ会議を抜けて船内へ戻る。会議が続いている間も歩いてタスクができる。
// 抜けた時の票は投票スキップとして数える。ホストが抜け出し屋の時は使えない。
public sealed class Truant : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Truant),
            player => new Truant(player),
            CustomRoles.Truant,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewL + 100,
            SetupOptionItem,
            "tru",
            "#7fb8a4"
        );

    public Truant(PlayerControl player)
    : base(RoleInfo, player)
    {
        usesLeft = OptionNumOfUse.GetInt();
    }

    private static OptionItem OptionNumOfUse;
    private enum OptionName
    {
        TruantNumOfUse,
    }

    private int usesLeft;

    private static void SetupOptionItem()
    {
        OptionNumOfUse = IntegerOptionItem.Create(RoleInfo, OptionName.TruantNumOfUse, new(1, 15, 1), 2, false)
            .SetValueFormat(OptionFormat.Times);
    }

    private bool CanUse => Player.IsAlive() && usesLeft > 0 && !Player.AmOwner && SelfVoteManager.Canuseability();

    public override bool CheckVoteAsVoter(PlayerControl votedFor)
    {
        if (!AmongUsClient.Instance.AmHost || votedFor == null || !Is(votedFor)) return true;
        if (Player.AmOwner)
        {
            Utils.SendMessage(Translator.GetString("TruantHostCannot"), Player.PlayerId);
            return true;
        }
        if (!CanUse || !MeetingEscape.Escape(Player)) return true;
        usesLeft--;
        MeetingVoteManager.Instance?.SetVote(Player.PlayerId, MeetingVoteManager.Skip, isIntentional: false);
        // 自分への票は数えず、投票の印は消す (本人の会議の画面はもう無い)
        return false;
    }

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(usesLeft > 0 ? RoleInfo.RoleColor : UnityEngine.Color.gray, $"({usesLeft})");

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || !Is(seen) || !CanUse) return "";
        return Translator.GetString("TruantVote").Color(RoleInfo.RoleColor);
    }
}
