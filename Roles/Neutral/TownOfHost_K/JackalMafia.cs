using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;
using Hazel;
using System.Linq;

namespace TownOfHostL.Roles.Neutral
{
    public sealed class JackalMafia : PortedRole, ILNKiller, ISchrodingerCatOwner, IUsePhantomButton
    {
        public static readonly SimpleRoleInfo RoleInfo =
            SimpleRoleInfo.Create(
                typeof(JackalMafia),
                player => new JackalMafia(player),
                CustomRoles.JackalMafia,
                () => OptionCanMakeSidekick.GetBool() ? RoleTypes.Phantom : RoleTypes.Impostor,
                CustomRoleTypes.Neutral,
                (int)Options.offsetId.Hamo + 52400,
                SetupOptionItem,
                "jm",
                "#00b4eb",
                true,
                countType: CountTypes.Jackal,
                assignInfo: new RoleAssignInfo(CustomRoles.JackalMafia, CustomRoleTypes.Neutral)
                {
                    AssignCountRule = new(1, 1, 1)
                },
                flags: RoleFlags.NeutralKiller
            );
        public JackalMafia(PlayerControl player)
        : base(
            RoleInfo,
            player,
            () => HasTask.False
        )
        {
            KillCooldown = OptionKillCooldown.GetFloat();
            Cooldown = OptionCooldown.GetFloat();
            CanVent = OptionCanVent.GetBool();
            CanUseSabotage = OptionCanUseSabotage.GetBool();
            JackalCanAlsoBeExposedToJMafia = OptionJackalCanAlsoBeExposedToJMafia.GetBool();
            JackalMafiaCanAlsoBeExposedToJackal = OptionJJackalMafiaCanAlsoBeExposedToJackal.GetBool();
            CanSideKick = OptionCanMakeSidekick.GetBool();
        }

