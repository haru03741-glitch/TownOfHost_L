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
    /// <summary>通信妨害の間もベイトが通報するか</summary>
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
        // 自殺ではキラーの警告の印を立てない (立てると本人の名前に印が残る)
        if (info.IsMeeting || info.IsSuicide) return;
        if (!OptionActiveComms.GetBool() && Utils.IsActive(SystemTypes.Comms)) return;

        var (killer, target) = info.AttemptTuple;
        BaitKillPlayer = killer;
        if (target.Is(CustomRoles.Bait) && !info.IsSuicide)
            _ = new LateTask(() =>
            {
                // 待つ間にキラーが抜けた時は通報させない (例外で印の後始末まで止めない)。印は自分が立てた分だけ外す
                if (killer && killer.Data != null && !killer.Data.Disconnected && target && target.Data != null) killer.CmdReportDeadBody(target.Data);
                if (BaitKillPlayer == killer) BaitKillPlayer = null;
            }, 0.15f + WaitTime + OptionMaxDelay.GetFloat() * IRandom.Instance.Next(0, 101) / 100f, "Bait Self Report");
    }

    public static PlayerControl BaitKillPlayer;
    /// <summary>
    /// キラーから見たベイト警告マーク
    /// キラーにはベイトをキルした時の警告マーク
    /// キラーが対象なためstatic実装
    /// </summary>
    /// <param name="seer">キラーの場合有効</param>
    /// <param name="seen">キラー自身またはスニッチの場合有効</param>
    /// <returns></returns>
    public static string GetMarkOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting = false)
    {
        //seenが省略の場合seer
        seen ??= seer;

        //キラーじゃなければ無し
        if (BaitKillPlayer == null) return "";
        if (BaitKillPlayer == seer && seen == seer)
        {
            return Utils.ColorString(RoleInfo.RoleColor, "！");
        }
        return "";
    }
}