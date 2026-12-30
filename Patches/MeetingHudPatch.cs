using System.Collections.Generic;
using System.Linq;
using System.Text;
using AmongUs.GameOptions;
using HarmonyLib;
using InnerNet;
using TownOfHostL.Modules;
using TownOfHostL.Roles.AddOns;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Impostor;
using TownOfHostL.Roles.Neutral;
using UnityEngine;
using static TownOfHostL.Translator;
using TownOfHostL.Core.Modes;
using TownOfHostL.Core;

namespace TownOfHostL;

[HarmonyPatch]
[PatchBundle(PatchBundles.Standard)]
public static partial class MeetingHudPatch
{
    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.CheckForEndVoting))]
    [PatchBundle(PatchBundles.Standard)]
    class CheckForEndVotingPatch
    {
        public static bool Prefix()
        {
            if (!AmongUsClient.Instance.AmHost) return true;
            MeetingVoteManager.Instance?.CheckAndEndMeeting();
            return false;
        }
    }
    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.CastVote))]
    [PatchBundle(PatchBundles.Standard)]
    public static class CastVotePatch
    {
        public static bool Prefix(MeetingHud __instance, [HarmonyArgument(0)] PlayerId srcPlayerId , [HarmonyArgument(1)] PlayerId suspectPlayerId )
        {
            var voter = Utils.GetPlayerById(srcPlayerId);
            var voted = Utils.GetPlayerById(suspectPlayerId);
            if (voter == null) return false;
            if (AmongUsClient.Instance.AmHost && __instance.state is MeetingHud.MeetingStates.Results or MeetingHud.MeetingStates.Proceeding) return false;
            if (AmongUsClient.Instance.AmHost && FirstTurnMeeting.CantAbilityNow)
            {
                MeetingVoteManager.Instance?.SetVote(srcPlayerId, MeetingVoteManager.Skip);
                return true;
            }
            if (Monika.IsTrashed(voter))
            {
                __instance.RpcClearVote(voter.PlayerId);
                return false;
            }
            if (AmongUsClient.Instance.AmHost && suspectPlayerId == MeetingVoteManager.Skip && TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.Elector.Has(voter))
            {
                __instance.RpcClearVote(voter.PlayerId);
                Utils.SendMessage(Translator.GetString("ElectorNoSkip"), voter.PlayerId);
                return false;
            }
            if (GavelAbility.IsCasting(voter.PlayerId))
            {
                MeetingVoteManager.Instance?.SetVote(srcPlayerId, suspectPlayerId);
                return true;
            }
            bool usesGavel = AmongUsClient.Instance.AmHost && GavelAbility.Active(voter);
            if ((!(usesGavel && voter.GetRoleClass() is Roles.Core.Interfaces.IGavelUser) && voter.GetRoleClass()?.CheckVoteAsVoter(voted) == false) || voter.Extra()?.CheckVoteAsVoter(voted) == false)
            {
                __instance.RpcClearVote(voter.PlayerId);
                Logger.Info($"{voter.GetNameWithRole()} は投票しない", nameof(CastVotePatch));
                return false;
            }
            if (!RoleHooks.CheckAnyVote(srcPlayerId, suspectPlayerId, voter))
            {
                __instance.RpcClearVote(voter.PlayerId);
                Logger.Info($"{voter.GetNameWithRole()} は投票しない！ => {suspectPlayerId}", nameof(CastVotePatch));
                return false;
            }
            if (voter.RoleAs<TownOfHostL.Roles.Core.Interfaces.ISelfVoter>() is TownOfHostL.Roles.Core.Interfaces.ISelfVoter selfVoter && !usesGavel && selfVoter.CanUseVoted())
            {
                byte pressed = suspectPlayerId;
                var counted = MeetingVoteManager.Instance?.AllVotes.TryGetValue(voter.PlayerId, out var before) == true && before.HasVoted ? before.VotedFor : (byte?)null;
                MeetingVoteManager.Instance?.SetVote(srcPlayerId, suspectPlayerId, isoverride: false);
                if (counted == pressed || (counted == null && pressed == MeetingVoteManager.Skip)) return true;
                __instance.RpcClearVote(voter.PlayerId);
                Utils.SendMessage(Translator.GetString("SelfVoterCancelMessage"), voter.PlayerId);
                return true;
            }

            if (AmongUsClient.Instance.AmHost && voted != null && TownOfHostL.Roles.Crewmate.Reversal.IsInReversalMeeting(voter.PlayerId) && !TownOfHostL.Roles.Crewmate.Reversal.IsSelectionLocked(voter.PlayerId))
            {
                TownOfHostL.Roles.Crewmate.Reversal.OnSelfVoteGuess(voter, voted);
                __instance.RpcClearVote(voter.PlayerId);
                return false;
            }

            MeetingVoteManager.Instance?.SetVote(srcPlayerId, suspectPlayerId);
            return true;
        }
    }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.SetJudgeOverrule))]
    [PatchBundle(PatchBundles.Standard)]
    public static class SetJudgeOverrulePatch
    {
        public static void ShowOverruleLocally(ushort overruleNonce)
        {
            var meetingHud = MeetingHud.Instance;
            if (meetingHud == null) return;

            bool anotherJudgeBeatYouToIt = false;
            var judgeRole = PlayerControl.LocalPlayer?.Data?.Role?.TryCast<JudgeRole>();
            if (judgeRole != null && judgeRole.HasAlreadyOverruledThisMeeting)
            {
                if (judgeRole.OverruleNonce == overruleNonce) judgeRole.ConsumeOverruleVotesUsage();
                else anotherJudgeBeatYouToIt = true;
            }
            meetingHud.ShowJudgeOverrule(anotherJudgeBeatYouToIt);
        }

        public static bool Prefix(MeetingHud __instance,
            [HarmonyArgument(0)] PlayerId judgePlayerId ,
            [HarmonyArgument(1)] PlayerId targetPlayerId ,
            [HarmonyArgument(2)] ushort overruleNonce)
        {
            if (!AmongUsClient.Instance.AmHost) return false;

            var voter = Utils.GetPlayerById(judgePlayerId);
            var votefor = Utils.GetPlayerById(targetPlayerId);
            if (voter == null || votefor == null)
            {
                Logger.Warn($"裁決者({judgePlayerId})か対象({targetPlayerId})が見つかりません", nameof(SetJudgeOverrulePatch));
                return false;
            }
            Logger.Info($"{voter.GetNameWithRole()} => {votefor.GetNameWithRole()} (nonce: {overruleNonce})", nameof(SetJudgeOverrulePatch));

            if (MeetingVoteManager.Instance != null && MeetingVoteManager.Instance.AllVotes.Values.Any(v => v.IsJudgeOverrule))
            {
                __instance.RpcClearVote(voter.PlayerId);
                return false;
            }

            if (__instance.state is MeetingHud.MeetingStates.Results or MeetingHud.MeetingStates.Proceeding) return false;
            if (GavelAbility.IsOn(voter))
            {
                if (Monika.IsTrashed(voter)) __instance.RpcClearVote(voter.PlayerId);
                else GavelAbility.Press(__instance, voter, votefor, voter.RoleAs<Roles.Core.Interfaces.IGavelUser>());
                return false;
            }
            byte balanced1 = Roles.Crewmate.Balancer.target1, balanced2 = Roles.Crewmate.Balancer.target2;
            if (!SelfVoteManager.Canuseability()
                || (Roles.Crewmate.Balancer.Id != byte.MaxValue && votefor.PlayerId != balanced1 && votefor.PlayerId != balanced2))
            {
                __instance.RpcClearVote(voter.PlayerId);
                Logger.Info($"{voter.GetNameWithRole()} の裁決は、裁決を使えない会議なので無効にしました", nameof(SetJudgeOverrulePatch));
                return false;
            }

            byte exilePlayerId = byte.MaxValue;
            if (voter.GetRoleClass()?.CallJudgeVote(voter, votefor, ref exilePlayerId) != true
                || exilePlayerId == byte.MaxValue)
            {
                __instance.RpcClearVote(voter.PlayerId);
                Logger.Info($"{voter.GetNameWithRole()} の裁決は無効化されました", nameof(SetJudgeOverrulePatch));
                return false;
            }

            MeetingVoteManager.Instance?.SetVote(
                judgePlayerId, targetPlayerId,
                judgeExiledId: exilePlayerId, judgeNonce: overruleNonce);
            return false;
        }
    }
    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
    [PatchBundle(PatchBundles.Standard)]
    class StartPatch
    {
        public static void Prefix()
        {
            Logger.Info("------------会議開始------------", "Phase");
            VentilationSystemPatch.ClearVent();
            ChatUpdatePatch.DoBlockChat = true;
            GameStates.AlreadyDied |= !Utils.IsAllAlive;
            try
            {
                Main.AllPlayerControls.Do(x => { if (ReportDeadBodyPatch.WaitReport.TryGetValue(x.PlayerId, out var wait)) wait.Clear(); });
                foreach (var tm in Main.AllAlivePlayerControls.Where(TownOfHostL.Core.PlayerTraits.RefreshesNameOnMeetingStart))
                    Utils.NotifyRoles(true, tm);
                TargetDeadArrow.OnStartMeeting();
                AddonRules.Fire("meeting", null);

                Modules.ExileScreenText.ClearReserved();
            }
            catch (System.Exception ex) { Logger.Exception(ex, "MeetingHud.Start.Prefix"); }
        }
        public static void Postfix(MeetingHud __instance)
        {
            MeetingStates.BeginMeeting();
            MeetingVoteManager.Start();

            SoundManager.Instance.ChangeAmbienceVolume(0f);
            if (!GameStates.IsModHost) return;
            try { ChatPushOut.OnMeetingStart(); }
            catch (System.Exception ex) { Logger.Exception(ex, "ChatPushOut.OnMeetingStart"); }
            try
            {
            foreach (var pva in __instance.playerStates)
            {
                var pc = Utils.GetPlayerById(pva.PlayerId);
                if (pc == null) continue;
                pva.ColorBlindName.transform.localPosition -= new Vector3(1.35f, 0f, 0f);
                foreach (var name in new[] { "RoleTextMeeting", "SuffixTextMeeting" })
                {
                    var old = pva.PlayerIcon.transform.Find(name);
                    if (old != null) Object.Destroy(old.gameObject);
                }

                var roleTextMeeting = Object.Instantiate(pva.NameText);
                var suffixTextMeeting = Object.Instantiate(pva.NameText);
                roleTextMeeting.transform.SetParent(pva.PlayerIcon.transform);
                suffixTextMeeting.transform.SetParent(pva.PlayerIcon.transform);

                roleTextMeeting.transform.localPosition = new Vector3(3.25f, 1.02f, -5f);
                roleTextMeeting.fontSize = 1.5f;
                roleTextMeeting.gameObject.name = "RoleTextMeeting";
                roleTextMeeting.enableWordWrapping = false;
                (roleTextMeeting.enabled, roleTextMeeting.text)
                    = Utils.GetRoleNameAndProgressTextData(true, PlayerControl.LocalPlayer, pc);
                if (roleTextMeeting.text.Contains('\n'))
                {
                    var one = roleTextMeeting.text.Replace("\n", " ");
                    float width = 0f;
                    foreach (var ch in one.RemoveHtmlTags()) width += ch < 0x2000 ? 0.6f : 1f;
                    const float fit = 14f;
                    roleTextMeeting.text = width <= fit ? one : $"<size={(int)(fit * 100f / width)}%>{one}</size>";
                }


                suffixTextMeeting.transform.localPosition = new Vector3(3.25f, 0.02f, 0f);
                suffixTextMeeting.fontSize = 1.5f;
                suffixTextMeeting.gameObject.name = "SuffixTextMeeting";
                suffixTextMeeting.enableWordWrapping = false;
                suffixTextMeeting.enabled = false;
                suffixTextMeeting.text = "";

                if (Options.IsSyncColorMode && Options.SCM_NothingMeetingNameColor.GetBool()
                    && PlayerControl.LocalPlayer.IsAlive())
                {
                    roleTextMeeting.enabled = false;
                    continue;
                }

                var suffixBuilder = new StringBuilder(32);
                TownOfHostL.Core.NameParts.AppendSuffix(suffixBuilder, PlayerControl.LocalPlayer, pc, isMeeting: true);

                if (suffixBuilder.Length > 0)
                {
                    suffixTextMeeting.text = suffixBuilder.ToString();
                    suffixTextMeeting.enabled = true;
                }
            }
            }
            catch (System.Exception ex) { Logger.Exception(ex, "MeetingHud.Start.Postfix.Names"); }
            try { PhantomButton.OnStartMeeting(); }
            catch (System.Exception ex) { Logger.Exception(ex, "PhantomButton.OnStartMeeting"); }
            RoleHooks.ForEachRole(role => role.OnStartMeeting(), "OnStartMeeting");
            GavelAbility.OnMeetingStart();
            PortedRole.SendRoleInfoNotices();
            InfectedTracker.OnMeetingStart();
            RoomTaskAssign.OnStartMeetingAll();
            RoleHooks.OnMeetingStart();

            List<string> messageList = new();

            if (Options.SyncButtonMode.GetBool())
            {
                messageList.Add(string.Format(GetString("Message.SyncButtonLeft"), Options.SyncedButtonCount.GetFloat() - Options.UsedButtonCount));
                Logger.Info("緊急会議ボタンはあと" + (Options.SyncedButtonCount.GetFloat() - Options.UsedButtonCount) + "回使用可能です。", "SyncButtonMode");
            }
            if (Options.ShowReportReason.GetBool())
            {
                if (ReportDeadBodyPatch.ReportTarget == null)
                {
                    messageList.Add(GetString("Message.isButton"));
                }
                else if (!ReportDeadBodyPatch.SpecialMeeting)
                {
                    var playerName = Utils.GetPlayerById(ReportDeadBodyPatch.ReportTarget.PlayerId).GetRealName(true);
                    messageList.Add(string.Format(GetString("Message.isReport"),
                        $"{playerName}{ReportDeadBodyPatch.ReportTarget.ColorName.Color(ReportDeadBodyPatch.ReportTarget.Color)}"));
                }
            }
            if (Options.ShowRevengeTarget.GetBool())
            {
                foreach (var Exiled_Target in RevengeTargetPlayer)
                {
                    messageList.Add(string.Format(GetString("Message.RevengeText"),
                        $"{Exiled_Target.exiled.PlainName()}{Exiled_Target.exiled.ColorName.Color(Exiled_Target.exiled.Color)}", $"{Exiled_Target.revengeTarget.PlainName()}{Exiled_Target.revengeTarget.ColorName.Color(Exiled_Target.revengeTarget.Color)}"));
                }
            }

            if (AntiBlackout.OverrideExiledPlayer && !ModeCatalog.IsCatchCat)
            {
                messageList.Add(GetString("Warning.OverrideExiledPlayer"));
            }
            if (ModeCatalog.IsCatchCat)
            {
                CatchCat.Infomation.ShowMeeting();
            }

            if (messageList.Count > 0)
            {
                string formatTag = "<size=70%><line-height=1.96pic>";

                var message = string.Join("\n", messageList);
                Utils.SendMessageAutoSplit($"{formatTag}{message}", true, formatTag: formatTag);
            }

            if (MeetingStates.FirstMeeting) TemplateManager.SendTemplate("OnFirstMeeting", noErr: true);
            {
                TemplateManager.SendTemplate("OnMeeting", noErr: true);
            }
            Modules.MeetingRoleList.OnMeetingStart();
            CoLog.OnMeetingStart();

            if (AmongUsClient.Instance.AmHost)
            {
                _ = new LateTask(() =>
                {
                    if (!GameStates.IsMeeting)
                    {
                        ChatUpdatePatch.DoBlockChat = false;
                        return;
                    }
                    foreach (var seen in Main.AllPlayerControls)
                    {
                        var seenName = seen.GetRealName(isMeeting: true);
                        var coloredName = Utils.ColorString(seen.GetRoleColor(true), seenName);
                        var claimTag = CoLog.SentTag(seen.PlayerId);
                        foreach (var seer in Main.AllPlayerControls)
                        {
                            seen.RpcSetNamePrivate(
                                (seer == seen ? coloredName : seenName.ApplyNameColorData(seer, seen, true)) + (seer.AmOwner ? "" : claimTag),
                                true,
                                seer);
                        }
                    }

                    bool addOns = !MeetingStates.FirstMeeting || Options.ShowAddOnInfoAtFirstMeeting.GetBool();
                    foreach (var pc in Main.AllPlayerControls)
                    {
                        if (!Main.ShowRoleInfoAtMeeting.Contains(pc.PlayerId)) continue;

                        Utils.ShowMyRoleInfo(pc, pc.PlayerId, addOns);
                        Main.ShowRoleInfoAtMeeting.Remove(pc.PlayerId);
                    }
                    ChatUpdatePatch.DoBlockChat = false;
                }, 3f, "SetName To Chat");
            }

            var topPlate = MeetingDisplayText.TopPlate();

            foreach (var pva in __instance.playerStates)
            {
                if (pva == null) continue;
                var seer = PlayerControl.LocalPlayer;

                var target = Utils.GetPlayerById(pva.PlayerId);
                if (target == null) continue;


                pva.NameText.text = target.GetRealName(isMeeting: true);

                if (Main.ShowRoleInfoAtMeeting.Contains(target.PlayerId))
                {

                }

                var sb = new StringBuilder();

                if (target.AmOwner && AmongUsClient.Instance.IsGameStarted)
                {
                    pva.NameText.text = GuessCommand.NumberPrefix(seer, target, true) + PlayerIdTag.Prefix(target.PlayerId) + pva.NameText.text.ApplyNameColorData(seer, target, true);

                    (Color c, string t) = (pva.NameText.color, "");
                    target.GetRoleClass()?.ApplyShownMainRole(ref c, ref t);
                    pva.NameText.color = c;
                }
                else
                {
                    pva.NameText.text = GuessCommand.NumberPrefix(seer, target, true) + PlayerIdTag.Prefix(target.PlayerId) + pva.NameText.text.ApplyNameColorData(seer, target, true);
                }

                sb.Append(TownOfHostL.Core.NameParts.DeathReason(seer, target));
                TownOfHostL.Core.NameParts.AppendMark(sb, seer, target, isMeeting: true);

                sb.Append(CoLog.PlateTag(target.PlayerId));
                pva.NameText.text += sb.ToString();

                if (AmongUsClient.Instance.AmHost && target == TownOfHostL.Modules.DeviceTimer.MeetingPlateTarget(seer))
                {
                    var plate = TownOfHostL.Modules.DeviceTimer.MeetingPlateText(seer);
                    if (plate != "") pva.NameText.text += "\n" + plate;
                }

                if (AmongUsClient.Instance.AmHost && topPlate != null && target == topPlate)
                    pva.NameText.text = MeetingDisplayText.AddTo(pva.NameText.text);
            }
            RevengeTargetPlayer.Clear();
        }
    }
    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Update))]
    [PatchBundle(PatchBundles.Standard)]
    class UpdatePatch
    {
        public static void Postfix(MeetingHud __instance)
        {
            if (!AmongUsClient.Instance.AmHost) return;
            Roles.Crewmate.Balancer.CheckTargetLoss(__instance);
            PortedRole.UpdateMeeting(__instance);
            if (MeetingVoteManager.Instance is { } pending
                && (pending.PendingCheck || pending.PendingEnd != null)
                && __instance.state is MeetingHud.MeetingStates.NotVoted or MeetingHud.MeetingStates.Voted)
            {
                if (pending.PendingEnd is { } end) end();
                else pending.CheckAndEndMeeting();
            }
            if (Input.GetMouseButtonUp(1) && Input.GetKey(KeyCode.LeftControl))
            {
                __instance.playerStates.DoIf(x => x.HighlightedFX.enabled, x =>
                {
                    var player = Utils.GetPlayerById(x.PlayerId);
                    player.SetRealKiller(PlayerControl.LocalPlayer, true);
                    player.Data.IsDead = true;
                    player.RpcExileV3(CustomDeathReason.Execution);
                    CustomRoleManager.CheckMurderInfos[player.PlayerId] = new MurderInfo(PlayerControl.LocalPlayer, player, player, player);
                    CustomRoleManager.OnMurderPlayer(player, player);
                    Main.AllPlayerControls.Do(pc => pc.KillFlash());
                    foreach (var va in __instance.playerStates)
                    {
                        if (va.VotedForId != player.PlayerId) continue;
                        var voter = Utils.GetPlayerById(va.PlayerId);
                        if (voter == null) continue;
                        __instance.RpcClearVote(voter.PlayerId);
                    }
                    MeetingVoteManager.OnMeetingKill(player.PlayerId);

                    string formatTag = "<size=70%><line-height=1.96pic>";
                    Utils.SendMessageAutoSplit($"{formatTag}{string.Format(GetString("Message.Executed"), player.GetPlainName())}", true);
                    Logger.Info($"{player.GetNameWithRole()}を処刑しました", "Execution");
                });
            }
        }
    }
    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.OnDestroy))]
    [PatchBundle(PatchBundles.Standard)]
    class OnDestroyPatch
    {
        public static void Postfix()
        {
            MeetingStates.FirstMeeting = false;
            MeetingStates.MeetingCalled = false;
            Logger.Info("------------会議終了------------", "Phase");
            ChatUpdatePatch.DoBlockChat = false;
            if (AmongUsClient.Instance.AmHost)
            {
                Modules.Net.SpawnGate.OnMeetingClosed();
                if (!AntiBlackout.IsCached) AntiBlackout.SetIsDead();
                _ = new LateTask(AntiBlackout.SendFillers, Modules.Net.HeadcountFiller.AfterClose - 1f, "AntiBlackout.SendFillers");
                Utils.AfterMeetingTasks();

                Main.AllPlayerControls.Where(pc => !pc.GetCustomRole().IsSpectator())
                    .Do(pc => RandomSpawn.CustomNetworkTransformPatch.FirstTP[pc.PlayerId] = !Modules.Net.MeetingEscape.HasEscaped(pc.PlayerId));

                _ = new LateTask(() =>
                {
                    if (!GameStates.IsInGame) return;


                    foreach (var pc in Main.AllPlayerControls)
                    {
                        try { SyncRole(pc); }
                        catch (System.Exception ex) { Logger.Exception(ex, "AfterMeeting_RoleSync"); }
                    }
                    void SyncRole(PlayerControl pc)
                    {
                        if (pc.GetClientId() == -1) return;

                        var role = pc.GetCustomRole();
                        var roleInfo = role.GetRoleInfo();


                        if (pc.PlayerId == PlayerControl.LocalPlayer.PlayerId
                            && Options.EnableGM.GetBool()) return;


                        if (PlayerState.GetByPlayerId(pc.PlayerId).IsDead) return;

                        var baseRole = RoleView.Living(pc, pc);
                        // 暗転対策の身代わりのインポスターとして見せている画面には、追放の演出の後で AntiBlackout が戻す
                        if (roleInfo?.IsDesyncImpostor == true)
                        {
                            if (!AntiBlackout.IsPendingDummy(pc, pc.GetClientId())) RoleView.SendIfChanged(pc, pc, baseRole);
                            foreach (var viewer in Main.AllPlayerControls)
                            {
                                if (viewer.PlayerId == pc.PlayerId) continue;
                                int viewerClientId = viewer.GetClientId();
                                if (viewerClientId == -1) continue;
                                if (viewer.PlayerId == PlayerControl.LocalPlayer.PlayerId) continue;
                                if (AntiBlackout.IsPendingDummy(pc, viewerClientId)) continue;
                                RoleView.SendIfChanged(pc, viewer, RoleView.Living(pc, viewer));
                            }
                            return;
                        }

                        if (AntiBlackout.IsPendingDummy(pc, pc.GetClientId()) || !RoleView.SendIfChanged(pc, pc, baseRole)) return;
                        Logger.Info($"AfterMeeting baseRole: {pc.GetNameWithRole()} -> {baseRole}", "AfterMeeting_RoleSync");
                    }

                    Utils.NotifyRoles();
                }, 0.5f, "AfterMeeting_RoleSync");
            }
            MeetingVoteManager.Instance?.Destroy();
        }
    }

    public static void TryAddAfterMeetingDeathPlayers(CustomDeathReason deathReason, params byte[] playerIds)
    {
        var AddedIdList = new List<byte>();
        foreach (var playerId in playerIds)
            if (Main.AfterMeetingDeathPlayers.TryAdd(playerId, deathReason))
                AddedIdList.Add(playerId);
        CheckForDeathOnExile(deathReason, AddedIdList.ToArray());
    }
    public static void CheckForDeathOnExile(CustomDeathReason deathReason, params byte[] playerIds)
    {
        foreach (var playerId in playerIds)
        {
            Lovers.VoteSuicide(playerId);
            LoverPair.OnVotedOut(playerId);
            RevengeOnExile(playerId, deathReason);
        }
    }
    public static List<(NetworkedPlayerInfo exiled, NetworkedPlayerInfo revengeTarget)> RevengeTargetPlayer;
    private static void RevengeOnExile(byte playerId, CustomDeathReason deathReason)
    {
        var player = Utils.GetPlayerById(playerId);
        if (player == null) return;
        if (!Core.PlayerTraits.RevengesOnExile(player)) return;

        var target = PickRevengeTarget(player, deathReason);
        if (target == null) return;
        TryAddAfterMeetingDeathPlayers(CustomDeathReason.Revenge, target.PlayerId);
        target.SetRealKiller(player);
        Logger.Info($"{player.GetNameWithRole()}の道連れ先:{target.GetNameWithRole()}", "RevengeOnExile");
    }
    private static PlayerControl PickRevengeTarget(PlayerControl exiledplayer, CustomDeathReason deathReason)
    {
        List<PlayerControl> TargetList = new();
        foreach (var candidate in Main.AllAlivePlayerControls)
        {
            if (candidate == exiledplayer || Main.AfterMeetingDeathPlayers.ContainsKey(candidate.PlayerId)) continue;

            if (HamoMadmate.UsesRevengeFilter(exiledplayer, deathReason))
            {
                if (HamoMadmate.RevengeTargetOk(candidate) && !PlayerTraits.NotRevengeTarget(candidate)) TargetList.Add(candidate);
                continue;
            }

            if (exiledplayer.GetRoleClass()?.PicksRevengeTarget(candidate) is { } picked)
            {
                if (picked && !PlayerTraits.NotRevengeTarget(candidate)) TargetList.Add(candidate);
                continue;
            }
            if (exiledplayer.Is(CustomRoles.Revenger) && Own(AddOnValues.OwnTargets))
            {
                var to = candidate.GetCustomRole().GetCustomRoleTypes() switch
                {
                    CustomRoleTypes.Impostor => AddOnValues.ToImpostor,
                    CustomRoleTypes.Madmate => AddOnValues.ToMadmate,
                    CustomRoleTypes.Neutral => AddOnValues.ToNeutral,
                    _ => AddOnValues.ToCrewmate,
                };
                if (Own(to) && !PlayerTraits.NotRevengeTarget(candidate) && (exiledplayer.GetRoleClass()?.CanRevengeOn(candidate) ?? true)) TargetList.Add(candidate);
                continue;
            }
            bool Own(string name) => AddOnValues.Bool(exiledplayer, CustomRoles.Revenger, name);

            if (exiledplayer.Is(CustomRoleTypes.Madmate) || exiledplayer.Is(CustomRoleTypes.Impostor))
            {
                if (candidate.Is(CustomRoleTypes.Impostor) && !Options.RevengeImpostorByImpostor.GetBool()) continue;
                if (candidate.Is(CustomRoleTypes.Madmate) && !Options.RevengeMadByImpostor.GetBool()) continue;
            }
            if (!(exiledplayer.GetRoleClass()?.CanRevengeOn(candidate) ?? true)) continue;

            if (candidate.Is(CustomRoleTypes.Neutral) && !Options.RevengeNeutral.GetBool()) continue;

            if (PlayerTraits.NotRevengeTarget(candidate)) continue;

            TargetList.Add(candidate);
        }
        if (TargetList == null || TargetList.Count == 0) return null;
        var rand = IRandom.Instance;
        var target = TargetList[rand.Next(TargetList.Count)];
        NetworkedPlayerInfo exiledInfo = exiledplayer.Data;
        NetworkedPlayerInfo targetInfo = target.Data;
        RevengeTargetPlayer.Add((exiledInfo, targetInfo));
        return target;
    }
}

[HarmonyPatch(typeof(PlayerVoteArea), nameof(PlayerVoteArea.SetHighlighted))]
[PatchBundle(PatchBundles.Standard)]
class SetHighlightedPatch
{
    public static bool Prefix(PlayerVoteArea __instance, bool value)
    {
        if (!AmongUsClient.Instance.AmHost) return true;
        if (!__instance.HighlightedFX) return false;
        __instance.HighlightedFX.enabled = value;
        return false;
    }
}