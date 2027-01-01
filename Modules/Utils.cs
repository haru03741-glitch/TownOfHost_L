using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using AmongUs.Data;
using AmongUs.GameOptions;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using Il2CppInterop.Runtime.InteropTypes;
using InnerNet;
using Microsoft.VisualBasic;
using TownOfHostL.Modules;
using TownOfHostL.Roles;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.AddOns.Crewmate;
using TownOfHostL.Roles.AddOns.Impostor;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Impostor;
using TownOfHostL.Roles.Neutral;
using UnityEngine;
using static TownOfHostL.Translator;

using TownOfHostL.Core;
using TownOfHostL.Core.Modes;
using TownOfHostL.Roles.AddOns;

namespace TownOfHostL;

public static partial class Utils
{
    public static bool IsActive(SystemTypes type)
    {
        if (ShipStatus.Instance == null) return false;
        if (ShipStatus.Instance.Systems == null) return false;

        MapNames map = GameMap.Base;

        switch (type)
        {
            case SystemTypes.Electrical:
                {
                    if (map is MapNames.Fungle) return false;
                    if (!ShipStatus.Instance.Systems.ContainsKey(type)) return false;
                    var system = ShipStatus.Instance.Systems[type];
                    if (system == null) return false;
                    var SwitchSystem = system.Cast<SwitchSystem>();
                    return SwitchSystem != null && SwitchSystem.IsActive;
                }
            case SystemTypes.Reactor:
                {
                    if (map is MapNames.Polus or MapNames.Airship) return false;
                    if (!ShipStatus.Instance.Systems.ContainsKey(type)) return false;
                    var system = ShipStatus.Instance.Systems[type];
                    if (system == null) return false;
                    var ReactorSystemType = system.Cast<ReactorSystemType>();
                    return ReactorSystemType != null && ReactorSystemType.IsActive;
                }
            case SystemTypes.Laboratory:
                {
                    if (map is not MapNames.Polus) return false;
                    if (!ShipStatus.Instance.Systems.ContainsKey(type)) return false;
                    var system = ShipStatus.Instance.Systems[type];
                    if (system == null) return false;
                    var ReactorSystemType = system.Cast<ReactorSystemType>();
                    return ReactorSystemType != null && ReactorSystemType.IsActive;
                }
            case SystemTypes.LifeSupp:
                {
                    if (map is not MapNames.Skeld and not MapNames.MiraHQ) return false;
                    if (!ShipStatus.Instance.Systems.ContainsKey(type)) return false;
                    var system = ShipStatus.Instance.Systems[type];
                    if (system == null) return false;
                    var LifeSuppSystemType = system.Cast<LifeSuppSystemType>();
                    return LifeSuppSystemType != null && LifeSuppSystemType.IsActive;
                }
            case SystemTypes.Comms:
                {
                    if (!ShipStatus.Instance.Systems.ContainsKey(type)) return false;
                    var system = ShipStatus.Instance.Systems[type];
                    if (system == null) return false;

                    if (map is MapNames.MiraHQ or MapNames.Fungle)
                    {
                        var HqHudSystemType = system.Cast<HqHudSystemType>();
                        return HqHudSystemType != null && HqHudSystemType.IsActive;
                    }
                    else
                    {
                        var HudOverrideSystemType = system.Cast<HudOverrideSystemType>();
                        return HudOverrideSystemType != null && HudOverrideSystemType.IsActive;
                    }
                }
            case SystemTypes.HeliSabotage:
                {
                    if (map is not MapNames.Airship) return false;
                    if (!ShipStatus.Instance.Systems.ContainsKey(type)) return false;
                    var system = ShipStatus.Instance.Systems[type];
                    if (system == null) return false;
                    var HeliSabotageSystem = system.Cast<HeliSabotageSystem>();
                    return HeliSabotageSystem != null && HeliSabotageSystem.IsActive;
                }
            case SystemTypes.MushroomMixupSabotage:
                {
                    if (map is not MapNames.Fungle) return false;
                    if (!ShipStatus.Instance.Systems.ContainsKey(type)) return false;
                    var system = ShipStatus.Instance.Systems[type];
                    if (system == null) return false;
                    var mushroomMixupSabotageSystem = system.TryCast<MushroomMixupSabotageSystem>();
                    return mushroomMixupSabotageSystem != null && mushroomMixupSabotageSystem.IsActive;
                }
            default:
                return false;
        }
    }
    public static bool IsActiveDontOpenMeetingSabotage(out SystemTypes sabotage)
    {
        sabotage = SystemTypes.Admin;
        SystemTypes[] Sabotage = { SystemTypes.Electrical, SystemTypes.Comms,
            SystemTypes.Reactor, SystemTypes.Laboratory,
            SystemTypes.LifeSupp,  SystemTypes.HeliSabotage };

        foreach (SystemTypes type in Sabotage)
        {
            if (IsActive(type))
            {
                sabotage = type;
                return true;
            }
        }

        return false;
    }
    public static SystemTypes GetCriticalSabotageSystemType() => GameMap.Current switch
    {
        MapNames.Polus => SystemTypes.Laboratory,
        MapNames.Airship => SystemTypes.HeliSabotage,
        _ => SystemTypes.Reactor,
    };
    public static void SetVision(this IGameOptions opt, bool HasImpVision)
    {
        if (HasImpVision)
        {
            opt.SetFloat(
                FloatOptionNames.CrewLightMod,
                opt.GetFloat(FloatOptionNames.ImpostorLightMod));
            if (IsActive(SystemTypes.Electrical))
            {
                opt.SetFloat(
                FloatOptionNames.CrewLightMod,
                opt.GetFloat(FloatOptionNames.CrewLightMod) * 5);
            }
            return;
        }
        else
        {
            opt.SetFloat(
                FloatOptionNames.ImpostorLightMod,
                opt.GetFloat(FloatOptionNames.CrewLightMod));
            if (IsActive(SystemTypes.Electrical))
            {
                opt.SetFloat(
                FloatOptionNames.ImpostorLightMod,
                opt.GetFloat(FloatOptionNames.ImpostorLightMod) / 5);
            }
            return;
        }
    }
    public static void TargetDies(MurderInfo info)
    {
        PlayerControl killer = info.AppearanceKiller, target = info.AttemptTarget;

        if (!target.Data.IsDead || GameStates.IsMeeting) return;
        GameLog.OnDeath(target);
        foreach (var seer in Main.AllPlayerControls)
        {
            if (KillFlashCheck(info, seer)) ShowKillFlash(seer);
        }
    }
    public static void ShowKillFlash(PlayerControl seer)
    {
        if (!SeerFlash.Applies(seer) || !SeerFlash.TryShow(seer)) seer.KillFlash();
        TownOfHostL.Modules.SpiritGuideCards.Send(seer, TownOfHostL.Modules.SpiritGuideCards.DeadBody);
    }
    public static bool KillFlashCheck(MurderInfo info, PlayerControl seer)
    {
        PlayerControl killer = info.AppearanceKiller, target = info.AttemptTarget;
        if (GmOptions.IsGM(seer)) return GmOptions.Get(GmOptions.CanSeeKillFlash);
        if (seer.GetCustomRole().IsSpectator()) return true;
        if (CheckKillFlashAfterDead(seer) && seer != target) return true;
        if (HamoGhost.SeesKillFlash(seer, target)) return true;
        if (PlayerTraits.KillFlashToAll(target)) return true;

        if (seer.Data.IsDead || TownOfHostL.Core.NativeObject.Same(killer, seer) || TownOfHostL.Core.NativeObject.Same(target, seer)) return false;
        if (SuddenDeath.SeesKillFlash(seer)) return true;

        bool byRole = seer.RoleAs<IKillFlashSeeable>() is IKillFlashSeeable killFlashSeeable && killFlashSeeable.CheckKillFlash(info);
        return byRole || PlayerTraits.SeesKillFlash(seer);
    }
    static readonly Dictionary<byte, float> flashUntil = new();

    /// <summary>まだ光っている人には重ねて送らない。全員へ連発するとパケットの合計が膨らみ、公式サーバーがホストを切断する。</summary>
    public static void KillFlash(this PlayerControl player)
    {
        float now = Time.realtimeSinceStartup;
        if (flashUntil.TryGetValue(player.PlayerId, out var until) && now < until) return;
        flashUntil[player.PlayerId] = now + Options.KillFlashDuration.GetFloat();
        bool ReactorCheck = IsActive(GetCriticalSabotageSystemType());

        if (!ReactorCheck)
        {
            if (player.AmOwner) VanillaFlash(Color.red, Options.KillFlashDuration.GetFloat());
            else player.ReactorFlash(0f);
        }
        player.KillFlashBlackOut();
    }
    public static void KillFlashBlackOut(this PlayerControl player)
    {
        var state = PlayerState.GetByPlayerId(player.PlayerId);
        state.IsBlackOut = true;
        player.MarkDirtySettings();
        _ = new LateTask(() =>
        {
            state.IsBlackOut = false;
            player.MarkDirtySettings();
        }, Options.KillFlashDuration.GetFloat(), "RemoveKillFlash");
    }
    public static (bool enabled, string text) GetRoleNameAndProgressTextData(bool isMeeting, PlayerControl seer, PlayerControl seen = null)
    {
        seen ??= seer;
        var coDisplay = (TownOfHostL.Core.NativeObject.Same(seer, seen) && isMeeting) ? DisplayComingOut.GetString(seer.GetCustomRole()) : "";
        var teamMark = RoleText.GetDisplayTeamMark(seer, seen);
        var roleName = RoleText.GetDisplayRoleName(isMeeting, seer, seen);
        var progressText = GetProgressText(seer, seen);
        var text = coDisplay + teamMark + roleName + (roleName != "" ? " " : "") + progressText;
        return (text != "", text);
    }
    public static string GetRoleName(CustomRoles role)
    {
        if (SnowMountain.TryGetRoleName(role, out var snowName)) return snowName;
        if (RoleMoves.IsTeamRole(role)) return RoleMoves.TeamName(role);
        if (CraftAddOns.Is(role)) return CraftAddOns.NameOf(role);
        if (!roleKeys.TryGetValue(role, out var key)) roleKeys[role] = key = role.Key();
        return GetRoleString(key);
    }
    static readonly Dictionary<CustomRoles, string> roleKeys = new();
    public static string GetAddonAbilityInfo(CustomRoles role)
    {
        var text = role.Key();
        return GetString($"{text}Info1");
    }
    public static string GetDeathReason(CustomDeathReason status)
    {
        return GetString("DeathReason." + status.Key());
    }
    public static Color GetRoleColor(CustomRoles role) => Addons.TryColor(role, out var c, out _) ? c : TownOfHostL.Core.RoleCatalog.Get(role).Color;
    public static string GetRoleColorCode(CustomRoles role) => Addons.TryColor(role, out _, out var code) ? code : TownOfHostL.Core.RoleCatalog.Get(role).ColorCode;
    public static string GetVitalText(byte playerId, bool RealKillerColor = false)
    {
        var state = PlayerState.GetByPlayerId(playerId);
        string deathReason = state.IsDead ? GetString("DeathReason." + state.DeathReason.Key()) : GetString("Alive");
        if (RealKillerColor)
        {
            var KillerId = state.GetRealKiller();
            Color color = KillerId != byte.MaxValue ? Main.PlayerColors[KillerId] : GetRoleColor(CustomRoles.Doctor);
            deathReason = ColorString(color, deathReason);
        }
        return deathReason;
    }

