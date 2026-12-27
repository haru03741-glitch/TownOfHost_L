using AmongUs.GameOptions;
using Hazel;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Neutral
{
    public sealed class GrimReaper : PortedRole, ILNKiller//死神はにゃんこを仲間にできない
    {
        public static readonly SimpleRoleInfo RoleInfo =
            SimpleRoleInfo.Create(
                typeof(GrimReaper),
                player => new GrimReaper(player),
                CustomRoles.GrimReaper,
                () => RoleTypes.Impostor,
                CustomRoleTypes.Neutral,
                (int)Options.offsetId.Hamo + 51800,
                SetupOptionItem,
                "gr",
                "#4b0082",
                true,
                countType: CountTypes.GrimReaper,//こいつ生存カウント分ける。(生存カウント入れないため)
                assignInfo: new RoleAssignInfo(CustomRoles.GrimReaper, CustomRoleTypes.Neutral)
                {
                    AssignCountRule = new(1, 1, 1)
                }
            );
        public GrimReaper(PlayerControl player)
        : base(
            RoleInfo,
            player,
            () => HasTask.False
        )
        {
            Holdings.Subscribe(CustomRoleManager.InstantWinsOthers, CheckInstantWin);
            KillCooldown = OptionKillCooldown.GetFloat();
            CanVent = OptionCanVent.GetBool();
            CanUseSabotage = OptionCanUseSabotage.GetBool();
            GrimReaperCanButtom = OptionGrimReaperCanButtom.GetBool();
            cankill = true;
        }

        private static OptionItem OptionKillCooldown;
        public static OptionItem OptionCanVent;
        public static OptionItem OptionCanUseSabotage;
        private static OptionItem OptionGrimReaperCanButtom;
        private static OptionItem OptionGrimActiveTime;
        private static float KillCooldown;
        public static bool CanVent;
        public static bool CanUseSabotage;
        private static bool GrimReaperCanButtom;
        bool cankill;
        enum OptionName
        {
            GrimReaperCanButtom,
            GrimReaperGrimActiveTime
        }

        Dictionary<byte, float> GrimPlayers = new(14);
        private static void SetupOptionItem()
        {
            SoloWinOption.Create(RoleInfo, defo: 0);
            OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 30f, false)
                .SetValueFormat(OptionFormat.Seconds);
            OptionGrimActiveTime = FloatOptionItem.Create(RoleInfo, OptionName.GrimReaperGrimActiveTime, new(3, 300, 1), 15, false).SetValueFormat(OptionFormat.Seconds);
            OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
            OptionCanUseSabotage = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanUseSabotage, false, false);//正味サボ使用不可でもいい気がする
            OptionGrimReaperCanButtom = BooleanOptionItem.Create(RoleInfo, OptionName.GrimReaperCanButtom, false, false);
            RoleAddAddons.Create(RoleInfo);
        }
        public float CalculateKillCooldown() => KillCooldown;
        public bool CanUseSabotageButton() => CanUseSabotage;
        public bool CanUseImpostorVentButton() => CanVent;
        public void OnCheckMurderAsKiller(MurderInfo info)
        {
            info.DoKill = false;

            if (!info.IsSuicide)
            {
                (var kille, var taret) = info.AttemptTuple;
                {
                    Logger.Info($"{kille?.Data?.PlainName()}:キル", "GrimReaper");
                    Main.AllPlayerKillCooldown[kille.PlayerId] = 200f;
                    kille.SyncSettings();//もう君はキルできないよ...!
                }
            }

            var (killer, target) = info.AttemptTuple;

            if (info.IsFakeSuicide) return;

            if (cankill)
            {
                if (!GrimPlayers.ContainsKey(target.PlayerId))
                {
                    killer.SetKillCooldown(delay: true);
                    GrimPlayers.Add(target.PlayerId, OptionGrimActiveTime.GetFloat());
                    cankill = false;
                }
                Utils.NotifyRoles(SpecifySeer: Player);
            }
        }
        public override void OnReportDeadBody(PlayerControl repo, NetworkedPlayerInfo __)
        {
            foreach (var targetId in GrimPlayers.Keys)
            {
                var target = Utils.GetPlayerById(targetId);
                KillBitten(target, true);
            }
            GrimPlayers.Clear();
        }

        public override void OnStartMeeting() => GrimPlayers.Clear();//ホスト以外はこっちでリセット

        public override void AfterMeetingTasks()
        {
            cankill = true;
            Main.AllPlayerKillCooldown[Player.PlayerId] = KillCooldown;
            if (!AmongUsClient.Instance.AmHost) return;
            Player.SyncSettings();
        }
        public override void OnFixedUpdate(PlayerControl player)
        {
            if (!GameStates.IsInTask || GameStates.CalledMeeting) return;

            List<byte> del = new();
            foreach (var (targetId, timer) in GrimPlayers)
            {
                if (timer < 0)
                {
                    del.Add(targetId);
                    cankill = true;
                    Main.AllPlayerKillCooldown[Player.PlayerId] = KillCooldown;
                    Player.SetKillCooldown(KillCooldown * 0.5f);
                    Utils.NotifyRoles(SpecifySeer: Player);
                }
                else
                {
                    GrimPlayers[targetId] -= Time.fixedDeltaTime;
                }
            }
            del.Do(x => GrimPlayers.Remove(x));
        }
        private void KillBitten(PlayerControl target, bool isButton = false)
        {
            if (target == null) return;
            var Grim = Player;
            if (target.IsAlive() && Player.IsAlive())
            {
                if (CustomRoleManager.OnCheckMurder(Grim, target, target, target, true, true, Killpower: 2, deathReason: CustomDeathReason.Grim))
                {
                    if (!isButton && Grim.IsAlive()) RPC.PlaySound(Grim.PlayerId, Sounds.KillSound);
                }
            }
        }
        public override bool CancelReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target, ref DontReportReason reportreson)
        {
            if (reporter.Is(CustomRoles.GrimReaper) && target != null)//死体通報はデフォでさせない。
            {
                reportreson = DontReportReason.Other;
                return true;
            }
            if (reporter.Is(CustomRoles.GrimReaper) && target == null && !GrimReaperCanButtom)//ボタン使用不可でボタンであろう場面のみ
            {
                reportreson = DontReportReason.Other;
                return true;
            }
            return false;
        }
        public bool OverrideKillButtonText(out string text)
        {
            text = GetString("WarlockCurseButtonText");
            return true;
        }
        public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
        {
            seen ??= seer;
            if (isForMeeting || !Player.IsAlive() || cankill || GrimPlayers.Count == 0) return "";

            if (seen.PlayerId == Player.PlayerId)
            {
                return Utils.ColorString(Main.PlayerColors.TryGetValue(GrimPlayers?.Keys?.FirstOrDefault() ?? byte.MaxValue, out var color) ? (Color)color : Color.white, "◆");
            }

            return GrimPlayers.ContainsKey(seen.PlayerId) ? $"<{RoleInfo.RoleColorCode}>◆</color>" : "";
        }

        /// <summary>ほかにキルする側が居なくなるか、クルーが全滅してインポスターと 2 人だけになったら勝つ</summary>
        private static bool CheckInstantWin(TownOfHostL.Core.Win.GameEndCounts counts)
        {
            var grims = counts[CountTypes.GrimReaper];
            if (grims == 0) return false;
            var last = counts.KillerSide == 0;
            var duel = grims == 1 && counts[CountTypes.Crew] == 0 && counts.KillerSide == 1 && counts[CountTypes.Impostor] == 1;
            if (!last && !duel) return false;
            // キルする側が最初からいない試合 (1 人で試す時など) は、始まってすぐ終わらせない
            if (last && counts.CrewSide > 0 && !PlayerState.AllPlayerStates.Values.Any(s => TownOfHostL.Core.Win.GameEndCounts.IsKillerSide(s.CountType))) return false;
            if (!CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.GrimReaper, byte.MaxValue)) return false;
            foreach (var pc in Main.AllPlayerControls)
            {
                if (!pc.Is(CustomRoles.GrimReaper)) continue;
                CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
                CustomWinnerHolder.NeutralWinnerIds.Add(pc.PlayerId);
            }
            return true;
        }
    }
}
