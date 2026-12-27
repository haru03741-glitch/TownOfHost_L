using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor
{
    public sealed class Mole : PortedRole, IImpostor
    {
        public static readonly SimpleRoleInfo RoleInfo =
            SimpleRoleInfo.Create(
                typeof(Mole),
                player => new Mole(player),
                CustomRoles.Mole,
                () => RoleTypes.Impostor,
                CustomRoleTypes.Impostor,
                (int)Options.offsetId.Hamo + 5700,
                null,
                "ml"
            );
        public Mole(PlayerControl player)
        : base(
            RoleInfo,
            player
        )
        {
            ventcount = 0;
        }
        int ventcount;
        public override bool CanVentMoving(PlayerPhysics physics, int ventId) => false;
        public override bool OnEnterVent(PlayerPhysics physics, int ventId)
        {
            ventcount++;
            After(() =>
            {
                if (ventcount > 1)
                {
                    ventcount--;
                    return;//2つ以上溜まっている場合は処理無し。
                }
                ventcount--;
                //簡単の方がええやろ(拗)
                int chance = IRandom.Instance.Next(0, ShipStatus.Instance.AllVents.Count);
                Player.RpcSnapTo((Vector2)ShipStatus.Instance.AllVents[chance].transform.position + new Vector2(0f, 0.1f));
                if (RoleHooks.NowVentId.ContainsKey(Player.PlayerId))
                {
                    RoleHooks.NowVentId[Player.PlayerId] = (byte)ShipStatus.Instance.AllVents[chance].Id;
                }
            }, 0.7f, $"TP-{ventcount}");
            return true;
        }
    }
}
