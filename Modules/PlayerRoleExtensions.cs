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
    /// <summary>このゲームで一度でもスポーンしたか (会議後のスポーンも含む)</summary>
    public bool HasSpawned { get; set; } = false;
    /// <summary>残りの緊急ボタンの数</summary>
    public float NumberOfRemainingButtons = Main.NormalOptions?.NumEmergencyMeetings ?? 1;
    /// <summary>開始直後の 10 秒キルボタンか</summary>
    public bool Is10secKillButton = true;
    /// <summary>試合の始まりのキルクールで数えている間の、その長さ (0 なら役職のキルクール)</summary>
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
    static readonly System.Text.RegularExpressions.Regex SizeTagRegex = new("</?size[^>]*>", System.Text.RegularExpressions.RegexOptions.Compiled);
    // 外したタグの前後が繋がって組み上がらないように、変わらなくなるまで外す
    public static string RemoveSizeTags(this string str)
    {
        if (str.IndexOf('<') < 0) return str;
        for (int i = 0; i < 8; i++)
        {
            var next = SizeTagRegex.Replace(str, "");
            if (next == str) return str;
            str = next;
        }
        return str.Replace("<", "＜");
    }
}

public static partial class Utils
{
    /// <summary>チャットに文を送る (ホストのみ)。sendTo を省くと全員へ。title が空なら題を付けない ("NonTitle" も空と同じ)</summary>
    public static void SendMessage(string text, byte sendTo = byte.MaxValue, string title = "")
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (text.RemoveHtmlTags() == "") return;
        if (title == "NonTitle") title = "";
        SendMessageAutoSplit(text, title != "", title, sendTo);
    }
    /// <summary>役職の色を付けた役職名</summary>
    public static string GetRoleColorAndName(CustomRoles role) => role < 0 ? "" : ColorString(GetRoleColor(role), GetString($"{role}"));
    /// <summary>試合の記録 (/l で見られるゲームログ) に 1 件足す。type はログの見出し</summary>
    public static void AddGameLog(string type, string text) => Modules.GameLog.Add(type, text);
    /// <summary>ヴァイパーにキルされた死体が溶けるまでの秒数 (本編の設定)</summary>
    public static float ViperDissolveTime
    {
        get
        {
            try { return Main.NormalOptions.GetFloat(FloatOptionNames.ViperDissolveTime); }
            catch { return 15f; }
        }
    }
    /// <summary>全員の画面をキルの閃光で光らせる</summary>
    public static void AllPlayerKillFlash()
    {
        foreach (var pc in Main.AllPlayerControls) pc.KillFlash();
    }
}

/// <summary>役職の能力から使うプレイヤーの道具 (役職の変更・部屋・キルの相手・色付きの名前など)</summary>
public static class PlayerRoleExtensions
{
    /// <summary>プレイヤーの色で塗った名前</summary>
    public static string ColoredName(this PlayerControl player)
    {
        if (player == null) return "";
        var name = player.GetPlainName();
        return Utils.ColorString(Main.PlayerColors.TryGetValue(player.PlayerId, out var c) ? (Color)c : Color.white, $"{name}");
    }
    public static string ColoredName(this byte playerId) => Utils.GetPlayerById(playerId)?.ColoredName() ?? "";
    /// <summary>本当の名前。試合中のホストの手元の PlayerName は役職などの付いた表示なので、文にはこれを使う</summary>
    public static string PlainName(this NetworkedPlayerInfo player)
        => GameStates.IsInGame && Main.AllPlayerNames != null && Main.AllPlayerNames.TryGetValue(player.PlayerId, out var name) ? name : player.PlayerName;
    public static string ColoredName(this NetworkedPlayerInfo player)
    {
        if (player == null) return "";
        return Utils.ColorString(Main.PlayerColors.TryGetValue(player.PlayerId, out var c) ? (Color)c : Color.white, player.PlainName());
    }

