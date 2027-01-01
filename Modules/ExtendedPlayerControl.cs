using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using InnerNet;
using UnityEngine;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Impostor;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Neutral;
using TownOfHostL.Roles.AddOns.Impostor;
using static TownOfHostL.Translator;
using AmongUs.Data;

using TownOfHostL.Core;
using TownOfHostL.Core.Modes;
using TownOfHostL.Roles.AddOns.Hamo;

namespace TownOfHostL;

public static partial class ExtendedPlayerControl
{
    public static void RpcSetCustomRole(this PlayerControl player, CustomRoles role)
    {
        if (player.GetCustomRole() == role) return;

        Main.ShowRoleInfoAtMeeting.Add(player.PlayerId);

        if (!role.IsAttribute())
        {
            PlayerState.GetByPlayerId(player.PlayerId).SetMainRole(role);
            Main.ShowChangeMainRole.Add(player.PlayerId);
        }
        else if (role.IsAttribute())
        {
            PlayerState.GetByPlayerId(player.PlayerId).SetSubRole(role);

        }

        if (AmongUsClient.Instance.AmHost)
        {
            if (!role.IsAttribute())
            {
                HamoAddOns.Amnesia.Clear(player.PlayerId);
                var roleClass = player.GetRoleClass();
                if (roleClass != null)
                {
                    roleClass.Dispose();
                    CustomRoleManager.CreateInstance(role, player);
                }
            }
        }
    }

    public static void RpcExile(this PlayerControl player)
    {
        RPC.ExileAsync(player);
    }
    public static InnerNet.ClientData GetClient(this PlayerControl player)
    {
        if (!TownOfHostL.Core.NativeObject.IsAlive(player)) return null;
        return TownOfHostL.Core.Players.ClientOf(player.PlayerId);
    }
    public static int GetClientId(this PlayerControl player)
    {
        var client = player.GetClient();
        return client == null ? -1 : client.Id;
    }
    public static bool LacksClient(this PlayerControl player, string what)
    {
        if (player.GetClientId() >= 0) return false;
        NoClientWarning.Report(player, what);
        return true;
    }
    public static CustomRoles GetCustomRole(this NetworkedPlayerInfo player)
    {
        return player == null || player.Object == null ? CustomRoles.Crewmate : player.Object.GetCustomRole();
    }
    public static CustomRoles GetCustomRole(this PlayerControl player)
    {
        if (!TownOfHostL.Core.NativeObject.IsAlive(player))
        {
            var caller = new System.Diagnostics.StackFrame(1, false);
            var callerMethod = caller.GetMethod();
            string callerMethodName = callerMethod.Name;
            string callerClassName = callerMethod.DeclaringType.FullName;
            Logger.Warn(callerClassName + "." + callerMethodName + "がCustomRoleを取得しようとしましたが、対象がnullでした。", "GetCustomRole");
            return CustomRoles.Crewmate;
        }
        var state = PlayerState.GetByPlayerId(player.PlayerId);

        return state?.GetNowMainRole() ?? CustomRoles.Crewmate;
    }

    public static List<CustomRoles> GetCustomSubRoles(this PlayerControl player)
    {
        if (!TownOfHostL.Core.NativeObject.IsAlive(player))
        {
            Logger.Warn("CustomSubRoleを取得しようとしましたが、対象がnullでした。", "getCustomSubRole");
            return new() { CustomRoles.NotAssigned };
        }
        return PlayerState.GetByPlayerId(player.PlayerId)?.SubRoles ?? new();
    }
    public static CountTypes GetCountTypes(this PlayerControl player)
    {
        if (!TownOfHostL.Core.NativeObject.IsAlive(player))
        {
            var caller = new System.Diagnostics.StackFrame(1, false);
            var callerMethod = caller.GetMethod();
            string callerMethodName = callerMethod.Name;
            string callerClassName = callerMethod.DeclaringType.FullName;
            Logger.Warn(callerClassName + "." + callerMethodName + "がCountTypesを取得しようとしましたが、対象がnullでした。", "GetCountTypes");
            return CountTypes.None;
        }

        return PlayerState.GetByPlayerId(player.PlayerId)?.CountType ?? CountTypes.None;
    }
    public static void RpcSetNameEx(this PlayerControl player, string name)
    {
        HudManagerPatch.LastSetNameDesyncCount++;

        Logger.Info($"Set:{player?.Data?.PlayerName}:{name} for All", "RpcSetNameEx");
        player.RpcSetName(name);
    }

    public static void RpcSetNamePrivate(this PlayerControl player, string name, bool DontShowOnModdedClient = false, PlayerControl seer = null, bool force = false)
    {
        if (!TownOfHostL.Core.NativeObject.IsAlive(player) || name == null || !AmongUsClient.Instance.AmHost) return;
        if (!TownOfHostL.Core.NativeObject.IsAlive(seer)) seer = player;
        if (!force && Main.LastNotifyNames.TryGetValue((player.PlayerId, seer.PlayerId), out var lastName) && lastName == name)
        {
            return;
        }
        Main.LastNotifyNames[(player.PlayerId, seer.PlayerId)] = name;
        HudManagerPatch.LastSetNameDesyncCount++;

        var clientId = seer.GetClientId();
        if (AmongUsClient.Instance.ClientId == clientId)
        {
            Modules.Net.VoiceChatTools.SetLocalName(player, name);
            return;
        }
        if (clientId < 0)
        {
            Main.LastNotifyNames.Remove((player.PlayerId, seer.PlayerId));
            NoClientWarning.Report(seer, "RpcSetNamePrivate");
            return;
        }
        if (IntroRolePage.HoldsNames(seer.PlayerId))
        {
            if (!force) return;
            name = IntroRolePage.PageName(seer, player);
        }
        else if (IntroTeamLabel.Holds(player, seer))
        {
            if (!force) return;
            name = IntroTeamLabel.LabelOf(seer.PlayerId);
        }
        else if (SeerFlash.Holds(player, seer)) name = SeerFlash.Wrap(seer, name);
        NameRpcBatcher.Enqueue(clientId, player.NetId, player.Data.NetId, name, DontShowOnModdedClient);
    }
    public static void RpcSetRoleDesync(this PlayerControl player, RoleTypes role, int clientId, bool transient = false)
    {

        if (player == null || GameEndChecker.BlocksRoleSend) return;
        if (clientId < 0)
        {
            NoClientWarning.Report(player, $"RpcSetRoleDesync({role})");
            return;
        }
        RoleView.NoteByClientId(clientId, player, role, transient);
        if (AmongUsClient.Instance.ClientId == clientId)
        {
            player.StartCoroutine(player.CoSetRole(role, true));
            return;
        }
        SendSetRoleTo(player, role, true, clientId);
    }

