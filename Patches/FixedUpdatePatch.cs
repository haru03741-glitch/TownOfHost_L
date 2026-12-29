using System;
using System.Linq;
using System.Text;
using HarmonyLib;
using TownOfHostL.Modules;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Impostor;
using UnityEngine;

using TownOfHostL.Core.Modes;

namespace TownOfHostL
{
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
    [PatchBundle(PatchBundles.Standard)]
    class FixedUpdatePatch
    {
        private static StringBuilder Mark = new(20);
        private static StringBuilder Suffix = new(120);       
        private static float OptionsSendTimer = 1f;
        private const int NameUpdateInterval = 5, MeetingNameUpdateInterval = 25;
        private static readonly System.Collections.Generic.Dictionary<IntPtr, TMPro.TextMeshPro> RoleTextCache = new();
        private static void PeriodicSendDirtyGameOptions()
        {
            OptionsSendTimer -= Time.fixedDeltaTime;
            if (OptionsSendTimer > 0f) return;
            OptionsSendTimer = 0.2f; 
            try
            {
                GameOptionsSender.SendAllGameOptions();
            }
            catch (Exception ex)
            {
                Logger.Error($"PeriodicSendDirtyGameOptions で例外: {ex.Message}", "FixedUpdatePatch");
            }
        }
        public static void Postfix(PlayerControl __instance)
        {
            try
            {
                if (!TownOfHostL.Core.NativeObject.IsAlive(__instance)) return;
                if (Core.CustomNetObject.Is(__instance)) return;

                var player = __instance;

                if (!GameStates.IsModHost) return;

                TargetArrow.OnFixedUpdate(player);
                GetArrow.OnFixedUpdate(player);
                if (AmongUsClient.Instance.AmHost) (player.RoleAs<TownOfHostL.Roles.Core.Interfaces.IUsePhantomButton>())?.FixedUpdate(player);
                TargetDeadArrow.OnFixedUpdate(player);
                VentSelect.OnFixedUpdate(player);
                CustomRoleManager.OnFixedUpdate(player);

                if (AmongUsClient.Instance.AmHost)
                {
                    if (GameStates.IsInTask && !ReportDeadBodyPatch.CannotReportList.Contains(__instance.PlayerId) && ReportDeadBodyPatch.WaitReport[__instance.PlayerId].Count > 0)
                    {
                        var info = ReportDeadBodyPatch.WaitReport[__instance.PlayerId][0];
                        ReportDeadBodyPatch.WaitReport[__instance.PlayerId].Clear();
                        Logger.Info($"{__instance.GetNameWithRole()}:通報可能になったため通報処理を行います", "ReportDeadbody");
                        __instance.ReportDeadBody(info);
                    }

                    DoubleTrigger.OnFixedUpdate(player);

                    if (GameStates.IsInTask && player.IsAlive() && Options.LadderDeath.GetBool())
                    {
                        FallFromLadder.FixedUpdate(player);
                    }

                    if (GameStates.IsInGame && player.AmOwner)
                        DisableDevice.FixedUpdate();

                    if (__instance.AmOwner) PeriodicSendDirtyGameOptions();
                }

                if (__instance.AmOwner)
                {
                    if (GameStates.IsInTask && !((__instance.Is(CustomRoleTypes.Impostor) && !__instance.IsLoneImpostor()) || __instance.GetCustomRole().JoinsImpostorTeam()) && __instance.HasKillButtonOnScreen() && !__instance.Data.IsDead)
                    {
                        var players = __instance.GetPlayersInAbilityRangeSorted(false);
                        PlayerControl closest = players.Count <= 0 ? null : players[0];
                        var hud = HudManager.Instance;
                        if (hud != null && hud.KillButton != null)
                        {
                            hud.KillButton.SetTarget(closest);
                        }
                    }
                }

                var nameTextObj = __instance?.cosmetics?.nameText;
                if (nameTextObj == null) return;

                int step = (int)Math.Round(Time.fixedTime / Time.fixedDeltaTime);
                if ((step + __instance.PlayerId) % NameUpdateInterval != 0) return;
                if ((step + __instance.PlayerId) % MeetingNameUpdateInterval != 0 && MeetingHud.Instance) return;

                TMPro.TextMeshPro RoleText = null;
                if (RoleTextCache.TryGetValue(nameTextObj.Pointer, out var cachedRoleText) && TownOfHostL.Core.NativeObject.IsAlive(cachedRoleText))
                    RoleText = cachedRoleText;
                var RoleTextTransform = RoleText is not null ? null : nameTextObj.transform.Find("RoleText");
                if (RoleTextTransform != null)
                {
                    try
                    {
                        RoleText = RoleTextTransform.GetComponent<TMPro.TextMeshPro>();
                        if (RoleText != null)
                        {
                            if (RoleTextCache.Count > 64) RoleTextCache.Clear();
                            RoleTextCache[nameTextObj.Pointer] = RoleText;
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn($"RoleText GetComponent で例外: {ex.Message}", "FixedUpdatePatch");
                        RoleText = null;
                    }
                }

                if (RoleText == null)
                {
                    return;
                }

                if (GameStates.IsLobby)
                {
                    if (Main.playerVersion.TryGetValue(__instance.PlayerId, out var ver))
                    {
                        try
                        {
                            if (Main.ForkId != ver.forkId)
                                TextWriteCache.SetText(nameTextObj, $"<color=#ff0000><size=1.2>{ver.forkId}</size>\n{__instance?.name}</color>");
                            else if (Main.version.CompareTo(ver.version) != 0)
                                TextWriteCache.SetText(nameTextObj, $"<color=#ff0000><size=1.2>v{ver.version}</size>\n{__instance?.name}</color>");
                            else
                                TextWriteCache.SetText(nameTextObj, __instance?.Data?.PlayerName);
                        }
                        catch (Exception ex)
                        {
                            Logger.Warn($"Lobby nameText 書き換えで例外: {ex.Message}", "FixedUpdatePatch");
                        }
                    }
                    else
                    {
                        try { TextWriteCache.SetText(nameTextObj, __instance?.Data?.PlayerName); } catch { }
                    }
                }

                if (GameStates.IsInGame)
                {
                    var seer = PlayerControl.LocalPlayer ?? __instance;
                    if (!TownOfHostL.Core.NativeObject.IsAlive(seer))
                    {
                        RoleText.enabled = false;
                        RoleText.text = "";
                        return;
                    }

                    bool enabled = false;
                    string roleTextStr = "";
                    try
                    {
                        (enabled, roleTextStr) = Utils.GetRoleNameAndProgressTextData(false, seer, __instance);
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn($"GetRoleNameAndProgressTextData で例外: {ex.Message}", "FixedUpdatePatch");
                        enabled = false;
                        roleTextStr = "";
                    }

                    RoleText.enabled = enabled;
                    TextWriteCache.SetText(RoleText, roleTextStr);

                    if (!AmongUsClient.Instance.IsGameStarted && AmongUsClient.Instance.NetworkMode != NetworkModes.FreePlay)
                    {
                        RoleText.enabled = false;
                        if (!__instance.AmOwner)
                        {
                            try { TextWriteCache.SetText(nameTextObj, __instance?.Data?.PlayerName); } catch { }
                        }
                    }

                    var target = __instance;
                    string RealName = target.GetRealName();
                    Mark.Clear();
                    Suffix.Clear();

                    try
                    {
                        RealName = RealName.ApplyNameColorData(seer, target, false);
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn($"ApplyNameColorData で例外: {ex.Message}", "FixedUpdatePatch");
                    }

                    try
                    {
                        (Color c, string t) = (default(Color), "");
                        var targetRoleClass = target.GetRoleClass();
                        targetRoleClass?.ApplyShownMainRole(ref c, ref t);
                        if (c.r != 0f || c.g != 0f || c.b != 0f || c.a != 0f)
                        {
                            RealName = RealName.Color(c);
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn($"OverrideShowMainRoleText で例外: {ex.Message}", "FixedUpdatePatch");
                    }

                    RealName = TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.Jumbo.Enlarge(target, RealName, false);
                    try
                    {
                        TownOfHostL.Core.NameParts.AppendMark(Mark, seer, target, false);
                        if (TownOfHostL.Core.NativeObject.Same(seer, target)) TownOfHostL.Core.NameParts.AppendReportMark(Mark, seer);
                        TownOfHostL.Core.NameParts.AppendSeenSuffix(Suffix, seer, target, false);
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn($"Mark/Suffix 組み立てで例外: {ex.Message}", "FixedUpdatePatch");
                    }

                    try
                    {
                        if (TownOfHostL.Core.NameParts.HideSeenName(false))
                            RealName = $"<size=0>{RealName}</size> ";
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn($"IsActive チェックで例外: {ex.Message}", "FixedUpdatePatch");
                    }

                    var temporaryName = PortedRole.TemporaryName(seer, target, false, RealName, out var temporaryAlone);
                    if (temporaryName != null)
                    {
                        RealName = temporaryName;
                        if (temporaryAlone)
                        {
                            Mark.Clear();
                            Suffix.Clear();
                            RoleText.enabled = false;
                        }
                    }

                    string DeathReason = "";
                    try
                    {
                        if (seer?.Data != null)
                            DeathReason = TownOfHostL.Core.NameParts.DeathReason(seer, target);
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn($"DeathReason 取得で例外: {ex.Message}", "FixedUpdatePatch");
                    }

                    try
                    {
                        if (Suffix.Length != 0)
                        {
                            RoleText.transform.SetLocalY(0.45f);
                            TextWriteCache.SetText(nameTextObj, $"{RealName}{DeathReason}{Mark}\r\n{Suffix}");
                        }
                        else
                        {
                            RoleText.transform.SetLocalY(0.3f);
                            TextWriteCache.SetText(nameTextObj, $"{RealName}{DeathReason}{Mark}");
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn($"名前表示反映で例外: {ex.Message}", "FixedUpdatePatch");
                    }
                }
                else
                {
                    try { RoleText.transform.SetLocalY(0.3f); } catch { }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"FixedUpdatePatch.Postfix で例外: {ex.Message}", "FixedUpdatePatch");
                Logger.Exception(ex, "FixedUpdatePatch");
            }
        }
    }
}