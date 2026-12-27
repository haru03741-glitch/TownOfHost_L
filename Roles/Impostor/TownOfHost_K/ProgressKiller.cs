using AmongUs.GameOptions;

using UnityEngine;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

public sealed class ProgressKiller : PortedRole, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(ProgressKiller),
            player => new ProgressKiller(player),
            CustomRoles.ProgressKiller,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 6200,
            SetupOptionItem,
            "pk"
        );
    public ProgressKiller(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        RequiredKillCount = OptionRequiredKillCount.GetInt();
        HideTaskTotal = OptionHideTaskTotal.GetBool();
    }
    public static OptionItem OptionRequiredKillCount;
    public static OptionItem OptionHideTaskTotal;
    enum OptionName
    {
        ProgressKillerRequiredKillCount,
        ProgressKillerHideTaskTotal,
    }
    public static int RequiredKillCount;
    public static bool HideTaskTotal;
    private static void SetupOptionItem()
    {
        OptionRequiredKillCount = IntegerOptionItem.Create(RoleInfo, OptionName.ProgressKillerRequiredKillCount, new(0, 15, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptionHideTaskTotal = BooleanOptionItem.Create(RoleInfo, OptionName.ProgressKillerHideTaskTotal, false, false);
    }
    public override bool NeedsSeenNames => true;
    public bool CanSeeTaskProgress()
        => Player.IsAlive() && MyState.GetKillCount(true) >= RequiredKillCount;
    public bool CanSeeTaskProgress(PlayerControl seen)
        => CanSeeTaskProgress()
        && seen != null
        && seen != Player
        && Utils.HasTasks(seen.Data, false);
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (!info.IsSuicide)
            Utils.NotifyRoles(SpecifySeer: Player);
    }
    public override void OverrideProgressTextAsSeer(PlayerControl seen, ref bool enabled, ref string text)
    {
        if (!CanSeeTaskProgress(seen)) return;
        enabled = true;
        var comms = Utils.IsActive(SystemTypes.Comms);
        text = Utils.GetTaskProgressText(seen.PlayerId, comms);
        if (HideTaskTotal)
            text = HideTaskTotalCount(text);
    }
    /// <summary>所持数を隠してみた。完了数と完了色はそのまま。</summary>
    static string HideTaskTotalCount(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var open = text.IndexOf('(');
        var slash = text.IndexOf('/', open + 1);
        var close = text.IndexOf(')', slash + 1);
        if (open < 0 || slash < 0 || close < 0) return text;
        return text[..slash] + text[close..];
    }
    public override string GetProgressText(bool comms = false)
    {
        var killCount = MyState.GetKillCount(true);
        if (killCount >= RequiredKillCount)
            return Utils.ColorString(RoleInfo.RoleColor, "★");
        return Utils.ColorString(Palette.ImpostorRed.ShadeColor(0.5f), $"({killCount}/{RequiredKillCount})");
    }
}
