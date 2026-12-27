using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;
public sealed class StrayWolf : RoleBase, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
         SimpleRoleInfo.Create(
            typeof(StrayWolf),
            player => new StrayWolf(player),
            CustomRoles.StrayWolf,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpY + 900,
            SetupOptionItem,
            "はぐれ狼",
            isDesyncImpostor : true,
            assignInfo: new RoleAssignInfo(CustomRoles.StrayWolf, CustomRoleTypes.Impostor)
            {
                AssignCountRule = new(1, 1, 1)
            },
            flags: RoleFlags.FixedCount | RoleFlags.LoneImpostor
        );
    public StrayWolf(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCooldown = OptionKillCooldown.GetFloat();
        useGuard = new();
    }
    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionKillByImpostor;

    public static readonly string[] KillModes =
{
            "StrayWolfKillMode.Always", "StrayWolfKillMode.AfterCheck", "StrayWolfKillMode.None"
        };
    public static KillMode GetKillModes() => (KillMode)OptionKillByImpostor.GetValue();
    public enum KillMode
    {
        Always,
        AfterCheck,
        None
    }

    enum OptionName
    {
        StrayWolfKillByImpostor,
    }
    private static float KillCooldown;
    List<byte> useGuard = new();

    public static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(2.5f, 180f, 2.5f), 20f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionKillByImpostor = StringOptionItem.Create(RoleInfo, OptionName.StrayWolfKillByImpostor, KillModes, 0, false);
    }
    public float CalculateKillCooldown() => KillCooldown;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(true);
    }

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (!Is(info.AttemptKiller) || info.IsSuicide || !info.CanKill) return;

        (var killer, var target) = info.AttemptTuple;
        if (!target.Is(CustomRoleTypes.Impostor)) return;
        if (GetKillModes() == KillMode.Always) return;
        if (useGuard.Contains(target.PlayerId))
        {
            if(GetKillModes() == KillMode.None)
            {
                info.DoKill = false; return;
            }
            else
            {
                return;
            }
        }

        killer.RpcProtectedMurderPlayer(target);
        target.RpcProtectedMurderPlayer(target);
        NameColorManager.Add(killer.PlayerId, target.PlayerId);
        NameColorManager.Add(target.PlayerId, killer.PlayerId);

        useGuard.Add(target.PlayerId);
        Logger.Info($"{killer.GetNameWithRole()} : インポスター({target.GetNameWithRole()})からのキルガード", "StrayWolf");
        Utils.NotifyRoles();

        info.CanKill = false;
        return;
    }
    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        (var killer, var target) = info.AttemptTuple;
        if (killer.GetCustomRole().IsDirectKillRole()) return true;
        if (!killer.Is(CustomRoleTypes.Impostor)) return true;
        if (GetKillModes() == KillMode.Always) return true;
        if (useGuard.Contains(killer.PlayerId))
        {
            if (GetKillModes() == KillMode.None)
            {
                info.DoKill = false; return false;
            }
            else
            {
                return true;
            }
        }

        killer.RpcProtectedMurderPlayer(target);
        target.RpcProtectedMurderPlayer(target);
        NameColorManager.Add(killer.PlayerId, target.PlayerId);
        NameColorManager.Add(target.PlayerId, killer.PlayerId);

        useGuard.Add(killer.PlayerId);
        Logger.Info($"{target.GetNameWithRole()} : インポスター({killer.GetNameWithRole()})へのキルガード", "StrayWolf");
        Utils.NotifyRoles();

        info.CanKill = false;
        return true;
    }
}