using AmongUs.GameOptions;

using TownOfHostL.Core.Win;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;

namespace TownOfHostL.Roles.Neutral
{
    /// <summary>役職の組が hamo の時のジャッカル。登録と共通の設定は <see cref="Jackal"/> が持つ</summary>
    public sealed class HamoJackal : PortedRole, ILNKiller, ISchrodingerCatOwner, IUsePhantomButton
    {
        public override bool SeesNamesInMushroomMixup => Jackal.OptionCanSeeNameMushroomMixup.GetBool();
        public HamoJackal(PlayerControl player)
        : base(
            Jackal.RoleInfo,
            player,
            () => HasTask.False
        )
        {
            CanSideKick = Jackal.OptionCanCreateSidekick.GetBool();
        }

        private static OptionItem OptionImpostorCanSidekick;
        /// <summary>サイドキックから、元の仲間のインポスターが白く見える</summary>
        public static OptionItem OptionSidekickCanSeeOldImpostorTeammates;
        /// <summary>元の仲間のインポスターから、サイドキックが白く見える</summary>
        public static OptionItem OptionImpostorCanSeeNameColor;
        private static OptionItem OptionCooldown;
        public static OptionItem OptionSidekickPromotion;
        enum OptionName
        {
            JackalImpostorCanSidekick,
            JackalbeforeImpCanSeeImp,
            Jackaldollimpgaimpnimieru,
            JackalSidekickPromotion,
        }
        bool CanSideKick;
        public static void SetupOptionItem()
        {
            OptionImpostorCanSidekick = BooleanOptionItem.Create(Jackal.RoleInfo, OptionName.JackalImpostorCanSidekick, false, false, Jackal.OptionCanCreateSidekick);
            OptionSidekickCanSeeOldImpostorTeammates = BooleanOptionItem.Create(Jackal.RoleInfo, OptionName.JackalbeforeImpCanSeeImp, false, false, OptionImpostorCanSidekick);
            OptionImpostorCanSeeNameColor = BooleanOptionItem.Create(Jackal.RoleInfo, OptionName.Jackaldollimpgaimpnimieru, false, false, OptionImpostorCanSidekick);
            OptionCooldown = FloatOptionItem.Create(Jackal.RoleInfo, GeneralOption.Cooldown, new(0f, 180f, 0.5f), 30f, false, Jackal.OptionCanCreateSidekick)
                .SetValueFormat(OptionFormat.Seconds);
            OptionSidekickPromotion = BooleanOptionItem.Create(Jackal.RoleInfo, OptionName.JackalSidekickPromotion, false, false, Jackal.OptionCanCreateSidekick);
            foreach (var o in new[] { OptionImpostorCanSidekick, OptionSidekickCanSeeOldImpostorTeammates, OptionImpostorCanSeeNameColor, OptionCooldown, OptionSidekickPromotion })
                o.SetEnabled(() => RoleSet.IsHamo);
        }
        public SchrodingerCat.TeamType SchrodingerCatChangeTo => SchrodingerCat.TeamType.Jackal;
        public float CalculateKillCooldown() => Jackal.OptionKillCooldown.GetFloat();
        public bool CanUseSabotageButton() => Jackal.OptionCanUseSabotage.GetBool();
        public bool CanUseImpostorVentButton() => Jackal.OptionCanVent.GetBool();
        public override bool OnInvokeSabotage(SystemTypes systemType) => Jackal.OptionCanUseSabotage.GetBool();
        public override void ApplyGameOptions(IGameOptions opt)
        {
            opt.SetVision(Jackal.OptionHasImpostorVision.GetBool());
            AURoleOptions.PhantomCooldown = JackalDoll.GetSideKickCount() <= JackalDoll.NowSideKickCount ? 200f : OptionCooldown.GetFloat();
        }
        public void ApplySchrodingerCatOptions(IGameOptions option) => ApplyGameOptions(option);
        public bool UseOneclickButton => CanSideKick;
        public override bool CanUseAbilityButton() => CanSideKick;
        bool IUsePhantomButton.IsPhantomRole => JackalDoll.GetSideKickCount() > JackalDoll.NowSideKickCount;
        bool IUsePhantomButton.IsresetAfterKill => false;
        public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
        {
            AdjustKillCooldown = true;
            if (!CanSideKick) return;

            if (JackalDoll.GetSideKickCount() <= JackalDoll.NowSideKickCount)
            {
                CanSideKick = false;
                return;
            }
            var target = Player.GetKillTarget(true);
            if (target == null)
            {
                ResetCooldown = false;
                return;
            }
            var targetrole = target.GetCustomRole();
            if (target == null || (targetrole is CustomRoles.King or CustomRoles.Jackal or CustomRoles.JackalAlien or CustomRoles.Jackaldoll or CustomRoles.JackalMafia or CustomRoles.Merlin or CustomRoles.Romeo or CustomRoles.Juliet or CustomRoles.JackalWolf or CustomRoles.AlienHijack or CustomRoles.JackalHadouHo or CustomRoles.Tama or CustomRoles.Autocrat) || ((targetrole.IsImpostor() || targetrole is CustomRoles.Egoist) && !OptionImpostorCanSidekick.GetBool()))
            {
                ResetCooldown = false;
                return;
            }
            if (Walkure.TryRejectRoleChange(Player, target, Walkure.RoleChangeSource.Jackal)) return;
            if (SuddenDeath.TeamMode)
            {
                SuddenDeath.JoinTeam(target, Player);
            }
            CanSideKick = false;
            Player.RpcProtectedMurderPlayer(target);
            target.RpcProtectedMurderPlayer(Player);
            target.RpcProtectedMurderPlayer(target);
            Utils.AddGameLog($"SideKick", string.Format(GetString("log.Sidekick"), target.ColoredName() + $"({RoleText.GetRoleNameText(target.PlayerId)})", Player.ColoredName()));
            target.RpcChangeRole(CustomRoles.Jackaldoll);
            SendRoleInfoNextMeeting(target.PlayerId);
            JackalDoll.Sidekick(target, Player);
            Utils.MarkEveryoneDirtySettings();
        }

        public override string GetAbilityButtonText() => GetString("Sidekick");
        public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
        {
            seen ??= seer;
            if (seen.PlayerId != seer.PlayerId || isForMeeting || !Player.IsAlive()
            || JackalDoll.GetSideKickCount() <= JackalDoll.NowSideKickCount || !CanSideKick) return "";

            if (isForHud) return GetString("PhantomButtonSideKick");
            return $"<size=50%>{GetString("PhantomButtonSideKick")}</size>";
        }
    }
}
