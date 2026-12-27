using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Neutral
{
    public sealed class Remotekiller : PortedRole, ILNKiller, ISchrodingerCatOwner
    {
        public static readonly SimpleRoleInfo RoleInfo =
            SimpleRoleInfo.Create(
                typeof(Remotekiller),
                player => new Remotekiller(player),
                CustomRoles.Remotekiller,
                () => RoleTypes.Impostor,
                CustomRoleTypes.Neutral,
                (int)Options.offsetId.Hamo + 53900,
                SetupOptionItem,
                "rk",
                "#8f00ce",
                true,
                introSound: () => GetIntroSound(RoleTypes.Impostor),
                countType: CountTypes.Remotekiller,
                assignInfo: new RoleAssignInfo(CustomRoles.Remotekiller, CustomRoleTypes.Neutral)
                {
                    AssignCountRule = new(1, 1, 1)
                },
                killingFaction: new(CountTypes.Remotekiller, CustomWinner.Remotekiller, 120, winnerRoles: [CustomRoles.Remotekiller]),
                flags: RoleFlags.NeutralKiller
            );
        public Remotekiller(PlayerControl player)
        : base(
            RoleInfo,
            player,
            () => HasTask.False
        )
        {
            KillCooldown = OptionKillCooldown.GetFloat();
            ReamoteTargetId = byte.MaxValue;
        }

        private static OptionItem OptionKillCooldown;
        private static OptionItem OptionKillAnimation;
        private byte ReamoteTargetId;
        private static float KillCooldown;

        enum OptionName
        {
            KillAnimation
        }

        private static void SetupOptionItem()
        {
            SoloWinOption.Create(RoleInfo, defo: 0);
            OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 30f, false)
                .SetValueFormat(OptionFormat.Seconds);
            OptionKillAnimation = BooleanOptionItem.Create(RoleInfo, OptionName.KillAnimation, true, false);
            RoleAddAddons.Create(RoleInfo, NeutralKiller: true);
        }
        public SchrodingerCat.TeamType SchrodingerCatChangeTo => SchrodingerCat.TeamType.Remotekiller;
        public float CalculateKillCooldown() => KillCooldown;
        public override bool OnInvokeSabotage(SystemTypes systemType) => false;

        public void OnCheckMurderAsKiller(MurderInfo info)
        {
            if (!info.CanKill) return; //キル出来ない相手には無効
            var (killer, target) = info.AttemptTuple;

            if (info.IsFakeSuicide) return;
            if (info.CheckHasGuard())
            {
                info.IsGuard = true;
                return;
            }
            //登録
            killer.SetKillCooldown(KillCooldown, target: target);
            ReamoteTargetId = target.PlayerId;
            info.DoKill = false;
        }
        public override void OnReportDeadBody(PlayerControl _, NetworkedPlayerInfo __)
        {
            ReamoteTargetId = byte.MaxValue;
        }
        public bool OverrideKillButtonText(out string text)
        {
            text = GetString("rkTargetButtonText");
            return true;
        }
        public override bool OnEnterVent(PlayerPhysics physics, int ventId)
        {
            var user = physics.myPlayer;
            if (ReamoteTargetId is not byte.MaxValue && Player.PlayerId == user.PlayerId)
            {
                var target = Utils.GetPlayerById(ReamoteTargetId);
                if (!target.IsAlive()) return true;
                if (OptionKillAnimation.GetBool())
                {
                    _ = new LateTask(() =>
                    {
                        // キルの演出を待っている1.2秒の間に、相手が死んだ・自分が死んだ・会議が始まった時はキルしない
                        // (以前は確認していなかったため、もう死んでいる人がもう一度キルされることがあった)
                        if (target == null || !target.IsAlive() || target.Data == null || target.Data.IsDead) return;
                        if (!user.IsAlive() || !GameStates.IsInTask || GameStates.CalledMeeting) return;
                        target.SetRealKiller(user);
                        Kill.Force(user, target);
                    }, 1.2f);
                }
                else
                {
                    target.SetRealKiller(user);
                    Kill.Suicide(target);
                }

                RPC.PlaySound(user.PlayerId, Sounds.KillSound);
                RPC.PlaySound(user.PlayerId, Sounds.TaskComplete);
                Logger.Info($"Remotekillerのターゲット{target.name}のキルに成功", "Remotekiller.kill");
                ReamoteTargetId = byte.MaxValue;
                return !OptionKillAnimation.GetBool();
            }
            return true;
        }
        public bool CanUseSabotageButton() => false;
        bool IKiller.OverrideKillButtonText(out string text)
        {
            text = GetString("MadChanger_Targetset");
            return true;
        }
    }
}
