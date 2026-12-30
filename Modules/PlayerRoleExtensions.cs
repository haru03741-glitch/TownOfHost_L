using TownOfHostL.Modules;
using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using InnerNet;
using UnityEngine;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL;

public partial class PlayerState
{
    public bool HasSpawned { get; set; } = false;
    public float NumberOfRemainingButtons = Main.NormalOptions?.NumEmergencyMeetings ?? 1;
    public bool Is10secKillButton = true;
    public float FirstKillCooldown;
}

public static partial class StringHelper
{
    public static string Color(this string str, UnityEngine.Color color) => Utils.ColorString(color, str);
    public static Color32 CodeColor(string code)
    {
        if (!code.StartsWith("#")) code = "#" + code;
        return TownOfHostL.Platform.HtmlColor.TryParse(code, out var c) ? c : UnityEngine.Color.white;
    }
    public static string RemoveSizeTags(this string str) => SizeTagRegex.Replace(str, "");
    static readonly System.Text.RegularExpressions.Regex SizeTagRegex = new("</?size[^>]*>", System.Text.RegularExpressions.RegexOptions.Compiled);
}

public static partial class Utils
{
    public const string AdditionalWinnerMark = "<#dddd00>★</color>";
    public const string AdditionalAliveWinnerMark = "<#349121>★</color>";
    public static void SendMessage(string text, byte sendTo = byte.MaxValue, string title = "")
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (text.RemoveHtmlTags() == "") return;
        if (title == "NonTitle") title = "";
        SendMessageAutoSplit(text, title != "", title, sendTo);
    }
    public static string GetRoleColorAndName(CustomRoles role) => role < 0 ? "" : ColorString(GetRoleColor(role), GetString($"{role.Key()}"));
    public static void AddGameLog(string type, string text) => Modules.GameLog.Add(type, text);
    public static float ViperDissolveTime
    {
        get
        {
            try { return Main.NormalOptions.GetFloat(FloatOptionNames.ViperDissolveTime); }
            catch { return 15f; }
        }
    }
    public static void AllPlayerKillFlash()
    {
        foreach (var pc in Main.AllPlayerControls) pc.KillFlash();
    }
}

public static class PlayerRoleExtensions
{
    public static bool BodyCanMove(this PlayerControl pc)
        => pc && pc.moveable && !pc.inVent && !pc.walkingToVent && !pc.onLadder && !pc.inMovingPlat
        && !GameStates.InMeetingUntilWrapUp && !(HudManager.InstanceExists && HudManager.Instance.IsIntroDisplayed);

    public static string ColoredName(this PlayerControl player)
    {
        if (player == null) return "";
        var name = player.GetPlainName();
        return Utils.ColorString(Main.PlayerColors.TryGetValue(player.PlayerId, out var c) ? (Color)c : Color.white, $"{name}");
    }
    public static string ColoredName(this byte playerId) => Utils.GetPlayerById(playerId)?.ColoredName() ?? "";
    public static string PlainName(this NetworkedPlayerInfo player)
        => GameStates.IsInGame && Main.AllPlayerNames != null && Main.AllPlayerNames.TryGetValue(player.PlayerId, out var name) ? name : player.PlayerName;
    public static string ColoredName(this NetworkedPlayerInfo player)
    {
        if (player == null) return "";
        return Utils.ColorString(Main.PlayerColors.TryGetValue(player.PlayerId, out var c) ? (Color)c : Color.white, player.PlainName());
    }

    public static void RpcChangeRole(this PlayerControl player, CustomRoles role, bool setRole = true)
    {
        if (player == null) return;
        if (player.GetCustomRole() == role) return;
        var isMain = !role.IsAttribute() && role > CustomRoles.NotAssigned;
        var oldClass = player.GetRoleClass();
        player.RpcSetCustomRole(role);
        if (!isMain) return;
        Logger.Info($"{player.GetNameWithRole().RemoveHtmlTags()} => {role.Key()}", "RpcChangeRole");
        if (!AmongUsClient.Instance.AmHost) return;
        if (oldClass != null && oldClass == player.GetRoleClass()) return;

        PlayerSpeed.Remove(player.PlayerId, RoleCopies.SpeedKey);
        NameColorManager.RemoveAll(player.PlayerId);
        if (setRole)
        {
            ApplyVanillaRoleWhenInTask(player, role);
        }
        player.ResetKillCooldown();
        player.SetKillCooldown(ForceProtect: true);
        player.RpcResetAbilityCooldown();
        (player.RoleAs<IUsePhantomButton>())?.Init(player);
        Utils.MarkEveryoneDirtySettings();
        Utils.NotifyRoles(ForceLoop: true);
    }