    public static bool HasTasks(NetworkedPlayerInfo p, bool ForRecompute = true)
    {
        if (GameStates.IsLobbyRoom) return false;
        if (p.Tasks == null) return false;
        if (p.Role == null) return false;
        // 追放の後の戻し待ちまでは暗転対策が抜けた人の Disconnected も偽にしているので、控えの値も見る
        if (AntiBlackout.RealDisconnected(p)) return false;

        var hasTasks = true;
        var States = PlayerState.GetByPlayerId(p.PlayerId);
        if (p.Role.IsImpostor)
            hasTasks = false;
        if (States == null) return false;
        if (ModeCatalog.IsCatchCat)
        {
            if (States.GetNowMainRole().IsCCLeaderRoles()) hasTasks = false;
        }
        else
        {
            // 死んでいて，死人のタスク免除が有効なら確定でfalse
            // 暗転対策の窓の間は Data.IsDead が全員偽なので、生死は PlayerState で見る (母数の再計算が死者のタスクを入れないように)。
            // 窓の外は今までどおり Data.IsDead (PlayerState が先に死亡になる SetDead の中から呼ばれる時に結果を変えない)
            bool dead = AntiBlackout.IsCached || AntiBlackout.IsRevertPending ? States.IsDead : p.IsDead;
            if (dead && Options.GhostIgnoreTasks.GetBool() && !TownOfHostL.Core.PlayerTraits.KeepsTasksWhenDead(p.Object) && HamoGhost.IgnoreTasksFor(p))
            {
                return false;
            }
            foreach (var isExempt in CustomRoleManager.TaskExemptionsOthers)
            {
                bool exempt;
                try { exempt = isExempt(p); }
                catch (Exception ex) { Logger.Exception(ex, "TaskExemption"); exempt = false; }
                if (exempt) return false;
            }
            var role = States.GetNowMainRole();
            var roleClass = CustomRoleManager.GetByPlayerId(p.PlayerId);
            if (roleClass != null)
            {
                switch (roleClass.HasTasks)
                {
                    case HasTask.True:
                        hasTasks = true;
                        break;
                    case HasTask.False:
                        hasTasks = false;
                        break;
                    case HasTask.ForRecompute:
                        hasTasks = !ForRecompute;
                        break;
                }
            }
            if (role.HasRoleFlag(RoleFlags.NoTasks) || role.IsImpostor() || RoleMoves.Moved(role) || RoleMerge.LosesTasks(role)) hasTasks = false;
            foreach (var subRole in States.SubRoles)
                if (subRole.HasRoleFlag(RoleFlags.TasksNotCountedForWin))
                    hasTasks &= !ForRecompute;
        }
        return hasTasks;
    }
    private static string GetProgressText(PlayerControl seer, PlayerControl seen = null)
    {
        seen ??= seer;
        bool enabled = TownOfHostL.Core.NativeObject.Same(seer, seen)
                    || (Main.VisibleTasksCount && (GmOptions.IsGM(seer) ? GmOptions.Get(GmOptions.CanSeeTaskProgress) : !seer.IsAlive() && !Options.GhostCantSeeOtherTasks.GetBool()))
                    || (seen.GetRoleClass()?.ShowsTaskProgressToAll ?? false)
                    || SpecialMode.KnowsTasks(seer);
        string text = null;

        seer.GetRoleClass()?.OverrideProgressTextAsSeer(seen, ref enabled, ref text);
        seen.GetRoleClass()?.OverrideProgressTextAsSeen(seer, ref enabled, ref text);
        var gmExtra = GmOptions.ExtraProgress(seer, seen);
        gmExtra += HamoGhost.ExtraProgress(seer, seen);
        if (!enabled) return gmExtra;
        text ??= GetProgressText(seen.PlayerId, IsActive(SystemTypes.Comms));
        text += gmExtra;
        if (ModeCatalog.IsCatchCat && TownOfHostL.Core.NativeObject.Same(seer, seen))
        {
            text += CatchCat.Common.GetMark(seer);
        }

        return text;
    }
    public static string GetProgressTextFor(byte playerId) => GetProgressText(playerId);
    private static string GetProgressText(byte playerId, bool comms = false)
    {
        var ProgressText = new StringBuilder();
        var State = PlayerState.GetByPlayerId(playerId);
        var role = State?.GetNowMainRole();
        var roleClass = CustomRoleManager.GetByPlayerId(playerId);
        ProgressText.Append(GetTaskProgressText(playerId, comms));
        ProgressText.Append(VentEnterTask.GetProgressText(playerId, comms));
        if (roleClass != null)
        {
            ProgressText.Append(roleClass.GetProgressText(comms));
            ProgressText.Append(RoleMerge.Of(playerId)?.GetProgressText(comms));
        }

        if (GetPlayerById(playerId).CanMakeMadmate()) ProgressText.Append(ColorString(Palette.ImpostorRed.ShadeColor(0.5f), $"[{Options.CanMakeMadmateCount.GetInt() - Main.SKMadmateNowCount}]"));

        return ProgressText.ToString();
    }
    public static string GetTaskProgressText(byte playerId, bool comms = false)
    {
        var state = PlayerState.GetByPlayerId(playerId);
        if (state == null || state.taskState == null || !state.taskState.hasTasks)
        {
            return "";
        }

        Color TextColor;
        var info = GetPlayerInfoById(playerId);
        var TaskCompleteColor = HasTasks(info) ? ColorGreen : GetRoleColor(state.GetNowMainRole()).ShadeColor(0.5f);
        var NonCompleteColor = HasTasks(info) ? ColorYellow : ColorWhite;
        if (Workhorse.IsThisRole(playerId))
            NonCompleteColor = Workhorse.RoleColor;

        var NormalColor = state.taskState.IsTaskFinished ? TaskCompleteColor : NonCompleteColor;
        if (state.taskState.GetNeedCountOrAll() <= state.taskState.CompletedTasksCount) NormalColor = TaskCompleteColor;

        TextColor = comms ? ColorGray : NormalColor;
        string Completed = comms ? "?" : $"{state.taskState.CompletedTasksCount}";
        return ColorString(TextColor, $"({Completed}/{state.taskState.GetNeedCountOrAll()})");

    }
    private static readonly Color ColorYellow = new() { r = 1f, g = 0.92156863f, b = 0.015686275f, a = 1f };
    private static readonly Color ColorGreen = new() { r = 0f, g = 1f, b = 0f, a = 1f };
    private static readonly Color ColorWhite = new() { r = 1f, g = 1f, b = 1f, a = 1f };
    private static readonly Color ColorGray = new() { r = 0.5f, g = 0.5f, b = 0.5f, a = 1f };
    public static (int, int) GetTasksState()
    {
        var completed = 0;
        var all = 0;
        foreach (var pc in Main.AllPlayerControls)
        {
            var taskState = PlayerState.GetByPlayerId(pc.PlayerId).taskState;
            if (taskState.hasTasks && HasTasks(pc.Data))
            {
                completed += taskState.CompletedTasksCount;
                all += taskState.AllTasksCount;
            }
        }
        (int vtComp, int vtTotal) = VentEnterTask.TaskWinCountData();
        return (completed + vtComp, all + vtTotal);
    }

    public static void ShowMyRoleInfo(PlayerControl player, byte PlayerId = byte.MaxValue, bool addOns = true)
    {
        if (!GameStates.IsInGame) return;
        var displayedRole = player.GetRoleClass()?.DisplayedRole;
        var myRole = displayedRole ?? player.GetCustomRole();
        var roleInfoLong = player.GetRoleInfo(true);
        var intro = player.GetRoleInfo(false);
        if (player.IsAlive() && TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.Amnesia.Has(player))
        {
            var (team, teamColor) = TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.Amnesia.TeamName(player);
            SendMessage(ColorString(teamColor, team), PlayerId, ColorString(teamColor, GetString("RoleInfoTitle")));
            return;
        }
        var roleName = player.GetRoleClass()?.GetRoleKey(true) ?? myRole.Key();
        var title = ColorString(GetRoleColor(myRole), GetString("RoleInfoTitle"));
        SendRoleCard(myRole, GetString(roleName), intro, roleInfoLong, PlayerId, !myRole.IsDontShowOptionRole(), title);

        if (!addOns) return;
        foreach (var subRole in player.GetCustomSubRoles())
        {
            if (subRole == CustomRoles.NotAssigned) continue;
            var standsFor = AddOnList.Get(subRole)?.StandsFor ?? CustomRoles.NotAssigned;
            if (standsFor != CustomRoles.NotAssigned && myRole == standsFor) continue;
            var shown = standsFor != CustomRoles.NotAssigned ? standsFor : subRole;
            var key = shown.Key();
            SendRoleCard(shown, GetString(key), Translator.HasString(key + "Info") ? GetString(key + "Info") : null,
                GetString($"{key}InfoLong"), PlayerId, false, ColorString(GetRoleColor(shown), GetString("AddonInfoTitle")));
        }
    }

    static void SendRoleCard(CustomRoles role, string name, string intro, string infoLong, byte PlayerId, bool withSettings, string title = "")
    {
        infoLong ??= "";
        foreach (var tail in new[] { FromLine(role), FromLine(role.VanillaRoleConversion()) })
            if (tail.Length > 0 && infoLong.EndsWith(tail)) infoLong = infoLong[..^tail.Length];
        infoLong += GavelAbility.InfoLine(role);
        if (MessageStyle.Now != null)
        {
            var settings = new StringBuilder();
            if (withSettings && Options.CustomRoleSpawnChances.TryGetValue(role, out var chance)) ShowChildrenSettings(chance, ref settings);
            MessageStyle.Now.SendRoleCard(role, name, intro, StripTeamPrefix(infoLong), settings.ToString(), PlayerId, title);
            return;
        }
        var color = GetRoleColor(role).ToReadableColor();
        string formatTag = "<size=75%><line-height=2.1pic>";

        var sb0 = new StringBuilder();
        sb0.Append("<size=75%><size=140%><b>").Append(name.Color(color)).Append("</b></size>\n");
        if (!string.IsNullOrEmpty(intro))
            sb0.Append("<size=110%>").Append(intro.Trim()).Append("</size>\n");
        sb0.Append("<line-height=2.1pic>");
        sb0.Append("<#9aa4b2>").Append(GetString("RoleDictionary.Team")).Append("<pos=34%>").Append(GetString("RoleDictionary.BaseRole"))
           .Append("<pos=68%>").Append(GetString("Basis")).Append("</color>\n");
        sb0.Append(RoleTeamText(role)).Append("<pos=34%>").Append(RoleBaseText(role)).Append("<pos=68%>").Append(RoleCountText(role)).Append('\n');
        var from = Roles.Core.RoleFrom.GetText(role);
        if (!string.IsNullOrEmpty(from)) sb0.Append(from).Append('\n');
        if (RoleSet.PackLine(role) is { Length: > 0 } packs) sb0.Append(packs).Append('\n');
        var detail = SplitSentences(StripTeamPrefix(infoLong));
        if (detail.Length > 0)
            sb0.Append("<#7fdcff>■ ").Append(GetString("RoleDictionary.Description")).Append("</color>\n").Append(detail);
        SendMessageAutoSplit(sb0.ToString(), false, title, PlayerId, formatTag);

        if (withSettings && Options.CustomRoleSpawnChances.TryGetValue(role, out var opt))
        {
            var sb = new StringBuilder();
            ShowChildrenSettings(opt, ref sb);
            if (sb.Length > 0)
            {
                formatTag = "<size=70%><line-height=1.96pic>";
                sb.Insert(0, $"{formatTag}<#b7ff8c>■ {GetString("RoleDictionary.Settings")}</color>（{name}）\n");
                SendMessageAutoSplitAndClearSB(PlayerId, sb, "", formatTag);
            }
        }
    }

    private static string GetRoleInfoLongText(CustomRoles role)
    {
        var r = role.VanillaRoleConversion();
        string roleInfoLong = "";
        if (Translator.HasString($"{role.Key()}InfoLong"))
        {
            roleInfoLong = GetString($"{role.Key()}InfoLong");
        }
        else if (Translator.HasString($"{r.Key()}InfoLong"))
        {
            roleInfoLong = GetString($"{r.Key()}InfoLong");
        }
        else if (r.IsVanilla())
        {
            var tag = "BlurbLong";
            if (r is CustomRoles.Impostor or CustomRoles.Crewmate or CustomRoles.Viper)
            {
                tag = "Blurb";
            }
            roleInfoLong = "\n" + GetString($"{r.Key()}{tag}");
        }
        else
        {
            roleInfoLong = GetString($"{role.Key()}InfoLong");
        }

        return roleInfoLong + FromLine(role);
    }

    public static string FromLine(CustomRoles role)
    {
        var from = TownOfHostL.Roles.Core.RoleFrom.GetText(role);
        var packs = RoleSet.PackLine(role);
        return (from.Length == 0 ? "" : "\n" + from) + (packs.Length == 0 ? "" : "\n" + packs) + TownOfHostL.Modules.RoleRarity.Line(role);
    }

    public static string GetRoleInfoLongWithColor(CustomRoles role)
    {
        string roleInfoLong = GetRoleInfoLongText(role);

        return $"{GetString(role.Key()).Color(GetRoleColor(role).ToReadableColor())}\n{roleInfoLong}";
    }

