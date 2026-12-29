using System;
using System.Linq;
using UnityEngine;
using AmongUs.GameOptions;
using Hazel;

using TownOfHostL.Core.Win;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.Core;

public partial class SimpleRoleInfo
{
    public Type ClassType;
    public Func<PlayerControl, RoleBase> CreateInstance;
    public CustomRoles RoleName;
    public Func<RoleTypes> BaseRoleType;
    public CustomRoleTypes CustomRoleType;
    public CountTypes CountType;
    public Color RoleColor;
    public string RoleColorCode;
    public int ConfigId;
    public TabGroup Tab;
    public OptionItem RoleOption => CustomRoleSpawnChances[RoleName];
    public bool IsEnable = false;
    public OptionCreatorDelegate OptionCreator;
    public string ChatCommand;
    public bool IsDesyncImpostor;
    public RoleFlags Flags;
    private Func<AudioClip> introSound;
    public AudioClip IntroSound => introSound?.Invoke();
    private Func<bool> canMakeMadmate;
    public bool CanMakeMadmate => canMakeMadmate?.Invoke() == true;
    public RoleAssignInfo AssignInfo { get; }
    public CustomRoles? IntroTeam { get; private set; }
    public bool IntroShowsImpostorCount { get; private set; }
    public bool IntroAsCrewmate { get; private set; }
    public Func<PlayerControl, (bool hasCommonTasks, int numLong, int numShort)?> TaskCount { get; private set; }
    internal void SetIntro(CustomRoles? team, bool asCrewmate, bool showsCount)
    {
        IntroTeam = team;
        IntroAsCrewmate = asCrewmate;
        IntroShowsImpostorCount = showsCount;
    }
    public bool OnlyVentCleaningTask { get; private set; }
    public KillingFaction KillingFaction { get; private set; }
    public WinTakeOver[] WinTakeOvers { get; private set; }
    public Func<string> LobbyWarning { get; private set; }

