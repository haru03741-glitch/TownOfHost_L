using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

/// <summary>
/// 自宅警備員。特に能力の無いクルーメイト。タスクも無い。
/// やること (自宅を警備する・ゴロゴロする…) が本人の名前の下に出て、会議が終わるたびに別の物へ変わる
/// (元はタスク一覧の 1 行。ホストだけで動かすため名前の下に出す)。
/// </summary>
public sealed class HomeSecurityGuard : RoleBase
{
    // 役職の元: SuperNewRoles
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(HomeSecurityGuard),
            player => new HomeSecurityGuard(player),
            CustomRoles.HomeSecurityGuard,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 191400,
            null,
            "hsg",
            "#00ff00"
        );
    public HomeSecurityGuard(PlayerControl player) : base(RoleInfo, player, () => HasTask.False)
    {
        currentIndex = -1;
        PickNext();
    }

    // やることの数 (HomeSecurityGuardTask1〜12)
    public const int TaskTextMax = 12;
    int currentIndex;

    void PickNext()
    {
        int next;
        do next = IRandom.Instance.Next(TaskTextMax);
        while (next == currentIndex && TaskTextMax > 1);
        currentIndex = next;
    }
    public override void AfterMeetingTasks()
    {
        if (!Player.IsAlive()) return;
        PickNext();
        Utils.NotifyRoles(SpecifySeer: Player);
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seer != Player || seen != Player || isForMeeting || !Player.IsAlive()) return "";
        var size = isForHud ? "" : "<size=60%>";
        return size + Utils.ColorString(RoleInfo.RoleColor, GetString($"HomeSecurityGuardTask{currentIndex + 1}"));
    }
}