    public static void ShowRoleInfoLong(CustomRoles role, byte PlayerId = byte.MaxValue)
    {
        SendRoleInfoCard(role, PlayerId, !role.IsDontShowOptionRole() && (PlayerId == byte.MaxValue || !Options.HideGameSettings.GetBool()));
    }

    public static void ShowClaimedRole(CustomRoles role, bool withSettings) => SendRoleInfoCard(role, byte.MaxValue, withSettings && !role.IsDontShowOptionRole());

    static void SendRoleInfoCard(CustomRoles role, byte PlayerId, bool withSettings)
    {
        var r = role.VanillaRoleConversion();
        SendRoleCard(role, GetString(role.Key()), Translator.HasString(role.Key() + "Info") ? GetString(role.Key() + "Info") : null,
            GetRoleInfoLongText(r), PlayerId, withSettings);
    }

    static bool localOnly;

    public static void ShowRoleInfoToMe(CustomRoles role)
    {
        var me = PlayerControl.LocalPlayer;
        if (me == null || role == CustomRoles.NotAssigned) return;
        bool host = AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost;
        bool withSettings = !role.IsDontShowOptionRole() && (host || !Options.HideGameSettings.GetBool());
        localOnly = !host;
        try { SendRoleInfoCard(role, me.PlayerId, withSettings); }
        catch (Exception e) { Logger.Warn($"役職の説明を出せませんでした ({role.Key()}): {e.Message}", "ShowRoleInfoToMe"); }
        finally { localOnly = false; }
    }

    internal static string RoleTeamText(CustomRoles role)
    {
        if (role.IsAddOn() || role.IsOtherAddOn()) return "<#ffd98c>" + GetString("RoleDictionary.AddOn") + "</color>";
        return role.GetCustomRoleTypes() switch
        {
            CustomRoleTypes.Impostor => "<#ff5a5a>" + GetString("TeamImpostor") + "</color>",
            CustomRoleTypes.Madmate => "<#ff7340>" + GetString("Madmate") + "</color>",
            CustomRoleTypes.Neutral => "<#d9a6ff>" + GetString("Neutral") + "</color>",
            CustomRoleTypes.Unit => "<#99ff99>" + GetString("RoleDictionary.Unit") + "</color>",
            _ => "<#8cd9ff>" + GetString("TeamCrewmate") + "</color>",
        };
    }

    internal static string RoleBaseText(CustomRoles role)
    {
        if (role.IsAddOn() || role.IsOtherAddOn()) return "-";
        var rt = role.GetRoleTypes();
        var key = rt.ToString();
        var name = Translator.HasString(key) ? GetString(key) : key;
        var col = rt is RoleTypes.Impostor or RoleTypes.Shapeshifter or RoleTypes.Phantom or RoleTypes.ImpostorGhost ? "ff5a5a" : "8cd9ff";
        return $"<#{col}>{name}</color>{GavelAbility.BaseText(role)}";
    }

    internal static string RoleCountText(CustomRoles role)
    {
        var info = role.GetRoleInfo();
        if (info == null) return "-";
        var c = info.CountType;
        switch (c)
        {
            case CountTypes.Crew: return "<#8cd9ff>" + GetString("TeamCrewmate") + "</color>";
            case CountTypes.Impostor: return "<#ff5a5a>" + GetString("TeamImpostor") + "</color>";
            case CountTypes.None:
            case CountTypes.OutOfGame: return GetString("RoleDictionary.CountNone");
        }
        var key = c.Key();
        if (!Translator.HasString(key)) return key;
        var col = RoleIds.TryParse(key, out var cr) ? GetRoleColor(cr).ToReadableColor() : color2;
        return GetString(key).Color(col);
    }
    static readonly Color color2 = Color.white;

    static readonly System.Text.RegularExpressions.Regex TeamPrefix = new(@"^\s*(\([^\n()]{1,20}\)\s*[:：]?|\[[^\n\[\]]{1,20}\]|【[^\n【】]{1,20}】)\s*\n?");
    static string StripTeamPrefix(string s) => string.IsNullOrEmpty(s) ? "" : TeamPrefix.Replace(s.Replace("\\n", "\n"), "", 1).Trim();

    static readonly System.Text.RegularExpressions.Regex SentenceEnd = new(@"。(?![\n」』）)】]|$)");
    static string SplitSentences(string s) => string.IsNullOrEmpty(s) ? "" : SentenceEnd.Replace(s, "。\n");

    private static bool HideSettingsFrom(byte PlayerId)
    {
        if (!Options.HideGameSettings.GetBool() || PlayerId == byte.MaxValue || PlayerId == PlayerControl.LocalPlayer?.PlayerId) return false;
        SendMessageAutoSplit(GetString("Message.HideGameSettings"), true, "", PlayerId);
        return true;
    }
    public static void ShowActiveSettingsHelp(byte PlayerId = byte.MaxValue)
    {
        if (HideSettingsFrom(PlayerId)) return;
        string formatTag = "<size=65%><line-height=1.82pic>";

        if (ModeCatalog.IsCatchCat)
        {
            CatchCat.Infomation.ShowSettingHelp(PlayerId);
        }
        else
        {
            formatTag = "<size=70%><line-height=1.96pic>";
            if (Options.RandomMapsMode.GetBool())
            {
                SendMessageAutoSplit($"{formatTag}{GetString("RandomMapsModeInfo")}", false, "", PlayerId, formatTag);
            }
            if (Options.EnableGM.GetBool())
            {
                SendMessageAutoSplit($"{formatTag}{GetRoleName(CustomRoles.GM)}{GetString("GMInfoLong")}", false, "", PlayerId, formatTag);
            }

            foreach (var role in RoleOrder.Sort(CustomRolesHelper.AllStandardRoles))
            {
                if (!role.IsEnable() || role.IsVanilla()) continue;
                if (role is CustomRoles.NormalImpostor) continue;

                string infoLongText = "";
                var roleName = role.Key();
                var vanillaName = role.VanillaRoleConversion().Key();
                if (Translator.HasString(roleName + "InfoLong"))
                {
                    infoLongText = GetString(roleName + "InfoLong");
                }
                else if (Translator.HasString(vanillaName + "InfoLong"))
                {
                    infoLongText = GetString(vanillaName + "InfoLong");
                }
                else if (role.IsNormalVanillaRole())
                {
                    infoLongText = '\n' + GetString(vanillaName + "BlurbLong");
                }
                else
                {
                    infoLongText = GetString(roleName + "InfoLong");
                }

                var sb = new StringBuilder();
                formatTag = "<size=70%><line-height=1.96pic>";

                sb.Append($"<size=85%>{GetRoleName(role)}</size>".Color(GetRoleColor(role).ToReadableColor()))
                    .Append(formatTag).Append(infoLongText);
                SendMessageAutoSplitAndClearSB(PlayerId, sb, "", formatTag);

                formatTag = "<size=60%><line-height=1.68pic>";
                ShowChildrenSettings(Options.CustomRoleSpawnChances[role], ref sb);
                if (sb.Length > 0)
                {
                    sb.Insert(0, formatTag);
                    SendMessageAutoSplit(sb.ToString(), false, "", PlayerId, formatTag);
                }
            }

            foreach (var role in RoleOrder.Sort(CustomRolesHelper.AllAddOnRoles.Where(role => role.IsOtherAddOn())))
            {
                if (!role.IsEnable()) continue;
                var addonName = role.Key();
                var sb = new StringBuilder();
                formatTag = "<size=70%><line-height=1.96pic>";

                sb.Append($"<size=85%>{GetRoleName(role)}</size>".Color(GetRoleColor(role).ToReadableColor()))
                    .Append(formatTag).Append(GetString($"{addonName}InfoLong"));
                SendMessageAutoSplitAndClearSB(PlayerId, sb, "", formatTag);

                formatTag = "<size=60%><line-height=1.68pic>";
                ShowChildrenSettings(Options.CustomRoleSpawnChances[role], ref sb);
                if (sb.Length > 0)
                {
                    sb.Insert(0, formatTag);
                    SendMessageAutoSplit(sb.ToString(), false, "", PlayerId, formatTag);
                }
            }

            foreach (var role in RoleOrder.Sort(CustomRolesHelper.AllAddOnRoles.Where(role => role.IsAddOn())))
            {
                if (!role.IsEnable()) continue;
                var addonName = role.Key();
                var sb = new StringBuilder();
                formatTag = "<size=70%><line-height=1.96pic>";

                sb.Append($"<size=85%>{GetRoleName(role)}</size>".Color(GetRoleColor(role).ToReadableColor()))
                    .Append(formatTag).Append(GetString($"{addonName}InfoLong"));

                SendMessageAutoSplit(sb.ToString(), false, "", PlayerId, formatTag);
            }
        }
        if (Options.NoGameEnd.GetBool())
        {
            formatTag = "<size=70%><line-height=1.96pic>";
            SendMessageAutoSplit($"{formatTag}{GetString("NoGameEndInfo")}", false, "", PlayerId, formatTag);
        }
    }
    public static void ShowActiveSettings(byte PlayerId = byte.MaxValue, bool settingsOnly = false)
    {
        bool roleAssignRandomMode = RoleAssignManager.OptionAssignMode.GetBool();
        string formatTag = $"<size={ActiveSettingsSize}>";

        var title = $"【{GetString("Settings")}】".Color(Color.yellow);
        if (Options.HideGameSettings.GetBool() && PlayerId != byte.MaxValue)
        {
            SendMessageAutoSplit(GetString("Message.HideGameSettings"), true, title, PlayerId);
            return;
        }
        var sb = new StringBuilder();
        if (ModeCatalog.IsCatchCat)
        {
            CatchCat.Infomation.ShowSetting(sb);
            SendMessageAutoSplitAndClearSB(PlayerId, sb, title, formatTag);
        }
        else
        {
            {
                sb.AppendFormat("<size={0}>", ActiveSettingsSize);

                formatTag = "<size=65%><line-height=1.82pic>";
                if (PlayerCountComposition.IsOn)
                {
                    var players = PlayerCountComposition.CountedPlayers;
                    sb.AppendFormat("<size={0}>{1}\n<line-height=1.82pic>", "65%", SettingHead($"{PlayerCountComposition.Enabled.GetName(true)} ({players})"));
                    foreach (var type in new[] { CustomRoleTypes.Impostor, CustomRoleTypes.Madmate, CustomRoleTypes.Crewmate, CustomRoleTypes.Neutral })
                    {
                        var (min, max) = PlayerCountComposition.Get(players, type);
                        sb.Append(SettingLine(GetString($"CustomRoleTypes.{type}"), min == max ? $"{min}" : $"{min}〜{max}")).Append('\n');
                    }
                }
                else
                {
                    sb.AppendFormat("<size={0}>{1}\n<line-height=1.82pic>", "65%", SettingHead($"{RoleAssignManager.OptionAssignMode.GetName(true)}: {RoleAssignManager.OptionAssignMode.GetString()}"));
                    if (roleAssignRandomMode)
                    {
                        ShowChildrenSettings(RoleAssignManager.OptionAssignMode, ref sb);
                    }
                }
                sb.Append("\n</line-height></size>");
                SendMessageAutoSplitAndClearSB(PlayerId, sb, title, formatTag);
                if (!settingsOnly)
                {

                SendRoleSettings(PlayerId, roleAssignRandomMode, null);
                }
            }

            formatTag = "<size=65%><line-height=1.82pic>";
            foreach (var opt in OptionItem.AllOptions.Where(x => x.GetBool() && x.Parent == null && x.IsFeatureOption && x.IsShown()))
            {
                if (Options.NotShowOption(opt.Name)) continue;
                if (opt == PlayerCountComposition.Enabled) continue;

                if (opt.Name == "MapOption_Skeld" && !Options.IsActiveSkeld) continue;
                if (opt.Name == "MapOption_MiraHQ" && !Options.IsActiveMiraHQ) continue;
                if (opt.Name == "MapOption_Polus" && !Options.IsActivePolus) continue;
                if (opt.Name == "MapOption_Airship" && !Options.IsActiveAirship) continue;
                if (opt.Name == "MapOption_Fungle" && !Options.IsActiveFungle) continue;

                if (opt.Name is "NameChangeMode" && Options.GetNameChangeModes() != NameChange.None
                    || opt.Name is "SyncColorMode" && Options.GetSyncColorMode() != SyncColorMode.None)
                {
                    sb.Append($"<size=72%>{SettingHead($"{opt.GetName(true)}: {opt.GetString()}")}\n</size>");
                }
                else
                {
                    sb.Append($"<size=72%>{SettingHead(opt.GetName(true))}\n</size>");
                }

                sb.Append(formatTag);
                ShowChildrenSettings(opt, ref sb);
                sb.Append("</line-height>\n</size>");
            }
            SendMessageAutoSplitAndClearSB(PlayerId, sb, formatTag: formatTag);
        }
    }

