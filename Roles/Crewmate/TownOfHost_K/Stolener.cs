using System.Collections.Generic;
using AmongUs.GameOptions;

using TownOfHostL.Roles.AddOns;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Stolener : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Stolener),
            player => new Stolener(player),
            CustomRoles.Stolener,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 35700,
            SetupOptionItem,
            "slt",
            "#605eb7"
        );
    public Stolener(PlayerControl player)
    : base(
        RoleInfo,
        player)
    {
        Killer = byte.MaxValue;
        CanUseaddon = OptionCanUseaddon.GetBool();
        CanUseAddonfinish = OptionCanUseaddonOnfinish.GetBool();
    }
    enum OptionName
    {
        StolenerCanuseaddon,
        StolenerCanUseaddonOnfinish,
    }
    static OptionItem OptionCanUseaddon; static bool CanUseaddon;
    static OptionItem OptionCanUseaddonOnfinish; static bool CanUseAddonfinish;
    //自身がアドオンを使えるか
    public bool ICanUseaddon => CanUseaddon && (!CanUseAddonfinish || MyTaskState.IsTaskFinished);
    byte Killer;//処理キャンセル用のキラー関数
    static void SetupOptionItem()
    {
        OptionCanUseaddon = BooleanOptionItem.Create(RoleInfo, OptionName.StolenerCanuseaddon, true, false);
        OptionCanUseaddonOnfinish = BooleanOptionItem.Create(RoleInfo, OptionName.StolenerCanUseaddonOnfinish, true, false, OptionCanUseaddon);
        RoleAddAddons.Create(RoleInfo, DefaaultOn: true);
    }
    public override bool OnCompleteTask()
    {
        if (CanUseAddonfinish && ICanUseaddon) RoleAddAddons.GrantTo(Player, CustomRoles.Stolener);
        return true;
    }
    ///マジシャンとかのキルでも受け渡したい
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || player.IsAlive() || Killer != byte.MaxValue) return;
        var realkiller = player?.GetRealKiller();

        Killer = realkiller?.PlayerId ?? (byte.MaxValue - 1);
        RoleAddAddons.GrantTo(realkiller, CustomRoles.Stolener);
        Logger.Info($"キラー設定：{realkiller?.Data?.name ?? "無し"}", "Stolener");
        realkiller?.SetKillCooldown(ForceProtect: true);
        Utils.NotifyRoles();

        if (realkiller is not null && RoleAddAddons.AllData.TryGetValue(CustomRoles.Stolener, out var add) && add.Gives(CustomRoles.Guarding))
            Guarding.AddGuards(realkiller, AddOnValues.Total(Player, CustomRoles.Guarding, AddOnValues.Guards));
        Utils.SyncAllSettings();
    }
}
