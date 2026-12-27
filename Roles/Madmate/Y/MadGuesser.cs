using System.Linq;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Class;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Madmate;

public sealed class MadGuesser : VoteGuesser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadGuesser),
            player => new MadGuesser(player),
            CustomRoles.MadGuesser,
            () => OptionCanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.MadY + 700,
            SetupOptionItem,
            "マッドゲッサー",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );
    public override string GetRoleKey(bool infoLong) => Madmate.TaskMadmateRoleKey(Player, infoLong);
    public MadGuesser(PlayerControl player)
    : base(
        RoleInfo,
        player
        )
    {
        AlwaysSuicide = OptionAlwaysSuicide.GetBool();

        NumOfGuess = OptionNumOfGuess.GetInt();
        MultipleInMeeting = OptionMultipleInMeeting.GetBool();
        HideMisfire = OptionHideMisfire.GetBool();
        GuessAfterVote = OptionGuessAfterVote.GetBool();
        GuessMethod = OptionGuessMethod.GetValue();
    }

    private static OptionItem OptionCanVent;
    private static OptionItem OptionAlwaysSuicide;
    private static OptionItem OptionNumOfGuess;
    private static OptionItem OptionMultipleInMeeting;
    private static OptionItem OptionHideMisfire;
    private static OptionItem OptionGuessAfterVote;
    private static OptionItem OptionGuessMethod;
    enum OptionName
    {
        CanVent,
        MadGuesserAlwaysSuicide,
        GuesserNumOfGuess,
        GuesserMultipleInMeeting,
        GuesserHideMisfire,
        GuesserGuessAfterVote,
    }

    public static void SetupOptionItem()
    {
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, OptionName.CanVent, false, false);
        OptionAlwaysSuicide = BooleanOptionItem.Create(RoleInfo, OptionName.MadGuesserAlwaysSuicide, false, false);
        OptionNumOfGuess = IntegerOptionItem.Create(RoleInfo, OptionName.GuesserNumOfGuess, new(1, 15, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptionMultipleInMeeting = BooleanOptionItem.Create(RoleInfo, OptionName.GuesserMultipleInMeeting, false, false);
        OptionHideMisfire = BooleanOptionItem.Create(RoleInfo, OptionName.GuesserHideMisfire, false, false);
        OptionGuessAfterVote = BooleanOptionItem.Create(RoleInfo, OptionName.GuesserGuessAfterVote, false, false);
        OptionGuessMethod = StringOptionItem.Create(RoleInfo, "GuesserGuessMethod", GuessMethodSelections, 0, false);
        SetupSight(RoleInfo);
        Options.SetUpAddOnOptions(RoleInfo.RoleName, RoleInfo.Tab);
    }

}