    public static void CopyCurrentSettings()
    {
        var sb = new StringBuilder();
        if (Options.HideGameSettings.GetBool() && !AmongUsClient.Instance.AmHost)
        {
            ClipboardHelper.PutClipboardString(GetString("Message.HideGameSettings"));
            return;
        }
        sb.Append($"━━━━━━━━━━━━【{GetString("Roles")}】━━━━━━━━━━━━");
        foreach (var role in Options.CustomRoleCounts.OrderBy(kv => RoleOrder.Key(kv.Key)))
        {
            if (!role.Key.IsEnable() || role.Key.IsHASRole() || role.Key.IsCCRole() ) continue;

            if (role.Key.IsAddOn() || role.Key.IsOtherAddOn())
                sb.Append($"\n〖{GetRoleName(role.Key)}×{role.Key.GetCount()}〗\n");
            else
                sb.Append($"\n【{GetRoleName(role.Key)}×{role.Key.GetCount()}】\n");
            ShowChildrenSettings(Options.CustomRoleSpawnChances[role.Key], ref sb);
            var text = sb.ToString();
            sb.Clear().Append(text.RemoveHtmlTags());
        }
        sb.Append($"━━━━━━━━━━━━【{GetString("Settings")}】━━━━━━━━━━━━");
        foreach (var opt in OptionItem.AllOptions.Where(x => x.GetBool() && x.Parent == null && x.IsFeatureOption && x.IsShown()))
        {
            if (!Options.NotShowOption(opt.Name))
                sb.Append($"\n【{opt.GetName(true)}】\n");
            ShowChildrenSettings(opt, ref sb);
            var text = sb.ToString();
            sb.Clear().Append(text.RemoveHtmlTags());
        }
        sb.Append($"━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
        ClipboardHelper.PutClipboardString(sb.ToString());
    }
    static bool SendRoleSettings(byte PlayerId, bool roleAssignRandomMode, TabGroup? only)
    {
        var sb = new StringBuilder();
        var formatTag = "<size=65%><line-height=1.82pic>";
        var blocks = new List<string>();
        TabGroup? lastTab = null;
        foreach (var role in RoleOrder.Sort(Options.CustomRoleCounts.Keys))
        {
            if (!role.IsEnable() || role.IsHASRole() || role.IsCCRole())
            {
                continue;
            }
            var tab = RoleOrder.TabOf(role);
            if (only != null && tab != only) continue;
            if (tab is TabGroup t && tab != lastTab) sb.Append("<size=85%>").Append(MessageStyle.Now != null ? MessageStyle.Now.Header(t) : RoleOrder.Header(t)).Append("</size>\n");
            lastTab = tab;

            sb.Append("<size=85%>").Append(MessageStyle.Now != null ? MessageStyle.Now.RoleName(role) : $"<u><b>{GetRoleName(role)}</b></u>".Color(GetRoleColor(role).ToReadableColor()))
                .Append(' ').Append(RoleChanceCount(role, roleAssignRandomMode)).Append("</size>");
            int head = sb.Length;
            ShowChildrenSettings(Options.CustomRoleSpawnChances[role], ref sb);
            if (sb.Length > head)
            {
                while (sb.Length > head && sb[^1] == '\n') sb.Length--;
                sb.Insert(head, "\n");
            }
            blocks.Add(sb.ToString());
            sb.Clear();
        }
        SendBlocks(blocks, "", PlayerId, formatTag);
        return blocks.Count > 0;
    }

    public static void ShowActiveRolesOf(TabGroup tab, byte PlayerId = byte.MaxValue)
    {
        if (Options.HideGameSettings.GetBool() && PlayerId != byte.MaxValue)
        {
            SendMessageAutoSplit(GetString("Message.HideGameSettings"), true, sendTo: PlayerId);
            return;
        }
        if (!ModeCatalog.Current.UsesStandardRoles || !SendRoleSettings(PlayerId, RoleAssignManager.OptionAssignMode.GetBool(), tab))
            SendMessageAutoSplit(GetString("Now.NoRolesInTab"), true, sendTo: PlayerId);
    }

    public static void ShowActiveRoles(byte PlayerId = byte.MaxValue)
    {
        if (Options.HideGameSettings.GetBool() && PlayerId != byte.MaxValue)
        {
            SendMessageAutoSplit(GetString("Message.HideGameSettings"), true, sendTo: PlayerId);
            return;
        }

        bool roleAssignRandomMode = RoleAssignManager.OptionAssignMode.GetBool();
        string formatTag = $"<size=80%><line-height=2.24pic>";
        var sb = new StringBuilder();

        if (Options.EnableGM.GetBool())
        {
            sb.AppendFormat("{0}{1} ：{2}</size>\n</line-height>", formatTag, $"<color={GetRoleColorCode(CustomRoles.GM)}>{GetRoleName(CustomRoles.GM)}</color>", Options.EnableGM.GetString());
        }
        if (!ModeCatalog.Current.UsesStandardRoles)
        {
            CustomRoles[] targetRoles = Array.Empty<CustomRoles>();
            if (ModeCatalog.IsCatchCat) targetRoles = CustomRolesHelper.AllCCRoles.Where(role => role.IsCCLeaderRoles()).ToArray();

            sb.Append(formatTag);
            foreach (CustomRoles role in targetRoles)
            {
                if (!role.IsEnable()) continue;

                sb.Append($" {GetRoleName(role)}".Color(GetRoleColor(role)));
                sb.Append($" x{role.GetCount()}\n");
            }
            SendMessageAutoSplitAndClearSB(PlayerId, sb, $"【{GetString("Roles")}】".Color(Color.yellow), formatTag);
        }
        else
        {
            var blocks = new List<string>();
            if (sb.Length > 0)
            {
                blocks.Add(sb.ToString());
                sb.Clear();
            }
            if (MessageStyle.Now != null)
            {
                foreach (var group in RoleOrder.Sort(CustomRolesHelper.AllStandardRoles.Concat(CustomRolesHelper.AllAddOnRoles)).Where(r => r.IsEnable() && !r.IsVanilla()).GroupBy(RoleOrder.TabOf))
                    foreach (var (part, i) in group.Chunk(8).Select((part, i) => (part, i)))
                        blocks.Add((i == 0 && group.Key is TabGroup g ? MessageStyle.Now.Header(g) + "\n" : "") + MessageStyle.Now.RoleRows(part));
                SendBlocks(blocks, $"【{GetString("Roles")}】".Color(Color.yellow), PlayerId, "<size=70%>");
                return;
            }
            TabGroup? lastTab = null;
            bool first = true;
            foreach (var role in RoleOrder.Sort(CustomRolesHelper.AllStandardRoles.Concat(CustomRolesHelper.AllAddOnRoles)))
            {
                if (!role.IsEnable()) continue;
                if (role.IsVanilla()) continue;
                var tab = RoleOrder.TabOf(role);
                if (first || tab != lastTab)
                {
                    if (sb.Length > 0) blocks.Add(sb.ToString());
                    sb.Clear();
                    if (tab is TabGroup t) sb.Append(RoleOrder.Header(t));
                }
                first = false;
                lastTab = tab;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append('<').Append(GetRoleColorCode(role)).Append('>').Append(GetRoleName(role)).Append("</color>")
                    .Append(RoleChanceCountColumns(role, roleAssignRandomMode));
            }
            if (sb.Length > 0) blocks.Add(sb.ToString());
            sb.Clear();
            SendBlocks(blocks, $"【{GetString("Roles")}】".Color(Color.yellow), PlayerId, formatTag);
        }
    }

    public static void ShowRoleHelpIndex(byte PlayerId = byte.MaxValue)
    {
        bool hide = Options.HideGameSettings.GetBool() && PlayerId != byte.MaxValue;
        var first = hide ? new List<CustomRoles>()
            : RoleOrder.Sort(CustomRolesHelper.AllStandardRoles).Where(r => r.IsEnable() && !r.IsVanilla() && r != CustomRoles.NormalImpostor).Take(1).ToList();
        var example = GetRoleName(first.Count > 0 ? first[0] : CustomRoles.Sheriff);
        var text = string.Format(GetString("RoleHelpIndexUsage"), example);
        if (!hide) text += "\n" + GetString("RoleHelpIndexActive");
        SendMessageAutoSplit("<size=80%><line-height=2.24pic>" + text, true, $"【{GetString("RoleHelpIndexTitle")}】".Color(Color.yellow), PlayerId, "<size=80%><line-height=2.24pic>");
    }
    public static string RoleChanceCountColumns(CustomRoles role, bool alwaysChance = false)
    {
        string chance = role.GetChance().ToString();
        var text = $"<pos=60%>{new string(' ', Math.Max(0, 3 - chance.Length))}{chance}%×{role.GetCount()}";
        return role.IsPairRole() ? text + GetString("Pair") : text;
    }
    public static string RoleChanceCount(CustomRoles role, bool alwaysChance = false)
    {
        int chance = role.GetChance();
        string text = chance < 100 || alwaysChance ? $"{chance}%×{role.GetCount()}" : $"×{role.GetCount()}";
        return role.IsPairRole() ? text + GetString("Pair") : text;
    }

    public static void ShowChildrenSettings(OptionItem option, ref StringBuilder sb, int deep = 0)
    {
        var lines = option.Children.Where(ShownInSettings).ToList();
        for (int i = 0; i < lines.Count; i++)
        {
            var opt = lines[i];
            if (deep > 0)
            {
                sb.Append(string.Concat(Enumerable.Repeat("┃", Mathf.Max(deep - 1, 0))));
                sb.Append(i == lines.Count - 1 ? "┗ " : "┣ ");
            }
            sb.Append(SettingLine(opt.GetName(true), opt.GetString())).Append('\n');
            if (opt.GetBool()) ShowChildrenSettings(opt, ref sb, deep + 1);
        }
    }
    static bool ShownInSettings(OptionItem opt)
    {
        if (opt.Name == "Maximum") return false;
        if (!(opt.EnabledCondition?.Invoke() ?? true)) return false;
        if (opt is FilterOptionItem pick)
        {
            if (pick.Linked == null) return pick.GetRole() != CustomRoles.NotAssigned;
            if (pick.LinkJoiner != null && pick.Linked[0] != pick) return false;
            return pick.Linked.Exists(o => o.GetRole() != CustomRoles.NotAssigned);
        }
        return opt.Parent.Name is not ("displayComingOut%type%" or "AddOnBuffAssign" or "AddOnBuffAssign%role%" or "AddOnDebuffAssign"
            or "AddOnDebuffAssign%role%" or "SkinControle" or "DisableTasks" or "EvilHackerFixedRole") || opt.GetBool();
    }
    public static string SettingHead(string name) => $"<color=#ffe36e><b>■ {name}</b></color>";
    public static string SettingLine(string name, string value) => $"{name}：<color=#8fd3ff>{value}</color>";
    public static void ShowVanillaSetting(byte PlayerId = byte.MaxValue)
    {
        if (HideSettingsFrom(PlayerId)) return;
        string formatTag = $"<size=70%><line-height=1.96pic>";

        StringBuilder message = new();
        message.Append(formatTag);
        foreach (var s in GameOptionsManager.Instance.CurrentGameOptions.ToHudString(GameData.Instance ? GameData.Instance.PlayerCount : 10))
        {
            if (s == '科') break;
            message.Append(s);
        }
        SendMessageAutoSplit(message.ToString(), true, "【Vanilla Setting】", PlayerId, formatTag);
    }

    public static void ShowLastResult(byte PlayerId = byte.MaxValue)
    {
        if (AmongUsClient.Instance.IsGameStarted)
        {
            SendMessageAutoSplit(GetString("CantUse.lastresult"), true, sendTo: PlayerId);
            return;
        }
        if (MessageStyle.Now != null) { MessageStyle.Now.SendLastResult(PlayerId); return; }
        var sb = new StringBuilder();
        var winnerColor = ((CustomRoles)CustomWinnerHolder.WinnerTeam).GetRoleInfo()?.RoleColor ?? Palette.DisabledGrey;

        sb.Append("""<align="center">""");
        sb.Append("<size=120%>").Append(GetString("LastResult")).Append("</size>").Append('\n');
        sb.Append(SetEverythingUpPatch.LastWinsText.Mark(winnerColor, false)).Append('\n');
        sb.Append("</align>");

        string formatTag = $"<size=70%><line-height=1.96pic>";

        sb.Append(formatTag);
        List<byte> cloneRoles = new(PlayerState.AllPlayerStates.Keys);
        foreach (var id in Main.winnerList)
        {            
            sb.Append($"★ ".Color(winnerColor)).Append(SummaryTexts(id, true)).Append('\n');
            cloneRoles.Remove(id);
        }
        SendMessageAutoSplitAndClearSB(PlayerId, sb, formatTag: formatTag);

        sb.Append(formatTag);
        foreach (var id in cloneRoles)
        {
            sb.Append($"　 ").Append(SummaryTexts(id, true)).Append('\n');
        }
        SendMessageAutoSplitAndClearSB(PlayerId, sb, formatTag: formatTag);
    }
    public static void ShowKillLog(byte PlayerId = byte.MaxValue, bool killsOnly = false)
    {
        string formatTag = $"<size=70%><line-height=1.96pic>";

        if (GameStates.IsInGame)
        {
            SendMessageAutoSplit($"{formatTag}{GetString("CantUse.killlog")}", true, "", PlayerId, formatTag);
            return;
        }
        var log = killsOnly && !string.IsNullOrEmpty(GameLog.LastKillsText) ? GameLog.LastKillsText : EndGamePatch.KillLog;
        SendMessageAutoSplit($"{formatTag}{log}", true, "", PlayerId, formatTag);
    }

    public static string GetTeamMark(CustomRoles role, int sizePer, bool sizeTag = true)
    {
        string text = "　";
        if (role.IsImpostor()) text = "<color=#ff1919>Ⓘ</color>";
        else if (role.IsMadmate()) text = "<color=#ff4500>Ⓜ</color>";
        else if (role.IsCrewmate()) text = "<color=#7ee6e6>Ⓒ</color>";
        else if (role.IsNeutral()) text = "<color=#ffa500>Ⓝ</color>";

        return sizeTag ? $"<size={sizePer}%>{text}</size>": text;
    }

    private static void SendMessageAutoSplitAndClearSB(byte PlayerId, StringBuilder sb, string title = "", string formatTag = "")
    {
        bool showTitle = title != string.Empty;
        SendMessageAutoSplit(sb.ToString(), showTitle, title, PlayerId, formatTag);
        sb.Clear();
    }

    private const int MaxQueuedMessagesPerTarget = 20;
    private const int MaxMessagesPerReply = 60;
    private static void EnqueueMessage((string text, byte sendTo, string title, bool custom) message)
    {
        if (localOnly)
        {
            if (message.custom) HostNote.PostSystem(message.text, "\n\n");
            else HostNote.PostSystem(message.title, message.text);
            return;
        }
        int queued = 0;
        foreach (var x in Main.MessagesToSend)
        {
            if (x.Item2 != message.sendTo) continue;
            if (x.Item1 == message.text) return;
            queued++;
        }
        if (replyDepth > 0)
        {
            if (replyRejected.Contains(message.sendTo)) return;
            if (!replyAdmitted.Contains(message.sendTo))
            {
                if (queued >= MaxQueuedMessagesPerTarget)
                {
                    replyRejected.Add(message.sendTo);
                    Logger.Warn($"宛先 {message.sendTo} への送信待ちが {queued} 件あるので、この返事は送りません", "SendMessage");
                    return;
                }
                replyAdmitted.Add(message.sendTo);
            }
            int sent = replySent.GetValueOrDefault(message.sendTo) + 1;
            replySent[message.sendTo] = sent;
            if (sent > MaxMessagesPerReply && message.sendTo != PlayerControl.LocalPlayer?.PlayerId)
            {
                if (!replyHeld.TryGetValue(message.sendTo, out var held)) replyHeld[message.sendTo] = held = new();
                held.Add(message);
                return;
            }
            Main.MessagesToSend.Add(message);
            return;
        }
        if (queued >= MaxQueuedMessagesPerTarget)
        {
            Logger.Warn($"宛先 {message.sendTo} への送信待ちが {MaxQueuedMessagesPerTarget} 件あるので送りません", "SendMessage");
            return;
        }
        Main.MessagesToSend.Add(message);
    }

    private static int replyDepth;
    private static readonly HashSet<byte> replyAdmitted = new();
    private static readonly HashSet<byte> replyRejected = new();
    private static readonly Dictionary<byte, int> replySent = new();
    private static readonly Dictionary<byte, List<(string text, byte sendTo, string title, bool custom)>> replyHeld = new();
    private static readonly Dictionary<byte, List<(string text, byte sendTo, string title, bool custom)>> replyRest = new();
    private sealed class ReplyScope : IDisposable
    {
        bool done;
        public void Dispose()
        {
            if (done) return;
            done = true;
            if (--replyDepth > 0) return;
            replyDepth = 0;
            replyAdmitted.Clear();
            replyRejected.Clear();
            replySent.Clear();
            if (replyHeld.Count == 0) return;
            foreach (var (to, held) in replyHeld)
            {
                replyRest[to] = held;
                Logger.Info($"宛先 {to} への返事が {MaxMessagesPerReply} 通を超えたので、残り {held.Count} 通を /more まで取っておきます", "SendMessage");
                Main.MessagesToSend.Add((string.Format(GetString("Reply.More"), held.Count), to, MessageStyle.DefaultTitle, false));
            }
            replyHeld.Clear();
        }
    }
    public static string SendReplyRest(byte sendTo)
    {
        bool own = replyRest.TryGetValue(sendTo, out var rest) && rest.Count > 0;
        if (!own && (sendTo == byte.MaxValue || !replyRest.TryGetValue(byte.MaxValue, out rest) || rest.Count == 0)) return GetString("Reply.NoMore");
        // 前の分がまだ送信待ちに残っている間は、続きを積むと上限で丸ごと落ちるので取っておく
        if (Main.MessagesToSend.Count(x => x.Item2 == sendTo || x.Item2 == byte.MaxValue) >= MaxQueuedMessagesPerTarget) return GetString("Reply.StillSending");
        if (own) replyRest.Remove(sendTo);
        using (OneReply())
            foreach (var m in rest) EnqueueMessage(m with { sendTo = sendTo });
        return null;
    }
    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void ClearReplyRest() => replyRest.Clear();
    public static void ForgetReplyRest(byte playerId) => replyRest.Remove(playerId);
    public static IDisposable OneReply()
    {
        replyDepth++;
        return new ReplyScope();
    }

    private static readonly System.Text.RegularExpressions.Regex HeightTagRe =
        new(@"<(/?)(size|line-height|u)(?:=([^>]*))?>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    public static string KeepTallLinesApart(string text)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf("<line-height", StringComparison.OrdinalIgnoreCase) < 0) return text;
        var lines = text.Split('\n');
        if (lines.Length < 2) return text;
        string lineHeight = null;
        float lhSize = 100f;
        var sizes = new Stack<float>();
        float curSize = 100f;
        var tall = new bool[lines.Length];
        var lhAtStart = new string[lines.Length];
        var lineSize = new float[lines.Length];
        var lineUnder = new bool[lines.Length];
        var lhSizeAtEnd = new float[lines.Length];
        bool any = false;
        for (int i = 0; i < lines.Length; i++)
        {
            lhAtStart[i] = lineHeight;
            float maxSize = lineHeight == null ? 0f : curSize;
            bool underline = false;
            foreach (System.Text.RegularExpressions.Match m in HeightTagRe.Matches(lines[i]))
            {
                bool close = m.Groups[1].Value == "/";
                var val = m.Groups[3].Value.Trim();
                switch (m.Groups[2].Value.ToLowerInvariant())
                {
                    case "size":
                        if (close) curSize = sizes.Count > 0 ? sizes.Pop() : 100f;
                        else
                        {
                            sizes.Push(curSize);
                            if (val.EndsWith("%") && float.TryParse(val.TrimEnd('%'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var p)) curSize = p;
                        }
                        maxSize = Math.Max(maxSize, curSize);
                        break;
                    case "line-height":
                        if (close) lineHeight = null;
                        else { lineHeight = val; lhSize = curSize; }
                        break;
                    case "u":
                        if (!close) underline = true;
                        break;
                }
            }
            tall[i] = lineHeight != null && (underline || maxSize > lhSize + 5f);
            lineSize[i] = maxSize;
            lineUnder[i] = underline;
            lhSizeAtEnd[i] = lhSize;
            any |= tall[i];
        }
        if (!any) return text;
        var sb = new StringBuilder(text.Length + 64);
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0 && tall[i - 1] && !tall[i] && lhAtStart[i] != null) sb.Append("<line-height=").Append(lhAtStart[i]).Append('>');
            sb.Append(lines[i]);
            if (i == lines.Length - 1) break;
            if ((tall[i] || tall[i + 1]) && lhAtStart[i + 1] != null)
            {
                float factor = Math.Max(lineSize[i], lineSize[i + 1]) / Math.Max(1f, lhSizeAtEnd[i]);
                if (lineUnder[i]) factor += 0.35f;
                sb.Append(ScaledLineHeight(lhAtStart[i + 1], Math.Max(1f, factor)));
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }
    private static string ScaledLineHeight(string value, float factor)
    {
        int end = 0;
        while (end < value.Length && (char.IsDigit(value[end]) || value[end] == '.')) end++;
        if (end == 0 || !float.TryParse(value[..end], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) return "</line-height>";
        return "<line-height=" + (v * factor).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + value[end..] + ">";
    }
    public static void SendRawChat(string text, byte sendTo = byte.MaxValue)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        EnqueueMessage((Modules.Net.CensorSafe.Pack(text), sendTo, Modules.Net.CensorSafe.Pack(MessageStyle.DefaultTitle), false));
    }
    private const int MAX_LENGTH = 320;
    private static int VisibleLength(string text) => text.RemoveHtmlTags().Length;
    private const int MAX_LINES = 13;
    internal const string FORMAT_TAG_START = "<align=left><color=#ffffff>";

    private static bool FitsOneMessage(string fullText, int maxBytes)
        => VisibleLength(fullText) <= MAX_LENGTH && fullText.Split('\n').Length <= MAX_LINES
            && Encoding.UTF8.GetByteCount(fullText) <= maxBytes;

    public static bool FitsWith(string title, string text)
        => FitsOneMessage($"{FORMAT_TAG_START}{title}\n{KeepTallLinesApart(text)}", TownOfHostL.Core.ChatSenderName.BodyBudget(TownOfHostL.Core.ChatSenderName.Sender()));

    public static void SendBlocks(IReadOnlyList<string> blocks, string title, byte sendTo, string formatTag)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        int maxBytes = TownOfHostL.Core.ChatSenderName.BodyBudget(TownOfHostL.Core.ChatSenderName.Sender());
        using var reply = OneReply();
        bool showTitle = title != "";
        string titleText = showTitle ? title + "\n" : "";
        var cur = new StringBuilder();
        foreach (var block in blocks)
        {
            if (string.IsNullOrEmpty(block)) continue;
            if (cur.Length > 0)
            {
                if (FitsOneMessage($"{FORMAT_TAG_START}{titleText}{KeepTallLinesApart($"{formatTag}{cur}\n{block}")}", maxBytes))
                {
                    cur.Append('\n').Append(block);
                    continue;
                }
                SendMessageAutoSplit(formatTag + cur, showTitle, title, sendTo, formatTag);
                showTitle = false;
                titleText = "";
                cur.Clear();
            }
            cur.Append(block);
        }
        if (cur.Length > 0) SendMessageAutoSplit(formatTag + cur, showTitle, title, sendTo, formatTag);
    }

    public static void SendMessageAutoSplit(string text, bool showTitle, string title = "", byte sendTo = byte.MaxValue, string formatTag = "<size=70%><line-height=1.96pic>")
    {
        if (!localOnly && !AmongUsClient.Instance.AmHost) return;
        if (!localOnly && sendTo == byte.MaxValue) Modules.Net.VcBotLink.OnSystem(showTitle ? title : "", text);

        if (HamoExperimental.Monochrome) { text = text.RemoveColorTags(); title = title.RemoveColorTags(); }
        text = Modules.Net.CensorSafe.Pack(KeepTallLinesApart(text));
        title = Modules.Net.CensorSafe.Pack(title);
        using var reply = OneReply();

        int MAX_LINE_BYTES = TownOfHostL.Core.ChatSenderName.BodyBudget(TownOfHostL.Core.ChatSenderName.Sender());

        string titleText = (title == "") ? Modules.Net.CensorSafe.Pack(MessageStyle.DefaultTitle) : title;
        if (Encoding.UTF8.GetByteCount(titleText) > MAX_LINE_BYTES / 2)
            titleText = SplitLineByBytes(titleText.RemoveHtmlTags(), MAX_LINE_BYTES / 2)[0];

        string fullText;
        if (showTitle)
        {
            fullText = $"{FORMAT_TAG_START}{titleText}\n{text}";
        }
        else
        {
            fullText = $"{FORMAT_TAG_START}{text}";
        }

        if (FitsOneMessage(fullText, MAX_LINE_BYTES))
        {
            EnqueueMessage((fullText, sendTo, "", true));
            return;
        }

        var lines = new List<string>();
        foreach (var line in text.Split("\n"))
        {
            int head = Encoding.UTF8.GetByteCount(FORMAT_TAG_START + formatTag) + (showTitle && lines.Count == 0 ? Encoding.UTF8.GetByteCount(titleText) + 1 : 0);
            lines.AddRange(SplitLineByBytes(line, Math.Max(100, MAX_LINE_BYTES - head)));
        }
        var chunk = new List<string>();

        bool showedTitle = false;
        bool firstSending = true;

        for (int i = 0; i < lines.Count; i++)
        {
            chunk.Add(lines[i]);

            string chunkText;
            if (showTitle && !showedTitle)
            {
                chunkText = firstSending ?
                    $"{FORMAT_TAG_START}{titleText}\n{string.Join("\n", chunk)}"
                    : $"{FORMAT_TAG_START}{titleText}\n{formatTag}{string.Join("\n", chunk)}";
            }
            else
            {
                chunkText = firstSending ? $"{FORMAT_TAG_START}{string.Join("\n", chunk)}"
                    : $"{FORMAT_TAG_START}{formatTag}{string.Join("\n", chunk)}";
            }

            bool willExceed = VisibleLength(chunkText) > MAX_LENGTH || chunk.Count > MAX_LINES
                || Encoding.UTF8.GetByteCount(chunkText) > MAX_LINE_BYTES;
            if (willExceed)
            {
                string sendText = string.Empty;

                if (chunk.Count == 1)
                {
                    sendText = chunkText;
                    chunk.Clear();
                }
                else
                {
                    var sendRaw = string.Join("\n", chunk.Take(chunk.Count - 1));
                    if (showTitle && !showedTitle)
                    {
                        sendText = firstSending ? $"{FORMAT_TAG_START}{titleText}\n{sendRaw}"
                            : $"{FORMAT_TAG_START}{titleText}\n{formatTag}{sendRaw}";
                    }
                    else
                    {
                        sendText = firstSending ? $"{FORMAT_TAG_START}{sendRaw}"
                            : $"{FORMAT_TAG_START}{formatTag}{sendRaw}";
                    }
                    var last = chunk.Last();
                    chunk.Clear();
                    chunk.Add(last);
                }

                if (HasVisibleText(sendText))
                {
                    EnqueueMessage((RemoveFirstNewLine(sendText), sendTo, "", true));
                    showedTitle = true;
                    firstSending = false;
                }
            }
        }

        if (chunk.Count > 0)
        {
            string finalText;
            var finalRaw = string.Join("\n", chunk);
            if (showTitle && !showedTitle)
            {
                finalText = firstSending ? $"{FORMAT_TAG_START}{titleText}\n{finalRaw}"
                    : $"{FORMAT_TAG_START}{titleText}\n{formatTag}{finalRaw}";
            }
            else
            {
                finalText = firstSending ? $"{FORMAT_TAG_START}{finalRaw}"
                    : $"{FORMAT_TAG_START}{formatTag}{finalRaw}";
            }

            if (HasVisibleText(finalRaw))
            {
                EnqueueMessage((RemoveFirstNewLine(finalText), sendTo, "", true));
            }
        }
    }
    private static List<string> SplitLineByBytes(string line, int maxBytes)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(line) || Encoding.UTF8.GetByteCount(line) <= maxBytes)
        {
            result.Add(line);
            return result;
        }