    static void ApplyVanillaRoleWhenInTask(PlayerControl player, CustomRoles role, bool waited = false)
    {
        if (player == null || !GameStates.IsInGame || player.GetCustomRole() != role) return;
        // 暗転対策の身代わりを戻すまでは送らない (客の追放の演出の締めより前に生存キル役の数を変えると暗転しうる)
        if (GameStates.IsInTask && !GameStates.InMeetingWindow) 
        {
            ApplyVanillaRole(player, role);
            if (waited && player.IsAlive() && Modules.RoleView.IsKillerRole(Modules.RoleView.SelfRole(player)))
            {
                player.ResetKillCooldown();
                player.SetKillCooldown(ForceProtect: true);
            }
            return;
        }
        _ = new LateTask(() => ApplyVanillaRoleWhenInTask(player, role, true), 1f, "");
    }

    static void ApplyVanillaRole(PlayerControl player, CustomRoles role)
    {
        if (player == null || !player.IsAlive()) return;
        Modules.RoleView.ApplyBasisChange(player);
    }

    public static CustomRoles GetTellResults(this PlayerControl target, PlayerControl pc)
    {
        var role = CustomRoles.NotAssigned;
        if (target.GetRoleClass() is RoleBase roleclass) role = roleclass.TellResults(pc);
        if (role is CustomRoles.NotAssigned) role = target.GetCustomRole();
        return role;
    }

    public static PlainShipRoom GetPlainShipRoom(this PlayerControl pc, bool IsDead)
    {
        if (ShipStatus.Instance == null) return null;
        var Rooms = ShipStatus.Instance.AllRooms;
        if (Rooms == null) return null;
        if (!pc.IsAlive()) return IsDead ? GetPlainShipRoom((Vector2)pc.transform.position) : null;
        foreach (var room in Rooms)
        {
            if (!room.roomArea) continue;
            if (pc.Collider.IsTouching(room.roomArea)) return room;
        }
        return null;
    }
    public static PlainShipRoom GetPlainShipRoom(this Vector2 pos)
    {
        if (ShipStatus.Instance == null) return null;
        var Rooms = ShipStatus.Instance.AllRooms;
        if (Rooms == null) return null;
        PlainShipRoom room = null;
        foreach (var psr in Rooms)
        {
            if (psr.roomArea == null) continue;
            if (psr.roomArea.OverlapPoint(pos)) room = psr;
        }
        return room;
    }
    public static string GetShipRoomName(this Vector2 pos, PlainShipRoom deforoom = null)
    {
        var Room = deforoom ??= pos.GetPlainShipRoom();
        var RoomName = Room == null ? "" : GetString($"{Room.RoomId}");
        if (Room == null || Room.RoomId is SystemTypes.Hallway)
        {
            var Distance = new Dictionary<byte, float>();
            var AllRooms = ShipStatus.Instance?.AllRooms;
            if (AllRooms != null)
                foreach (var room in AllRooms)
                {
                    if (room.RoomId == SystemTypes.Hallway) continue;
                    Distance[(byte)room.RoomId] = Vector2.Distance(pos, room.transform.position);
                }
            if (Distance.Count == 0) return RoomName;
            var nearest = Distance.OrderBy(x => x.Value).First().Key;
            var Nearestroom = GetString($"{(SystemTypes)nearest}");
            RoomName = Room == null ? string.Format(GetString("Nearroom"), Nearestroom) : Nearestroom + RoomName;
        }
        return RoomName;
    }
    public static string GetShipRoomName(this PlayerControl pc)
    {
        if (ShipStatus.Instance == null || pc == null) return "";
        var Room = pc.GetPlainShipRoom(true);
        return GetShipRoomName((Vector2)pc.transform.position, Room);
    }