    private SimpleRoleInfo(
        Type classType,
        Func<PlayerControl, RoleBase> createInstance,
        CustomRoles roleName,
        Func<RoleTypes> baseRoleType,
        CustomRoleTypes customRoleType,
        CountTypes countType,
        int configId,
        OptionCreatorDelegate optionCreator,
        string chatCommand,
        string colorCode,
        bool isDesyncImpostor,
        TabGroup tab,
        Func<AudioClip> introSound,
        Func<bool> canMakeMadmate,
        RoleAssignInfo assignInfo,
        RoleFlags flags
    )
    {
        ClassType = classType;
        CreateInstance = player =>
        {
            OptionItem.MarkRoleInGame(RoleName);
            return createInstance(player);
        };
        RoleName = roleName;
        BaseRoleType = baseRoleType;
        CustomRoleType = customRoleType;
        CountType = countType;
        ConfigId = configId;
        OptionCreator = optionCreator;
        IsDesyncImpostor = isDesyncImpostor;
        this.introSound = introSound;
        this.canMakeMadmate = canMakeMadmate;
        ChatCommand = chatCommand;
        AssignInfo = assignInfo;
        Flags = flags;

        if (colorCode == "")
            colorCode = customRoleType switch
            {
                CustomRoleTypes.Impostor or CustomRoleTypes.Madmate => "#ff1919",
                CustomRoleTypes.Crewmate => "#8cffff",
                _ => "#ffffff"
            };
        RoleColorCode = colorCode;

        _ = TownOfHostL.Platform.HtmlColor.TryParse(colorCode, out RoleColor);

        if (tab == TabGroup.ModMainSettings)
            tab = CustomRoleType switch
            {
                CustomRoleTypes.Impostor => TabGroup.ImpostorRoles,
                CustomRoleTypes.Madmate => TabGroup.MadmateRoles,
                CustomRoleTypes.Crewmate => TabGroup.CrewmateRoles,
                CustomRoleTypes.Neutral => TabGroup.NeutralRoles,
                CustomRoleTypes.Unit => TabGroup.UnitRoles,
                _ => tab
            };
        Tab = tab;

        CustomRoleManager.AllRolesInfo.Add(roleName, this);
    }
    public static SimpleRoleInfo Create(
        Type classType,
        Func<PlayerControl, RoleBase> createInstance,
        CustomRoles roleName,
        Func<RoleTypes> baseRoleType,
        CustomRoleTypes customRoleType,
        int configId,
        OptionCreatorDelegate optionCreator,
        string chatCommand,
        string colorCode = "",
        bool isDesyncImpostor = false,
        TabGroup tab = TabGroup.ModMainSettings,
        Func<AudioClip> introSound = null,
        Func<bool> canMakeMadmate = null,
        CountTypes? countType = null,
        RoleAssignInfo assignInfo = null,
        RoleFlags flags = RoleFlags.None,
        CustomRoles? introTeam = null,
        bool introShowsImpostorCount = false,
        bool? introAsCrewmate = null,
        Func<PlayerControl, (bool hasCommonTasks, int numLong, int numShort)?> taskCount = null,
        bool onlyVentCleaningTask = false,
        KillingFaction killingFaction = null,
        WinTakeOver[] winTakeOvers = null,
        Func<string> lobbyWarning = null
    )
    {
        countType ??= customRoleType == CustomRoleTypes.Impostor ? CountTypes.Impostor : CountTypes.Crew;
        assignInfo ??= new RoleAssignInfo(roleName, customRoleType);

        SimpleRoleInfo info =
            new(
                classType,
                createInstance,
                roleName,
                baseRoleType,
                customRoleType,
                countType.Value,
                configId,
                optionCreator,
                chatCommand,
                colorCode,
                isDesyncImpostor,
                tab,
                introSound,
                canMakeMadmate,
                assignInfo,
                flags
            );
        info.IntroTeam = introTeam;
        info.IntroShowsImpostorCount = introShowsImpostorCount;
        info.IntroAsCrewmate = introAsCrewmate ?? (isDesyncImpostor && customRoleType == CustomRoleTypes.Crewmate);
        info.TaskCount = taskCount;
        info.OnlyVentCleaningTask = onlyVentCleaningTask;
        info.KillingFaction = killingFaction;
        info.WinTakeOvers = winTakeOvers;
        info.LobbyWarning = lobbyWarning;
        return info;
    }
    public static SimpleRoleInfo CreateForVanilla(
        Type classType,
        Func<PlayerControl, RoleBase> createInstance,
        RoleTypes baseRoleType,
        string colorCode = "",
        bool canMakeMadmate = false,
        RoleAssignInfo assignInfo = null,
        RoleFlags flags = RoleFlags.None
    )
    {
        CustomRoles roleName;
        CustomRoleTypes customRoleType;
        CountTypes countType = CountTypes.Crew;

        switch (baseRoleType)
        {
            case RoleTypes.Engineer:
                roleName = CustomRoles.Engineer;
                customRoleType = CustomRoleTypes.Crewmate;
                break;
            case RoleTypes.Scientist:
                roleName = CustomRoles.Scientist;
                customRoleType = CustomRoleTypes.Crewmate;
                break;
            case RoleTypes.Tracker:
                roleName = CustomRoles.Tracker;
                customRoleType = CustomRoleTypes.Crewmate;
                break;
            case RoleTypes.Noisemaker:
                roleName = CustomRoles.Noisemaker;
                customRoleType = CustomRoleTypes.Crewmate;
                break;
            case RoleTypes.Detective:
                roleName = CustomRoles.Detective;
                customRoleType = CustomRoleTypes.Crewmate;
                break;
            case RoleTypes.Judge:
                roleName = CustomRoles.Judge;
                customRoleType = CustomRoleTypes.Crewmate;
                break;
            case RoleTypes.GuardianAngel:
                roleName = CustomRoles.GuardianAngel;
                customRoleType = CustomRoleTypes.Crewmate;
                break;
            case RoleTypes.Impostor:
                roleName = CustomRoles.Impostor;
                customRoleType = CustomRoleTypes.Impostor;
                countType = CountTypes.Impostor;
                break;
            case RoleTypes.Shapeshifter:
                roleName = CustomRoles.Shapeshifter;
                customRoleType = CustomRoleTypes.Impostor;
                countType = CountTypes.Impostor;
                break;
            case RoleTypes.Phantom:
                roleName = CustomRoles.Phantom;
                customRoleType = CustomRoleTypes.Impostor;
                countType = CountTypes.Impostor;
                break;
            case RoleTypes.Viper:
                roleName = CustomRoles.Viper;
                customRoleType = CustomRoleTypes.Impostor;
                countType = CountTypes.Impostor;
                break;
            default:
                roleName = CustomRoles.Crewmate;
                customRoleType = CustomRoleTypes.Crewmate;
                break;
        }
        return
            new(
                classType,
                createInstance,
                roleName,
                () => baseRoleType,
                customRoleType,
                countType,
                -1,
                null,
                null,
                colorCode,
                false,
                TabGroup.ModMainSettings,
                null,
                () => canMakeMadmate,
                assignInfo ?? new(roleName, customRoleType),
                flags | RoleFlags.Vanilla
            );
    }
    public delegate void OptionCreatorDelegate();
}