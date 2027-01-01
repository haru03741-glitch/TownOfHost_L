using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using HarmonyLib;
using Hazel;
using UnityEngine;
using TownOfHostL.Core.Win;
using TownOfHostL.Roles.Core;

namespace TownOfHostL
{
    [HarmonyPatch(typeof(LogicGameFlowNormal), nameof(LogicGameFlowNormal.CheckEndCriteria))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    class GameEndChecker
    {
        private static GameEndRuleSet predicate;
        private static GameOverReason lastReason = GameOverReason.ImpostorsByKill;
        private static int errorLogCount;
        public static bool Prefix()
        {
            try
            {
                return PrefixCore();
            }
            catch (System.Exception ex)
            {
                if (errorLogCount++ < 5) Logger.Exception(ex, "GameEndChecker");
                if (predicate != null && CustomWinnerHolder.WinnerTeam != CustomWinner.Default)
                {
                    predicate = null;
                    try { ShipStatus.Instance.enabled = false; } catch { }
                    var reason = lastReason;
                    if (CustomWinnerHolder.WinnerIds.Count == 0)
                    {
                        try { reason = WinnerResolver.Resolve(reason); }
                        catch (System.Exception ex2) { Logger.Exception(ex2, "GameEndChecker.Resolve"); }
                    }
                    StartEndGame(OutroReason(reason));
                }
                return false;
            }
        }
        private static GameOverReason OutroReason(GameOverReason reason)
        {
            bool crewReason = reason is GameOverReason.CrewmatesByTask or GameOverReason.CrewmatesByVote;
            if (crewReason && (CustomWinnerHolder.WinnerTeam != CustomWinner.Crewmate || HamoConvenient.OutroCrew))
                return GameOverReason.ImpostorsByVote;
            return reason;
        }
        private static bool PrefixCore()
        {
            if (GameStates.IsFreePlay) return false;
            if (!AmongUsClient.Instance.AmHost) return true;
            if (Modules.GameManagerWindow.InWindow) return false;
            if (GameStates.IsLobby || !AmongUsClient.Instance.IsGameStarted) return false;

            if (predicate == null) return false;

            if (Options.NoGameEndByRole.GetBool()
                && CustomWinnerHolder.WinnerTeam is not (CustomWinner.Default or CustomWinner.Draw)) return false;

            predicate.Check(out var reason);
            WinTakeOvers.RunOnGameEnd(ref reason);
            if (TownOfHostL.Roles.Crewmate.Notary.TryCancelDirectWin()) return false;
            lastReason = reason;

            if (CustomWinnerHolder.WinnerTeam == CustomWinner.Default) return false;

            Logger.Info($"GameEnd winner: {CustomWinnerHolder.WinnerTeam.Key()}, reason: {reason}", "GameEndChecker");
            Main.AllPlayerControls.Do(pc =>
            {
                Camouflage.RpcSetSkin(false, pc, ForceRevert: true);
                SkinChangeMode.RpcSetSkin(pc, pc);
            });
            Modules.Net.OutfitSync.SendAllNow();
            try { Roles.Impostor.SilentKiller.RestoreForGameEnd(); }
            catch (System.Exception ex) { Logger.Exception(ex, "SilentKiller.RestoreForGameEnd"); }

            reason = WinnerResolver.Resolve(reason);
            HamoSabotage.AfterResolve(reason);
            ShipStatus.Instance.enabled = false;

            StartEndGame(OutroReason(reason));
            predicate = null;
            return false;
        }
        public static bool EndingStarted { get; private set; }
        public static bool BlocksRoleSend => EndingStarted && GameStates.IsInGame && AmongUsClient.Instance.AmHost && !SendingOutcome;
        public static bool SendingOutcome { get; private set; }
        [Attributes.GameModuleInitializer]
        public static void ResetEnding() => EndingStarted = false;
        private const float StuckSeconds = 30f;
        private static float startedAt = float.PositiveInfinity;
        public static void OnGameStarting() => startedAt = UnityEngine.Time.realtimeSinceStartup;

        private static bool IsStuckBeforeRoles => !Main.IsSetRoleFinished && AmongUsClient.Instance.IsGameStarted && ShipStatus.Instance && !GameStates.IsFreePlay
            && UnityEngine.Time.realtimeSinceStartup - startedAt > StuckSeconds;
        public static bool CanAbort => !TownOfHostL.Core.Modes.PatchBundleSet.StandardLive ? TownOfHostL.Core.Modes.VanillaHnsGameEnd.CanEnd : AmongUsClient.Instance && AmongUsClient.Instance.AmHost && !EndingStarted
            && (GameStates.IsInGame && Main.IsSetRoleFinished || IsStuckBeforeRoles);

        public static void Abort()
        {
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.IsGameStarted || EndingStarted) return;
            if (!TownOfHostL.Core.Modes.PatchBundleSet.StandardLive)
            {
                TownOfHostL.Core.Modes.VanillaHnsGameEnd.Abort();
                return;
            }
            CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Draw);
            if (GameManager.Instance) GameManager.Instance.LogicFlow.CheckEndCriteria();
            if (EndingStarted || Main.IsSetRoleFinished) return;
            Logger.Warn("役職を配る前に止まっているので、そのまま試合を終わらせる", "GameEndChecker");
            predicate = null;
            StartEndGame(GameOverReason.ImpostorsByKill);
        }

