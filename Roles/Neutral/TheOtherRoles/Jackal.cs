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
                    [CustomRoles.JackalHadouHo, CustomRoles.JackalWolf, CustomRoles.JackalBusker, CustomRoles.Tama, CustomRoles.Jackal, CustomRoles.JClient, CustomRoles.JSidekick,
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
        /// <summary>ジャッカルが死んだら (死に方によらず) 少し後にサイドキックの昇格を見る</summary>
        private static void OnPlayerDeadOthers(byte playerId, CustomDeathReason reason)
        {
            if (CustomRoleManager.GetByPlayerId(playerId) is not Jackal) return;

            Logger.Info($"checkPromoted byDead({reason}) Jackal:{playerId}", "Jackal");
            new LateTask(() => CheckPromoted(), 0.5f, "JackalPromotedByDead");
        }

        public static OptionItem OptionKillCooldown;
        public static OptionItem OptionCanVent;
        public static OptionItem OptionCanUseSabotage;
        public static OptionItem OptionHasImpostorVision;
        public static OptionItem OptionCanSeeNameMushroomMixup;
        public static OptionItem OptionCanCreateSidekick;
        enum OptionName
        {
            JackalCanSeeNameMushroomMixup,
            JackalCanCreateSidekick,
        }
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

        // サイドキック化の 1 回押しはキルでないので、守りより前に振り分ける (押した相手の守りを使わせない)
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

            //サイドキック中のターゲットはキルができない。待ちに入った相手だけを覚える
            // (待ちの間に別の相手を押した時は、待ちは最初の相手のままなので、覚えると外す所が無い)
            if (killer.IsDoubleTriggerPendingFor(target)) sidekickTarget.Add(target.PlayerId);

            return false;
        }
        public void SetSidekick(PlayerControl jackal, PlayerControl sidekick)
        {
            //サイドキックターゲットの解除 (跳ね返された時も外す)
            sidekickTarget.Remove(sidekick.PlayerId);
            // 待ちの間にジャッカルが別の役職へ替えられた時は、外れた役職のままサイドキックを作らない
            if (IsGone || Player == null || !jackal.Is(CustomRoles.Jackal)) return;
            // 待ちの間にどちらかが死んだ・抜けた時はサイドキックにしない (死体の役職を替えて回数を使わない)
            if (!jackal.IsAlive() || !sidekick.IsAlive()) return;
            // ワルキューレはサイドキックにされるのを跳ね返す
            if (Roles.Crewmate.Walkure.TryRejectRoleChange(jackal, sidekick, Roles.Crewmate.Walkure.RoleChangeSource.Jackal)) return;
            jackal.RpcProtectedMurderPlayer(sidekick);
            jackal.SetKillCooldown();

            canSidekickCount--;

            Logger.Info($"Create JSidekick:{sidekick.name} ({sidekick.GetCustomRole()}=>{CustomRoles.JSidekick})", "Jackal");
            // 役職を替えてから、サイドキックと全員の見え方を規則どおりに送る (ジャッカルの陣営どうしはインポスターに見える)
            sidekick.RpcSetCustomRole(CustomRoles.JSidekick);
            RoleView.ApplyBasisChange(sidekick);

            //サイドキック⇔ジャッカル色表示
            NameColorManager.Add(jackal.PlayerId, sidekick.PlayerId, jackal.GetRoleColorCode());
            NameColorManager.RemoveAll(sidekick.PlayerId);
            NameColorManager.Add(sidekick.PlayerId, jackal.PlayerId, jackal.GetRoleColorCode());

            PlayerGameOptionsSender.SetDirty(Player.PlayerId);
            PlayerGameOptionsSender.SetDirty(sidekick.PlayerId);
            Utils.NotifyRoles(SpecifySeer: jackal);
            Utils.NotifyRoles(SpecifySeer: sidekick);

            //サイドキックターゲットの解除
            sidekickTarget.Remove(sidekick.PlayerId);
        }
        public override bool OnCheckMurderAsTarget(MurderInfo info)
        {
            (var killer, var target) = info.AttemptTuple;

            //キル可能判定（サイドキック中ターゲットはキル不可）
            if (sidekickTarget.Contains(killer.PlayerId))
            {
                Logger.Info($"{killer.GetNameWithRole()}はサイドキックターゲットのため、キルはキャンセルされました。", "Jackal");
                return false;
            }

            return true;
        }
        /// <summary>生きたまま別の役職へ替えられた時も、死んだ時と同じく少し後にサイドキックの昇格を見る</summary>
        public override void OnDestroy()
        {
            if (!AmongUsClient.Instance.AmHost || !GameStates.IsInGame || GameEndChecker.EndingStarted) return;
            if (Player == null || !Player.IsAlive()) return;
            Logger.Info($"checkPromoted byRoleChange Jackal:{Player.PlayerId}", "Jackal");
            new LateTask(() => CheckPromoted(), 0.5f, "JackalPromotedByRoleChange");
        }
        // 待ちの間に会議が始まると 1 回押しの処理は走らないので、覚えた相手をここで外す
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
            // 死の知らせから 0.5 秒の間に試合が動いても、ほかのジャッカルが生きていれば昇格させない (会議明けの確認と同じ条件)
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