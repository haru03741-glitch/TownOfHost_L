using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Madmate;

public sealed class MadCount : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadCount),
            player => new MadCount(player),
            CustomRoles.MadCount,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 76950,
            SetupOptionItem,
            "mdc",
            "#be7c35",
            true
        );

    public MadCount(PlayerControl player) : base(RoleInfo, player)
    {
        count = 0f;
        canVent = OptionCanVent.GetBool();
    }

    static OptionItem OptionCanVent;
    bool canVent;
    float count;

    enum OptionName { MadCountCanVent }

    static void SetupOptionItem()
    {
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, OptionName.MadCountCanVent, true, false);
        RoleAddAddons.Create(RoleInfo, MadMate: true, DefaaultOn: true);
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!Player.IsAlive()) return;
        if (GameStates.IsMeeting) return;

        var seesImpostor = Player.GetPlayersInAbilityRangeSorted(false)
            .Any(pc => pc != null && pc.IsAlive() && pc.GetCustomRole().IsImpostor());

        if (seesImpostor)
        {
            count += UnityEngine.Time.fixedDeltaTime;
        }
    }

    public override void OnStartMeeting()
    {
        if (AmongUsClient.Instance.AmHost)
            Utils.SendMessage(string.Format(GetString("MadCountMeetingMessage"), (int)count), Player.PlayerId);

        count = 0f;
    }

    public override bool CanClickUseVentButton => canVent;

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null,
        bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || seer.PlayerId != seen.PlayerId || !Player.IsAlive()) return "";
        return "";
    }

}
