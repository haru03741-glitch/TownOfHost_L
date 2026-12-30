using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;

namespace TownOfHostL.Roles.Madmate;

public sealed class MadSender : PortedRole, IKillFlashSeeable, IDeathReasonSeeable, ISelfVoter, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadSender),
            player => new MadSender(player),
            CustomRoles.MadSender,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 93550,
            SetupOptionItem,
            "msd",
            "#ff1919",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );

    static OptionItem OptionUses;
    static OptionItem OptionCanSeeImpostor;
    enum OptionName { SenderUses, MadSenderCanSeeImpostor }

    static void SetupOptionItem()
    {
        OptionUses = IntegerOptionItem.Create(RoleInfo, OptionName.SenderUses, new(0, 999, 1), 5, false).SetValueFormat(OptionFormat.Times);
        OptionCanSeeImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.MadSenderCanSeeImpostor, false, false);
    }

    public MadSender(PlayerControl player) : base(RoleInfo, player, () => HasTask.ForRecompute)
    {
        state = new();
        canSeeKillFlash = Options.MadmateCanSeeKillFlash.GetBool();
        canSeeDeathReason = Options.MadmateCanSeeDeathReason.GetBool();
    }
    static bool canSeeKillFlash;
    static bool canSeeDeathReason;
    public bool? CheckKillFlash(MurderInfo info) => canSeeKillFlash;
    public bool? CheckSeeDeathReason(PlayerControl seen) => canSeeDeathReason;

    readonly SenderState state;

    GavelState IGavelUser.Gavel => new(state.Left(OptionUses.GetInt()) > 0, Left: state.Left(OptionUses.GetInt()));
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
        => state.CheckVote(Player, votedForId, voter, OptionUses.GetInt());

    public bool TryIntercept(string text) => state.TryIntercept(Player, text, OptionUses.GetInt());

    public override void OnStartMeeting() => state.Reset();

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!OptionCanSeeImpostor.GetBool() || seer.PlayerId != Player.PlayerId || seen.PlayerId == seer.PlayerId) return "";
        var role = seen.GetCustomRole();
        return role.IsImpostor() || role is CustomRoles.Egoist ? "<#ff1919>★</color>" : "";
    }

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(state.Left(OptionUses.GetInt()) > 0 ? RoleInfo.RoleColor : (UnityEngine.Color)StringHelper.CodeColor("#cccccc"), $"({state.Left(OptionUses.GetInt())})");

    public bool HasPending => state.HasPending;
    public void ClearPendingLocal() => state.HasPending = false;
}