        var sb = new StringBuilder();
        var bytes = 0;
        var inTag = false;
        for (int i = 0; i < line.Length; i++)
        {
            var charLength = char.IsHighSurrogate(line[i]) && i + 1 < line.Length ? 2 : 1;
            var piece = line.Substring(i, charLength);
            var pieceBytes = Encoding.UTF8.GetByteCount(piece);

            if (line[i] == '<') inTag = true;
            if (!inTag && sb.Length > 0 && bytes + pieceBytes > maxBytes)
            {
                result.Add(sb.ToString());
                sb.Clear();
                bytes = 0;
            }
            sb.Append(piece);
            bytes += pieceBytes;
            if (line[i] == '>') inTag = false;

            i += charLength - 1;
        }
        if (sb.Length > 0) result.Add(sb.ToString());
        return result;
    }

    private static bool HasVisibleText(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        string withoutTags = Regex.Replace(text, "<.*?>", "");
        withoutTags = withoutTags.Replace("\r", "").Replace("\n", "").Replace("\t", "");
        return !string.IsNullOrWhiteSpace(withoutTags);
    }

    private static string RemoveFirstNewLine(string text)
    {
        int tagEndIndex = 0;

        while (tagEndIndex < text.Length && text[tagEndIndex] == '<')
        {
            int closeIndex = text.IndexOf('>', tagEndIndex);

            if (closeIndex < 0)
            {
                break;
            }

            tagEndIndex = closeIndex + 1;
        }

        if (tagEndIndex < text.Length && text[tagEndIndex] == '\n')
        {
            return text.Remove(tagEndIndex, 1);
        }

        return text;
    }

    public static void ApplySuffix()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (PlayerControl.LocalPlayer == null || PlayerControl.LocalPlayer.Data == null || DataManager.player == null) return;
        string name = DataManager.player.Customization.Name;
        if (Main.nickName != "") name = Main.nickName;
        if (AmongUsClient.Instance.IsGameStarted) return;

        bool plain = Modules.Net.VoiceChatTools.Enabled;
        name = DevTag.Decorate(PlayerControl.LocalPlayer, name);
        // 部屋の行: (公開の部屋なら TOHL の版) ・ゲームモード ・GM なら GM。ホストが名前ごと送るので、Mod を入れていない人にも見える。
        // 役職は出さない (GM のほかは、/sr で決めた役職でも見せない)
        // 名前の下 (一番下) に置く (TOH-hamo と同じ)。上に置くと、Mod の人の画面で名前の上に出る二つ名と重なって、名前が埋もれた
        // フリープレイは試合が始まっても IsGameStarted が立たないので、部屋の見出しを付けない (名前の上に重なって出ていた)
        var header = GameStates.IsFreePlay || plain ? "" : "\r\n" + LobbyHeader();
        switch (plain ? SuffixModes.None : Options.GetSuffixMode())
        {
            case SuffixModes.None:
                break;
            case SuffixModes.TOH_L:
                name += $"\r\n<color={Main.ModColor}>TOH_L v{Main.PluginVersion}</color>";
                break;
            case SuffixModes.Streaming:
                name += $"\r\n<color={Main.ModColor}>{GetString("SuffixMode.Streaming")}</color>";
                break;
            case SuffixModes.Recording:
                name += $"\r\n<color={Main.ModColor}>{GetString("SuffixMode.Recording")}</color>";
                break;
            case SuffixModes.RoomHost:
                name += $"\r\n<color={Main.ModColor}>{GetString("SuffixMode.RoomHost")}</color>";
                break;
            case SuffixModes.OriginalName:
                name += $"\r\n<color={Main.ModColor}>{DataManager.player.Customization.Name}</color>";
                break;
        }
        name += header;
        if (name == PlayerControl.LocalPlayer.name) lastLobbyHeader = header;
        else if (PlayerControl.LocalPlayer.CurrentOutfitType == PlayerOutfitType.Default)
        {
            PlayerControl.LocalPlayer.RpcSetName(name);
            lastLobbyHeader = header;
        }
    }
    static string lastLobbyHeader;
    public static string StripLobbyHeader(string name)
        => !string.IsNullOrEmpty(lastLobbyHeader) && name != null && name.EndsWith(lastLobbyHeader, StringComparison.Ordinal)
            ? name[..^lastLobbyHeader.Length] : StripHostHeader(name);
    public static string StripHostHeader(string name)
    {
        if (string.IsNullOrEmpty(name)) return name;
        int nl = name.LastIndexOf('\n');
        if (nl < 0 || !name[(nl + 1)..].StartsWith(HeaderSize + $"<color={Main.ModColor}>", StringComparison.Ordinal)) return name;
        int end = nl > 0 && name[nl - 1] == '\r' ? nl - 1 : nl;
        return name[..end];
    }
    public static string LobbyChatName(string name)
    {
        if (string.IsNullOrEmpty(name)) return name;
        var s = Modules.ReadyCheck.Strip(Modules.DevTag.StripGuest(Modules.DevTag.StripTitle(Modules.DevTag.StripHostTag(StripHostHeader(name)))));
        int nl = s.IndexOfAny(new[] { '\r', '\n' });
        return nl >= 0 ? s[..nl] : s;
    }
    const string HeaderSize = "<size=75%>";
    static string LobbyHeader()
    {
        var mode = ModeCatalog.Current.Id switch
        {
            CustomGameMode.VanillaHideAndSeek => GetString("HideAndSeek"),
            var id => GetString(id.ToString()),
        };
        var line = AmongUsClient.Instance.IsGamePublic ? $"TownOfHost_L v{Main.PluginVersion} " : "";
        line = $"<color={Main.ModColor}>{line}{mode}</color>";
        if (Options.EnableGM != null && Options.EnableGM.GetBool())
            line += " " + ColorString(GetRoleColor(CustomRoles.GM), "GM");
        return HeaderSize + line + "</size>";
    }
    public static PlayerControl GetPlayerById(int playerId) => GetPlayerById((byte)playerId);
    public static PlayerControl GetPlayerById(byte playerId)
    {
        return TownOfHostL.Core.Players.ById(playerId);
    }
    public static PlayerControl GetPlayerByColorName(string colorName)
    {
        if (colorName == null) return null;
        return Main.AllPlayerControls.Where(pc =>
                GetColorTypeName(pc.Data.DefaultOutfit.ColorId).ToLower() == colorName.ToLower() ||
                Palette.GetColorName(pc.Data.DefaultOutfit.ColorId).ToLower() == colorName.ToLower()).FirstOrDefault();
    }
    public static string GetColorTypeName(int colorId)
    {
        if (colorId >= 0 && colorId < Palette.ColorNames.Length)
        {
            var name = Palette.ColorNames[colorId].ToString();
            return name[5..];
        }
        return "???";
    }

    public static NetworkedPlayerInfo GetPlayerInfoById(int PlayerId) =>
        PlayerId is >= 0 and <= byte.MaxValue ? GameData.Instance.GetPlayerById((byte)PlayerId) : null;
    private static StringBuilder SelfMark = new(20);
    private static StringBuilder SelfSuffix = new(20);
    private static StringBuilder SelfLower = new(20);
    private static StringBuilder TargetMark = new(20);
    private static StringBuilder TargetSuffix = new(20);
    public static void NotifyRoles(bool isForMeeting = false, PlayerControl SpecifySeer = null, bool NoCache = false, bool ForceLoop = false)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!isForMeeting)
        {
            TownOfHostL.Core.NotifyRolesQueue.Enqueue(SpecifySeer, NoCache, ForceLoop);
            return;
        }
        TownOfHostL.Core.NotifyRolesQueue.Flush();
        NotifyRolesNow(isForMeeting, SpecifySeer, NoCache, ForceLoop);
    }
    public static void NotifyRolesNow(bool isForMeeting = false, PlayerControl SpecifySeer = null, bool NoCache = false, bool ForceLoop = false)
    {
        try
        {
            BuildAndSendNames(isForMeeting, SpecifySeer, NoCache, ForceLoop);
        }
        finally
        {
            NameRpcBatcher.Flush();
        }
    }
    private static void BuildAndSendNames(bool isForMeeting, PlayerControl SpecifySeer, bool NoCache, bool ForceLoop)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (Main.AllPlayerControls == null) return;

        if (GameStates.IsMeeting) return;

        if (GameEndChecker.EndingStarted) return;
        // 名前の下の役職などは役職の仕組みが組む。無いモードで送ると、そのモードが出した名前を上書きする
        if (!PatchBundleSet.StandardLive) return;

        if (MushroomMixupUpdateSystemPatch.InSabotage) return;
        if (GameStates.IsLobbyRoom) return;

        var logger = Logger.Handler("NotifyRoles");
        bool loopLog = Logger.IsTagEnabled(logger.Tag);
        if (Logger.IsTagEnabled(logger.Tag))
        {
            var callerMethod = new System.Diagnostics.StackFrame(1, false).GetMethod();
            logger.Info($"NotifyRolesが{callerMethod?.DeclaringType?.FullName}.{callerMethod?.Name}から呼び出されました");
        }
        HudManagerPatch.NowCallNotifyRolesCount++;
        HudManagerPatch.LastSetNameDesyncCount = 0;

        bool everyoneNeedsSeenNames = NoCache || ForceLoop || TownOfHostL.Core.NameParts.EveryoneNeedsSeenNames();
        bool hideSeenNames = TownOfHostL.Core.NameParts.HideSeenName(isForMeeting);
        var seerList = PlayerControl.AllPlayerControls;
        if (SpecifySeer != null)
        {
            seerList = new();
            seerList.Add(SpecifySeer);
        }
        foreach (var seer in seerList)
        {
            try
            {
            if (!TownOfHostL.Core.NativeObject.IsAlive(seer) || seer.Data == null || seer.Data.Disconnected) continue;

            string fontSize = isForMeeting ? "1.5" : Main.RoleTextSize.ToString();
            if (isForMeeting && (seer.GetClient()?.PlatformData?.Platform is Platforms.Playstation or Platforms.Switch)) fontSize = "70%";
            if (loopLog) logger.Info($"NotifyRoles-Loop1-{seer.GetNameWithRole()}:START");

            SelfMark.Clear();
            TownOfHostL.Core.NameParts.AppendSelfMark(SelfMark, seer, isForMeeting);
            SelfSuffix.Clear();
            TownOfHostL.Core.NameParts.AppendSuffix(SelfSuffix, seer, null, isForMeeting);
            SelfLower.Clear();
            TownOfHostL.Core.NameParts.AppendSelfLower(SelfLower, seer, isForMeeting);

            string SeerRealName = GuessCommand.NumberPrefix(seer, seer, isForMeeting) + PlayerIdTag.Prefix(seer.PlayerId) + seer.GetRealName(isForMeeting);

            var (enabled, text) = GetRoleNameAndProgressTextData(isForMeeting, seer);
            string SelfRoleName = enabled ? $"<size={fontSize}>{text}</size>{(isForMeeting ? CoLog.RoleLineTag(seer.PlayerId) : "")}" : "";
            if (isForMeeting && !enabled) SelfMark.Append(CoLog.NameTag(seer.PlayerId));
            string SelfDeathReason = TownOfHostL.Core.NameParts.DeathReason(seer, seer);

            StringBuilder SelfName = new();
            bool keepsOwnNameInSyncColor = seer.GetRoleClass()?.KeepsOwnNameInSyncColorMeeting ?? false;
            if (!(Options.IsSyncColorMode && isForMeeting && seer.IsAlive())
                || keepsOwnNameInSyncColor)
            {
                SelfName.Append(SelfRoleName).Append("\r\n");
            }

            Color SelfNameColor = seer.GetRoleColor();

            string t = "";
            seer.GetRoleClass()?.ApplyShownMainRole(ref SelfNameColor, ref t);
            if (TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.Amnesia.TryGetSelfColor(seer, out var teamColor)) SelfNameColor = teamColor;
            SeerRealName = TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.Jumbo.Enlarge(seer, SeerRealName, isForMeeting);

            if (Options.IsSyncColorMode && Options.SCM_NothingMeetingNameColor.GetBool() && isForMeeting && seer.IsAlive() &&
                !seer.Is(CustomRoleTypes.Impostor) &&
                !keepsOwnNameInSyncColor)
            {
                SelfName.Append($"{ColorString(Color.white, SeerRealName)}{SelfDeathReason}{SelfMark}");
            }
            else
            {
                SelfName.Append($"{ColorString(SelfNameColor, SeerRealName)}{SelfDeathReason}{SelfMark}");
            }

            if (SelfSuffix.Length != 0)
            {
                SelfName.Append("\r\n").Append($"<size={fontSize}>{SelfSuffix}</size>");
            }
            if (SelfLower.Length != 0)
            {
                SelfName.Append("\r\n").Append($"<size={fontSize}>{SelfLower}</size>");
            }

            if (!isForMeeting) SelfName.Append("\r\n");

            string plateText = isForMeeting ? TownOfHostL.Modules.DeviceTimer.MeetingPlateText(seer) : "";
            var plateTarget = plateText != "" ? TownOfHostL.Modules.DeviceTimer.MeetingPlateTarget(seer) : null;
            if (plateTarget != null && TownOfHostL.Core.NativeObject.Same(plateTarget, seer)) SelfName.Append("\r\n").Append(plateText);

            if (PortedRole.TemporaryName(seer, seer, isForMeeting, SeerRealName, out var selfAlone) is { } selfTemporary)
            {
                if (selfAlone) SelfName.Clear().Append(selfTemporary);
                else SelfName.Replace(SeerRealName, selfTemporary);
            }

            var topPlate = isForMeeting ? MeetingDisplayText.TopPlate() : null;
            string name = SelfName.ToString();
            if (topPlate != null && TownOfHostL.Core.NativeObject.Same(topPlate, seer)) name = MeetingDisplayText.AddTo(name);
            seer.RpcSetNamePrivate(name, true, force: NoCache);

            bool fullLoop = everyoneNeedsSeenNames || TownOfHostL.Core.NameParts.NeedsSeenNames(seer);
            if (fullLoop || !seer.AmOwner || plateTarget != null || topPlate != null || CoLog.NeedsAnyName(isForMeeting))
            {
                foreach (var target in Main.AllPlayerControls)
                {
                    if (TownOfHostL.Core.NativeObject.Same(target, seer)) continue;
                    bool isPlateTarget = plateTarget != null && TownOfHostL.Core.NativeObject.Same(target, plateTarget);
                    bool isTopPlate = topPlate != null && TownOfHostL.Core.NativeObject.Same(target, topPlate);
                    if (!fullLoop && !target.AmOwner && !isPlateTarget && !isTopPlate && !CoLog.NeedsName(target.PlayerId, isForMeeting)) continue;
                    try
                    {
                        if (loopLog) logger.Info($"NotifyRoles-Loop2-{target.GetNameWithRole()}:START");

                        TargetMark.Clear();
                        TownOfHostL.Core.NameParts.AppendMark(TargetMark, seer, target, isForMeeting);

                        var targetRoleData = GetRoleNameAndProgressTextData(isForMeeting, seer, target);
                        var TargetRoleText = targetRoleData.enabled ? $"<size={fontSize}>{targetRoleData.text}</size>{(isForMeeting ? CoLog.RoleLineTag(target.PlayerId) : "")}\r\n" : "";
                        if (isForMeeting && !targetRoleData.enabled) TargetMark.Append(CoLog.NameTag(target.PlayerId));

                        TargetSuffix.Clear();
                        TownOfHostL.Core.NameParts.AppendSeenSuffix(TargetSuffix, seer, target, isForMeeting);
                        if (TargetSuffix.Length > 0)
                        {
                            TargetSuffix.Insert(0, $"\r\n<size={fontSize}>");
                            TargetSuffix.Append("</size>");
                        }

                        string TargetPlayerName = target.GetRealName(isForMeeting);
                        if (!isForMeeting && Options.GetNameChangeModes() != NameChange.Crew && Main.CheckShapeshift.TryGetValue(target.PlayerId, out var targetShifted) && targetShifted
                            && Main.ShapeshiftTarget.TryGetValue(target.PlayerId, out var shiftTo) && shiftTo != target.PlayerId
                            && Main.AllPlayerNames.TryGetValue(shiftTo, out var shiftName))
                            TargetPlayerName = shiftName;

                        TargetPlayerName = TargetPlayerName.ApplyNameColorData(seer, target, isForMeeting);
                        TargetPlayerName = GuessCommand.NumberPrefix(seer, target, isForMeeting) + TargetPlayerName;
                        if (PlayerIdTag.On)
                        {
                            byte shownId = !isForMeeting && Main.CheckShapeshift.TryGetValue(target.PlayerId, out var idShifted) && idShifted
                                && Main.ShapeshiftTarget.TryGetValue(target.PlayerId, out var idShiftTo) ? idShiftTo : target.PlayerId;
                            TargetPlayerName = PlayerIdTag.Tag(shownId) + TargetPlayerName;
                        }

                        TargetPlayerName = TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.Jumbo.Enlarge(target, TargetPlayerName, isForMeeting);

                        string TargetDeathReason = TownOfHostL.Core.NameParts.DeathReason(seer, target);

                        if (hideSeenNames || (!isForMeeting && TownOfHostL.Modules.Net.SeerCamouflage.IsActive(seer.PlayerId)))
                            TargetPlayerName = $"<size=0%>{TargetPlayerName}</size>";

                        var temporary = PortedRole.TemporaryName(seer, target, isForMeeting, TargetPlayerName, out var alone);
                        string TargetName = alone && temporary != null ? temporary : $"{TargetRoleText}{temporary ?? TargetPlayerName}{TargetDeathReason}{TargetMark}{TargetSuffix}";
                        if (isPlateTarget) TargetName += "\r\n" + plateText;

                        if (isTopPlate) TargetName = MeetingDisplayText.AddTo(TargetName);

                        target.RpcSetNamePrivate(TargetName, true, seer, force: NoCache);

                        if (loopLog) logger.Info($"NotifyRoles-Loop2-{target.GetNameWithRole()}:END");
                    }
                    catch (Exception ex) { Logger.Exception(ex, "NotifyRoles.Target"); }
                }
            }
            if (loopLog) logger.Info($"NotifyRoles-Loop1-{seer.GetNameWithRole()}:END");
            }
            catch (Exception ex) { Logger.Exception(ex, "NotifyRoles.Seer"); }
        }
        if (!isForMeeting && SpecifySeer == null) CoLog.NamesRestored();
    }
    public static void MarkEveryoneDirtySettings()
    {
        PlayerGameOptionsSender.SetDirtyToAll();
    }
    public static void SyncAllSettings()
    {
        PlayerGameOptionsSender.SetDirtyToAll();
        GameOptionsSender.SendAllGameOptions();
    }
    public static void AfterMeetingTasks()
    {
        if (Balancer.Scheduled) return;
        GuessCommand.AfterMeeting();
        TownOfHostL.Roles.AddOns.Common.BountyGuesser.AfterMeeting();
        HamoMapTask.SetPlatform();
        PersonalDoors.RequestResend();
        if (AmongUsClient.Instance.AmHost && Balancer.Id == byte.MaxValue && Balancer.target1 != byte.MaxValue && Balancer.target2 != byte.MaxValue)
        {
            foreach (var roleClass in Modules.RoleMerge.All)
                if (roleClass is Balancer balancer) balancer.BalancerAfterMeetingTasks();
            return;
        }
        var endOfDay = MeetingStates.Day;
        if (MeetingStates.TryEndDay() && AmongUsClient.Instance.AmHost)
        {
            GameLog.OnNewDay();
            TownOfHostL.Modules.TaskTurnChat.AfterMeeting();
            Roles.Crewmate.PoisonTaster.AfterMeeting();
            Hypnosis.AfterMeeting();
            Roles.Madmate.MadContractor.AfterMeeting();
            try { Roles.Madmate.MadMagic.AfterMeeting(endOfDay); }
            catch (Exception ex) { Logger.Exception(ex, "MadMagic.AfterMeeting"); }
            TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.AfterMeeting(endOfDay);
            _ = new LateTask(() => AddonRules.Fire("round", null), 1.5f, "AddonRules.Round");
        }
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            var state = PlayerState.GetByPlayerId(pc.PlayerId);
            state.IsBlackOut = false;
        }
        if (!FirstTurnMeeting.InFirst) RoleHooks.ForEachRole(roleClass => roleClass.AfterMeetingTasks(), "AfterMeetingTasks");
        Balancer.AfterMeetingReset();

        TownOfHostL.Roles.AddOns.Common.Mistletoe.AfterMeetingTasks();
        VentEnterTask.AfterMeetingTasks();
        PortedRole.RefreshColors();

        if (Options.AirShipVariableElectrical.GetBool())
            AirShipElectricalDoors.Initialize();
        DoorsReset.ResetDoors();
    }

    public static void SetKillFlashAfterDead(PlayerControl pc, bool isHost = false)
    {
        string name = pc.GetPlainName();
        if (!Main.KillFlashAfterDead.Contains(name))
        {
            if (isHost) Main.KillFlashAfterDeadByHost.Value = true;
            Main.KillFlashAfterDead.Add(name);
            SendMessageAutoSplit(string.Format(GetString("Message.KillFlashAfterDeadOn"), name), true, sendTo: pc.PlayerId);
            Logger.Info($"KillFlashAfterDead ON - {name}", "ChatCommand");
        }
        else
        {
            if (isHost) Main.KillFlashAfterDeadByHost.Value = false;
            Main.KillFlashAfterDead.Remove(name);
            SendMessageAutoSplit(string.Format(GetString("Message.KillFlashAfterDeadOff"), name), true, sendTo: pc.PlayerId);
            Logger.Info($"KillFlashAfterDead OFF - {name}", "ChatCommand");
        }
    }
    public static bool CheckKillFlashAfterDead(PlayerControl pc)
    {
        if (pc.IsAlive()) return false;
        string name = pc.GetPlainName();
        return Main.KillFlashAfterDead.Contains(name);
    }

    public static void CountAlivePlayers(bool sendLog = false)
    {
        int AliveImpostorCount = Main.AllAlivePlayerControls.Count(pc => pc.Is(CustomRoleTypes.Impostor));
        if (Main.AliveImpostorCount != AliveImpostorCount)
        {
            Logger.Info("生存しているインポスター:" + AliveImpostorCount + "人", "CountAliveImpostors");
            Main.AliveImpostorCount = AliveImpostorCount;
            LastImpostor.SetSubRole();
        }
        TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.OnAliveChanged();

        if (sendLog)
        {
            var sb = new StringBuilder(100);
            foreach (var countTypes in Factions.All)
            {
                var playersCount = PlayersCount(countTypes);
                if (playersCount == 0) continue;
                sb.Append($"{countTypes.Key()}:{AlivePlayersCount(countTypes)}/{playersCount}, ");
            }
            sb.Append($"All:{AllAlivePlayersCount}/{AllPlayersCount}");
            Logger.Info(sb.ToString(), "CountAlivePlayers");
        }
    }
    public static string PadRightV2(this object text, int num)
    {
        int bc = 0;
        var t = text.ToString();
        foreach (char c in t) bc += Encoding.GetEncoding("UTF-8").GetByteCount(c.ToString()) == 1 ? 1 : 2;
        return t?.PadRight(Mathf.Max(num - (bc - t.Length), 0));
    }
    public static DirectoryInfo GetLogFolder()
        => Directory.CreateDirectory($"{Application.persistentDataPath}/TownOfHost_L/Logs");
    public static void DumpLog()
    {
        var logs = GetLogFolder();
        var filename = CopyLog(logs.FullName);
        OpenDirectory(filename);
        if (PlayerControl.LocalPlayer != null && HudManager.InstanceExists)
            TownOfHostL.Modules.HostNote.Post(Translator.GetString("Message.LogsSavedInLogsFolder"));
    }
    public static string CopyLog(string path)
    {
        string t = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
        string stem = $"{path}/TownOfHost-v{Main.PluginVersion}-{t}";
        string fileName = $"{stem}.log";
        for (int n = 2; File.Exists(fileName); n++) fileName = $"{stem}-{n}.log";
        LogFile.CopyTail(0, fileName, null);
        return fileName;
    }
    public static void OpenLogFolder()
    {
        LogFile.Flush();
        if (LogStore.CurrentPath != null) OpenDirectory(LogStore.CurrentPath);
        else OpenDirectory(GetLogFolder().FullName);
    }
    public static void OpenDirectory(string path)
    {
        Process.Start("Explorer.exe", $"/select,{path}");
    }
    public static string SummaryTexts(byte id, bool isForChat) => SummaryTexts(id, isForChat, null);
    public static string SummaryTexts(byte id, bool isForChat, string progressText)
    {
        var longestNameByteCount = Main.AllPlayerNames.Values.Select(name => name.GetByteCount()).OrderByDescending(byteCount => byteCount).FirstOrDefault();
        var pos = Math.Min(((float)longestNameByteCount / 2) + 1.5f , 11.5f);

        var builder = new StringBuilder();
        builder.Append(ColorString(Main.PlayerColors[id], Main.AllPlayerNames[id]));
        builder.AppendFormat("<pos={0}em>", pos).Append(isForChat ? (progressText ?? GetProgressText(id)).RemoveColorTags() : progressText ?? GetProgressText(id)).Append("</pos>");
        pos += 4f;
        builder.AppendFormat("<pos={0}em>", pos).Append(GetVitalText(id)).Append("</pos>");
        pos += DestroyableSingleton<TranslationController>.Instance.currentLanguage.languageID == SupportedLangs.English ? 8f : 4.5f;
        builder.AppendFormat("<pos={0}em>", pos);
        builder.Append(RoleText.GetRoleNameText(id, true));
        int kills = PlayerState.GetByPlayerId(id)?.GetKillCount(ExcludeSelfKill: true) ?? 0;
        if (kills > 0) builder.Append(' ').Append(ColorString(Palette.ImpostorRed, string.Format(GetString("SummaryKillCount"), kills)));
        builder.Append("</pos>");
        return builder.ToString();
    }
    public static string RemoveHtmlTags(this string str) => Regex.Replace(str, "<[^>]*?>", "");
    public static string RemoveColorTags(this string str)
    {
        for (int i = 0; i < 8; i++)
        {
            var next = Regex.Replace(str, "</?color(=#[0-9a-fA-F]*)?>", "");
            if (next == str) return str;
            str = next;
        }
        return str.Replace("<", "＜");
    }
    public const float ReactorFlashAlpha = 0.372549f;
    private static int vanillaFlashGeneration;

    /// 本編と同じく、板が消えても警報音は最後まで鳴らす。暗転 (視界 0) は呼んだ側で立てる。
    public static void VanillaFlash(Color color, float duration)
    {
        var hud = DestroyableSingleton<HudManager>.Instance;
        if (hud == null || hud.FullScreen == null) return;
        var obj = hud.transform.FindChild("KillFlash_FullScreen")?.gameObject;
        if (obj == null)
        {
            obj = GameObject.Instantiate(hud.FullScreen.gameObject, hud.transform);
            obj.name = "KillFlash_FullScreen";
        }
        int gen = ++vanillaFlashGeneration;
        hud.StartCoroutine(CoVanillaFlash(obj, Zoom.FullScreenBaseScale(hud.FullScreen),new(color.r, color.g, color.b, ReactorFlashAlpha), duration, gen).WrapToIl2Cpp());
        var clip = ShipStatus.Instance != null ? ShipStatus.Instance.SabotageSound : null;
        if (clip != null && Constants.ShouldPlaySfx()) SoundManager.Instance.PlaySound(clip, false, 1f);
    }
    private static System.Collections.IEnumerator CoVanillaFlash(GameObject obj, Vector3 baseScale, Color color, float duration, int gen)
    {
        var renderer = obj.GetComponent<SpriteRenderer>();
        for (float time = 0f; time < duration; time += Time.deltaTime)
        {
            if (obj == null || gen != vanillaFlashGeneration) yield break;
            obj.SetActive(true);
            var uiCam = DestroyableSingleton<HudManager>.Instance?.UICamera;
            float zoom = uiCam != null ? Mathf.Max(1f, uiCam.orthographicSize / 3f) : 1f;
            obj.transform.localScale = new Vector3(baseScale.x * zoom, baseScale.y * zoom, baseScale.z);
            renderer.color = color;
            yield return null;
        }
        if (obj != null && gen == vanillaFlashGeneration) obj.SetActive(false);
    }

    private static readonly Dictionary<(string, float), Sprite> SpriteCache = new();
    public static Sprite LoadSprite(string path, float pixelsPerUnit = 1f, bool mipmaps = false)
    {
        if (SpriteCache.TryGetValue((path, pixelsPerUnit), out var cached) && cached != null) return cached;
        Sprite sprite = null;
        try
        {
            var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(path);
            var texture = new Texture2D(1, 1, TextureFormat.ARGB32, mipmaps);
            using MemoryStream ms = new();
            stream.CopyTo(ms);
            ImageConversion.LoadImage(texture, ms.ToArray());
            sprite = Sprite.Create(texture, new(0, 0, texture.width, texture.height), new(0.5f, 0.5f), pixelsPerUnit);
            texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            sprite.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            SpriteCache[(path, pixelsPerUnit)] = sprite;
        }
        catch
        {
            Logger.Error($"\"{path}\"の読み込みに失敗しました。", "LoadImage");
        }
        return sprite;
    }


    public static string ColorString(Color32 color, string str) => $"<color=#{color.r:x2}{color.g:x2}{color.b:x2}{color.a:x2}>{str}</color>";
    public static string ColorString(Color color, string str) => ColorString(ToColor32(color), str);
    public static Color32 ToColor32(Color c) => new() { r = ToByte(c.r), g = ToByte(c.g), b = ToByte(c.b), a = ToByte(c.a) };
    private static byte ToByte(float v) => (byte)Math.Round(v < 0f ? 0f : v > 1f ? 255f : v * 255f);
    public static Color ShadeColor(this Color color, float Darkness = 0)
    {
        bool IsDarker = Darkness >= 0;
        if (!IsDarker) Darkness = -Darkness;
        float Weight = IsDarker ? 0 : Darkness;
        float R = (color.r + Weight) / (Darkness + 1);
        float G = (color.g + Weight) / (Darkness + 1);
        float B = (color.b + Weight) / (Darkness + 1);
        return new Color { r = R, g = G, b = B, a = color.a };
    }

    public static void Safe(Action action, string tag)
    {
        try
        {
            action?.Invoke();
        }
        catch (Exception ex)
        {
            Logger.Error($"Safe wrapper caught exception: {ex.Message}", tag);
            Logger.Exception(ex, tag);
        }
    }

    public static bool TryCast<T>(this Il2CppObjectBase obj, out T casted)
    where T : Il2CppObjectBase
    {
        casted = obj.TryCast<T>();
        return casted != null;
    }
    public static int AllPlayersCount => PlayerState.AllPlayerStates.Values.Count(state => state.CountType != CountTypes.OutOfGame);
    public static int AllAlivePlayersCount => Main.AllAlivePlayerControls.Count(pc => !pc.Is(CountTypes.OutOfGame));
    public static bool IsAllAlive => PlayerState.AllPlayerStates.Values.All(state => state.CountType == CountTypes.OutOfGame || !state.IsDead);
    public static int PlayersCount(CountTypes countTypes) => PlayerState.AllPlayerStates.Values.Count(state => state.CountType == countTypes);
    public static int AlivePlayersCount(CountTypes countTypes) => Main.AllAlivePlayerControls.Count(pc => pc.Is(countTypes));
    private const string ActiveSettingsSize = "90%";
    public static float SafeGetKillDistance()
    {
        try
        {
            var gm = GameManager.Instance;
            if (gm == null)
            {
                Logger.Warn("GameManager.Instance が null のため SafeGetKillDistance はデフォルトを返します", "Utils");
                return 0.5f;
            }

            try
            {
                var logic = gm.LogicOptions;
                if (logic == null)
                {
                    Logger.Warn("GameManager.Instance.LogicOptions が null のため SafeGetKillDistance はデフォルトを返します", "Utils");
                    return 0.5f;
                }

                return logic.GetKillDistance();
            }
            catch (System.NullReferenceException ex)
            {
                Logger.Error($"LogicOptions.GetKillDistance で例外: {ex.Message}", "Utils");
                Logger.Exception(ex, "Utils");
                return 0.5f;
            }
            catch (System.Exception ex)
            {
                Logger.Error($"LogicOptions.GetKillDistance で予期しない例外: {ex.Message}", "Utils");
                Logger.Exception(ex, "Utils");
                return 0.5f;
            }
        }
        catch (System.Exception ex)
        {
            Logger.Error($"SafeGetKillDistance の取得で例外: {ex.Message}", "Utils");
            Logger.Exception(ex, "Utils");
            return 0.5f;
        }
    }
}