    private static void SendSetRoleTo(PlayerControl player, RoleTypes role, bool canOverrideRole, int clientId, bool outcome = false)
    {
        if (!outcome && GameEndChecker.BlocksRoleSend) return;
        var seer = AmongUsClient.Instance.GetClient(clientId)?.Character;
        if (seer != null && Flashlight.IsHolding(seer.PlayerId))
        {
            Logger.Info($"SetRole を懐中電灯の点け直しの後へ回す: {player?.name}({role}) → {seer.name}", "RpcSetRole");
            Flashlight.RunAfterHold(seer.PlayerId, () => { if (player != null) SendSetRoleTo(player, role, canOverrideRole, clientId, outcome); });
            return;
        }
        MessageWriter writer = AmongUsClient.Instance.StartRpcImmediately(player.NetId, (byte)RpcCalls.SetRole, Hazel.SendOption.Reliable, clientId);
        writer.Write((ushort)role);
        writer.Write(canOverrideRole);
        AmongUsClient.Instance.FinishRpcImmediately(writer);

        Logger.Info($"RpcSetRoleDesync toClientId:{clientId}) player:{player?.name}({role})", "RpcSetRole");
    }
    public static void RpcSetRoleNormal(this PlayerControl player, RoleTypes role, bool canOverrideRole = false)
    {
        if (player == null || GameEndChecker.BlocksRoleSend) return;
        RoleView.RecordForAll(player, role);
        if (AmongUsClient.Instance?.AmClient == true)
        {
            try
            {
                player.StartCoroutine(player.CoSetRole(role, canOverrideRole));
            }
            catch (Exception ex)
            {
                Logger.Warn($"CoSetRole invoke failed: {ex.Message}", "RpcSetRoleNormal");
            }
        }
        try
        {
            if (Flashlight.AnyHolding)
            {
                foreach (var client in AmongUsClient.Instance.allClients)
                {
                    if (client == null || client.Id == AmongUsClient.Instance.ClientId || client.Character == null) continue;
                    SendSetRoleTo(player, role, canOverrideRole, client.Id, GameEndChecker.SendingOutcome);
                }
                return;
            }
            var writer = AmongUsClient.Instance.StartRpcImmediately(player.NetId, (byte)RpcCalls.SetRole, Hazel.SendOption.Reliable, -1);
            writer.Write((ushort)role);
            writer.Write(canOverrideRole);
            AmongUsClient.Instance.FinishRpcImmediately(writer);
            Logger.Info($"RpcSetRoleNormal toClientId:All(-1) player:{player?.name}({role}) override:{canOverrideRole}", "RpcSetRole");
        }
        catch (Exception ex)
        {
            Logger.Error($"RpcSetRoleNormal failed: {ex.Message}", "RpcSetRoleNormal");
        }
    }

    private static readonly Dictionary<byte, int> killCooldownSeq = new();
    public static void SetKillCooldown(this PlayerControl player, float time = -1f, bool ForceProtect = false, PlayerControl target = null, bool delay = true, SendOption channel = SendOption.Reliable)
    {
        if (player == null) return;
        if (!ForceProtect && !player.CanUseKillButton()) return;

        if (IUsePhantomButton.IPPlayerKillCooldown.ContainsKey(player.PlayerId))
            IUsePhantomButton.IPPlayerKillCooldown[player.PlayerId] = 0;
        if (PlayerState.GetByPlayerId(player.PlayerId) is { } cooling) cooling.FirstKillCooldown = 0f;
        float newCooldown;
        if (time >= 0f)
        {
            newCooldown = time;
            if (!ForceProtect && PlayerState.GetByPlayerId(player.PlayerId) is PlayerState state) state.Is10secKillButton = false;
        }
        else
        {
            player.ResetKillCooldown();
            newCooldown = Main.AllPlayerKillCooldown[player.PlayerId];
        }

        Main.AllPlayerKillCooldown[player.PlayerId] = newCooldown * 2f;
        player.SyncSettings();
        var playerId = player.PlayerId;
        int seq = killCooldownSeq[playerId] = (killCooldownSeq.TryGetValue(playerId, out var last) ? last : 0) + 1;

        void Protect()
        {
            if (player == null) return;
            player.RpcProtectedMurderPlayer(target, channel);

            _ = new LateTask(() =>
            {
                if (player == null) return;
                if (killCooldownSeq.TryGetValue(playerId, out var now) && now != seq) return;
                player.ResetKillCooldown();
                player.SyncSettings();
            }, 1f, "SetKillCooldown_Reset");
        }
        if (delay)
        {
            if ((CheckMurderPatch.TimeSinceLastKill.TryGetValue(player.PlayerId, out var sinceKill) && sinceKill < 1f)
                || DoubleTrigger.RunningSingleActionFor == player.PlayerId)
                CheckMurderPatch.TimeSinceLastKill[player.PlayerId] = -0.2f;
            _ = new LateTask(Protect, 0.2f, "SetKillCooldown_ProtectedMurder");
        }
        else Protect();
    }
    public static void RpcFailedMurderPlayer(this PlayerControl killer, PlayerControl target)
    {
        if (killer.AmOwner && !TownOfHostL.Modules.Net.OfficialServer.IsActive)
        {
            killer.MurderPlayer(target, MurderResultFlags.FailedError);
            return;
        }
        killer.RpcMurderPlayer(target, false);
    }
    public static void RpcSpecificMurderPlayer(this PlayerControl killer, PlayerControl target = null)
    {
        if (target == null) target = killer;
        if (killer.AmOwner)
        {
            killer.MurderPlayer(target);
        }
        else
        {
            if (killer.LacksClient("MurderPlayer")) return;
            MessageWriter messageWriter = AmongUsClient.Instance.StartRpcImmediately(killer.NetId, (byte)RpcCalls.MurderPlayer, SendOption.Reliable, killer.GetClientId());
            messageWriter.WriteNetObject(target);
            messageWriter.Write((int)SucceededFlags);
            AmongUsClient.Instance.FinishRpcImmediately(messageWriter);
        }
    }
    public static void RpcSetScannerForAll(this PlayerControl player, bool on)
    {
        if (!AmongUsClient.Instance.AmHost || player == null) return;
        byte count = (byte)(player.scannerCount + 1);
        player.SetScanner(on, count);
        var writer = AmongUsClient.Instance.StartRpcImmediately(player.NetId, (byte)RpcCalls.SetScanner, SendOption.Reliable, -1);
        writer.Write(on);
        writer.Write(count);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }
    [Obsolete]
    public static void RpcSpecificProtectPlayer(this PlayerControl killer, PlayerControl target = null, int colorId = 0)
    {
        if (AmongUsClient.Instance.AmClient)
        {
            killer.ProtectPlayer(target, colorId);
        }
        if (killer.LacksClient("ProtectPlayer")) return;
        MessageWriter messageWriter = AmongUsClient.Instance.StartRpcImmediately(killer.NetId, (byte)RpcCalls.ProtectPlayer, SendOption.Reliable, killer.GetClientId());
        messageWriter.WriteNetObject(target);
        messageWriter.Write(colorId);
        AmongUsClient.Instance.FinishRpcImmediately(messageWriter);
        AbilityCooldownClock.Restart(killer);
    }
    /// 守護・キル失敗の RPC は本来その人が送る物で、Reliable で短い間に集中すると公式サーバーで切断される恐れがあるので、届かなくても困らない送り方にする
    public static SendOption IntroCooldownChannel => Modules.Net.OfficialServer.IsActive ? SendOption.None : SendOption.Reliable;

