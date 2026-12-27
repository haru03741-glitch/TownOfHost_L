using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;
public sealed class Bait : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Bait),
            player => new Bait(player),
            CustomRoles.Bait,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewTOH + 100,
            SetUpOptionItem,
            "ベイト",
            "#00f7ff",
            flags: RoleFlags.ReportableByAll
        );
    public Bait(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        WaitTime = OptionWaitTime.GetFloat();

        Holdings.Subscribe(CustomRoleManager.MarkOthers, GetMarkOthers);
    }
    private static OptionItem OptionWaitTime, OptionMaxDelay, OptionActiveComms;
    enum OptionName
    {
        BaitWaitTime,
        BaitMaxDelay
    }
    public static bool WorksInComms => OptionActiveComms.GetBool();
    private static float WaitTime;
    private static void SetUpOptionItem()
    {
        OptionWaitTime = FloatOptionItem.Create(RoleInfo, OptionName.BaitWaitTime, new(0f, 15f, 1f), 0f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionMaxDelay = FloatOptionItem.Create(RoleInfo, OptionName.BaitMaxDelay, new(0f, 180f, 0.5f), 0f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionActiveComms = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanUseActiveComms, true, false);
    }

    public override void Add()
    {
        BaitKillPlayer = null;
    }
    public override void OnMurderPlayerAsTarget(MurderInfo info)
    {
        if (info.IsMeeting || info.IsSuicide) return;
        if (!OptionActiveComms.GetBool() && Utils.IsActive(SystemTypes.Comms)) return;

        var (killer, target) = info.AttemptTuple;
        BaitKillPlayer = killer;
        if (target.Is(CustomRoles.Bait) && !info.IsSuicide)
            _ = new LateTask(() =>
            {
                if (killer && killer.Data != null && !killer.Data.Disconnected && target && target.Data != null) killer.CmdReportDeadBody(target.Data);
                if (BaitKillPlayer == killer) BaitKillPlayer = null;
            }, 0.15f + WaitTime + OptionMaxDelay.GetFloat() * IRandom.Instance.Next(0, 101) / 100f, "Bait Self Report");
    }

    public static PlayerControl BaitKillPlayer;
    public static string GetMarkOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting = false)
    {
        seen ??= seer;

        if (BaitKillPlayer == null) return "";
        if (BaitKillPlayer == seer && seen == seer)
        {
            return Utils.ColorString(RoleInfo.RoleColor, "！");
        }
        return "";
    }
}