        public static void StartEndGame(GameOverReason reason)
        {
            if (EndingStarted)
            {
                Logger.Info($"終わりの送信は始まっているので、{reason} の終わりは重ねない", "GameEndChecker");
                return;
            }
            EndingStarted = true;
            AmongUsClient.Instance.StartCoroutine(CoEndGame(AmongUsClient.Instance, reason).WrapToIl2Cpp());
        }
        private static IEnumerator CoEndGame(AmongUsClient self, GameOverReason reason)
        {
            try { Modules.Net.VitalsMask.EndAll(); }
            catch (System.Exception ex) { Logger.Exception(ex, "CoEndGame.VitalsMask"); }
            try { Modules.Net.HeadcountFiller.ClearAll(); }
            catch (System.Exception ex) { Logger.Exception(ex, "CoEndGame.HeadcountFiller"); }
            List<byte> ReviveRequiredPlayerIds = new();
            var winner = CustomWinnerHolder.WinnerTeam;
            foreach (var pc in Main.AllPlayerControls)
            {
                SendingOutcome = true;
                try { SetGhostRoleFor(pc); }
                catch (System.Exception ex) { Logger.Exception(ex, "CoEndGame.SetGhostRole"); }
                finally { SendingOutcome = false; }
            }
            void SetGhostRoleFor(PlayerControl pc)
            {
                if (winner == CustomWinner.Draw)
                {
                    SetGhostRole(ToGhostImpostor: true);
                    return;
                }

                bool canWin = CustomWinnerHolder.WinnerIds.Contains(pc.PlayerId) ||
                    CustomWinnerHolder.WinnerRoles.Contains(pc.GetCustomRole());
                canWin &= !CustomWinnerHolder.CantWinPlayerIds.Contains(pc.PlayerId);
                bool isCrewmateWin = reason.Equals(GameOverReason.CrewmatesByVote) || reason.Equals(GameOverReason.CrewmatesByTask);
                SetGhostRole(ToGhostImpostor: canWin ^ isCrewmateWin);

                void SetGhostRole(bool ToGhostImpostor)
                {
                    var isDead = pc.Data.IsDead;
                    if (!isDead && pc.IsAlive()) ReviveRequiredPlayerIds.Add(pc.PlayerId);
                    if (ToGhostImpostor)
                    {
                        Logger.Info($"{pc.GetNameWithRole()}: ImpostorGhostに変更", "ResetRoleAndEndGame");
                        pc.RpcSetRoleNormal(RoleTypes.ImpostorGhost);
                    }
                    else
                    {
                        Logger.Info($"{pc.GetNameWithRole()}: CrewmateGhostに変更", "ResetRoleAndEndGame");
                        pc.RpcSetRoleNormal(RoleTypes.CrewmateGhost);
                    }
                    pc.Data.IsDead = isDead || !pc.IsAlive();
                }
            }

            GameDataSerializePatch.SharedNameOverride.Clear();

            yield return new WaitForSeconds(EndGameDelay);

            foreach (var pc in Main.AllPlayerControls)
            {
                if (pc == null || pc.Data == null || pc.Data.Disconnected || ReviveRequiredPlayerIds.Contains(pc.PlayerId)) continue;
                if (!Main.AllPlayerNames.TryGetValue(pc.PlayerId, out var plainName) || string.IsNullOrEmpty(plainName)) continue;
                foreach (var seer in Main.AllPlayerControls)
                {
                    if (seer == null || seer.AmOwner || seer.Data == null || seer.Data.Disconnected) continue;
                    pc.RpcSetNamePrivate(plainName, true, seer);
                }
            }
            NameRpcBatcher.Flush();

            if (ReviveRequiredPlayerIds.Count > 0)
            {
                for (int i = 0; i < ReviveRequiredPlayerIds.Count; i++)
                {
                    var playerId = ReviveRequiredPlayerIds[i];
                    var playerInfo = GameData.Instance.GetPlayerById(playerId);
                    if (playerInfo == null) continue;
                    playerInfo.IsDead = false;
                    playerInfo.SetDirtyBit(0b_1u << playerId);
                    AmongUsClient.Instance.SendAllStreamedObjects();
                }
                yield return new WaitForSeconds(EndGameDelay);
            }

            try { SetRoleSummaryText(); }
            catch (System.Exception ex) { Logger.Exception(ex, "SetRoleSummaryText"); }
            NameRpcBatcher.Flush();
            yield return new WaitForSeconds(EndGameDelay);

            GameManager.Instance.RpcEndGame(reason, false);
          
        }
        private static void SetRoleSummaryText()
        {
            var winners = new List<PlayerControl>();
            foreach (var pc in Main.AllPlayerControls)
            {
                if (CustomWinnerHolder.WinnerIds.Contains(pc.PlayerId)) winners.Add(pc);
            }
            foreach (var team in CustomWinnerHolder.WinnerRoles)
            {
                winners.AddRange(Main.AllPlayerControls.Where(p => p.Is(team) && !winners.Contains(p)));
            }
            foreach (var id in CustomWinnerHolder.CantWinPlayerIds)
            {
                var pc = Main.AllPlayerControls.FirstOrDefault(p => p.PlayerId == id);
                if (pc == null) continue;
                winners.Remove(pc);
            }

            List<byte> winnerList = new();
            if (winners.Count != 0)
                foreach (var pc in winners)
                {
                    if (CustomWinnerHolder.WinnerTeam is not CustomWinner.Draw && pc.GetCustomRole().IsSpectator()) continue;
                    if (CustomWinnerHolder.WinnerIds.Contains(pc.PlayerId) && winnerList.Contains(pc.PlayerId)) continue;
                    if (CustomWinnerHolder.CantWinPlayerIds.Contains(pc.PlayerId)) continue;

                    winnerList.Add(pc.PlayerId);
                }
            string color;
            string line;
            switch (CustomWinnerHolder.WinnerTeam)
            {
                case CustomWinner.Draw:
                    line = Translator.GetString("ForceEnd");
                    color = "#AAAAAA";
                    break;
                case CustomWinner.None:
                    line = Translator.GetString("EveryoneDied");
                    color = "#AAAAAA";
                    break;
                default:
                    var winnerRole = (CustomRoles)CustomWinnerHolder.WinnerTeam;
                    color = CustomWinnerHolder.WinnerTeam == CustomWinner.Crewmate
                        ? Utils.GetRoleColorCode(CustomRoles.Engineer)
                        : winnerRole >= 0 && !SuddenDeath.IsTeamWinner(CustomWinnerHolder.WinnerTeam) ? Utils.GetRoleColorCode(winnerRole) : "#FFFFFF";
                    if (SuddenDeath.TryGetTeamWinText(out var teamText)) line = teamText;
                    else if (CatchCatWinKey() is { } key) line = Translator.GetString(key);
                    else
                    {
                        line = Utils.GetRoleName(winnerRole);
                        foreach (var added in CustomWinnerHolder.AdditionalWinnerRoles)
                            line += "＆" + Utils.ColorString(Utils.GetRoleColor(added), Utils.GetRoleName(added));
                        line += Translator.GetString("Win");
                    }
                    break;
            }
            var size = Mathf.Clamp(OutroLineWidth / Mathf.Max(1, line.RemoveHtmlTags().Length), 1.6f, 4.6f);
            var headline = $"<voffset=26><size={size.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}><color={color}>{line}</color></size></voffset>\n";
            const string Balance = "\n<voffset=-27><alpha=#00>.";

            string NameLine(PlayerControl pc)
            {
                var name = Main.AllPlayerNames.TryGetValue(pc.PlayerId, out var n) ? n : pc.Data?.PlayerName ?? "";
                if (!winnerList.Contains(pc.PlayerId)) return name;
                var role = pc.GetCustomRole();
                return $"<color={Utils.GetRoleColorCode(role)}>{Utils.GetRoleName(role)}</color>\n<color=#ffffff>{name}</color>";
            }

            Modules.GuestSummary.Prepare(winnerList);
            var first = winnerList.Count == 0 ? null : Main.AllPlayerControls.FirstOrDefault(p => p.PlayerId == winnerList.Min());
            foreach (var pc in Main.AllPlayerControls)
            {
                if (pc == null || pc.AmOwner || pc.LacksClient("WinnerName") || Modules.Net.ModClientSync.IsPeer(pc.OwnerId)) continue;
                try
                {
                    var target = winnerList.Contains(pc.PlayerId) ? pc : first ?? pc;
                    var text = Modules.GuestSummary.AddTo($"<line-height=2>{headline}{NameLine(target)}", Balance, pc);
                    target.RpcSetNamePrivate(text, true, pc, true);
                    foreach (var id in winnerList)
                    {
                        if (id == target.PlayerId || Utils.GetPlayerById(id) is not { } other) continue;
                        other.RpcSetNamePrivate(NameLine(other), true, pc, true);
                    }
                }
                catch (System.Exception ex)
                {
                    Logger.Exception(ex, "SetRoleSummaryText(per player)");
                }
            }
        }
        private const float OutroLineWidth = 52f;
        private static string CatchCatWinKey() => !Core.Modes.ModeCatalog.IsCatchCat ? null : CustomWinnerHolder.WinnerTeam switch
        {
            CustomWinner.RedL => "CCRedWin",
            CustomWinner.BlueL => "CCBlueWin",
            CustomWinner.YellowL => "CCYellowWin",
            _ => null,
        };
        private const float EndGameDelay = 0.2f;

        public static void SetPredicateToNormal() => SetPredicate(GameEndRuleSet.Normal);
        public static void SetPredicateToCatchCat() => SetPredicate(CatchCat.GameEnd.Rules);
        public static void SetPredicateTo(GameEndRuleSet rules) => SetPredicate(rules);
        private static void SetPredicate(GameEndRuleSet rules) { predicate = rules; errorLogCount = 0; GameEndRules.ResetForNewGame(); }
    }
}