        public static OptionItem OptionKillCooldown;
        private static OptionItem OptionCooldown;
        public static OptionItem OptionCanVent;
        public static OptionItem OptionCanUseSabotage;
        static OptionItem OptionHasImpostorVision;
        private static OptionItem OptionJackalCanAlsoBeExposedToJMafia;
        private static OptionItem OptionJJackalMafiaCanAlsoBeExposedToJackal;
        private static OptionItem OptionJJackalCanKillMafia;
        static OptionItem OptionImpostorCanSidekick;
        public static OptionItem OptionSidekickCanSeeOldImpostorTeammates;
        public static OptionItem OptionImpostorCanSeeNameColor;
        public static OptionItem OptionCanMakeSidekick;
        static OptionItem OptionNoOthersMate;
        public static OptionItem OptionSidekickPromotion;
        private static float KillCooldown;
        private static float Cooldown;
        public static bool CanVent;
        public static bool CanUseSabotage;
        private static bool JackalCanAlsoBeExposedToJMafia;
        private static bool JackalMafiaCanAlsoBeExposedToJackal;
        bool CanSideKick;
        public enum JackalOption
        {
            JackalCanAlsoBeExposedToJMafia,
            JackalMafiaCanAlsoBeExposedToJackal,
            JackalCanKillMafia,
            JackalImpostorCanSidekick,
            JackalbeforeImpCanSeeImp,
            Jackaldollimpgaimpnimieru,
            JackalSidekickPromotion
        }
        private static void SetupOptionItem()
        {
            OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 30f, false)
                .SetValueFormat(OptionFormat.Seconds);
            OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
            OptionCanUseSabotage = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanUseSabotage, false, false);
            OptionHasImpostorVision = BooleanOptionItem.Create(RoleInfo, GeneralOption.ImpostorVision, true, false);
            OptionJJackalCanKillMafia = BooleanOptionItem.Create(RoleInfo, JackalOption.JackalCanKillMafia, false, false);
            OptionJJackalMafiaCanAlsoBeExposedToJackal = BooleanOptionItem.Create(RoleInfo, JackalOption.JackalMafiaCanAlsoBeExposedToJackal, false, false);
            OptionJackalCanAlsoBeExposedToJMafia = BooleanOptionItem.Create(RoleInfo, JackalOption.JackalCanAlsoBeExposedToJMafia, true, false);
            ObjectOptionitem.Create(RoleInfo, "SideKickOption", true, null);
            OptionCanMakeSidekick = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanCreateSideKick, true, false);
            OptionNoOthersMate = Jackal.CreateNoOthersMate(RoleInfo, OptionCanMakeSidekick);
            OptionImpostorCanSidekick = BooleanOptionItem.Create(RoleInfo, JackalOption.JackalImpostorCanSidekick, false, false, OptionCanMakeSidekick);
            OptionSidekickCanSeeOldImpostorTeammates = BooleanOptionItem.Create(RoleInfo, JackalOption.JackalbeforeImpCanSeeImp, false, false, OptionImpostorCanSidekick);
            OptionImpostorCanSeeNameColor = BooleanOptionItem.Create(RoleInfo, JackalOption.Jackaldollimpgaimpnimieru, false, false, OptionImpostorCanSidekick);
            OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0f, 180f, 0.5f), 30f, false, OptionCanMakeSidekick)
            .SetValueFormat(OptionFormat.Seconds);
            OptionSidekickPromotion = BooleanOptionItem.Create(RoleInfo, JackalOption.JackalSidekickPromotion, false, false, OptionCanMakeSidekick);
            RoleAddAddons.Create(RoleInfo, NeutralKiller: true);
        }
        public SchrodingerCat.TeamType SchrodingerCatChangeTo => SchrodingerCat.TeamType.Jackal;
        public float CalculateKillCooldown() => KillCooldown;
        public bool CanUseSabotageButton() => CanUseSabotage;
        public bool CanUseImpostorVentButton() => CanVent;
        public override bool OnInvokeSabotage(SystemTypes systemType) => CanUseSabotage;
        public override void ApplyGameOptions(IGameOptions opt)
        {
            opt.SetVision(OptionHasImpostorVision.GetBool());
            AURoleOptions.PhantomCooldown = JackalDoll.GetSideKickCount() <= JackalDoll.NowSideKickCount ? 200f : Cooldown;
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
            if (target == null || Jackal.RefusesMate(OptionNoOthersMate, target, Player) || (targetrole is CustomRoles.King or CustomRoles.Jackal or CustomRoles.JackalAlien or CustomRoles.JackalMafia or CustomRoles.Merlin or CustomRoles.Romeo or CustomRoles.Juliet or CustomRoles.JackalWolf or CustomRoles.AlienHijack or CustomRoles.JackalHadouHo or CustomRoles.Autocrat) || ((targetrole.IsImpostor() || targetrole is CustomRoles.Egoist) && !OptionImpostorCanSidekick.GetBool()))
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

        public bool CanUseKillButton()
        {
            if (PlayerState.AllPlayerStates == null) return false;
            int livingImpostorsNum = 0;
            foreach (var pc in Main.AllAlivePlayerControls)
            {
                if (pc.PlayerId == Player.PlayerId) continue;
                if (pc.Is(CountTypes.Jackal)) livingImpostorsNum++;
            }
            return livingImpostorsNum <= 0;
        }
        public override bool OnCheckMurderAsTarget(MurderInfo info)
        {
            (var killer, var target) = info.AttemptTuple;
            if (killer.Is(CountTypes.Jackal) && !OptionJJackalCanKillMafia.GetBool())
            {
                info.DoKill = false;
                killer.SetKillCooldown();
                return false;
            }
            return true;
        }
        protected override void RoleNameAsSeer(PlayerControl seen, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
        {
            addon = false;
            if ((seen.Is(CustomRoles.Jackal) || seen.Is(CustomRoles.JackalMafia) || seen.Is(CustomRoles.JackalAlien) || seen.Is(CustomRoles.JackalWolf)) && JackalMafiaCanAlsoBeExposedToJackal)
                enabled = true;
        }
        protected override void RoleNameAsSeen(PlayerControl seen, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
        {
            addon = false;
            if ((seen.Is(CustomRoles.Jackal) || seen.Is(CustomRoles.JackalMafia) || seen.Is(CustomRoles.JackalAlien) || seen.Is(CustomRoles.JackalWolf)) && JackalCanAlsoBeExposedToJMafia)
                enabled = true;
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

        public override void CheckWinner(GameOverReason reason)
        {
            if (Player.IsWinner(CustomWinner.Jackal) && !Player.IsLovers())
            {
                foreach (var j in Main.AllPlayerControls.Where(pc => pc.Is(CountTypes.Jackal)))
                {
                    if (j.GetPlayerState().GetKillCount() > 0) return;
                }
            }
        }
    }
}