    /// <summary>
    /// 試合の途中で役職を替える (ホストのみ)。setRole が true なら本編の役職も見る人ごとに配り直す (規則は Modules.RoleView)。
    /// 替えた後、名前の色・キルクール・アビリティクールを戻し、全員の設定と名前を送り直す
    /// </summary>
    public static void RpcChangeRole(this PlayerControl player, CustomRoles role, bool setRole = true)
    {
        if (player == null) return;
        if (player.GetCustomRole() == role) return;
        var isMain = role < CustomRoles.StartAddon && role > CustomRoles.NotAssigned;
        var oldClass = player.GetRoleClass();
        player.RpcSetCustomRole(role);
        if (!isMain) return;
        Logger.Info($"{player.GetNameWithRole().RemoveHtmlTags()} => {role}", "RpcChangeRole");
        if (!AmongUsClient.Instance.AmHost) return;
        if (oldClass != null && oldClass == player.GetRoleClass()) return;

        NameColorManager.RemoveAll(player.PlayerId);
        if (setRole)
        {
            ApplyVanillaRoleWhenInTask(player, role);
        }
        player.ResetKillCooldown();
        player.SetKillCooldown(ForceProtect: true);
        player.RpcResetAbilityCooldown();
        (player.GetRoleClass() as IUsePhantomButton)?.Init(player);
        Utils.MarkEveryoneDirtySettings();
        Utils.NotifyRoles(ForceLoop: true);
    }

    /// <summary>会議や追放の演出の間に替えた時は、タスクの時間に戻るまで待ってから配り直す</summary>
    static void ApplyVanillaRoleWhenInTask(PlayerControl player, CustomRoles role, bool waited = false)
    {
        if (player == null || !GameStates.IsInGame || player.GetCustomRole() != role) return;
        // 暗転対策の身代わりを戻すまでは送らない (客の追放の演出の締めより前に生存キル役の数を変えると暗転しうる)
        if (GameStates.IsInTask && !GameStates.InMeetingWindow) 
        {
            ApplyVanillaRole(player, role);
            // 待った時は、替えた時に入れたキルクールがこの送りより先に届いている。キルを持たない役職から替わった客はすぐキルできてしまうので入れ直す
            if (waited && player.IsAlive() && Modules.RoleView.IsKillerRole(Modules.RoleView.SelfRole(player)))
            {
                player.ResetKillCooldown();
                player.SetKillCooldown(ForceProtect: true);
            }
            return;
        }
        _ = new LateTask(() => ApplyVanillaRoleWhenInTask(player, role, true), 1f, "");
    }

    /// <summary>役職が変わった人の本編の役職を、見る人ごとに配り直す (規則は Modules.RoleView)</summary>
    static void ApplyVanillaRole(PlayerControl player, CustomRoles role)
    {
        if (player == null || !player.IsAlive()) return;
        // 本人の画面は試合開始の配役と同じく基底の役職にする (デシンクで基底がファントム・シェイプシフターの役職は、そのボタンで能力を使う)
        Modules.RoleView.ApplyBasisChange(player);
    }

    // ===== 占い =====
    public static CustomRoles GetTellResults(this PlayerControl target, PlayerControl pc)
    {
        var role = CustomRoles.NotAssigned;
        if (target.GetRoleClass() is RoleBase roleclass) role = roleclass.TellResults(pc);
        if (role is CustomRoles.NotAssigned) role = target.GetCustomRole();
        return role;
    }

    // ===== 部屋 =====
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

    // ===== 陣営 =====
    public static bool IsTeammate(this PlayerControl player, PlayerControl target)
    {
        // サドンデスは自分以外がみな敵。チーム戦なら同じチームだけが仲間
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

    // ===== キルの相手 =====
    public static PlayerControl TryGetKilltarget(this PlayerControl pc, bool IsOneclick = false, bool includeTeam = false)
    {
        // 鬼の体の差し替えの窓の間は GameManager が無い (キルも止めている)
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
            // キルの判定が止める状態 (ベント・はしご・動く足場の途中、一時的な幽霊) の人は選ばない (少し遠い殺せる人を選ぶ)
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
    /// <param name="includeTeam">仲間のインポスターも選ぶ (キルでない能力の相手を探す時)</param>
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

    // ===== 会議中キル =====
    public static void RpcMeetingKill(this PlayerControl killer, PlayerControl target = null)
    {
        if (!GameStates.InGame) return;
        if (target == null) target = killer;
        // ホスト自身の画面は送らずに済む。TOHL を入れた客も客の間は本編のまま動くので、本編の客と同じく送る
        if (target.AmOwner) return;
        if (target.LacksClient("MeetingKill")) return;
        var messageWriter = AmongUsClient.Instance.StartRpcImmediately(killer.NetId, (byte)RpcCalls.MurderPlayer, SendOption.Reliable, target.GetClientId());
        messageWriter.WriteNetObject(target);
        messageWriter.Write((int)MurderResultFlags.Succeeded);
        AmongUsClient.Instance.FinishRpcImmediately(messageWriter);
    }
}
