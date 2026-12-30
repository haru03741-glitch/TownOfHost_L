using System.Linq;
using System.Collections.Generic;
using AmongUs.GameOptions;

using TownOfHostL.Core.Win;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Modules;
using AmongUs.Data.Player;

namespace TownOfHostL.Roles.Neutral
{
    public sealed class Jackal : RoleBase, IKiller, ISchrodingerCatOwner, IRoleChangePress
    {
        public bool PressChangesRole => canSidekickCount > 0;
        public override bool SeesNamesInMushroomMixup => CanSeeNameMushroomMixup;
        public static readonly SimpleRoleInfo RoleInfo =
            SimpleRoleInfo.Create(
                typeof(Jackal),
                player => RoleSet.IsHamo ? new HamoJackal(player) : new Jackal(player),
                CustomRoles.Jackal,
                () => RoleSet.IsHamo && OptionCanCreateSidekick.GetBool() ? RoleTypes.Phantom : RoleTypes.Impostor,
                CustomRoleTypes.Neutral,
                (int)Options.offsetId.NeuJackal + 0,
                SetupOptionItem,
                "ジャッカル",
                "#00b4eb",
                true,
                countType: CountTypes.Jackal,
                assignInfo: new RoleAssignInfo(CustomRoles.Jackal, CustomRoleTypes.Neutral)
                {
                    AssignCountRule = new(1, 1, 1)
                },
                flags: RoleFlags.FixedCount | RoleFlags.DontSelectLoyalty | RoleFlags.AddAddOn | RoleFlags.NeutralKiller | RoleFlags.CountedAsKiller,
                introTeam: CustomRoles.Jackal,
                killingFaction: new(CountTypes.Jackal, CustomWinner.Jackal, 100,
                    [CustomRoles.JackalHadouHo, CustomRoles.JackalWolf, CustomRoles.JackalBusker, CustomRoles.Tama, CustomRoles.Jackal, CustomRoles.JSidekick,
                    CustomRoles.JackalMafia, CustomRoles.JackalAlien, CustomRoles.Jackaldoll])
            );
        public Jackal(PlayerControl player)
        : base(
            RoleInfo,
            player,
            () => HasTask.False
        )
        {
            KillCooldown = OptionKillCooldown.GetFloat();
            CanVent = OptionCanVent.GetBool();
            CanUseSabotage = OptionCanUseSabotage.GetBool();
            HasImpostorVision = OptionHasImpostorVision.GetBool();
            CanSeeNameMushroomMixup = OptionCanSeeNameMushroomMixup.GetBool();
            canCreateSidekick = OptionCanCreateSidekick.GetBool();

            canSidekickCount = canCreateSidekick ? 1 : 0;
            Holdings.Subscribe(CustomRoleManager.OnPlayerDeadOthers, OnPlayerDeadOthers);
        }
        private static void OnPlayerDeadOthers(byte playerId, CustomDeathReason reason)
        {
            if (CustomRoleManager.GetByPlayerId(playerId) is not Jackal) return;

            Logger.Info($"checkPromoted byDead({reason.Key()}) Jackal:{playerId}", "Jackal");
            new LateTask(() => CheckPromoted(), 0.5f, "JackalPromotedByDead");
        }

        public static OptionItem OptionKillCooldown;
        public static OptionItem OptionCanVent;
        public static OptionItem OptionCanUseSabotage;
        public static OptionItem OptionHasImpostorVision;
        public static OptionItem OptionCanSeeNameMushroomMixup;
        public static OptionItem OptionCanCreateSidekick;
        public static OptionItem OptionNoOthersMate;
        enum OptionName
        {
            JackalCanSeeNameMushroomMixup,
            JackalCanCreateSidekick,
        }
        public static OptionItem CreateNoOthersMate(SimpleRoleInfo info, OptionItem parent = null)
            => BooleanOptionItem.Create(info, "JackalNoOthersMate", true, false, parent);
        public static bool RefusesMate(OptionItem option, PlayerControl target, PlayerControl owner = null)
            => target != null && ((option?.GetBool() == true && target.GetCustomRole() is CustomRoles.JSidekick or CustomRoles.Tama or CustomRoles.Jackaldoll)
                || (owner != null && target.GetCustomRole() is CustomRoles.Jackaldoll && JackalDoll.BossAndSidekicks.TryGetValue(target.PlayerId, out var mate) && mate.Owner == owner.PlayerId));
        public static float KillCooldown;
        public static bool CanVent;
        public static bool CanUseSabotage;
        public static bool HasImpostorVision;
        public static bool CanSeeNameMushroomMixup;
        private static bool canCreateSidekick;

        private int canSidekickCount;
        private readonly List<byte> sidekickTarget = new();
        public static CustomRoles[] AdditionalRoles => RoleSet.IsHamo
            ? OptionCanCreateSidekick.GetBool() ? [CustomRoles.Jackaldoll] : []
            : canCreateSidekick ? [CustomRoles.JSidekick] : [];

        public SchrodingerCat.TeamType SchrodingerCatChangeTo => SchrodingerCat.TeamType.Jackal;