    public static void RpcResetAbilityCooldown(this PlayerControl target, bool sync = false, SendOption channel = SendOption.Reliable)
    {
        if (target == null || !AmongUsClient.Instance.AmHost)
        {
            return;
        }
        if (CustomWinnerHolder.WinnerTeam is not CustomWinner.Default) return;
        if (!sync && PlayerGameOptionsSender.HasPending(target.PlayerId)) sync = true;
        if (sync)
        {
            target.SyncSettings();
            bool inWindow = GameStates.InMeetingWindow;
            _ = new LateTask(() =>
            {
                if (!inWindow && GameStates.InMeetingWindow) return;
                ResetAbilityCooldownNow(target, channel);
            }, 0.2f, "RpcResetAbilityCooldown.Sync");
            return;
        }
        ResetAbilityCooldownNow(target, channel);
    }
    private static void ResetAbilityCooldownNow(PlayerControl target, SendOption channel)
    {
        if (target == null || !AmongUsClient.Instance.AmHost || !GameStates.IsInGame) return;
        if (CustomWinnerHolder.WinnerTeam is not CustomWinner.Default) return;
        Logger.Info($"アビリティクールダウンのリセット:{target.name}({target.PlayerId})", "RpcResetAbilityCooldown");
        if (PlayerControl.LocalPlayer == target)
        {
            PlayerControl.LocalPlayer.Data.Role.SetCooldown();
        }
        else
        {
            if (target.LacksClient("ResetAbilityCooldown")) return;
            if (Flashlight.IsHolding(target.PlayerId))
            {
                Logger.Info($"{target.name}: クールの数え直しを懐中電灯の点け直しの後へ回す", "RpcResetAbilityCooldown");
                Flashlight.RunAfterHold(target.PlayerId, () => ResetAbilityCooldownNow(target, channel));
                return;
            }
            MessageWriter writer = AmongUsClient.Instance.StartRpcImmediately(target.NetId, (byte)RpcCalls.ProtectPlayer, channel, target.GetClientId());
            writer.WriteNetObject(target);
            writer.Write(0);
            AmongUsClient.Instance.FinishRpcImmediately(writer);
            AbilityCooldownClock.Restart(target);
        }
    }
    public static void RpcSpecificShapeshift(this PlayerControl player, PlayerControl target, bool shouldAnimate)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (player.PlayerId == 0)
        {
            player.Shapeshift(target, shouldAnimate);
            return;
        }
        if (player.LacksClient("Shapeshift")) return;
        MessageWriter messageWriter = AmongUsClient.Instance.StartRpcImmediately(player.NetId, (byte)RpcCalls.Shapeshift, SendOption.Reliable, player.GetClientId());
        messageWriter.WriteNetObject(target);
        messageWriter.Write(shouldAnimate);
        AmongUsClient.Instance.FinishRpcImmediately(messageWriter);
    }
    public static void RpcSpecificRejectShapeshift(this PlayerControl player, PlayerControl target, bool shouldAnimate)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        foreach (var seer in Main.AllPlayerControls)
        {
            if (seer != player)
            {
                if (seer.LacksClient("RejectShapeshift")) continue;
                MessageWriter msg = AmongUsClient.Instance.StartRpcImmediately(player.NetId, (byte)RpcCalls.RejectShapeshift, SendOption.Reliable, seer.GetClientId());
                AmongUsClient.Instance.FinishRpcImmediately(msg);
            }
            else
            {
                player.RpcSpecificShapeshift(target, shouldAnimate);
            }
        }
    }
    public static void RpcDesyncUpdateSystem(this PlayerControl target, SystemTypes systemType, int amount)
    {
        if (target.LacksClient("UpdateSystem")) return;
        MessageWriter messageWriter = AmongUsClient.Instance.StartRpcImmediately(ShipStatus.Instance.NetId, (byte)RpcCalls.UpdateSystem, SendOption.Reliable, target.GetClientId());
        messageWriter.Write((byte)systemType);
        messageWriter.WriteNetObject(target);
        messageWriter.Write((byte)amount);
        AmongUsClient.Instance.FinishRpcImmediately(messageWriter);
    }

    public static void MarkDirtySettings(this PlayerControl player)
    {
        PlayerGameOptionsSender.SetDirty(player.PlayerId);
    }
    public static void SyncSettings(this PlayerControl player)
    {
        PlayerGameOptionsSender.SetDirty(player.PlayerId);
        GameOptionsSender.SendAllGameOptions();
    }
    public static TaskState GetPlayerTaskState(this PlayerControl player)
    {
        return PlayerState.GetByPlayerId(player.PlayerId).GetTaskState();
    }


    public static string GetAllRoleName(this PlayerControl player)
    {
        if (!player) return null;
        var text = Utils.GetRoleName(player.GetCustomRole());
        text += RoleText.GetSubRoleMarks(player.GetCustomSubRoles());
        return text.RemoveHtmlTags();
    }
    public static string GetNameWithRole(this PlayerControl player)
    {
        return $"{player?.Data?.PlayerName}" + (GameStates.IsInGame ? $"({player?.GetAllRoleName()})" : "");
    }
    public static string GetRoleColorCode(this PlayerControl player, bool temporaryRole = false)
    {
        var role = player.GetCustomRole();
        if (temporaryRole)
        {
            var standIn = PlayerTraits.StandInRole(player);
            if (standIn != CustomRoles.NotAssigned)
                return Utils.GetRoleColorCode(standIn);
        }

        (Color c, string t) = (Color.clear, "");
        player.GetRoleClass()?.ApplyShownMainRole(ref c, ref t);
        if (c != Color.clear) return TownOfHostL.Platform.HtmlColor.ToRgb(c);
        else return Utils.GetRoleColorCode(role);
    }
    public static Color GetRoleColor(this PlayerControl player, bool temporaryRole = false)
    {
        var role = player.GetCustomRole();
        if (temporaryRole)
        {
            var standIn = PlayerTraits.StandInRole(player);
            if (standIn != CustomRoles.NotAssigned)
                return Utils.GetRoleColor(standIn);
        }

        (Color c, string t) = (Color.clear, "");
        player.GetRoleClass()?.ApplyShownMainRole(ref c, ref t);
        if (c != Color.clear) return c;
        else return Utils.GetRoleColor(role);
    }
    public static void ResetPlayerCam(this PlayerControl pc, float delay = 0f)
    {
        if (pc == null || !AmongUsClient.Instance.AmHost || pc.AmOwner) return;

        var systemtypes = Utils.GetCriticalSabotageSystemType();

        _ = new LateTask(() =>
        {
            pc.RpcDesyncUpdateSystem(systemtypes, 128);
        }, 0f + delay, "Reactor Desync");

        _ = new LateTask(() =>
        {
            pc.RpcSpecificMurderPlayer();
        }, 0.2f + delay, "Murder To Reset Cam");

        _ = new LateTask(() =>
        {
            pc.RpcDesyncUpdateSystem(systemtypes, 16);
            if (GameMap.IsAirship)
                pc.RpcDesyncUpdateSystem(systemtypes, 17);
        }, 0.4f + delay, "Fix Desync Reactor");
    }
    public static void ReactorFlash(this PlayerControl pc, float delay = 0f)
    {
        if (pc == null) return;
        var systemtypes = Utils.GetCriticalSabotageSystemType();
        float FlashDuration = Options.KillFlashDuration.GetFloat();

        SendWithOptions(pc, systemtypes, 128);

        _ = new LateTask(() =>
        {
            if (GameMap.IsAirship) SendWithOptions(pc, systemtypes, 16, 17);
            else SendWithOptions(pc, systemtypes, 16);
        }, FlashDuration + delay, "Fix Desync Reactor");
    }
    private static void SendWithOptions(PlayerControl pc, SystemTypes system, params byte[] amounts)
    {
        if (pc == null) return;
        var sender = PlayerGameOptionsSender.Of(pc.PlayerId);
        if (sender != null) { sender.Carry(system, amounts); return; }
        foreach (var amount in amounts) pc.RpcDesyncUpdateSystem(system, amount);
    }

    public static string GetPlainName(this PlayerControl player)
    {
        if (!TownOfHostL.Core.NativeObject.IsAlive(player)) return null;
        if (GameStates.IsInGame)
            return Main.AllPlayerNames != null && Main.AllPlayerNames.TryGetValue(player.PlayerId, out var n) ? n : player.Data?.PlayerName;
        if (player.AmOwner) return Main.nickName != "" ? Main.nickName : DataManager.player.Customization.Name;
        return Modules.DevTag.Strip(Utils.StripHostHeader(player.Data?.PlayerName));
    }
    public static string GetRealName(this PlayerControl player, bool isMeeting = false)
    {
        try
        {
            if (!TownOfHostL.Core.NativeObject.IsAlive(player)) return null;
            string cachedName = (Main.AllPlayerNames != null && Main.AllPlayerNames.TryGetValue(player.PlayerId, out var n))
                ? n
                : player?.Data?.PlayerName;
            if (Options.GetNameChangeModes() == NameChange.Crew)
                return isMeeting ? cachedName : GetString("CustomRoleTypes.Crewmate");
            return cachedName;
        }
        catch (System.Exception e)
        {
            Logger.Warn($"GetRealNameで例外が発生しました: {e}", "GetRealName");
            try { return player?.name; } catch { return null; }
        }
    }
    public static bool CanUseKillButton(this PlayerControl pc)
    {
        if (!pc.IsAlive() || pc.Data.Role.Role == RoleTypes.GuardianAngel) return false;
        if (pc.GetCustomRole().IsCCLeaderRoles()) return true;
        if (HamoAddOns.NoKill(pc)) return false;

        var roleCanUse = (pc.RoleAs<IKiller>())?.CanUseKillButton();

        if (roleCanUse != true && (pc.Extra() as IKiller)?.CanUseKillButton() == true) return true;
        return roleCanUse ?? pc.Is(CustomRoleTypes.Impostor);
    }
    public static bool HasKillButtonOnScreen(this PlayerControl pc)
        => pc.CanUseKillButton()
           && pc.PetRole() is not { UsesPet: true, PetReplacesKillButton: true };
    public static bool CanUseImpostorVentButton(this PlayerControl pc)
    {
        if (!pc.IsAlive()) return false;
        if (pc.GetCustomRole().IsCCLeaderRoles()) return !CatchCat.Option.LeaderIgnoreVent.GetBool();

        var roleCanUse = (pc.RoleAs<IKiller>())?.CanUseImpostorVentButton();
        if (roleCanUse != true && ((pc.Extra() as IKiller)?.CanUseImpostorVentButton() == true || RoleMoves.ToImpostor(pc.GetCustomRole()))) roleCanUse = true;
        roleCanUse = Tuning.Vent(pc) ?? roleCanUse;
        if (roleCanUse == true && (TownOfHostL.Roles.AddOns.Common.Minimum.BlocksVent(pc) || HamoAddOns.NoVent(pc))) return false;
        return roleCanUse ?? HamoAddOns.ForgetfulImpostor(pc);
    }
    public static bool CanUseSabotageButton(this PlayerControl pc)
    {
        if (TownOfHostL.Roles.Ghost.DemonicSupporter.CanSabotage(pc)) return true;
        var roleCanUse = (pc.RoleAs<IKiller>())?.CanUseSabotageButton();
        if (roleCanUse != true && ((pc.Extra() as IKiller)?.CanUseSabotageButton() == true || RoleMoves.ToImpostor(pc.GetCustomRole()))) roleCanUse = true;
        if (RoleMoves.ToCrew(pc.GetCustomRole())) return false;
        if (roleCanUse == true && (TownOfHostL.Roles.AddOns.Common.Minimum.BlocksSabotage(pc) || HamoAddOns.NoSabotage(pc))) return false;

        return roleCanUse ?? HamoAddOns.ForgetfulImpostor(pc);
    }
    public static void ResetKillCooldown(this PlayerControl player)
    {
        Main.AllPlayerKillCooldown[player.PlayerId] = (player.RoleAs<IKiller>())?.CalculateKillCooldown() ?? Options.DefaultKillCooldown;
        if (ModeCatalog.IsCatchCat && player.GetCustomRole().IsCCLeaderRoles())
            Main.AllPlayerKillCooldown[player.PlayerId] = CatchCat.LeaderPlayer.CalculateKillCooldown(player);
        if (player.PlayerId == LastImpostor.currentId)
            LastImpostor.SetKillCooldown(player);
        if (TownOfHostL.Roles.Impostor.EvilCommander.TryGetKillCooldownOverride(player.PlayerId, out var overridden))
            Main.AllPlayerKillCooldown[player.PlayerId] = overridden;
        TownOfHostL.Roles.Madmate.MadDevote.AdjustKillCooldown(player);
        TownOfHostL.Roles.Madmate.MadBanana.AdjustKillCooldown(player);
        TownOfHostL.Roles.Madmate.MadContractor.AdjustKillCooldown(player);
        TownOfHostL.Roles.Impostor.Sacrificer.AdjustKillCooldown(player);
        HamoAddOns.AdjustKillCooldown(player);
        Tuning.AdjustKillCooldown(player);
        TownOfHostL.Roles.AddOns.Common.Minimum.OverrideKillCooldown(player);
        SuddenDeath.OverrideKillCooldown(player);
    }
    public static bool CanMakeMadmate(this PlayerControl player)
    {
        if (
            Options.CanMakeMadmateCount.GetInt() <= Main.SKMadmateNowCount ||
            player == null ||
            player.Data.Role.Role != RoleTypes.Shapeshifter)
        {
            return false;
        }

        var isSidekickableCustomRole = player.RoleAs<ISidekickable>() is ISidekickable sidekickable && sidekickable.CanMakeSidekick();

        return isSidekickableCustomRole ||
            player.GetCustomRole().CanMakeMadmate();
    }
    public static void RpcExileV2(this PlayerControl player)
    {
        player.Exiled();
        MessageWriter writer = AmongUsClient.Instance.StartRpcImmediately(player.NetId, (byte)RpcCalls.Exiled, SendOption.Reliable, -1);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }

    public static void MurderPlayer(this PlayerControl killer, PlayerControl target)
    {
        killer.MurderPlayer(target, SucceededFlags);
    }
    public const MurderResultFlags SucceededFlags = MurderResultFlags.Succeeded | MurderResultFlags.DecisionByHost;
    public static void RpcProtectedMurderPlayer(this PlayerControl killer, PlayerControl target = null, SendOption channel = SendOption.Reliable)
    {
        if (!killer.IsAlive()) return;

        if (target == null) target = killer;
        if (killer.AmOwner)
        {
            killer.MurderPlayer(target, MurderResultFlags.FailedProtected);
        }
        if (killer.PlayerId != 0)
        {
            if (killer.LacksClient("MurderPlayer(FailedProtected)")) return;
            var writer = AmongUsClient.Instance.StartRpcImmediately(killer.NetId, (byte)RpcCalls.MurderPlayer, channel, killer.GetClientId());
            writer.WriteNetObject(target);
            writer.Write((int)MurderResultFlags.FailedProtected);
            AmongUsClient.Instance.FinishRpcImmediately(writer);
        }
    }
    private static int noCheckMeetingExileWaits;
    private static float noCheckMeetingWaitUntil;
    private static int noCheckMeetingSettleWaits;
    private static int noCheckMeetingWindowWaits;
    public static bool NoCheckMeetingWaiting => Time.realtimeSinceStartup < noCheckMeetingWaitUntil;
    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void InitNoCheckStartMeeting()
    {
        noCheckMeetingWaitUntil = 0f;
        noCheckMeetingExileWaits = 0;
        noCheckMeetingSettleWaits = 0;
        noCheckMeetingWindowWaits = 0;
    }
    public static bool NoCheckStartMeeting(this PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (!TownOfHostL.Core.Modes.PatchBundleSet.StandardLive)
        {
            if (TownOfHostL.Core.Modes.VanillaHnsMeeting.Request(reporter) is not { } why) return true;
            Modules.HostNote.Post(why);
            return false;
        }
        if (AmongUsClient.Instance.AmHost && Time.realtimeSinceStartup < noCheckMeetingWaitUntil) return false;
        return NoCheckStartMeetingCore(reporter, target);
    }
    private static bool NoCheckStartMeetingCore(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        noCheckMeetingWaitUntil = 0f;
        if (AmongUsClient.Instance.AmHost)
        {
            // 会議中・会議を開くと決めた後・試合の外や終わり際は開かない
            // (通すと会議中の旗と全員の暗転を立てたまま、会議が来ずに残る)
            if (reporter == null || !TownOfHostL.Core.Modes.PatchBundleSet.StandardLive || GameStates.IsMeeting || MeetingStates.MeetingCalled || !GameStates.IsInGame
                || AmongUsClient.Instance.IsGameOver || GameEndChecker.EndingStarted)
                return false;
            // 追放の画面の途中に会議を始めると暗転のまま進めなくなるので、終わるまで待つ
            if (ExileController.Instance != null)
            {
                if (noCheckMeetingExileWaits++ >= 40) { noCheckMeetingExileWaits = 0; Logger.Warn("追放の画面が終わらないので、会議を開くのをやめました", "NoCheckStartMeeting"); return false; }
                noCheckMeetingWaitUntil = Time.realtimeSinceStartup + 1f;
                _ = new LateTask(() => NoCheckStartMeetingCore(reporter, target), 0.5f, "NoCheckStartMeeting.WaitExile");
                return true;
            }
            noCheckMeetingExileWaits = 0;
            bool hold = false;
            if (SeekerBody.Active) { SeekerBody.ReleaseAllForMeeting(); hold = true; }
            if (TempGhost.ReturnAllForMeeting()) hold = true;
            if (Revive.IsSettling && noCheckMeetingSettleWaits < 8) hold = true;
            // 会議明けの暗転対策の戻しが終わるまでも待つ (通報の経路は Revive が預かる。この間に開くと、戻しの予約が次の会議の中で走る)
            if (Revive.InAfterMeetingWindow && noCheckMeetingWindowWaits++ < 90)
            {
                noCheckMeetingWaitUntil = Time.realtimeSinceStartup + 1f;
                _ = new LateTask(() => NoCheckStartMeetingCore(reporter, target), 0.25f, "");
                return true;
            }
            // 暗転対策で客の画面に足した見えない人数は、会議の前に消す。客の追放の演出の締めより前に消すと暗転する
            if (Modules.Net.ScreenRescue.InCutscene && noCheckMeetingSettleWaits < 8) hold = true;
            else if (Modules.Net.HeadcountFiller.FlushForMeeting()) hold = true;
            if (hold)
            {
                noCheckMeetingSettleWaits++;
                noCheckMeetingWaitUntil = Time.realtimeSinceStartup + Revive.SettleTime + 1f;
                _ = new LateTask(() => NoCheckStartMeetingCore(reporter, target), Revive.SettleTime + 0.1f, "SeekerBody hold meeting");
                return true;
            }
            noCheckMeetingSettleWaits = 0;
            noCheckMeetingWindowWaits = 0;
            ReportDeadBodyPatch.reporter = reporter.Data;
            ReportDeadBodyPatch.ReportTarget = target;
            ReportDeadBodyPatch.SpecialMeeting = reporter.Data?.PlayerId == target?.PlayerId;
            // 通報の処理を通らないので、会議を開くと決めた後の後始末 (役職の通報の処理・暗転・変身の解除・会議用の名前など) をここでする
            // 後始末の例外で、会議中の旗と全員の暗転を立てたまま会議を開かずに止めない
            try { ReportDeadBodyPatch.PrepareMeeting(reporter, target); }
            catch (Exception ex) { Logger.Exception(ex, "NoCheckStartMeeting"); }
        }
        MeetingRoomManager.Instance.AssignSelf(reporter, target);
        DestroyableSingleton<HudManager>.Instance.OpenMeetingRoom(reporter);
        reporter.RpcStartMeeting(target);
        return true;
    }
    public static bool IsModClient(this PlayerControl player) => Main.playerVersion.ContainsKey(player.PlayerId);
    public static List<PlayerControl> GetPlayersInAbilityRangeSorted(this PlayerControl player, bool ignoreColliders = false) => GetPlayersInAbilityRangeSorted(player, pc => true, ignoreColliders);
    public static List<PlayerControl> GetPlayersInAbilityRangeSorted(this PlayerControl player, Predicate<PlayerControl> predicate, bool ignoreColliders = false)
    {
        var rangePlayersIL = RoleBehaviour.GetTempPlayerList();
        List<PlayerControl> rangePlayers = new();

        if (player?.Data?.Role == null)
            return rangePlayers;
        if (GameManagerWindow.InWindow)
            return rangePlayers;

        player.Data.Role.GetPlayersInAbilityRangeSorted(rangePlayersIL, ignoreColliders);
        foreach (var pc in rangePlayersIL)
        {
            if (predicate(pc)) rangePlayers.Add(pc);
        }
        return rangePlayers;
    }
    public static bool IsNeutralKiller(this PlayerControl player)
        => (player.GetRoleClass() as Roles.Core.PortedRole)?.KillsAsNeutral ?? player.GetCustomRole().IsNeutralKiller();
    public static bool IsCrewKiller(this PlayerControl player)
        => player.GetCustomRole().IsCrewKiller();
    public static bool IsCountedNeutralKiller(this PlayerControl player)
        => player.GetCustomRole().IsCountedNeutralKiller();
    public static bool IsCountedCrewKiller(this PlayerControl player)
        => player.GetCustomRole().IsCountedCrewKiller();
    public static bool KnowDeathReason(this PlayerControl seer, PlayerControl seen)
    {
        if (seen.IsAlive())
        {
            return false;
        }
        if (GmOptions.IsGM(seer)) return GmOptions.Get(GmOptions.CanSeeDeathReason);
        if (!seer.IsAlive() && Options.GhostCanSeeDeathReason.GetBool())
        {
            return true;
        }

        if (PlayerTraits.SeesDeathReason(seer) || TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.Medicalrecord.Has(seen)) return true;
        return seer.RoleAs<IDeathReasonSeeable>() is IDeathReasonSeeable deathReasonSeeable && deathReasonSeeable.CheckSeeDeathReason(seen);
    }
    public static string GetRoleInfo(this PlayerControl player, bool InfoLong = false)
    {
        var believed = player.GetRoleClass()?.DisplayedRole;
        var role = (believed ?? player.GetCustomRole()).VanillaRoleConversion();
        var text = role.Key();

        if (role.IsVanilla())
        {
            if (!InfoLong) return GetString($"{text}Blurb");
            if (Translator.HasString($"{text}InfoLong")) return GetString($"{text}InfoLong");
            return "\n" + GetString(role is CustomRoles.Crewmate or CustomRoles.Impostor ? $"{text}Blurb" : $"{text}BlurbLong");
        }

        if (believed == null) text = player.GetRoleClass()?.GetRoleKey(InfoLong) ?? text;
        var info = GetString($"{text}{(InfoLong ? "InfoLong" : "Info")}");
        return InfoLong && SaruWarningOption.ShouldWarn(role) ? $"{info}\n<color=#ff3333>{GetString("SaruWarningText")}</color>" : info;
    }
    public static void SetRoleEx(this PlayerControl player, RoleTypes role)
    {
        bool ghostRole = RoleManager.IsGhostRole(role);
        if (!player.Data || GameManager.Instance == null || !GameManager.Instance) return;
        RoleView.Record(PlayerControl.LocalPlayer, player, role);

        DestroyableSingleton<RoleManager>.Instance.SetRole(player, role);
        player.Data.Role.SpawnTaskHeader(player);
        if (!ghostRole) player.MyPhysics.SetBodyType(player.BodyType);

        if (!player.AmOwner) return;

        if (ghostRole)
        {
            DestroyableSingleton<HudManager>.Instance.ReportButton.gameObject.SetActive(false);
        }
        else
        {
            if (player.Data.Role.IsImpostor)
            {
                DataManager.Player.Stats.IncrementStat(StatID.GamesAsImpostor);
                DataManager.Player.Stats.ResetStat(StatID.CrewmateStreak);
            }
            else
            {
                DataManager.Player.Stats.IncrementStat(StatID.GamesAsCrewmate);
                DataManager.Player.Stats.IncrementStat(StatID.CrewmateStreak);
            }
            DestroyableSingleton<HudManager>.Instance.MapButton.gameObject.SetActive(true);
            DestroyableSingleton<HudManager>.Instance.ReportButton.gameObject.SetActive(true);
            DestroyableSingleton<HudManager>.Instance.UseButton.gameObject.SetActive(true);
        }
    }
    public static void SetRealKiller(this PlayerControl target, PlayerControl killer, bool NotOverRide = false)
    {
        if (target == null)
        {
            Logger.Info("target=null", "SetRealKiller");
            return;
        }
        var State = PlayerState.GetByPlayerId(target.PlayerId);
        if (State == null) return;
        if (State.RealKiller.Item1 != DateTime.MinValue && NotOverRide) return;
        byte killerId = killer == null ? byte.MaxValue : killer.PlayerId;
        if (AmongUsClient.Instance.AmHost && target.IsAlive()) State.KillRoom = target.GetShipRoomName();
        RPC.SetRealKiller(target.PlayerId, killerId);
    }
    public static PlayerControl GetRealKiller(this PlayerControl target)
    {
        var killerId = PlayerState.GetByPlayerId(target.PlayerId).GetRealKiller();
        return killerId == byte.MaxValue ? null : Utils.GetPlayerById(killerId);
    }
    public static PlainShipRoom GetPlainShipRoom(this PlayerControl pc)
    {
        if (!pc.IsAlive()) return null;
        var Rooms = ShipStatus.Instance.AllRooms;
        if (Rooms == null) return null;
        foreach (var room in Rooms)
        {
            if (!room.roomArea) continue;
            if (pc.Collider.IsTouching(room.roomArea))
                return room;
        }
        return null;
    }
    public static bool RpcSnapTo(this PlayerControl pc, Vector2 position, bool force = false)
    {
        if (!force && !Modules.Net.SnapToBudget.CanSend()) return false;
        SendSnapTo(pc.NetTransform, position);
        return true;
    }
    public static bool SnapToTeleport(this PlayerControl pc, Vector2 position, bool force = false)
        => pc.RpcSnapTo(position, force);

    private const ushort SnapToSidStep = 32;
    public static void SendSnapTo(CustomNetworkTransform netTransform, Vector2 position)
    {
        ushort sid = (ushort)(netTransform.lastSequenceId + SnapToSidStep);
        netTransform.SnapTo(position, sid);
        MessageWriter writer = AmongUsClient.Instance.StartRpcImmediately(netTransform.NetId, (byte)RpcCalls.SnapTo, SendOption.Reliable);
        NetHelpers.WriteVector2(position, writer);
        writer.Write(sid);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }
    public static bool IsProtected(this PlayerControl self) => self.protectedByGuardianId > -1;

    public static bool Is(this PlayerControl target, CustomRoles role) =>
        role.IsAttribute() ? target.GetCustomSubRoles().Contains(role) : target.GetCustomRole() == role;
    public static bool Is(this PlayerControl target, CustomRoleTypes type) { return target.GetCustomRole().GetCustomRoleTypes() == type; }
    public static bool Is(this PlayerControl target, RoleTypes type) { return target.GetCustomRole().GetRoleTypes() == type; }
    public static bool Is(this PlayerControl target, CountTypes type) { return target.GetCountTypes() == type; }
    public static bool IsAlive(this PlayerControl target)
    {
        if (GameStates.IsLobbyRoom)
        {
            return true;
        }
        if (!TownOfHostL.Core.NativeObject.IsAlive(target))
        {
            return false;
        }
        if (PlayerState.GetByPlayerId(target.PlayerId) is not PlayerState state)
        {
            return true;
        }
        return !state.IsDead;
    }
    public static void RpcExileV3(this PlayerControl player, CustomDeathReason reason, bool keepExisting = false)
    {
        if (player == null) return;
        if (GameEndChecker.BlocksRoleSend)
        {
            // 結果の記録だけ残す。手元の Data も死なせる (暗転対策で伏せた追放者は戻しで生きたまま残してあり、
            // ここで死なせないと結果へ送る生死が生きたままになる)。送るのは結果の送信に任せる
            PlayerState.GetByPlayerId(player.PlayerId)?.SetDead(reason, keepExisting);
            if (player.Data != null) player.Data.IsDead = true;
            return;
        }
        // ホストの追放の締めから暗転対策の戻しまでの新しい死は、戻しの後まで待たせる
        // (本編の客がまだ追放の締めの頭数の判定をしていないことがあり、先に死が届くと暗転しうる。キルの送り口と同じ)
        if (AntiBlackout.InRevertWindow && player.Data != null && !player.Data.IsDead)
        {
            Logger.Info($"{player.GetNameWithRole().RemoveHtmlTags()}: 暗転対策の戻しの前なので、死を戻しの後まで待たせます ({reason.Key()})", "RpcExileV3");
            AntiBlackout.RunAfterRevert(() =>
            {
                if (player == null || player.Data == null || player.Data.Disconnected || player.Data.IsDead) return;
                player.RpcExileV3(reason, keepExisting);
            });
            return;
        }
        if (!TownOfHostL.Core.Modes.PatchBundleSet.StandardLive)
        {
            PlayerState.GetByPlayerId(player.PlayerId)?.SetDead(reason, keepExisting);
            player.RpcExileV2();
            return;
        }
        PlayerControlSetRolePatch.SendGhostRoleNow = true;
        try { player.Exiled(); }
        finally { PlayerControlSetRolePatch.SendGhostRoleNow = false; }
        PlayerState.GetByPlayerId(player.PlayerId)?.SetDead(reason, keepExisting);
        player.Data.IsDead = true;
        GameDataSerializePatch.SerializeMessageCount++;
        try
        {
            RpcSyncAllNetworkedPlayer();
        }
        finally
        {
            GameDataSerializePatch.SerializeMessageCount--;
        }
    }
    // 参考元: SuperNewRoles / TOH-K
    public static void RpcSyncAllNetworkedPlayer(int targetClientId = -1, SendOption sendOption = SendOption.Reliable)
    {
        if (AntiBlackout.IsCached) return;

        if (targetClientId >= 0 && targetClientId == PlayerControl.LocalPlayer.GetClientId()) return;
        MessageWriter writer = MessageWriter.Get(sendOption);
        if (targetClientId < 0)
        {
            writer.StartMessage(5);
            writer.Write(AmongUsClient.Instance.GameId);
        }
        else
        {
            writer.StartMessage(6);
            writer.Write(AmongUsClient.Instance.GameId);
            writer.WritePacked(targetClientId);
        }

        foreach (var player in GameData.Instance.AllPlayers)
        {

            if (writer.Length > 400)
            {
                writer.EndMessage();
                AmongUsClient.Instance.SendOrDisconnect(writer);
                writer.Recycle();

                writer = MessageWriter.Get(sendOption);
                if (targetClientId < 0)
                {
                    writer.StartMessage(5);
                    writer.Write(AmongUsClient.Instance.GameId);
                }
                else
                {
                    writer.StartMessage(6);
                    writer.Write(AmongUsClient.Instance.GameId);
                    writer.WritePacked(targetClientId);
                }
            }

            writer.StartMessage(1);
            writer.WritePacked(player.NetId);
            player.Serialize(writer, false);
            writer.EndMessage();
        }

        writer.EndMessage();
        AmongUsClient.Instance.SendOrDisconnect(writer);
        writer.Recycle();
    }
}

