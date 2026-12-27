using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;

public sealed class FakeJester : PortedRole, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(FakeJester),
            player => new FakeJester(player),
            CustomRoles.FakeJester,
            () => Jester.CanVent ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 85400,
            SetupOptionItem,
            "fje",
            "#ec62a5",
            introSound: () => GetIntroSound(RoleTypes.Crewmate)
        );

    public FakeJester(PlayerControl player) : base(RoleInfo, player)
    {
    }

    static OptionItem OptionAwakenMeetingCount;
    static OptionItem OptionIsAdditionalWin;

    enum OptionName
    {
        FakeJesterAwakenMeetingCount,
        FakeJesterIsAdditionalWin,
    }

    static void SetupOptionItem()
    {
        OptionAwakenMeetingCount = IntegerOptionItem.Create(RoleInfo, OptionName.FakeJesterAwakenMeetingCount,
            new(3, 5, 1), 3, false)
            .SetValueFormat(OptionFormat.Times);
        OptionIsAdditionalWin = BooleanOptionItem.Create(RoleInfo, OptionName.FakeJesterIsAdditionalWin, true, false);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = 0f;
        AURoleOptions.EngineerInVentMaxTime = 0f;
        opt.SetVision(false);
    }

    private int passedMeetingCount;
    private bool isAwakened;

    public override void OnStartMeeting()
    {
        passedMeetingCount++;
        if (!isAwakened && passedMeetingCount >= OptionAwakenMeetingCount.GetInt())
        {
            isAwakened = true;
            Utils.SendMessage(GetString("FakeJester.Awaken"), Player.PlayerId);
            Utils.AddGameLog("FakeJester", string.Format(GetString("FakeJester.log"), Player.ColoredName()));
        }
    }

    public override CustomRoles Misidentify() => isAwakened ? CustomRoles.NotAssigned : CustomRoles.Jester;

    protected override void RoleNameAsSeen(PlayerControl seer, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
    {
        if (!isAwakened) return;

        if (seer.PlayerId == Player.PlayerId)
        {
            return;
        }

        roleText += $"{Utils.GetRoleColorAndName(CustomRoles.FakeJester)}";
    }

    public bool CheckWin(ref CustomRoles winnerRole)
    {
        if (!isAwakened || !Player.IsAlive()) return false;

        if (OptionIsAdditionalWin.GetBool())
        {
            winnerRole = CustomRoles.FakeJester;
            return true;
        }

        if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.FakeJester, Player.PlayerId))
        {
            CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);
        }
        return false;
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || !Is(seen) || !Player.IsAlive()) return "";
        if (!isAwakened) return "";

        var mes = $"<color={RoleInfo.RoleColorCode}>{GetString("FakeJester.AwakenedLabel")}</color>";
        return isForHud ? mes : $"<size=40%>{mes}</size>";
    }
}