        private static void SetupOptionItem()
        {
            OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(2.5f, 180f, 2.5f), 30f, false)
                .SetValueFormat(OptionFormat.Seconds);
            OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
            OptionCanUseSabotage = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanUseSabotage, false, false);
            OptionHasImpostorVision = BooleanOptionItem.Create(RoleInfo, GeneralOption.ImpostorVision, true, false);
            OptionCanSeeNameMushroomMixup = BooleanOptionItem.Create(RoleInfo, OptionName.JackalCanSeeNameMushroomMixup, true, false);
            OptionCanCreateSidekick = BooleanOptionItem.Create(RoleInfo, OptionName.JackalCanCreateSidekick, true, false);
            OptionNoOthersMate = CreateNoOthersMate(RoleInfo, OptionCanCreateSidekick);
            HamoJackal.SetupOptionItem();
            Options.SetUpAddOnOptions(RoleInfo.RoleName, RoleInfo.Tab);
        }
        public override void Add()
        {
            Player.AddDoubleTrigger();
        }

        public float CalculateKillCooldown() => KillCooldown;
        public bool CanUseSabotageButton() => CanUseSabotage;
        public bool CanUseImpostorVentButton() => CanVent;
        public override void ApplyGameOptions(IGameOptions opt) => opt.SetVision(HasImpostorVision);
        public override bool OnInvokeSabotage(SystemTypes systemType) => CanUseSabotage;
        public void ApplySchrodingerCatOptions(IGameOptions option) => ApplyGameOptions(option);

        public bool OnCheckMurderBeforeGuards(MurderInfo info)
        {
            (var killer, var target) = info.AttemptTuple;

            if (target != null && target.Is(CustomRoles.JSidekick))
            {
                Logger.Info($"cantKillSidekick jackal: {killer?.name}, sidekick: {target?.name}", "Jackal");
                return false;
            }

            if (canSidekickCount <= 0) return true;

            if (killer.CheckDoubleTrigger(target, () => { SetSidekick(killer, target); }))
            {
                sidekickTarget.Remove(target.PlayerId);
                return true;
            }

            if (killer.IsDoubleTriggerPendingFor(target)) sidekickTarget.Add(target.PlayerId);

            return false;
        }
        public void SetSidekick(PlayerControl jackal, PlayerControl sidekick)
        {
            sidekickTarget.Remove(sidekick.PlayerId);
            if (IsGone || Player == null || !jackal.Is(CustomRoles.Jackal)) return;
            if (!jackal.IsAlive() || !sidekick.IsAlive()) return;
            if (RefusesMate(OptionNoOthersMate, sidekick))
            {
                Logger.Info($"{sidekick.name} ({sidekick.GetCustomRole().Key()}) はほかのジャッカルの仲間なので作らない", "Jackal");
                jackal.RpcProtectedMurderPlayer(sidekick);
                jackal.SetKillCooldown();
                return;
            }
            if (Roles.Crewmate.Walkure.TryRejectRoleChange(jackal, sidekick, Roles.Crewmate.Walkure.RoleChangeSource.Jackal)) return;
            jackal.RpcProtectedMurderPlayer(sidekick);
            jackal.SetKillCooldown();

            canSidekickCount--;

            Logger.Info($"Create JSidekick:{sidekick.name} ({sidekick.GetCustomRole().Key()}=>{CustomRoles.JSidekick.Key()})", "Jackal");
            sidekick.RpcSetCustomRole(CustomRoles.JSidekick);
            RoleView.ApplyBasisChange(sidekick);

            NameColorManager.Add(jackal.PlayerId, sidekick.PlayerId, jackal.GetRoleColorCode());
            NameColorManager.RemoveAll(sidekick.PlayerId);
            NameColorManager.Add(sidekick.PlayerId, jackal.PlayerId, jackal.GetRoleColorCode());

            PlayerGameOptionsSender.SetDirty(Player.PlayerId);
            PlayerGameOptionsSender.SetDirty(sidekick.PlayerId);
            Utils.NotifyRoles(SpecifySeer: jackal);
            Utils.NotifyRoles(SpecifySeer: sidekick);

            sidekickTarget.Remove(sidekick.PlayerId);
        }
        public override bool OnCheckMurderAsTarget(MurderInfo info)
        {
            (var killer, var target) = info.AttemptTuple;

            if (sidekickTarget.Contains(killer.PlayerId))
            {
                Logger.Info($"{killer.GetNameWithRole()}はサイドキックターゲットのため、キルはキャンセルされました。", "Jackal");
                return false;
            }

            return true;
        }
        public override void OnDestroy()
        {
            if (!AmongUsClient.Instance.AmHost || !GameStates.IsInGame || GameEndChecker.EndingStarted) return;
            if (Player == null || !Player.IsAlive()) return;
            Logger.Info($"checkPromoted byRoleChange Jackal:{Player.PlayerId}", "Jackal");
            new LateTask(() => CheckPromoted(), 0.5f, "JackalPromotedByRoleChange");
        }
        public override void OnStartMeeting() => sidekickTarget.Clear();
        public override void AfterMeetingTasks()
        {
            if (!AmongUsClient.Instance.AmHost) return;

            if (Main.AllAlivePlayerControls.Any(pc => pc.Is(CustomRoles.Jackal))) return;

            Logger.Info($"checkPromoted AfterMeeting Jackal:{Player?.Data?.PlayerName}", "Jackal");
            new LateTask(() => CheckPromoted(), 0.5f, "JackalPromotedAfterMeeting");
        }
        public static void CheckPromoted()
        {
            if (Main.AllAlivePlayerControls.Any(pc => pc.Is(CustomRoles.Jackal)))
            {
                Logger.Info($"NotPromote jackal alive", "Jackal");
                return;
            }
            if (Main.AllAlivePlayerControls.Any(pc => pc.GetRoleClass() is JSidekick { Promoted: true }))
            {
                Logger.Info($"NotPromote exists promoted", "Jackal");
                return;
            }

            var list = Main.AllAlivePlayerControls.Where(pc => pc.GetRoleClass() is JSidekick).ToArray();

            Logger.Info($"CheckPromote sidekick count: {list.Count()}", "Jackal");
            if (list.Count() < 1) return;

            var sidekick = list[IRandom.Instance.Next(list.Count())];
            (sidekick.GetRoleClass() as JSidekick)?.BePromoted();
        }
    }
}