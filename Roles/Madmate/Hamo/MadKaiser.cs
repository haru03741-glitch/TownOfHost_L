using AmongUs.GameOptions;



using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;



namespace TownOfHostL.Roles.Madmate;



public sealed class MadKaiser : RoleBase

{

    // 役職の元: TownOfHost-hamo
    public static readonly SimpleRoleInfo RoleInfo =

        SimpleRoleInfo.Create(
            typeof(MadKaiser),
            player => new MadKaiser(player),
            CustomRoles.MadKaiser,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 23500,
            SetupOptionItem,
            "mk",
            "#8b0000",
            introSound: () => GetIntroSound(RoleTypes.Crewmate),
            countType: CountTypes.Crew
        );



    public MadKaiser(PlayerControl player)

    : base(

        RoleInfo,

        player

    )

    {
        Holdings.Subscribe(CustomRoleManager.EveryoneNeedsSeenNamesOthers, () => true);

        RequiredTaskPercent = OptionRequiredTaskPercent.GetInt();

    }



    static OptionItem OptionRequiredTaskPercent;



    enum OptionName

    {

        MadKaiserRequiredTaskPercent

    }



    private int RequiredTaskPercent;



    private static void SetupOptionItem()

    {

        OptionRequiredTaskPercent = IntegerOptionItem.Create(RoleInfo, OptionName.MadKaiserRequiredTaskPercent, new(5, 95, 5), 80, false)

            .SetValueFormat(OptionFormat.Percent);

        RoleAddAddons.Create(RoleInfo, MadMate: true, DefaaultOn: true);

    }



    public override void ApplyGameOptions(IGameOptions opt) { }



    private float GetTaskCompletePercent()

    {

        if (GameData.Instance == null || GameData.Instance.TotalTasks <= 0) return 0f;

        return 100f * GameData.Instance.CompletedTasks / GameData.Instance.TotalTasks;

    }



    public override void OverrideDisplayRoleNameAsSeen(PlayerControl seer, bool isMeeting, ref TownOfHostL.Core.RoleNameView view)

    {

        seer ??= Player;

        if (seer == Player) return;

        if (!seer.Is(CustomRoleTypes.Crewmate) && view.Enabled) return;



        view.Enabled = true;

        

        if (GetTaskCompletePercent() >= RequiredTaskPercent)

        {

            view.SetMainRole(RoleInfo.RoleColor, GetString("MadKaiserRevealedTitle"));

        }

        else

        {

            view.SetMainRole(StringHelper.CodeColor("#FFD700"), GetString("MadKaiserDisguiseTitle"));

        }

    }

}

