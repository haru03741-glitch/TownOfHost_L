using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor
{
    public sealed class Vampire : RoleBase, IImpostor
    {
        public static readonly SimpleRoleInfo RoleInfo =
            SimpleRoleInfo.Create(
                typeof(Vampire),
                player => new Vampire(player),
                CustomRoles.Vampire,
                () => RoleTypes.Impostor,
                CustomRoleTypes.Impostor,
                (int)Options.offsetId.ImpTOH + 400,
                SetupOptionItem,
                "ヴァンパイア",
                introSound: () => GetIntroSound(RoleTypes.Shapeshifter)
            );
        public Vampire(PlayerControl player)
        : base(
            RoleInfo,
            player
        )
        {
            KillDelay = OptionKillDelay.GetFloat();

            BittenPlayers.Clear();
        }

        static OptionItem OptionKillCooldown, OptionKillDelay, OptionSpeedDown, OptionSpeedDownCount;
        enum OptionName
        {
            VampireKillDelay,
            VampireSpeedDown,
            VampireSpeedDownCount
        }

        static float KillDelay;

        Dictionary<byte, float> BittenPlayers = new(14);
        const float BiteGuardSeconds = 1f;
        float lastBiteAt = float.NegativeInfinity;

        private static void SetupOptionItem()
        {
            OptionKillDelay = FloatOptionItem.Create(RoleInfo, OptionName.VampireKillDelay, new(1f, 1000f, 1f), 10f, false)
                .SetValueFormat(OptionFormat.Seconds);
            OptionKillCooldown = RoleKillCooldown.Create(RoleInfo);
            OptionSpeedDown = BooleanOptionItem.Create(RoleInfo, OptionName.VampireSpeedDown, false, false);
            OptionSpeedDownCount = FloatOptionItem.Create(RoleInfo, OptionName.VampireSpeedDownCount, new(0f, 1000f, 1f), 5f, false, OptionSpeedDown)
                .SetValueFormat(OptionFormat.Seconds);
        }
        public void OnCheckMurderAsKiller(MurderInfo info)
        {
            if (!info.CanKill || info.CheckHasGuard()) return;
            var (killer, target) = info.AttemptTuple;

            if (target.Is(CustomRoles.Bait)) return;
            if (info.IsFakeSuicide) return;

            if (Time.time - lastBiteAt < BiteGuardSeconds)
            {
                info.DoKill = false;
                return;
            }

            if (!BittenPlayers.ContainsKey(target.PlayerId))
            {
                lastBiteAt = Time.time;
                Crewmate.Jizo.NoteKill(killer);
                killer.SetKillCooldown();
                BittenPlayers.Add(target.PlayerId, 0f);
                PlayerState.GetByPlayerId(target.PlayerId).CanUseMovingPlatform = false;
            }
            info.DoKill = false;
        }
        public override void OnFixedUpdate(PlayerControl _)
        {
            if (!AmongUsClient.Instance.AmHost || !GameStates.IsInTask) return;

            foreach (var (targetId, timer) in BittenPlayers.ToArray())
            {
                if (timer >= KillDelay)
                {
                    var target = Utils.GetPlayerById(targetId);
                    KillBitten(target);
                    BittenPlayers.Remove(targetId);
                }
                else
                {
                    BittenPlayers[targetId] += Time.fixedDeltaTime;
                    SlowDown(targetId, timer);
                }
            }
        }
        public override void OnDestroy()
        {
            if (BittenPlayers.Count == 0 || !GameStates.IsInTask || GameEndChecker.EndingStarted) return;
            var vampireId = Player.PlayerId;
            var bitten = new List<byte>(BittenPlayers.Keys);
            BittenPlayers.Clear();
            _ = new LateTask(() => KillBittenAfterRoleChange(vampireId, bitten), 0f, "Vampire.BittenAfterRoleChange");
        }
        private static void KillBittenAfterRoleChange(byte vampireId, List<byte> bitten)
        {
            if (!GameStates.IsInGame || GameEndChecker.EndingStarted) return;
            if (GameStates.InMeetingWindow)
            {
                _ = new LateTask(() => KillBittenAfterRoleChange(vampireId, bitten), 1f, "Vampire.BittenAfterRoleChange");
                return;
            }
            var vampire = Utils.GetPlayerById(vampireId);
            foreach (var targetId in bitten)
            {
                var target = Utils.GetPlayerById(targetId);
                if (target == null) continue;
                PlayerState.GetByPlayerId(targetId).CanUseMovingPlatform = true;
                if (!target.IsAlive()) continue;
                PlayerState.GetByPlayerId(targetId).DeathReason = CustomDeathReason.Bite;
                if (vampire != null) target.SetRealKiller(vampire);
                Kill.Suicide(target);
            }
        }
        public override void OnReportDeadBody(PlayerControl _, NetworkedPlayerInfo __)
        {
            foreach (var targetId in BittenPlayers.Keys)
            {
                var target = Utils.GetPlayerById(targetId);
                KillBitten(target, true);
            }
            BittenPlayers.Clear();
        }
        public bool OverrideKillButtonText(out string text)
        {
            text = GetString("VampireBiteButtonText");
            return true;
        }

        public float CalculateKillCooldown() => RoleKillCooldown.Get(OptionKillCooldown);
        string SpeedKey => $"Vampire{Player.PlayerId}";
        void SlowDown(byte targetId, float timer)
        {
            float from = OptionSpeedDownCount.GetFloat();
            if (!OptionSpeedDown.GetBool() || timer < from || KillDelay <= from) return;
            int step = Mathf.FloorToInt((timer - from) / (KillDelay - from) * 10f);
            if (step == Mathf.FloorToInt((timer - Time.fixedDeltaTime - from) / (KillDelay - from) * 10f)) return;
            Holdings.MultiplySpeed(targetId, SpeedKey, Mathf.Max(0.05f, 1f - step / 10f));
            Utils.GetPlayerById(targetId)?.MarkDirtySettings();
        }
        private void KillBitten(PlayerControl target, bool isButton = false)
        {
            var vampire = Player;
            if (target == null) return;
            if (OptionSpeedDown.GetBool())
            {
                Holdings.RemoveSpeed(target.PlayerId, SpeedKey);
                target.MarkDirtySettings();
            }
            PlayerState.GetByPlayerId(target.PlayerId).CanUseMovingPlatform = true;
            if (target.IsAlive())
            {

                if (target.MyPhysics.Animations.IsPlayingAnyLadderAnimation() || !vampire.IsAlive())
                {
                    PlayerState.GetByPlayerId(target.PlayerId).DeathReason = CustomDeathReason.Bite;
                    target.SetRealKiller(vampire);
                    Kill.Suicide(target);
                    Logger.Info($"Vampireに噛まれている{target.name}を梯子の上かヴァンパイアの死後にキルしました。", "Vampire.KillBitten");
                }
                else
                {

                    if (CustomRoleManager.OnCheckMurder(
                        vampire, target,
                        target, target, false, deathReason: CustomDeathReason.Bite))
                    {
                        target.SetRealKiller(vampire);
                        Logger.Info($"Vampireに噛まれている{target.name}を自爆させました。", "Vampire.KillBitten");
                        if (!isButton && vampire.IsAlive())
                        {
                            RPC.PlaySound(vampire.PlayerId, Sounds.KillSound);
                        }
                    }
                    else
                    {
                        Logger.Info($"Vampireに噛まれている{target.name}はキルされませんでした。", "Vampire.KillBitten");
                    }
                }
            }
            else
            {
                Logger.Info($"Vampireに噛まれている{target.name}はすでに死んでいました。", "Vampire.KillBitten");
            }
        }
    }
}