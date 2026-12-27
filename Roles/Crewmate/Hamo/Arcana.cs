using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Arcana : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Arcana),
            player => new Arcana(player),
            CustomRoles.Arcana,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 39300,
            SetupOptionItem,
            "arc",
            "#FF33D4",
            introSound: () => GetIntroSound(RoleTypes.Crewmate),
            countType: CountTypes.Crew
        );

    public Arcana(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
    }

    static OptionItem OptionReflectRoleChange;
    static OptionItem OptionReflectAttributeGrant;
    static OptionItem OptionKnowSelf;
    private static Options.OverrideTasksData Tasks;

    enum OptionName
    {
        ArcanaReflectRoleChange,
        ArcanaReflectAttributeGrant,
        ArcanaKnowSelf,
    }

    static void SetupOptionItem()
    {
        OptionReflectRoleChange = BooleanOptionItem.Create(RoleInfo, OptionName.ArcanaReflectRoleChange, true, false);
        OptionReflectAttributeGrant = BooleanOptionItem.Create(RoleInfo, OptionName.ArcanaReflectAttributeGrant, false, false);
        Tasks = Options.OverrideTasksData.Create(RoleInfo, RoleInfo.RoleName, tasks: (false, 4, 3, 4));
        OptionKnowSelf = BooleanOptionItem.Create(RoleInfo, OptionName.ArcanaKnowSelf, false, false);
    }

    public static bool ReflectRoleChangeEnabled => OptionReflectRoleChange.GetBool();
    public static bool ReflectAttributeGrantEnabled => OptionReflectAttributeGrant.GetBool();

    public static int CountAliveCrewmates()
    {
        var count = 0;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            var role = pc.GetTellResults(null);
            if (role.IsCrewmate() || role.IsMadmate()) count++;
        }
        return count;
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seen) || !Player.IsAlive()) return "";
        if (MyTaskState.HasCompletedEnoughCountOfTasks(1) is false) return "";

        var count = CountAliveCrewmates();
        var mes = $"<color={RoleInfo.RoleColorCode}>{string.Format(GetString("Arcana.AliveCrewmateCount"), count)}</color>";
        return isForHud ? mes : $"<size=40%>{mes}</size>";
    }

    public override CustomRoles Misidentify() => OptionKnowSelf.GetBool() ? CustomRoles.NotAssigned : CustomRoles.Crewmate;
    public override CustomRoles TellResults(PlayerControl player) => CustomRoles.Crewmate;


    public static void ReflectKillRoleChanger(PlayerControl changer, PlayerControl arcanaTarget)
    {
        if (changer == null || arcanaTarget == null) return;
        if (!AmongUsClient.Instance.AmHost) return;

        Utils.SendMessage(string.Format(GetString("Arcana.ReflectRoleChangeAnnounce"),
            arcanaTarget.ColoredName(),
            changer.ColoredName()));

        Utils.AddGameLog("Arcana",
            string.Format(GetString("Arcana.LogRoleReflect"), arcanaTarget.ColoredName(), changer.ColoredName()));

        _ = new LateTask(() =>
        {
            if (changer != null && changer.IsAlive())
                Kill.Suicide(changer);
        }, Main.LagTime, "Arcana.ReflectKillRoleChanger", true);
    }

    public static void ReflectKillAttributeGranter(PlayerControl granter, PlayerControl arcanaTarget)
    {
        if (granter == null || arcanaTarget == null) return;
        if (!AmongUsClient.Instance.AmHost) return;

        Utils.SendMessage(string.Format(GetString("Arcana.ReflectAttributeGrantAnnounce"),
            arcanaTarget.ColoredName(),
            granter.ColoredName()), granter.PlayerId);

        Utils.AddGameLog("Arcana",
            string.Format(GetString("Arcana.LogAddonReflect"), arcanaTarget.ColoredName(), granter.ColoredName()));

        granter.RpcProtectedMurderPlayer();
    }
}