[HarmonyLib.HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSetName))]
[PatchBundle(PatchBundles.Host)]
static class RpcSetNameMirrorPatch
{
    public static void Postfix(PlayerControl __instance, string name)
    {
        if (!AmongUsClient.Instance.AmHost || Main.LastNotifyNames == null || __instance == null) return;
        foreach (var seer in Main.AllPlayerControls)
            Main.LastNotifyNames[(__instance.PlayerId, seer.PlayerId)] = name;
    }
}

static class NameRpcBatcher
{
    private const int MaxLength = 1000;
    private const int Overhead = 24;
    private const int OfficialNameBytes = 900;
    private static readonly Dictionary<int, CustomRpcSender> senders = new();

    public static void Enqueue(int clientId, uint netId, uint dataNetId, string name, bool dontShowOnModdedClient)
    {
        name = Modules.Net.NameWire.Pack(name);
        var bytes = System.Text.Encoding.UTF8.GetByteCount(name);
        if (bytes > OfficialNameBytes && Modules.Net.OfficialServer.IsActive)
        {
            Logger.Warn($"名前が長いので切り詰め: {bytes}バイト", "NameRpcBatcher");
            name = TrimToBytes(name, OfficialNameBytes);
            bytes = System.Text.Encoding.UTF8.GetByteCount(name);
        }
        var size = bytes + Overhead;
        if (senders.TryGetValue(clientId, out var current) && current.stream.Length + size > MaxLength)
        {
            senders.Remove(clientId);
            current.SendMessage();
        }
        if (!senders.TryGetValue(clientId, out var sender))
        {
            sender = CustomRpcSender.Create("NameRpcBatcher", SendOption.Reliable);
            sender.StartMessage(clientId);
            senders[clientId] = sender;
        }
        sender.StartRpc(netId, RpcCalls.SetName)
            .Write(dataNetId)
            .Write(name)
            .Write(dontShowOnModdedClient)
            .EndRpc();
    }

    private static string TrimToBytes(string text, int maxBytes)
    {
        int bytes = 0;
        int end = 0;
        while (end < text.Length)
        {
            int len = char.IsSurrogatePair(text, end) ? 2 : 1;
            int charBytes = System.Text.Encoding.UTF8.GetByteCount(text.AsSpan(end, len));
            if (bytes + charBytes > maxBytes) break;
            bytes += charBytes;
            end += len;
        }
        var trimmed = text[..end];
        int open = trimmed.LastIndexOf('<');
        if (open >= 0 && trimmed.IndexOf('>', open) < 0) trimmed = trimmed[..open];
        return trimmed;
    }

    public static void Discard()
    {
        foreach (var sender in senders.Values) sender.Release();
        senders.Clear();
    }

    public static void Flush()
    {
        if (senders.Count == 0) return;
        var pending = senders.Values.ToList();
        senders.Clear();
        foreach (var sender in pending)
        {
            try { sender.SendMessage(); }
            catch (Exception ex) { Logger.Exception(ex, "NameRpcBatcher.Flush"); }
        }
    }
}
