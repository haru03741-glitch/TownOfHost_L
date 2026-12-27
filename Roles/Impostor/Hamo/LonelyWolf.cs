using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

public sealed class LonelyWolf : PortedRole, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(LonelyWolf),
            player => new LonelyWolf(player),
            CustomRoles.LonelyWolf,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 92600,
            SetupOptionItem,
            "lwo",
            "#FF1919",
            flags: RoleFlags.LoneImpostor
        );

    static OptionItem OptionKillCooldown;
    static OptionItem OptionMadImpostor;
    enum OptionName { LonelyWolfMadImpostor }

    static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0.5f, 180f, 0.5f), 30f, false).SetValueFormat(OptionFormat.Seconds);
        OptionMadImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.LonelyWolfMadImpostor, true, false);
    }

    public LonelyWolf(PlayerControl player) : base(RoleInfo, player) { }

    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();

    static bool IsKillableNonCrew(PlayerControl target)
    {
        var role = target.GetCustomRole();
        if (role.IsCrewmate() || role.IsMadmate()) return false;
        if (role.IsImpostor()) return true;
        return target.GetRoleClass() is IKiller k && k.CanUseKillButton();
    }

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;
        if (killer.PlayerId != Player.PlayerId || target == null || !IsKillableNonCrew(target)) return;
        info.DoKill = false;
        if (target.GetCustomRole().IsImpostor() && !OptionMadImpostor.GetBool())
        {
            // キルが弾かれる
            killer.RpcProtectedMurderPlayer(target);
            killer.SetKillCooldown();
            return;
        }
        MakeMadmate(target);
    }

    void MakeMadmate(PlayerControl target)
    {
        Player.RpcProtectedMurderPlayer(target);
        target.RpcProtectedMurderPlayer(target);
        After(() => Player.SetKillCooldown(target: target), Main.LagTime, "LonelyWolf.Kc");
        Utils.AddGameLog("SideKick", string.Format(GetString("log.Sidekick"), target.ColoredName() + $"({RoleText.GetRoleNameText(target.PlayerId)})", Player.ColoredName()));
        target.RpcChangeRole(CustomRoles.SKMadmate);
        // お互いが分かる
        NameColorManager.Add(Player.PlayerId, target.PlayerId, "#ff1919");
        NameColorManager.Add(target.PlayerId, Player.PlayerId, "#ff1919");
        SendRoleInfoNextMeeting(target.PlayerId);
        target.RpcSetRole(CustomRoles.SKMadmate.GetRoleInfo()?.BaseRoleType() ?? RoleTypes.Crewmate, true);
        Main.SKMadmateNowCount++;
        target.MarkDirtySettings();
        Utils.NotifyRoles();
    }

    protected override void RoleNameAsSeen(PlayerControl seer, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
    {
        if (seer == null || seer.PlayerId == Player.PlayerId) return;
        var r = seer.GetCustomRole();
        if (r.IsImpostor() && !r.HasRoleFlag(RoleFlags.LoneImpostor)) enabled = true;
    }
}
