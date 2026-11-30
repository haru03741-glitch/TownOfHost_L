using System;
using System.Linq;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;

using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Impostor
{
    public static class LastImpostor
    {
        public static readonly AddOnInfo Info = new(
            CustomRoles.LastImpostor,
            AddOnGroup.Impostor,
            "#ff1919",
            setupOptions: SetupCustomOption,
            flags: RoleFlags.FirstWriteAddOn | RoleFlags.DontSelectLoyalty,
            chatCommand: "ラストインポスター",
            prefixKey: "Last-");

        public static byte currentId = byte.MaxValue;
        public static OptionItem IsChangeKillCooldown;
        public static OptionItem KillCooldown;
        public static void SetupCustomOption()
        {
            SetupRoleOptions(TabGroup.Addons, CustomRoles.LastImpostor, new(1, 1, 1));
            IsChangeKillCooldown = BooleanOptionItem.Create("LastImpostorChangeKillCooldown", true, TabGroup.Addons, false).SetParent(Options.CustomRoleSpawnChances[CustomRoles.LastImpostor]);
            KillCooldown = FloatOptionItem.Create("KillCooldown", new(0f, 60f, 0.5f), 15f, TabGroup.Addons, false).SetParent(IsChangeKillCooldown)
                .SetValueFormat(OptionFormat.Seconds);
            SetUpAddOnOptions(CustomRoles.LastImpostor, TabGroup.Addons);
        }
        [GameModuleInitializer]
        public static void Init() => currentId = byte.MaxValue;
        public static void Add(byte id) => currentId = id;
        public static void SetKillCooldown(PlayerControl pc)
        {
            // 「キルクールを変更する」を切った時は、役職のキルクールのままにする
            if (currentId == byte.MaxValue || !IsChangeKillCooldown.GetBool() || !CanChangeKillColldown(pc)) return;
            Main.AllPlayerKillCooldown[currentId] = KillCooldown.GetFloat();
        }
        public static bool CanBeLastImpostor(PlayerControl pc)
            => pc.IsAlive()
            && !pc.Is(CustomRoles.LastImpostor)
            && pc.Is(CustomRoleTypes.Impostor)
            && pc.GetCustomRole()
            is not CustomRoles.CCRedLeader
            && ((pc.GetRoleClass() as TownOfHostL.Roles.Core.Interfaces.IImpostor)?.CanBeLastImpostor ?? true);
            //and not CustomRoles.ONWerewolf
            //and not CustomRoles.ONBigWerewolf;

        public static bool CanChangeKillColldown(PlayerControl pc)
            => pc.IsAlive()
            && pc.Is(CustomRoles.LastImpostor)
            && pc.GetCustomRole()
            is not CustomRoles.Vampire
                and not CustomRoles.BountyHunter
                and not CustomRoles.SerialKiller
                and not CustomRoles.Greedier
                and not CustomRoles.Ambitioner
                and not CustomRoles.GrudgeCharger
                and not CustomRoles.Charger
                and not CustomRoles.Escalationer
                and not CustomRoles.Maestro
                and not CustomRoles.HateKiller
                and not CustomRoles.Evolver
                and not CustomRoles.Berserker;

        public static void SetSubRole()
        {
            //ラストインポスターがすでにいれば処理不要
            if (currentId != byte.MaxValue) return;
            if (!CustomRoles.LastImpostor.IsPresent() || Main.AliveImpostorCount != 1)
                return;
            foreach (var pc in Main.AllAlivePlayerControls)
            {
                if (CanBeLastImpostor(pc))
                {
                    pc.RpcSetCustomRole(CustomRoles.LastImpostor);
                    if (AddOnBuffAssign[CustomRoles.LastImpostor].GetBool() || AddOnDebuffAssign[CustomRoles.LastImpostor].GetBool())
                    {
                        foreach (var Addon in Enum.GetValues(typeof(CustomRoles)).Cast<CustomRoles>().Where(x => x.IsAddOn()))
                        {
                            if (AddOnRoleOptions.TryGetValue((CustomRoles.LastImpostor, Addon), out var option) && option.GetBool())
                            {
                                pc.RpcSetCustomRole(Addon);
                            }
                        }
                    }
                    Add(pc.PlayerId);
                    SetKillCooldown(pc);
                    pc.SyncSettings();
                    Utils.NotifyRoles();
                    break;
                }
            }
        }
    }
}