    public static bool IsTeammate(this PlayerControl player, PlayerControl target)
    {
        if (SuddenDeath.Active) return player.PlayerId == target.PlayerId || SuddenDeath.SameTeam(player.PlayerId, target.PlayerId);
        var plrole = player.GetCustomRole();
        var tgrole = target.GetCustomRole();
        if (plrole.IsImpostor() || plrole.JoinsImpostorTeam())
            return tgrole.IsImpostor() || tgrole.JoinsImpostorTeam();
        if (player.Is(CountTypes.Jackal)) return target.Is(CountTypes.Jackal);
        return false;
    }
    public static bool IsWinner(this PlayerControl player, CustomWinner? team = null)
    {
        if (CustomWinnerHolder.WinnerIds.Contains(player.PlayerId) && !CustomWinnerHolder.CantWinPlayerIds.Contains(player.PlayerId))
            return !team.HasValue || CustomWinnerHolder.winners.Contains(team.Value) || CustomWinnerHolder.AdditionalWinnerRoles.Contains((CustomRoles)team.Value);
        return false;
    }

    public static PlayerControl TryGetKilltarget(this PlayerControl pc, bool IsOneclick = false, bool includeTeam = false)
    {
        if (!GameManager.Instance) return null;
        if (!OverrideKilldistance.TryGet(pc.GetCustomRole(), out int distanceIndex)) distanceIndex = GameManager.Instance.LogicOptions.currentGameOptions.GetInt(Int32OptionNames.KillDistance);
        float killdis = NormalGameOptionsV12.KillDistances[Mathf.Clamp(distanceIndex, 0, 2)];
        if (pc.Data.IsDead || pc.inVent) return null;
        var roletype = pc.GetCustomRole().GetCustomRoleTypes();
        Vector2 psi = pc.GetTruePosition();
        var ta = pc;
        foreach (var playerInfo in GameData.Instance.AllPlayers)
        {
            if (playerInfo.Disconnected || playerInfo.PlayerId == pc.PlayerId || playerInfo.IsDead) continue;
            var tage = playerInfo.Object;
            if (tage == null || tage.inVent || tage.walkingToVent || tage.onLadder || tage.inMovingPlat || TownOfHostL.Modules.TempGhost.IsGhost(tage) || !tage.IsAlive()) continue;
            if (IsOneclick && !includeTeam && tage.GetCustomRole().GetCustomRoleTypes() == roletype && roletype is CustomRoleTypes.Impostor) continue;
            var vector = tage.GetTruePosition() - psi;
            float dis = vector.magnitude;
            if (IsOneclick) dis = Mathf.Clamp(dis - 2f, 0.01f, 99);
            if (dis > killdis || PhysicsHelpers.AnyNonTriggersBetween(psi, vector.normalized, dis, Constants.ShipAndObjectsMask)) continue;
            killdis = dis;
            ta = tage;
        }
        return ta == pc ? null : ta;
    }
    public static PlayerControl GetKillTarget(this PlayerControl player, bool IsOneclick, bool includeTeam = false)
    {
        if (includeTeam) return player.TryGetKilltarget(IsOneclick, true);
        var playerrole = player.GetCustomRole();
        if (IsOneclick && !player.AmOwner) return player.TryGetKilltarget(true);
        if (player.AmOwner && GameStates.IsInTask && !GameStates.Intro && !(playerrole.IsImpostor() || playerrole.JoinsImpostorTeam())
            && (playerrole.GetRoleInfo()?.IsDesyncImpostor ?? false) && !player.Data.IsDead)
            return player.TryGetKilltarget();
        var players = player.GetPlayersInAbilityRangeSorted(false);
        return players.Count <= 0 ? null : players[0];
    }

    public static void RpcMeetingKill(this PlayerControl killer, PlayerControl target = null)
    {
        if (!GameStates.InGame) return;
        if (target == null) target = killer;
        if (target.AmOwner) return;
        if (target.LacksClient("MeetingKill")) return;
        var messageWriter = AmongUsClient.Instance.StartRpcImmediately(killer.NetId, (byte)RpcCalls.MurderPlayer, SendOption.Reliable, target.GetClientId());
        messageWriter.WriteNetObject(target);
        messageWriter.Write((int)MurderResultFlags.Succeeded);
        AmongUsClient.Instance.FinishRpcImmediately(messageWriter);
    }
}
