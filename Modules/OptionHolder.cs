using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;

using TownOfHostL.Modules;
using TownOfHostL.Roles;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Unit;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.AddOns.Impostor;
using TownOfHostL.Roles.AddOns.Crewmate;
using TownOfHostL.Roles.AddOns;

namespace TownOfHostL;

/// <summary>値は GameMode の設定の選択肢の並びと揃える。どの設定にも付けない値は後ろに置く。</summary>
public enum CustomGameMode
{
    Standard,
    CatchCat,
    HideMenu,
    /// <summary>本編のかくれんぼ。設定では選ばず、ロビーの切り替え (/mode) で入る。</summary>
    VanillaHideAndSeek,
    TaskBattle,
    SuddenDeath,
    All = int.MaxValue
}
[HarmonyPatch]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
public static partial class Options
{
    [HarmonyPatch(typeof(TranslationController), nameof(TranslationController.Initialize)), HarmonyPostfix]
    public static void OptionsLoadStart()
    {
        // 2 回目に呼ばれると設定を二重に作り、保存待ちの変更もファイルの値で上書きしてしまう
        if (IsLoaded) return;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Load();
        Logger.Info($"Options.Load {watch.ElapsedMilliseconds}ms", "Options");
    }
    /// <summary>設定を全部作り直し、保存した値を読み直す (役職パックを足した時)。前の OptionItem は使えなくなる</summary>
    public static void Rebuild()
    {
        if (!IsLoaded) return;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        OptionSaver.Flush();
        // 起動の時と同じ「まだ何も無い」所から作る (親を作るより先に子を作る役職があり、前の設定が残っていると親を取り違える)
        var had = new List<FieldInfo>();
        foreach (var type in Packs.AllTypes)
        {
            if (type.ContainsGenericParameters) continue;
            foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (!field.IsInitOnly && !field.IsLiteral && typeof(OptionItem).IsAssignableFrom(field.FieldType) && field.GetValue(null) != null) { field.SetValue(null, null); had.Add(field); }
        }
        OptionItem.ForgetAll();
        AddOnRoleOptions.Clear();
        AddOnBuffAssign.Clear();
        AddOnDebuffAssign.Clear();
        OverrideTasksData.AllData.Clear();
        SoloWinOption.AllData.Clear();
        OverrideKilldistance.AllData.Clear();
        RoleAddAddons.AllData.Clear();
        InitialKillCooldown.Forget();
        SettingsUI.PresetStore.ForgetKeys();
        IsLoaded = false;
        Load();
        var lost = had.Where(f => f.GetValue(null) == null).Select(f => $"{f.DeclaringType.Name}.{f.Name}").ToArray();
        if (lost.Length > 0) Logger.Error($"作り直されなかった設定があります ({lost.Length}): {string.Join(", ", lost)}", "Options");
        Logger.Info($"設定を作り直しました {watch.ElapsedMilliseconds}ms ({OptionItem.AllOptions.Count} 個)", "Options");
    }
    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.Start)), HarmonyPostfix]
    public static void WaitOptionsLoad()
    {
        Logger.Info("Options.Load End", "Options");
    }

    public static OptionItem GameMode;
    public static CustomGameMode CurrentGameMode => GameMode == null ? CustomGameMode.Standard : gameModeIds[System.Math.Clamp(GameMode.GetValue(), 0, gameModeIds.Length - 1)];
    static readonly CustomGameMode[] gameModeIds =
    {
        CustomGameMode.Standard, CustomGameMode.TaskBattle, CustomGameMode.SuddenDeath,
    };

    public static readonly string[] gameModes =
    {
         "Standard", "TaskBattle", "SuddenDeath",
    };

    // MapActive
    // 反転スケルドの決まりはスケルドの設定を使う
    public static bool IsActiveSkeld => AddedTheSkeld?.GetValue() == 1 || AddedDleks?.GetValue() == 1 || Main.NormalOptions == null || GameMap.IsSkeld;
    public static bool IsActiveMiraHQ => AddedMiraHQ?.GetValue() == 1 || Main.NormalOptions == null || GameMap.Current == MapNames.MiraHQ;
    public static bool IsActivePolus => AddedPolus?.GetValue() == 1 || Main.NormalOptions == null || GameMap.Current == MapNames.Polus;
    public static bool IsActiveAirship => AddedTheAirship?.GetValue() == 1 || Main.NormalOptions == null || GameMap.Current == MapNames.Airship;
    public static bool IsActiveFungle => AddedTheFungle?.GetValue() == 1 || Main.NormalOptions == null || GameMap.Current == MapNames.Fungle;

    public static Dictionary<CustomRoles, OptionItem> CustomRoleCounts;
    public static Dictionary<CustomRoles, IntegerOptionItem> CustomRoleSpawnChances;
    public static readonly string[] rates =
    {
        "Rate0",  "Rate5",  "Rate10", "Rate20", "Rate30", "Rate40",
        "Rate50", "Rate60", "Rate70", "Rate80", "Rate90", "Rate100",
    };

    public static Dictionary<(CustomRoles, CustomRoles), OptionItem> AddOnRoleOptions = new();
    public static Dictionary<CustomRoles, OptionItem> AddOnBuffAssign = new();
    public static Dictionary<CustomRoles, OptionItem> AddOnDebuffAssign = new();

    public static OptionItem EnableGM;
    public static float DefaultKillCooldown = Main.NormalOptions?.KillCooldown ?? 20;
    public static OptionItem DefaultShapeshiftCooldown;
    public static OptionItem ImpostorOperateVisibility;
    public static OptionItem CanMakeMadmateCount;
    public static OptionItem MadmateCanFixLightsOut;
    public static OptionItem MadmateCanFixComms;
    public static OptionItem MadmateHasImpostorVision;
    public static OptionItem MadmateCanSeeKillFlash;
    public static OptionItem MadmateCanSeeOtherVotes;
    public static OptionItem MadmateCanSeeDeathReason;
    public static OptionItem MadmateRevengeCrewmate;
    public static OptionItem MadmateVentCooldown;
    public static OptionItem MadmateVentMaxTime;

    public static OptionItem KillFlashDuration;
    public static OptionItem GuardShieldArt;

    // 本編のかくれんぼ (/mode hns) の決まり
    public static OptionItem VanillaHnsSeekers;
    public static OptionItem VanillaHnsTimeOnKill;
    public static OptionItem VanillaHnsSeekerRole;
    public static OptionItem VanillaHnsAbilityDuration;
    public static OptionItem VanillaHnsAbilityCooldown;
    public static OptionItem VanillaHnsGhostGuard;
    public static OptionItem VanillaHnsGuardDuration;
    public static OptionItem VanillaHnsGuardCooldown;
    public static OptionItem VanillaHnsHiddenSeeker;
    public static OptionItem VanillaHnsCatch;
    public static OptionItem VanillaHnsCatchGrace;
    public static OptionItem VanillaHnsCatchCooldown;
    public static OptionItem VanillaHnsThawTime;
    public static OptionItem VanillaHnsIceLife;
    public static OptionItem VanillaHnsRescueSpeed;
    public static OptionItem VanillaHnsRescueTime;
    public static OptionItem VanillaHnsDash;
    public static OptionItem VanillaHnsDashSpeed;
    public static OptionItem VanillaHnsDashDuration;
    public static OptionItem VanillaHnsDashTiredSpeed;
    public static OptionItem VanillaHnsDashTired;
    public static OptionItem VanillaHnsDashCooldown;
    public static OptionItem VanillaHnsLastSpeed;
    public static OptionItem VanillaHnsRise;
    public static OptionItem VanillaHnsRiseCount;
    public static OptionItem VanillaHnsFury;
    public static OptionItem VanillaHnsFuryDuration;
    public static OptionItem VanillaHnsFuryCost;
    public static OptionItem VanillaHnsMimicDuration;
    public static OptionItem VanillaHnsMimicCooldown;
    public static OptionItem VanillaHnsMimicUses;
    public static OptionItem FlashlightMode;
    public static OptionItem FlashlightCrewSize;
    public static OptionItem FlashlightImpostorSize;

    public static OptionItem DisableTasks;

    public static OptionItem MapOption_Skeld;
    public static OptionItem MapOption_MiraHQ;
    public static OptionItem MapOption_Polus;
    public static OptionItem MapOption_Airship;
    public static OptionItem MapOption_Fungle;

    public static OptionItem DisableDevices_Skeld;
    public static OptionItem DisableAdmin_Skeld;
    public static OptionItem DisableCamera_Skeld;
    public static OptionItem DisableDevices_MiraHQ;
    public static OptionItem DisableAdmin_MiraHQ;
    public static OptionItem DisableDoorLog_MiraHQ;
    public static OptionItem DisableDevices_Polus;
    public static OptionItem DisableAdmin_Polus;
    public static OptionItem DisableCamera_Polus;
    public static OptionItem DisableVital_Polus;
    public static OptionItem DisableDevices_Airship;
    public static OptionItem DisableCockpitAdmin_Airship;
    public static OptionItem DisableRecordsAdmin_Airship;
    public static OptionItem DisableCamera_Airship;
    public static OptionItem DisableVital_Airship;
    public static OptionItem DisableDevices_Fungle;
    public static OptionItem DisableVital_Fungle;
    public static OptionItem DisableDevicesIgnoreConditions;
    public static OptionItem DisableDevicesIgnoreImpostors;
    public static OptionItem DisableDevicesIgnoreMadmates;
    public static OptionItem DisableDevicesIgnoreNeutrals;
    public static OptionItem DisableDevicesIgnoreCrewmates;
    public static OptionItem DisableDevicesIgnoreAfterAnyoneDied;

    public static OptionItem RandomMapsMode;
    public static OptionItem ShowNextSpawn;
    public static OptionItem AddedTheSkeld;
    public static OptionItem AddedMiraHQ;
    public static OptionItem AddedDleks;
    public static OptionItem AddedPolus;
    public static OptionItem AddedTheAirship;
    public static OptionItem AddedTheFungle;

    public static OptionItem RandomSpawn_Skeld;
    public static OptionItem RandomSpawn_MiraHQ;
    public static OptionItem RandomSpawn_Polus;
    public static OptionItem RandomSpawn_Airship;
    public static OptionItem RandomSpawn_Fungle;
    public static OptionItem AdditionalSpawn_Skeld;
    public static OptionItem AdditionalSpawn_MiraHQ;
    public static OptionItem AdditionalSpawn_Polus;
    public static OptionItem AdditionalSpawn_AirshipTAKADA;
    public static OptionItem AdditionalSpawn_Fungle;
    public static OptionItem DisableNearButton_Skeld;
    public static OptionItem DisableNearButton_MiraHQ;
    public static OptionItem DisableNearButton_Polus;
    public static OptionItem DisableNearButton_Airship;
    public static OptionItem DisableNearButton_Fungle;
    public static OptionItem FirstFixedSpawn_Skeld;
    public static OptionItem FirstFixedSpawn_MiraHQ;
    public static OptionItem FirstFixedSpawn_Polus;
    public static OptionItem FirstFixedSpawn_Fungle;
    public static OptionItem CustomSpawn_Skeld;
    public static OptionItem CustomSpawnOnly_Skeld;
    public static OptionItem CustomSpawn_MiraHQ;
    public static OptionItem CustomSpawnOnly_MiraHQ;
    public static OptionItem CustomSpawn_Polus;
    public static OptionItem CustomSpawnOnly_Polus;
    public static OptionItem CustomSpawn_Airship;
    public static OptionItem CustomSpawnOnly_Airship;
    public static OptionItem CustomSpawn_Fungle;
    public static OptionItem CustomSpawnOnly_Fungle;

    public static OptionItem VoteMode;
    public static OptionItem WhenSkipVote;
    public static OptionItem WhenSkipVoteIgnoreFirstMeeting;
    public static OptionItem WhenSkipVoteIgnoreNoDeadBody;
    public static OptionItem WhenSkipVoteIgnoreEmergency;
    public static OptionItem WhenNonVote;
    public static OptionItem WhenTie;
    public static readonly string[] voteModes =
    {
        "Default", "Suicide", "SelfVote", "Skip"
    };
    public static readonly string[] tieModes =
    {
        "TieMode.Default", "TieMode.All", "TieMode.Random"
    };
    public static VoteMode GetWhenSkipVote() => (VoteMode)WhenSkipVote.GetValue();
    public static VoteMode GetWhenNonVote() => (VoteMode)WhenNonVote.GetValue();

    public static OptionItem SyncButtonMode;
    public static OptionItem SyncedButtonCount;
    public static int UsedButtonCount = 0;

    public static OptionItem AllAliveMeeting;
    public static OptionItem AllAliveMeetingTime;

    public static OptionItem AdditionalEmergencyCooldown;
    public static OptionItem AdditionalEmergencyCooldownThreshold;
    public static OptionItem AdditionalEmergencyCooldownTime;

    public static OptionItem LadderDeath;
    public static OptionItem LadderDeathChance;


    public static OptionItem SabotageTimeControl_Skeld;
    public static OptionItem SkeldReactorTimeLimit;
    public static OptionItem SkeldO2TimeLimit;
    public static OptionItem SabotageTimeControl_MiraHQ;
    public static OptionItem MiraHQReactorTimeLimit;
    public static OptionItem MiraHQO2TimeLimit;
    public static OptionItem SabotageTimeControl_Polus;
    public static OptionItem SabotageTimeControl_Airship;
    public static OptionItem SabotageTimeControl_Fungle;
    public static OptionItem PolusReactorTimeLimit;
    public static OptionItem AirshipReactorTimeLimit;
    public static OptionItem FungleReactorTimeLimit;
    public static OptionItem FungleMushroomMixupDuration;

    public static OptionItem ModifySabotageCooldown;
    public static OptionItem SabotageCooldown;

    public static OptionItem LightsOutSpecialSettings_Airship;
    public static OptionItem DisableAirshipViewingDeckLightsPanel;
    public static OptionItem DisableAirshipGapRoomLightsPanel;
    public static OptionItem DisableAirshipCargoLightsPanel;
    public static OptionItem BlockDisturbancesToSwitches;
    public static OptionItem DisableButtonInMushroomMixup;

    public static OptionItem ResetDoorsEveryTurns_Polus;
    public static OptionItem ResetDoorsEveryTurns_Airship;
    public static OptionItem ResetDoorsEveryTurns_Fungle;
    public static OptionItem DoorsResetMode_Polus;
    public static OptionItem DoorsResetMode_Airship;
    public static OptionItem DoorsResetMode_Fungle;

    public static OptionItem AirShipVariableElectrical;
    public static OptionItem DisableAirshipMovingPlatform;
    public static OptionItem FungleCanUseZipline;
    public static OptionItem FungleCanUseZiplineFromTop;
    public static OptionItem FungleCanUseZiplineFromUnder;
    public static OptionItem FungleCanSporeTrigger;

    public static OptionItem FixFirstKillCooldown;
    public static OptionItem DisableTaskWin;
    public static OptionItem GhostCantSeeOtherRoles;
    public static OptionItem GhostCantSeeOtherTasks;
    public static OptionItem GhostCantSeeOtherVotes;
    public static OptionItem GhostCanSeeOtherTeams;
    public static OptionItem GhostCanSeeDeathReason;
    public static OptionItem GhostIgnoreTasks;
    public static OptionItem CommsCamouflage;
    public static OptionItem DisableSabotage;
    public static OptionItem DisableSabotageReactor;
    public static OptionItem DisableSabotageO2;
    public static OptionItem DisableSabotageLights;
    public static OptionItem DisableSabotageComms;
    public static OptionItem DisableSabotageMushroom;
    public static OptionItem DisableSabotageDoors;
    public static OptionItem DoorSabotageDuration;
    public static OptionItem DoorSabotageGrace;
    public static OptionItem DeadImpostorCannotSabotage;

    public static OptionItem SkinControle;
    public static OptionItem NoHat;
    public static OptionItem NoFullFaceHat;
    public static OptionItem NoSkin;
    public static OptionItem NoVisor;
    public static OptionItem NoPet;
    public static OptionItem NoDuplicateHat;
    public static OptionItem NoDuplicateSkin;

    public static OptionItem NoGameEnd;
    public static OptionItem NoGameEndByCount;
    public static OptionItem NoGameEndByTask;
    public static OptionItem NoGameEndBySabotage;
    public static OptionItem NoGameEndByRole;
    public static OptionItem AutoDisplayLastResult;
    public static OptionItem WelcomeMessage;
    public static OptionItem WelcomeMessageDelay;
    public static OptionItem RoomRulesOnJoin;
    public static OptionItem PresetDescriptionOnChange;
    public static OptionItem RoomRulesNeedAgree;
    public static OptionItem ReadyCheck;
    public static OptionItem LobbyShapeshift;
    public static OptionItem LobbyShapeshiftTarget;
    public static OptionItem LobbyShapeshiftDuration;
    public static OptionItem ReadyByArea;
    public static OptionItem ReadyAreaSide;
    public static OptionItem ReadyAreaSize;
    public static OptionItem ReadyByCommand;
    public static OptionItem ReadyAutoStart;
    public static OptionItem ReadyAutoStartMinPlayers;
    public static OptionItem ReadyAutoStartDelay;
    public static OptionItem AutoDisplayKillLog;
    public static OptionItem SuffixMode;
    public static OptionItem VoiceChatToolSupport;
    public static OptionItem BlackoutAutoRescue;
    public static OptionItem HideGameSettings;
    public static OptionItem NameChangeMode;
    public static OptionItem ChangeNameToRoleInfo;
    public static OptionItem RoleAssigningAlgorithm;

    public static OptionItem ApplyDenyNameList;
    public static OptionItem HideLobbyCommands;
    public static OptionItem HideMeetingCommands;
    public static OptionItem KickPlayerFriendCodeNotExist;
    public static OptionItem ApplyBanList;
    public static OptionItem AntiCheat;
    public static OptionItem CheaterAutoBan;
    public static OptionItem CheatLobbyKill;
    public static OptionItem CheatIllegalRpc;

    // TOH_Y機能
    // 会議収集理由表示
    public static OptionItem ShowReportReason;
    public static OptionItem ExileScreenMode;
    public static OptionItem ExileScreenShowKillers;
    public static OptionItem ShowRevengeTarget;
    public static OptionItem ShowRoleInfoAtFirstMeeting;
    public static OptionItem RevengeNeutral;
    public static OptionItem RevengeMadByImpostor;
    public static OptionItem RevengeImpostorByImpostor;

    public static OptionItem HostGhostIgnoreTasks;
    public static OptionItem ChangeIntro;
    public static OptionItem DisplayTeamMark;
    public static OptionItem AddonShow;
    public static readonly string[] addonShowModes =
    {
        "addonShowModes.Default", "addonShowModes.All", "addonShowModes.TOH"
    };
    public static AddonShowMode GetAddonShowModes() => (AddonShowMode)AddonShow.GetValue();
    public static readonly string[] nameChangeModes =
    {
        "nameChangeMode.None", "nameChangeMode.Crew", "nameChangeMode.Color"
    };
    public static NameChange GetNameChangeModes() => (NameChange)NameChangeMode.GetValue();

    public static readonly string[] suffixModes =
    {
        "SuffixMode.None",
        "SuffixMode.Version",
        "SuffixMode.Streaming",
        "SuffixMode.Recording",
        "SuffixMode.RoomHost",
        "SuffixMode.OriginalName"
    };
    public static readonly string[] RoleAssigningAlgorithms =
    {
        "RoleAssigningAlgorithm.Default",
        "RoleAssigningAlgorithm.NetRandom",
        "RoleAssigningAlgorithm.HashRandom",
        "RoleAssigningAlgorithm.Xorshift",
        "RoleAssigningAlgorithm.MersenneTwister",
    };
    public static SuffixModes GetSuffixMode()
    {
        return (SuffixModes)SuffixMode.GetValue();
    }

    public static OptionItem SyncColorModeSelect;
    public static readonly string[] SelectSyncColorMode =
    {
        "None", "Clone", "fif_fif", "ThreeCornered", "Twin"
    };
    public static OptionItem SCM_NothingMeetingNameColor;
    public static OptionItem SCM_RestoredDeadPlayer;

    public static bool IsSyncColorMode => GetSyncColorMode() != SyncColorMode.None;
    public static SyncColorMode GetSyncColorMode() => (SyncColorMode)SyncColorModeSelect.GetValue();

    public static bool IsLoaded = false;
    public static int GetRoleCount(CustomRoles role)
    {
        return GetRoleChance(role) == 0 ? 0 : CustomRoleCounts.TryGetValue(role, out var option) ? option.GetInt() : 0;
    }

    public static int GetRoleChance(CustomRoles role)
    {
        return RoleSet.Has(role) && CustomRoleSpawnChances.TryGetValue(role, out var option) ? option.GetInt() : 0;
    }
    public static void Load()
    {

        // ゲームモード
        // 選択肢の並びを変えた時は、保存済みの番号が別のモードを指さないよう鍵の名前を替える
        GameMode = StringOptionItem.Create("GameMode", gameModes, 0, TabGroup.ModMainSettings, false)
            .SetKeyName("GameMode2")
            .SetColor(new Color32(204, 204, 0, 255))
            .SetHeader(true)
            .SetGameMode(CustomGameMode.All);
        RoleSet.Setup();

        OptionItem.CreatingFeatures = true;
        HideGameSettings = StringOptionItem.Create("HideGameSettings", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Color.gray);
        OptionItem.CreatingFeatures = false;

        #region 役職・詳細設定
        CustomRoleCounts = new();
        CustomRoleSpawnChances = new();

        var sortedRoleInfo = CustomRoleManager.AllRolesInfo.Values.OrderBy(role => role.ConfigId);
        EnableGM = StringOptionItem.Create("EnableGM", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(new Color32(255, 91, 112, 255))
            .SetHeader(true, Translator.GetString("GM"))
            .SetGameMode(CustomGameMode.All);
        GmOptions.Setup(EnableGM);

        if (Main.IsHalloween)
        {
            JackOLantern.SetupRoleOptions();
            JackOLantern.RoleInfo.OptionCreator?.Invoke();
        }

        sortedRoleInfo.Where(role => role.RoleName.IsNewRole()).Do(info =>
        {
            SetupRoleOptions(info);
            info.OptionCreator?.Invoke();
            WinPriority.EnsureOption(info);
            InitialKillCooldown.CreateOption(info);
        });
        sortedRoleInfo.Where(role => !role.RoleName.IsDontShowOptionRole() && !role.RoleName.IsNewRole()).Do(info =>
        {
            SetupRoleOptions(info);
            info.OptionCreator?.Invoke();
            WinPriority.EnsureOption(info);
            InitialKillCooldown.CreateOption(info);
        });

        TextOptionItem.Create("Head.CommonImpostor", TabGroup.ImpostorRoles);
        DefaultShapeshiftCooldown = FloatOptionItem.Create("DefaultShapeshiftCooldown", new(5f, 999f, 5f), 15f, TabGroup.ImpostorRoles, false)
            .SetValueFormat(OptionFormat.Seconds);
        ImpostorOperateVisibility = StringOptionItem.Create("ImpostorOperateVisibility", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ImpostorRoles, false);

        CanMakeMadmateCount = IntegerOptionItem.Create("CanMakeMadmateCount", new(0, 15, 1), 0, TabGroup.MadmateRoles, false)
            .SetColor(Palette.ImpostorRed)
            .SetHeader(true, Translator.GetString("SKMadmateInfo"))
            .SetValueFormat(OptionFormat.Players);
        MadmateRevengeCrewmate = StringOptionItem.Create("MadmateExileCrewmate", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.MadmateRoles, false).SetParent(CanMakeMadmateCount).SetGameMode(CustomGameMode.Standard).SetTopic(OptionTopic.Meeting);

        SetupHamoMadmateOptions();

        TextOptionItem.Create("Head.CommonMadmate", TabGroup.MadmateRoles);
        MadmateVentCooldown = FloatOptionItem.Create("MadmateVentCooldown", new(0f, 180f, 5f), 0f, TabGroup.MadmateRoles, false)
            .SetValueFormat(OptionFormat.Seconds);
        MadmateVentMaxTime = FloatOptionItem.Create("MadmateVentMaxTime", new(0f, 180f, 5f), 0f, TabGroup.MadmateRoles, false)
            .SetValueFormat(OptionFormat.Seconds);
        // 視界・票の見え方・キルフラッシュ・死因はサイドキックに限らず全部のマッドメイトに効くので、共通の欄に置く
        MadmateHasImpostorVision = StringOptionItem.Create("MadmateHasImpostorVision", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.MadmateRoles, false).SetGameMode(CustomGameMode.Standard);
        MadmateCanSeeOtherVotes = StringOptionItem.Create("MadmateCanSeeOtherVotes", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.MadmateRoles, false).SetGameMode(CustomGameMode.Standard).SetTopic(OptionTopic.Meeting);
        // 前はサイドキックの人数の下にあり、人数が 0 だとほかのマッドメイト (マッド側のシュレディンガーの猫など) にも効かなかった。保存した値が消えないよう、キーは前のまま
        MadmateCanFixLightsOut = StringOptionItem.Create("MadmateCanFixLightsOut", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.MadmateRoles, false).SetKeyName("CanMakeMadmateCount/MadmateCanFixLightsOut").SetGameMode(CustomGameMode.Standard).SetTopic(OptionTopic.Sabotage);
        MadmateCanFixComms = StringOptionItem.Create("MadmateCanFixComms", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.MadmateRoles, false).SetKeyName("CanMakeMadmateCount/MadmateCanFixComms").SetGameMode(CustomGameMode.Standard).SetTopic(OptionTopic.Sabotage);
        MadmateCanSeeKillFlash = StringOptionItem.Create("MadmateCanSeeKillFlash", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.MadmateRoles, false).SetKeyName("CanMakeMadmateCount/MadmateCanSeeKillFlash").SetGameMode(CustomGameMode.Standard);
        MadmateCanSeeDeathReason = StringOptionItem.Create("MadmateCanSeeDeathReason", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.MadmateRoles, false).SetKeyName("CanMakeMadmateCount/MadmateCanSeeDeathReason").SetGameMode(CustomGameMode.Standard);
        SetupHamoCommonMadmateOptions();

        //TextOptionItem.Create("Head.NewAddOn", TabGroup.Addons).SetColor(Color.green);

        TextOptionItem.Create("Head.ImpostorAddOn", TabGroup.Addons).SetColor(Palette.ImpostorRed);
        AddOnList.SetupOptions(AddOnGroup.Impostor);

        TextOptionItem.Create("Head.CrewmateAddOn", TabGroup.Addons).SetColor(Palette.CrewmateBlue);
        AddOnList.SetupOptions(AddOnGroup.Crewmate);

        TextOptionItem.Create("Head.NeutralAddOn", TabGroup.Addons).SetColor(Palette.Orange);
        AddOnList.SetupOptions(AddOnGroup.Neutral);

        TextOptionItem.Create("Head.BuffAddOn", TabGroup.Addons).SetColor(Color.yellow);
        AddOnList.SetupOptions(AddOnGroup.Buff);

        TextOptionItem.Create("Head.DebuffAddOn", TabGroup.Addons).SetColor(Palette.Purple);
        AddOnList.SetupOptions(AddOnGroup.Debuff);

        TextOptionItem.Create("Head.GhostRole", TabGroup.GhostRoles).SetColor(new Color32(140, 160, 200, 255));
        AddOnList.SetupOptions(AddOnGroup.Ghost);
        #endregion

        TextOptionItem.Create("Head.RoleAssign", TabGroup.ModMainSettings).SetColor(Palette.LightBlue);
        // ここから役職の共通設定までは機能の設定 (設定一覧の「機能」の欄に出す)
        OptionItem.CreatingFeatures = true;
        RoleAssigningAlgorithm = StringOptionItem.Create("RoleAssigningAlgorithm", RoleAssigningAlgorithms, 0, TabGroup.ModMainSettings, true)
            .RegisterUpdateValueEvent((object obj, OptionItem.UpdateValueEventArgs args) => IRandom.SetInstanceById(args.CurrentValue))
            .SetGameMode(CustomGameMode.All)
            .SetColor(Palette.LightBlue);
        RoleAssignManager.SetupOptionItem();

        SetupHamoModeOptions();
        // 本編のかくれんぼ (/mode hns) の決まり。本編の勝敗のまま、鬼の人数・残り時間・鬼と死んだ隠れる側の役職を変える
        VanillaHnsSeekers = IntegerOptionItem.Create("VanillaHnsSeekers", new(1, 5, 1), 1, TabGroup.ModMainSettings, false)
            .SetHeader(true)
            .SetColor(Color.cyan)
            .SetValueFormat(OptionFormat.Players)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsTimeOnKill = IntegerOptionItem.Create("VanillaHnsTimeOnKill", new(-30, 30, 5), 0, TabGroup.ModMainSettings, false)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        // 本編のかくれんぼでは役職の能力の秒数が客の手元で 1 秒に決まるので、長さと待ち時間はホストが数える (Core/Modes/VanillaHnsAbilities)
        VanillaHnsSeekerRole = StringOptionItem.Create("VanillaHnsSeekerRole", new string[] { "VanillaHnsRole.Default", "Shapeshifter", "Phantom" }, 0, TabGroup.ModMainSettings, false)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsAbilityDuration = IntegerOptionItem.Create("VanillaHnsAbilityDuration", new(3, 30, 1), 10, TabGroup.ModMainSettings, false).SetParent(VanillaHnsSeekerRole)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsAbilityCooldown = IntegerOptionItem.Create("VanillaHnsAbilityCooldown", new(5, 60, 5), 20, TabGroup.ModMainSettings, false).SetParent(VanillaHnsSeekerRole)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsGhostGuard = StringOptionItem.Create("VanillaHnsGhostGuard", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsGuardDuration = IntegerOptionItem.Create("VanillaHnsGuardDuration", new(3, 30, 1), 10, TabGroup.ModMainSettings, false).SetParent(VanillaHnsGhostGuard)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsGuardCooldown = IntegerOptionItem.Create("VanillaHnsGuardCooldown", new(5, 60, 5), 30, TabGroup.ModMainSettings, false).SetParent(VanillaHnsGhostGuard)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        // 鬼の正体を隠れる側から隠す (Core/Modes/VanillaHnsHiddenSeeker)
        VanillaHnsHiddenSeeker = BooleanOptionItem.Create("VanillaHnsHiddenSeeker", false, TabGroup.ModMainSettings, false)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        // 捕まえた時の決まり・死者のよみがえり・鬼の本気 (Core/Modes の VanillaHnsCatch・VanillaHnsRise・VanillaHnsFury)
        VanillaHnsCatch = StringOptionItem.Create("VanillaHnsCatch", new string[] { "VanillaHnsCatch.Kill", "VanillaHnsCatch.Spread", "VanillaHnsCatch.Tag", "VanillaHnsCatch.Freeze" }, 0, TabGroup.ModMainSettings, false)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsCatchCooldown = IntegerOptionItem.Create("VanillaHnsCatchCooldown", new(0, 15, 1), 3, TabGroup.ModMainSettings, false).SetParent(VanillaHnsCatch)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        // 氷鬼 (VanillaHnsFreeze)
        VanillaHnsThawTime = IntegerOptionItem.Create("VanillaHnsThawTime", new(1, 10, 1), 3, TabGroup.ModMainSettings, false).SetParent(VanillaHnsCatch)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsIceLife = IntegerOptionItem.Create("VanillaHnsIceLife", new(0, 90, 5), 30, TabGroup.ModMainSettings, false).SetParent(VanillaHnsCatch)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsRescueSpeed = IntegerOptionItem.Create("VanillaHnsRescueSpeed", new(100, 200, 10), 130, TabGroup.ModMainSettings, false).SetParent(VanillaHnsCatch)
            .SetValueFormat(OptionFormat.Percent)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsRescueTime = IntegerOptionItem.Create("VanillaHnsRescueTime", new(1, 15, 1), 4, TabGroup.ModMainSettings, false).SetParent(VanillaHnsCatch)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsCatchGrace = IntegerOptionItem.Create("VanillaHnsCatchGrace", new(2, 15, 1), 5, TabGroup.ModMainSettings, false)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsRise = BooleanOptionItem.Create("VanillaHnsRise", false, TabGroup.ModMainSettings, false)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsRiseCount = IntegerOptionItem.Create("VanillaHnsRiseCount", new(1, 15, 1), 2, TabGroup.ModMainSettings, false).SetParent(VanillaHnsRise)
            .SetValueFormat(OptionFormat.Players)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsFury = BooleanOptionItem.Create("VanillaHnsFury", false, TabGroup.ModMainSettings, false)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsFuryDuration = IntegerOptionItem.Create("VanillaHnsFuryDuration", new(5, 60, 5), 15, TabGroup.ModMainSettings, false).SetParent(VanillaHnsFury)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsFuryCost = IntegerOptionItem.Create("VanillaHnsFuryCost", new(0, 60, 5), 20, TabGroup.ModMainSettings, false).SetParent(VanillaHnsFury)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        // 足の速さ (VanillaHnsDash)
        VanillaHnsDash = BooleanOptionItem.Create("VanillaHnsDash", false, TabGroup.ModMainSettings, false)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsDashSpeed = IntegerOptionItem.Create("VanillaHnsDashSpeed", new(110, 200, 10), 150, TabGroup.ModMainSettings, false).SetParent(VanillaHnsDash)
            .SetValueFormat(OptionFormat.Percent)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsDashDuration = IntegerOptionItem.Create("VanillaHnsDashDuration", new(1, 10, 1), 3, TabGroup.ModMainSettings, false).SetParent(VanillaHnsDash)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsDashTiredSpeed = IntegerOptionItem.Create("VanillaHnsDashTiredSpeed", new(40, 100, 10), 70, TabGroup.ModMainSettings, false).SetParent(VanillaHnsDash)
            .SetValueFormat(OptionFormat.Percent)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsDashTired = IntegerOptionItem.Create("VanillaHnsDashTired", new(0, 10, 1), 3, TabGroup.ModMainSettings, false).SetParent(VanillaHnsDash)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsDashCooldown = IntegerOptionItem.Create("VanillaHnsDashCooldown", new(5, 60, 5), 20, TabGroup.ModMainSettings, false).SetParent(VanillaHnsDash)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsLastSpeed = IntegerOptionItem.Create("VanillaHnsLastSpeed", new(100, 200, 10), 100, TabGroup.ModMainSettings, false)
            .SetValueFormat(OptionFormat.Percent)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        // 本編のかくれんぼで隠れる側に載せる役職 (Core/Modes/VanillaHideAndSeekRoles)
        SetupRoleOptions(TabGroup.ModMainSettings, CustomRoles.HASFox, customGameMode: CustomGameMode.VanillaHideAndSeek);
        SetupRoleOptions(TabGroup.ModMainSettings, CustomRoles.HASTroll, customGameMode: CustomGameMode.VanillaHideAndSeek);
        SetupRoleOptions(TabGroup.ModMainSettings, CustomRoles.HASPortalMaker, customGameMode: CustomGameMode.VanillaHideAndSeek);
        SetupRoleOptions(TabGroup.ModMainSettings, CustomRoles.HASMimic, customGameMode: CustomGameMode.VanillaHideAndSeek);
        VanillaHnsMimicDuration = IntegerOptionItem.Create("VanillaHnsMimicDuration", new(3, 20, 1), 8, TabGroup.ModMainSettings, false).SetParent(CustomRoleSpawnChances[CustomRoles.HASMimic])
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsMimicCooldown = IntegerOptionItem.Create("VanillaHnsMimicCooldown", new(5, 60, 5), 20, TabGroup.ModMainSettings, false).SetParent(CustomRoleSpawnChances[CustomRoles.HASMimic])
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);
        VanillaHnsMimicUses = IntegerOptionItem.Create("VanillaHnsMimicUses", new(1, 10, 1), 2, TabGroup.ModMainSettings, false).SetParent(CustomRoleSpawnChances[CustomRoles.HASMimic])
            .SetValueFormat(OptionFormat.Times)
            .SetGameMode(CustomGameMode.VanillaHideAndSeek);

        // CC: 今の試合開始の流れ (StandardIntroHelper) に載っておらず、客にイントロが届かず暗転するので選べないままにする
        //CatchCat.Option.SetupCustomOption();

        TextOptionItem.Create("Head.Map", TabGroup.ModMainSettings).SetColor(Palette.Orange).SetGameMode(CustomGameMode.All);
        // 始まる場所をばらばらにするマップで、次に出る場所を会議中に本人へ知らせる (Patches/RandomSpawnPatch)
        ShowNextSpawn = BooleanOptionItem.Create("ShowNextSpawn", false, TabGroup.ModMainSettings, false).SetGameMode(CustomGameMode.All);
        /**************** SKELD ****************/
        MapOption_Skeld = StringOptionItem.Create("MapOption_Skeld", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Palette.Orange)
            .SetGameMode(CustomGameMode.All);
        RandomSpawn_Skeld = StringOptionItem.Create("RandomSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Skeld)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All);
        AdditionalSpawn_Skeld = StringOptionItem.Create("AdditionalSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_Skeld)
            .SetGameMode(CustomGameMode.All);
        DisableNearButton_Skeld = StringOptionItem.Create("DisableNearButton", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_Skeld)
            .SetGameMode(CustomGameMode.All);
        CustomSpawn_Skeld = StringOptionItem.Create("CustomSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_Skeld)
            .SetGameMode(CustomGameMode.All);
        CustomSpawnOnly_Skeld = StringOptionItem.Create("CustomSpawnOnly", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(CustomSpawn_Skeld)
            .SetGameMode(CustomGameMode.All);
        FirstFixedSpawn_Skeld = StringOptionItem.Create("FirstFixedSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_Skeld)
            .SetGameMode(CustomGameMode.All);
        DisableDevices_Skeld = StringOptionItem.Create("DisableDevices", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Skeld)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All);
        DisableAdmin_Skeld = StringOptionItem.Create("DisableAdmin", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableDevices_Skeld).SetGameMode(CustomGameMode.All);
        DisableCamera_Skeld = StringOptionItem.Create("DisableCamera", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableDevices_Skeld).SetGameMode(CustomGameMode.All);
        SabotageTimeControl_Skeld = StringOptionItem.Create("SabotageTimeControl", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Skeld)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.Sabotage);
        SkeldReactorTimeLimit = FloatOptionItem.Create("ReactorTimeLimit", new(1f, 60f, 1f), 30f, TabGroup.ModMainSettings, false).SetParent(SabotageTimeControl_Skeld)
            .SetValueFormat(OptionFormat.Seconds).SetGameMode(CustomGameMode.All);
        SkeldO2TimeLimit = FloatOptionItem.Create("O2TimeLimit", new(1f, 60f, 1f), 30f, TabGroup.ModMainSettings, false).SetParent(SabotageTimeControl_Skeld)
            .SetValueFormat(OptionFormat.Seconds).SetGameMode(CustomGameMode.All);

        /**************** MIRA HQ ****************/
        MapOption_MiraHQ = StringOptionItem.Create("MapOption_MiraHQ", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Palette.Orange)
            .SetGameMode(CustomGameMode.All);
        RandomSpawn_MiraHQ = StringOptionItem.Create("RandomSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_MiraHQ)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All);
        AdditionalSpawn_MiraHQ = StringOptionItem.Create("AdditionalSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_MiraHQ)
            .SetGameMode(CustomGameMode.All);
        DisableNearButton_MiraHQ = StringOptionItem.Create("DisableNearButton", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_MiraHQ)
            .SetGameMode(CustomGameMode.All);
        CustomSpawn_MiraHQ = StringOptionItem.Create("CustomSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_MiraHQ)
            .SetGameMode(CustomGameMode.All);
        CustomSpawnOnly_MiraHQ = StringOptionItem.Create("CustomSpawnOnly", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(CustomSpawn_MiraHQ)
            .SetGameMode(CustomGameMode.All);
        FirstFixedSpawn_MiraHQ = StringOptionItem.Create("FirstFixedSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_MiraHQ)
            .SetGameMode(CustomGameMode.All);
        DisableDevices_MiraHQ = StringOptionItem.Create("DisableDevices", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_MiraHQ)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All);
        DisableAdmin_MiraHQ = StringOptionItem.Create("DisableAdmin", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableDevices_MiraHQ).SetGameMode(CustomGameMode.All);
        DisableDoorLog_MiraHQ = StringOptionItem.Create("DisableMiraHQDoorLog", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableDevices_MiraHQ).SetGameMode(CustomGameMode.All);
        SabotageTimeControl_MiraHQ = StringOptionItem.Create("SabotageTimeControl", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_MiraHQ)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.Sabotage);
        MiraHQReactorTimeLimit = FloatOptionItem.Create("ReactorTimeLimit", new(1f, 60f, 1f), 45f, TabGroup.ModMainSettings, false).SetParent(SabotageTimeControl_MiraHQ)
            .SetValueFormat(OptionFormat.Seconds).SetGameMode(CustomGameMode.All);
        MiraHQO2TimeLimit = FloatOptionItem.Create("O2TimeLimit", new(1f, 60f, 1f), 45f, TabGroup.ModMainSettings, false).SetParent(SabotageTimeControl_MiraHQ)
            .SetValueFormat(OptionFormat.Seconds).SetGameMode(CustomGameMode.All);

        /**************** POLUS ****************/
        MapOption_Polus = StringOptionItem.Create("MapOption_Polus", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Palette.Orange)
            .SetGameMode(CustomGameMode.All);
        RandomSpawn_Polus = StringOptionItem.Create("RandomSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Polus)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All);
        AdditionalSpawn_Polus = StringOptionItem.Create("AdditionalSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_Polus)
            .SetGameMode(CustomGameMode.All);
        DisableNearButton_Polus = StringOptionItem.Create("DisableNearButton", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_Polus)
            .SetGameMode(CustomGameMode.All);
        CustomSpawn_Polus = StringOptionItem.Create("CustomSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_Polus)
            .SetGameMode(CustomGameMode.All);
        CustomSpawnOnly_Polus = StringOptionItem.Create("CustomSpawnOnly", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(CustomSpawn_Polus)
            .SetGameMode(CustomGameMode.All);
        FirstFixedSpawn_Polus = StringOptionItem.Create("FirstFixedSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_Polus)
            .SetGameMode(CustomGameMode.All);
        DisableDevices_Polus = StringOptionItem.Create("DisableDevices", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Polus)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All);
        DisableAdmin_Polus = StringOptionItem.Create("DisableAdmin", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableDevices_Polus).SetGameMode(CustomGameMode.All);
        DisableCamera_Polus = StringOptionItem.Create("DisableCamera", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableDevices_Polus).SetGameMode(CustomGameMode.All);
        DisableVital_Polus = StringOptionItem.Create("DisableVital", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableDevices_Polus).SetGameMode(CustomGameMode.All);
        ResetDoorsEveryTurns_Polus = StringOptionItem.Create("ResetDoorsEveryTurns", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Polus)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.Meeting);
        DoorsResetMode_Polus = StringOptionItem.Create("DoorsResetMode", EnumHelper.GetAllNames<DoorsReset.ResetMode>(), 0, TabGroup.ModMainSettings, false).SetParent(ResetDoorsEveryTurns_Polus).SetGameMode(CustomGameMode.All);
        SabotageTimeControl_Polus = StringOptionItem.Create("SabotageTimeControl", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Polus)
            .SetColor(Color.magenta)
            .SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.Sabotage);
        PolusReactorTimeLimit = FloatOptionItem.Create("ReactorTimeLimit", new(1f, 60f, 1f), 30f, TabGroup.ModMainSettings, false).SetParent(SabotageTimeControl_Polus)
            .SetValueFormat(OptionFormat.Seconds).SetGameMode(CustomGameMode.All);

        /**************** AIRSHIP ****************/
        MapOption_Airship = StringOptionItem.Create("MapOption_Airship", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Palette.Orange)
            .SetGameMode(CustomGameMode.All);
        RandomSpawn_Airship = StringOptionItem.Create("RandomSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Airship)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All);
        AdditionalSpawn_AirshipTAKADA = StringOptionItem.Create("AdditionalSpawn_AirshipTAKADA", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_Airship)
            .SetGameMode(CustomGameMode.All);
        DisableNearButton_Airship = StringOptionItem.Create("DisableNearButton", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_Airship)
            .SetGameMode(CustomGameMode.All);
        CustomSpawn_Airship = StringOptionItem.Create("CustomSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_Airship)
            .SetGameMode(CustomGameMode.All);
        CustomSpawnOnly_Airship = StringOptionItem.Create("CustomSpawnOnly", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(CustomSpawn_Airship)
            .SetGameMode(CustomGameMode.All);
        DisableDevices_Airship = StringOptionItem.Create("DisableDevices", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Airship)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All);
        DisableCockpitAdmin_Airship = StringOptionItem.Create("DisableAirshipCockpitAdmin", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableDevices_Airship).SetGameMode(CustomGameMode.All);
        DisableRecordsAdmin_Airship = StringOptionItem.Create("DisableAirshipRecordsAdmin", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableDevices_Airship).SetGameMode(CustomGameMode.All);
        DisableCamera_Airship = StringOptionItem.Create("DisableCamera", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableDevices_Airship).SetGameMode(CustomGameMode.All);
        DisableVital_Airship = StringOptionItem.Create("DisableVital", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableDevices_Airship).SetGameMode(CustomGameMode.All);
        ResetDoorsEveryTurns_Airship = StringOptionItem.Create("ResetDoorsEveryTurns", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Airship)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.Meeting);
        DoorsResetMode_Airship = StringOptionItem.Create("DoorsResetMode", EnumHelper.GetAllNames<DoorsReset.ResetMode>(), 0, TabGroup.ModMainSettings, false).SetParent(ResetDoorsEveryTurns_Airship).SetGameMode(CustomGameMode.All);
        AirShipVariableElectrical = StringOptionItem.Create("AirShipVariableElectrical", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Airship)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All);
        DisableAirshipMovingPlatform = StringOptionItem.Create("DisableAirshipMovingPlatform", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Airship)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All);
        SabotageTimeControl_Airship = StringOptionItem.Create("SabotageTimeControl", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Airship)
            .SetColor(Color.magenta)
            .SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.Sabotage);
        AirshipReactorTimeLimit = FloatOptionItem.Create("ReactorTimeLimit", new(1f, 90f, 1f), 60f, TabGroup.ModMainSettings, false).SetParent(SabotageTimeControl_Airship)
            .SetValueFormat(OptionFormat.Seconds).SetGameMode(CustomGameMode.All);
        LightsOutSpecialSettings_Airship = StringOptionItem.Create("LightsOutSpecialSettings_Airship", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Airship)
            .SetColor(Color.magenta).SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.Sabotage);
        DisableAirshipViewingDeckLightsPanel = StringOptionItem.Create("DisableAirshipViewingDeckLightsPanel", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(LightsOutSpecialSettings_Airship).SetGameMode(CustomGameMode.All);
        DisableAirshipGapRoomLightsPanel = StringOptionItem.Create("DisableAirshipGapRoomLightsPanel", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(LightsOutSpecialSettings_Airship).SetGameMode(CustomGameMode.All);
        DisableAirshipCargoLightsPanel = StringOptionItem.Create("DisableAirshipCargoLightsPanel", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(LightsOutSpecialSettings_Airship).SetGameMode(CustomGameMode.All);

        /**************** FUNGLE ****************/
        MapOption_Fungle = StringOptionItem.Create("MapOption_Fungle", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Palette.Orange)
            .SetGameMode(CustomGameMode.All);
        RandomSpawn_Fungle = StringOptionItem.Create("RandomSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Fungle)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All);
        AdditionalSpawn_Fungle = StringOptionItem.Create("AdditionalSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_Fungle)
            .SetGameMode(CustomGameMode.All);
        DisableNearButton_Fungle = StringOptionItem.Create("DisableNearButton", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_Fungle)
            .SetGameMode(CustomGameMode.All);
        CustomSpawn_Fungle = StringOptionItem.Create("CustomSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_Fungle)
            .SetGameMode(CustomGameMode.All);
        CustomSpawnOnly_Fungle = StringOptionItem.Create("CustomSpawnOnly", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(CustomSpawn_Fungle)
            .SetGameMode(CustomGameMode.All);
        FirstFixedSpawn_Fungle = StringOptionItem.Create("FirstFixedSpawn", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomSpawn_Fungle)
            .SetGameMode(CustomGameMode.All);
        DisableDevices_Fungle = StringOptionItem.Create("DisableDevices", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Fungle)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All);
        DisableVital_Fungle = StringOptionItem.Create("DisableVital", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableDevices_Fungle).SetGameMode(CustomGameMode.All);
        ResetDoorsEveryTurns_Fungle = StringOptionItem.Create("ResetDoorsEveryTurns", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Fungle)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.Meeting);
        DoorsResetMode_Fungle = StringOptionItem.Create("DoorsResetMode", EnumHelper.GetAllNames<DoorsReset.ResetMode>(), 0, TabGroup.ModMainSettings, false).SetParent(ResetDoorsEveryTurns_Fungle).SetGameMode(CustomGameMode.All);
        FungleCanUseZipline = StringOptionItem.Create("FungleCanUseZipline", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Fungle)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All);
        FungleCanUseZiplineFromTop = StringOptionItem.Create("FungleCanUseZiplineFromTop", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(FungleCanUseZipline).SetGameMode(CustomGameMode.All);
        FungleCanUseZiplineFromUnder = StringOptionItem.Create("FungleCanUseZiplineFromUnder", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(FungleCanUseZipline).SetGameMode(CustomGameMode.All);
        FungleCanSporeTrigger = StringOptionItem.Create("FungleCanSporeTrigger", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Fungle)
            .SetColor(Color.yellow).SetGameMode(CustomGameMode.All);
        SabotageTimeControl_Fungle = StringOptionItem.Create("SabotageTimeControl", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Fungle)
            .SetColor(Color.magenta)
            .SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.Sabotage);
        FungleReactorTimeLimit = FloatOptionItem.Create("ReactorTimeLimit", new(1f, 60f, 1f), 50f, TabGroup.ModMainSettings, false).SetParent(SabotageTimeControl_Fungle)
            .SetValueFormat(OptionFormat.Seconds).SetGameMode(CustomGameMode.All);
        FungleMushroomMixupDuration = FloatOptionItem.Create("FungleMushroomMixupDuration", new(1f, 20f, 1f), 10f, TabGroup.ModMainSettings, false).SetParent(SabotageTimeControl_Fungle)
            .SetValueFormat(OptionFormat.Seconds).SetGameMode(CustomGameMode.All);
        DisableButtonInMushroomMixup = StringOptionItem.Create("DisableButtonInMushroomMixup", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(MapOption_Fungle)
            .SetColor(Color.magenta).SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.Sabotage);

        TextOptionItem.Create("Head.MapCommon", TabGroup.ModMainSettings).SetColor(Color.yellow).SetGameMode(CustomGameMode.All);
        DisableDevicesIgnoreConditions = StringOptionItem.Create("IgnoreConditions", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.yellow);
        DisableDevicesIgnoreImpostors = StringOptionItem.Create("IgnoreImpostors", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableDevicesIgnoreConditions);
        DisableDevicesIgnoreMadmates = StringOptionItem.Create("IgnoreMadmates", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableDevicesIgnoreConditions);
        DisableDevicesIgnoreNeutrals = StringOptionItem.Create("IgnoreNeutrals", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableDevicesIgnoreConditions);
        DisableDevicesIgnoreCrewmates = StringOptionItem.Create("IgnoreCrewmates", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableDevicesIgnoreConditions);
        DisableDevicesIgnoreAfterAnyoneDied = StringOptionItem.Create("IgnoreAfterAnyoneDied", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableDevicesIgnoreConditions);
        SetupHamoDeviceOptions();
        RandomMapsMode = StringOptionItem.Create("RandomMapsMode", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetHeader(true)
            .SetColor(new Color32(255, 204, 102, 255))
            .SetGameMode(CustomGameMode.All);
        AddedTheSkeld = StringOptionItem.Create("AddedTheSkeld", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomMapsMode).SetColor(new Color32(102, 102, 102, 255)).SetGameMode(CustomGameMode.All);
        AddedMiraHQ = StringOptionItem.Create("AddedMIRAHQ", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomMapsMode).SetColor(new Color32(255, 102, 51, 255)).SetGameMode(CustomGameMode.All);
        AddedPolus = StringOptionItem.Create("AddedPolus", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomMapsMode).SetColor(new Color32(152, 0, 152, 255)).SetGameMode(CustomGameMode.All);
        AddedDleks = StringOptionItem.Create("AddedDleks", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomMapsMode).SetColor(new Color32(102, 102, 102, 255)).SetGameMode(CustomGameMode.All);
        AddedTheAirship = StringOptionItem.Create("AddedTheAirship", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomMapsMode).SetColor(new Color32(255, 51, 0, 255)).SetGameMode(CustomGameMode.All);
        AddedTheFungle = StringOptionItem.Create("AddedTheFungle", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(RandomMapsMode).SetColor(new Color32(255, 153, 0, 255)).SetGameMode(CustomGameMode.All);

        // サボタージュ：マップ共通 (サボタージュの無いモードでは出さない。ドアの分はドアのサボタージュがあれば出す)
        int sabotageStart = OptionItem.AllOptions.Count;
        TextOptionItem.Create("Head.Sabotage", TabGroup.ModMainSettings).SetColor(Color.magenta).SetGameMode(CustomGameMode.All);
        ModifySabotageCooldown = StringOptionItem.Create("ModifySabotageCooldown", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.magenta).SetGameMode(CustomGameMode.All);
        SabotageCooldown = FloatOptionItem.Create("SabotageCooldown", new(1f, 60f, 1f), 30f, TabGroup.ModMainSettings, false).SetParent(ModifySabotageCooldown)
            .SetValueFormat(OptionFormat.Seconds).SetGameMode(CustomGameMode.All);
        BlockDisturbancesToSwitches = StringOptionItem.Create("BlockDisturbancesToSwitches", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.magenta).SetGameMode(CustomGameMode.All);
        CommsCamouflage = StringOptionItem.Create("CommsCamouflage", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.magenta)
            .SetGameMode(CustomGameMode.All);
        OptionItem.SetTopicFrom(sabotageStart, OptionTopic.Sabotage);
        // サボタージュを種類ごとに無効化 (ホストが受け付けない)。親はドアだけの時も出し、子で分ける
        DisableSabotage = StringOptionItem.Create("DisableSabotage", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.magenta).SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.AnySabotage);
        DisableSabotageReactor = StringOptionItem.Create("DisableSabotage.Reactor", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableSabotage).SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.Sabotage);
        DisableSabotageO2 = StringOptionItem.Create("DisableSabotage.O2", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableSabotage).SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.Sabotage);
        DisableSabotageLights = StringOptionItem.Create("DisableSabotage.Lights", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableSabotage).SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.Sabotage);
        DisableSabotageComms = StringOptionItem.Create("DisableSabotage.Comms", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableSabotage).SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.Sabotage);
        DisableSabotageMushroom = StringOptionItem.Create("DisableSabotage.Mushroom", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableSabotage).SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.Sabotage);
        DisableSabotageDoors = StringOptionItem.Create("DisableSabotage.Doors", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(DisableSabotage).SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.DoorSabotage);
        // スケルドのドアのサボタージュで閉まっている時間 (本編は 10 秒)
        DoorSabotageDuration = FloatOptionItem.Create("DoorSabotageDuration", new(10f, 120f, 5f), 10f, TabGroup.ModMainSettings, false)
            .SetValueFormat(OptionFormat.Seconds).SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.DoorSabotage);
        // タスクの時間が始まってから、しばらくドアを閉められない (Modules/DoorSabotageHold)
        DoorSabotageGrace = FloatOptionItem.Create("DoorSabotageGrace", new(0f, 300f, 1f), 0f, TabGroup.ModMainSettings, false)
            .SetValueFormat(OptionFormat.Seconds).SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.DoorSabotage);
        int sabotageRest = OptionItem.AllOptions.Count;
        // 死んだインポスターのサボタージュを受け付けない
        DeadImpostorCannotSabotage = StringOptionItem.Create("DeadImpostorCannotSabotage", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.magenta).SetGameMode(CustomGameMode.All);

        SetupHamoSabotageOptions();
        OptionItem.SetTopicFrom(sabotageRest, OptionTopic.Sabotage);

        // 会議の節 (会議の無いモードでは出さない)
        int meetingStart = OptionItem.AllOptions.Count;
        TextOptionItem.Create("Head.Meeting", TabGroup.ModMainSettings).SetColor(Color.cyan).SetGameMode(CustomGameMode.All);
        SetupHamoMeetingOptions();
        ShowReportReason = StringOptionItem.Create("ShowReportReason", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Color.cyan)
            .SetGameMode(CustomGameMode.All);

        ShowRoleInfoAtFirstMeeting = StringOptionItem.Create("ShowRoleInfoAtFirstMeeting", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Color.cyan);

        // ボタン回数同期
        SyncButtonMode = StringOptionItem.Create("SyncButtonMode", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.cyan);
        SyncedButtonCount = IntegerOptionItem.Create("SyncedButtonCount", new(0, 100, 1), 10, TabGroup.ModMainSettings, false).SetParent(SyncButtonMode)
            .SetValueFormat(OptionFormat.Times);

        VoteMode = StringOptionItem.Create("VoteMode", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.cyan)
            .SetGameMode(CustomGameMode.All);
        WhenSkipVote = StringOptionItem.Create("WhenSkipVote", voteModes[0..3], 0, TabGroup.ModMainSettings, false).SetParent(VoteMode);
        WhenSkipVoteIgnoreFirstMeeting = StringOptionItem.Create("WhenSkipVoteIgnoreFirstMeeting", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(WhenSkipVote);
        WhenSkipVoteIgnoreNoDeadBody = StringOptionItem.Create("WhenSkipVoteIgnoreNoDeadBody", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(WhenSkipVote);
        WhenSkipVoteIgnoreEmergency = StringOptionItem.Create("WhenSkipVoteIgnoreEmergency", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(WhenSkipVote);
        WhenNonVote = StringOptionItem.Create("WhenNonVote", voteModes, 0, TabGroup.ModMainSettings, false).SetParent(VoteMode)
            .SetGameMode(CustomGameMode.All);
        WhenTie = StringOptionItem.Create("WhenTie", tieModes, 0, TabGroup.ModMainSettings, false).SetParent(VoteMode);

        AllAliveMeeting = StringOptionItem.Create("AllAliveMeeting", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.cyan);
        AllAliveMeetingTime = FloatOptionItem.Create("AllAliveMeetingTime", new(1f, 300f, 1f), 10f, TabGroup.ModMainSettings, false).SetParent(AllAliveMeeting)
            .SetValueFormat(OptionFormat.Seconds);

        AdditionalEmergencyCooldown = StringOptionItem.Create("AdditionalEmergencyCooldown", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.cyan);
        AdditionalEmergencyCooldownThreshold = IntegerOptionItem.Create("AdditionalEmergencyCooldownThreshold", new(1, 15, 1), 1, TabGroup.ModMainSettings, false).SetParent(AdditionalEmergencyCooldown)
            .SetValueFormat(OptionFormat.Players);
        AdditionalEmergencyCooldownTime = FloatOptionItem.Create("AdditionalEmergencyCooldownTime", new(1f, 60f, 1f), 1f, TabGroup.ModMainSettings, false).SetParent(AdditionalEmergencyCooldown)
            .SetValueFormat(OptionFormat.Seconds);

        // 追放の画面の文 (MOD なしのクライアントにも出る)
        ExileScreenMode = StringOptionItem.Create("ExileScreenText", new string[] { "ColoredOff", "ExileScreenText.Name", "ExileScreenText.Team", "ExileScreenText.Role" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.cyan);
        ExileScreenShowKillers = StringOptionItem.Create("ExileScreenShowKillers", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(ExileScreenMode);
        OptionItem.SetTopicFrom(meetingStart, OptionTopic.Meeting);

        TextOptionItem.Create("Head.Revenge", TabGroup.ModMainSettings).SetColor(Palette.Orange).SetGameMode(CustomGameMode.Standard);
        ShowRevengeTarget = StringOptionItem.Create("ShowRevengeTarget", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Color.cyan);
        RevengeImpostorByImpostor = StringOptionItem.Create("RevengeImpostorByImpostor", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Palette.ImpostorRed);
        RevengeMadByImpostor = StringOptionItem.Create("RevengeMadByImpostor", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Palette.ImpostorRed);
        RevengeNeutral = StringOptionItem.Create("RevengeNeutral", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Palette.Orange);

        TextOptionItem.Create("Head.Task", TabGroup.ModMainSettings).SetColor(Color.green).SetGameMode(CustomGameMode.All);
        DisableTasks = StringOptionItem.Create("DisableTasks", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.green)
            .SetGameMode(CustomGameMode.All);
        TaskDisableOptions.Create(DisableTasks);

        DisableTaskWin = StringOptionItem.Create("DisableTaskWin", new string[] { "ColoredOff", "ColoredOn", "DisableTaskWin.WhenCrewDead" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.green);
        //ホストの死後タスク免除
        HostGhostIgnoreTasks = StringOptionItem.Create("HostGhostIgnoreTasks", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Color.green);
        GhostIgnoreTasks = StringOptionItem.Create("GhostIgnoreTasks", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Color.green);

        SetupHamoGhostIgnoreTasksOptions();

        TextOptionItem.Create("Head.Ghost", TabGroup.ModMainSettings).SetColor(Palette.LightBlue).SetGameMode(CustomGameMode.All);
        GhostCantSeeOtherRoles = StringOptionItem.Create("GhostCantSeeOtherRoles", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Palette.LightBlue)
            .SetGameMode(CustomGameMode.All);
        GhostCantSeeOtherTasks = StringOptionItem.Create("GhostCantSeeOtherTasks", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Palette.LightBlue)
            .SetGameMode(CustomGameMode.All);
        GhostCantSeeOtherVotes = StringOptionItem.Create("GhostCantSeeOtherVotes", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Palette.LightBlue)
            .SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.Meeting);
        GhostCanSeeOtherTeams = StringOptionItem.Create("GhostCanSeeOtherTeams", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Palette.LightBlue)
            .SetGameMode(CustomGameMode.All);
        GhostCanSeeDeathReason = StringOptionItem.Create("GhostCanSeeDeathReason", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Palette.LightBlue)
            .SetGameMode(CustomGameMode.All);

        SetupHamoGhostOptions();

        TextOptionItem.Create("Head.Other", TabGroup.ModMainSettings).SetColor(Palette.CrewmateBlue).SetGameMode(CustomGameMode.All);
        KillFlashDuration = FloatOptionItem.Create("KillFlashDuration", new(0.1f, 0.45f, 0.05f), 0.3f, TabGroup.ModMainSettings, true)
            .SetColor(Palette.ImpostorRed)
            .SetValueFormat(OptionFormat.Seconds);
        SeerFlash.SetupCustomOption();
        // キルを守りで止めた時、守られた人の画面にだけ盾のドット絵を出す
        GuardShieldArt = BooleanOptionItem.Create("GuardShieldArt", true, TabGroup.ModMainSettings, false)
            .SetColor(Palette.CrewmateBlue);
        // CO可否表示(id+499まで使用)
        DisplayComingOut.SetupCustomOption();
        DisplayTeamMark = StringOptionItem.Create("DisplayTeamMark", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Palette.CrewmateBlue);
        FixFirstKillCooldown = StringOptionItem.Create("FixFirstKillCooldown", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Palette.CrewmateBlue);
        IntroRolePage.SetupCustomOption();
        IntroFx.SetupCustomOption();
        SetupHamoMainOptions();

        LadderDeath = StringOptionItem.Create("LadderDeath", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Palette.CrewmateBlue)
            .SetGameMode(CustomGameMode.All);
        LadderDeathChance = StringOptionItem.Create("LadderDeathChance", rates[1..], 0, TabGroup.ModMainSettings, false).SetParent(LadderDeath).SetGameMode(CustomGameMode.All);
        SetupHamoLadderOptions();

        SkinControle = StringOptionItem.Create("SkinControle", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Palette.CrewmateBlue)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        NoHat = StringOptionItem.Create("NoHat", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true).SetParent(SkinControle).SetGameMode(CustomGameMode.All);
        NoFullFaceHat = StringOptionItem.Create("NoFullFaceHat", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true).SetParent(SkinControle).SetGameMode(CustomGameMode.All);
        NoSkin = StringOptionItem.Create("NoSkin", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true).SetParent(SkinControle).SetGameMode(CustomGameMode.All);
        NoVisor = StringOptionItem.Create("NoVisor", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true).SetParent(SkinControle).SetGameMode(CustomGameMode.All);
        NoPet = StringOptionItem.Create("NoPet", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true).SetParent(SkinControle).SetGameMode(CustomGameMode.All);
        NoDuplicateHat = StringOptionItem.Create("NoDuplicateHat", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true).SetParent(SkinControle).SetGameMode(CustomGameMode.All);
        NoDuplicateSkin = StringOptionItem.Create("NoDuplicateSkin", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true).SetParent(SkinControle).SetGameMode(CustomGameMode.All);
        VoiceReader.SetupCustomOption();
        // 生存者の切断で自動廃村
        Modules.AutoAbort.SetupCustomOption();
        Modules.AutoProgress.SetupCustomOption();
        Modules.AutoRehost.SetupCustomOption();
        Modules.RoomRebuild.SetupCustomOption();
        Modules.Streaming.Audience.SetupCustomOption();
        Modules.AfkDetector.SetupCustomOption();
        Modules.JoinGuard.SetupCustomOption();
        Modules.MeetingExtras.SetupCustomOption();
        Modules.DeviceTimer.SetupCustomOption();
        Modules.VentLimit.SetupCustomOption();
        Modules.VentLock.SetupCustomOption();
        // 耳打ち・荒らしの書き込みのキック
        Modules.Whisper.SetupCustomOption();
        Modules.TeamChat.SetupCustomOption();
        Modules.TaskTurnChat.SetupCustomOption();
        Modules.ChatGuard.SetupCustomOption();
        ChatCommandTable.SetupCustomOption();

        TextOptionItem.Create("Head.GameMode", TabGroup.ModMainSettings).SetColor(Color.yellow).SetGameMode(CustomGameMode.Standard);
        SyncColorModeSelect = StringOptionItem.Create("SyncColorMode", SelectSyncColorMode, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.yellow)
            .SetGameMode(CustomGameMode.Standard);
        SCM_NothingMeetingNameColor = StringOptionItem.Create("SCM_NothingMeetingNameColor", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(SyncColorModeSelect)
            .SetGameMode(CustomGameMode.Standard).SetTopic(OptionTopic.Meeting);
        SCM_RestoredDeadPlayer = StringOptionItem.Create("SCM_RestoredDeadPlayer", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(SyncColorModeSelect)
            .SetGameMode(CustomGameMode.Standard);
        // 懐中電灯モード: 全員の視界を本編のかくれんぼの懐中電灯にする (Modules/Flashlight)
        FlashlightMode = StringOptionItem.Create("FlashlightMode", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.yellow)
            .SetGameMode(CustomGameMode.Standard);
        FlashlightCrewSize = FloatOptionItem.Create("FlashlightCrewSize", new(0.1f, 1.5f, 0.05f), 0.35f, TabGroup.ModMainSettings, false).SetParent(FlashlightMode)
            .SetValueFormat(OptionFormat.Multiplier)
            .SetGameMode(CustomGameMode.Standard);
        FlashlightImpostorSize = FloatOptionItem.Create("FlashlightImpostorSize", new(0.1f, 1.5f, 0.05f), 0.5f, TabGroup.ModMainSettings, false).SetParent(FlashlightMode)
            .SetValueFormat(OptionFormat.Multiplier)
            .SetGameMode(CustomGameMode.Standard);


        TextOptionItem.Create("Head.System", TabGroup.ModMainSettings).SetColor(Color.blue).SetGameMode(CustomGameMode.All);
        // 終わり方ごとの子は通常モードの勝ち方の物なので、親だけをどのモードでも出す
        NoGameEnd = StringOptionItem.Create("NoGameEnd", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode(withChildren: false);
        // 終わり方ごとに止める。初期値は全部 ON (親だけ ON にすれば、どの終わり方でも終わらない)
        NoGameEndByCount = StringOptionItem.Create("NoGameEnd.ByCount", new string[] { "ColoredOff", "ColoredOn" }, 1, TabGroup.ModMainSettings, false).SetParent(NoGameEnd)
            .SetGameMode(CustomGameMode.All);
        NoGameEndByTask = StringOptionItem.Create("NoGameEnd.ByTask", new string[] { "ColoredOff", "ColoredOn" }, 1, TabGroup.ModMainSettings, false).SetParent(NoGameEnd)
            .SetGameMode(CustomGameMode.All);
        NoGameEndBySabotage = StringOptionItem.Create("NoGameEnd.BySabotage", new string[] { "ColoredOff", "ColoredOn" }, 1, TabGroup.ModMainSettings, false).SetParent(NoGameEnd)
            .SetGameMode(CustomGameMode.All).SetTopic(OptionTopic.Sabotage);
        NoGameEndByRole = StringOptionItem.Create("NoGameEnd.ByRole", new string[] { "ColoredOff", "ColoredOn" }, 1, TabGroup.ModMainSettings, false).SetParent(NoGameEnd)
            .SetGameMode(CustomGameMode.All);
        AutoDisplayLastResult = StringOptionItem.Create("AutoDisplayLastResult", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetGameMode(CustomGameMode.All);
        AutoDisplayKillLog = StringOptionItem.Create("AutoDisplayKillLog", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetGameMode(CustomGameMode.All);
        // 部屋に入ってきた人へのウェルカムメッセージ (Modules/WelcomeMessage)。中身は運営が鯖で決め、いつ出すかはホストが決める
        WelcomeMessage = StringOptionItem.Create("WelcomeMessage", Modules.WelcomeMessage.Modes, Modules.WelcomeMessage.ModeFirstSinceLaunch, TabGroup.ModMainSettings, true)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        WelcomeMessageDelay = FloatOptionItem.Create("WelcomeMessageDelay", new(1f, 30f, 1f), 3f, TabGroup.ModMainSettings, true).SetParent(WelcomeMessage)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.All);
        // 入ってきた人に部屋のルール (/rule の文) を 1 回だけ見せる (Modules/RoomRules)。同意 (/agree) を求めることもできる
        RoomRulesOnJoin = BooleanOptionItem.Create("RoomRulesOnJoin", false, TabGroup.ModMainSettings, true)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        RoomRulesNeedAgree = BooleanOptionItem.Create("RoomRulesNeedAgree", false, TabGroup.ModMainSettings, true).SetParent(RoomRulesOnJoin)
            .SetGameMode(CustomGameMode.All);
        // ロビーの変身 (Modules/LobbyShapeshift)。ペットをかわいがるか /ss で他の人の姿になる
        LobbyShapeshift = BooleanOptionItem.Create("LobbyShapeshift", false, TabGroup.ModMainSettings, true)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        LobbyShapeshiftTarget = StringOptionItem.Create("LobbyShapeshiftTarget", Modules.LobbyShapeshift.TargetModes, 0, TabGroup.ModMainSettings, true).SetParent(LobbyShapeshift)
            .SetGameMode(CustomGameMode.All);
        LobbyShapeshiftDuration = FloatOptionItem.Create("LobbyShapeshiftDuration", new(0f, 180f, 5f), 30f, TabGroup.ModMainSettings, true).SetParent(LobbyShapeshift)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.All);
        // プリセットを読み込んだ時に、その説明文を全員のチャットへ出す (Modules/PresetDescription)
        PresetDescriptionOnChange = BooleanOptionItem.Create("PresetDescriptionOnChange", true, TabGroup.ModMainSettings, true)
            .SetAnyMode()
            .SetGameMode(CustomGameMode.All);
        // ロビーの準備OK (Modules/ReadyCheck)。場所で・コマンドで、をそれぞれ選べる
        ReadyCheck = StringOptionItem.Create("ReadyCheck", new string[] { "ColoredOff", "ColoredOn" }, 1, TabGroup.ModMainSettings, true)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        ReadyByArea = StringOptionItem.Create("ReadyByArea", new string[] { "ColoredOff", "ColoredOn" }, 1, TabGroup.ModMainSettings, true).SetParent(ReadyCheck)
            .SetGameMode(CustomGameMode.All);
        ReadyAreaSide = StringOptionItem.Create("ReadyAreaSide", Modules.ReadyCheck.Sides, Modules.ReadyCheck.SideBottom, TabGroup.ModMainSettings, true).SetParent(ReadyByArea)
            .SetGameMode(CustomGameMode.All);
        ReadyAreaSize = FloatOptionItem.Create("ReadyAreaSize", new(10f, 60f, 5f), 30f, TabGroup.ModMainSettings, true).SetParent(ReadyByArea)
            .SetValueFormat(OptionFormat.Percent)
            .SetGameMode(CustomGameMode.All);
        ReadyByCommand = StringOptionItem.Create("ReadyByCommand", new string[] { "ColoredOff", "ColoredOn" }, 1, TabGroup.ModMainSettings, true).SetParent(ReadyCheck)
            .SetGameMode(CustomGameMode.All);
        // 全員が準備OK になったら秒読みを始める (誰かが外れたら止める)
        ReadyAutoStart = StringOptionItem.Create("ReadyAutoStart", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true).SetParent(ReadyCheck)
            .SetGameMode(CustomGameMode.All);
        ReadyAutoStartMinPlayers = IntegerOptionItem.Create("ReadyAutoStartMinPlayers", new(2, 15, 1), 4, TabGroup.ModMainSettings, true).SetParent(ReadyAutoStart)
            .SetValueFormat(OptionFormat.Players)
            .SetGameMode(CustomGameMode.All);
        ReadyAutoStartDelay = IntegerOptionItem.Create("ReadyAutoStartDelay", new(3, 30, 1), 5, TabGroup.ModMainSettings, true).SetParent(ReadyAutoStart)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.All);
        SuffixMode = StringOptionItem.Create("SuffixMode", suffixModes, 0, TabGroup.ModMainSettings, true)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        // AutoMuteUs・BetterCrewLink と一緒に使う (Modules/Net/VoiceChatTools)。ロビーの名前に行や印を足さず、試合中もホストの手元の PlayerInfo の名前を本当の名前に保つ
        VoiceChatToolSupport = StringOptionItem.Create("VoiceChatToolSupport", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetGameMode(CustomGameMode.All);
        // 暗転したまま動けない人をホストが自動で戻す (Modules/Net/BlackoutWatch)
        BlackoutAutoRescue = StringOptionItem.Create("BlackoutAutoRescue", new string[] { "ColoredOff", "ColoredOn" }, 1, TabGroup.ModMainSettings, true)
            .SetGameMode(CustomGameMode.All);
        NameChangeMode = StringOptionItem.Create("NameChangeMode", nameChangeModes, 0, TabGroup.ModMainSettings, true)
            .SetGameMode(CustomGameMode.All);
        ChangeNameToRoleInfo = StringOptionItem.Create("ChangeNameToRoleInfo", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetGameMode(CustomGameMode.All);
        AddonShow = StringOptionItem.Create("AddonShowMode", addonShowModes, 0, TabGroup.ModMainSettings, true);
        ChangeIntro = StringOptionItem.Create("ChangeIntro", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true);

        Modules.ArtStyles.SetupOptions();

        // 入室の確認 (BAN・禁止名・フレンドコード) とロビーキルの検出は本編のかくれんぼの間も動くので、かくれんぼの画面にも出す
        TextOptionItem.Create("Head.Participation", TabGroup.ModMainSettings).SetColor(Palette.Purple).SetGameMode(CustomGameMode.All);
        ApplyDenyNameList = StringOptionItem.Create("ApplyDenyNameList", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        KickPlayerFriendCodeNotExist = StringOptionItem.Create("KickPlayerFriendCodeNotExist", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        ApplyBanList = StringOptionItem.Create("ApplyBanList", new string[] { "ColoredOff", "ColoredOn" }, 1, TabGroup.ModMainSettings, true)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        AntiCheat = StringOptionItem.Create("AntiCheat", new string[] { "ColoredOff", "ColoredOn" }, 1, TabGroup.ModMainSettings, true)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode(withChildren: false);
        CheaterAutoBan = StringOptionItem.Create("CheaterAutoBan", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true).SetParent(AntiCheat)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode(withChildren: false);
        CheatLobbyKill = StringOptionItem.Create("CheatLobbyKill", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, true).SetParent(AntiCheat)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode(withChildren: false);
        // 本編の客なら送らない電文 (ホストだけが送るキル・会議の開始など) が試合中に届いた時: 0 = 何もしない・1 = ホストに知らせる・2 = 追い出す
        CheatIllegalRpc = StringOptionItem.Create("CheatIllegalRpc", new string[] { "ColoredOff", "CheatIllegalRpcNotify", "CheatIllegalRpcKick" }, 1, TabGroup.ModMainSettings, true).SetParent(AntiCheat)
            .SetGameMode(CustomGameMode.All);

        LoadRoleCommonOptions();
        OptionItem.CreatingFeatures = false;

        DebugModeManager.SetupCustomOption();

        OptionSaver.Load();

        IsLoaded = true;
    }

    public static bool NotShowOption(string optionName)
    {
        return optionName is "KillFlashDuration"
                        or "AssignMode"
                        or "SuffixMode"
                        or "HideGameSettings"
                        or "AutoDisplayLastResult"
                        or "AutoDisplayKillLog"
                        or "WelcomeMessage"
                        or "RoleAssigningAlgorithm"
                        or "ShowReportReason"
                        or "ShowRoleInfoAtFirstMeeting"
                        or "HostGhostIgnoreTasks"
                        or "RevengeNeutral"
                        or "ChangeNameToRoleInfo"
                        or "ApplyDenyNameList"
                        or "KickPlayerFriendCodeNotExist"
                        or "ApplyBanList"
                        or "AntiCheat"
                        or "CheaterAutoBan"
                        or "CheatLobbyKill"
                        or "CheatIllegalRpc"
                        or "ChangeIntro"
                        or "AddonShowMode";
    }
    public static void SetupRoleOptions(SimpleRoleInfo info) =>
    SetupRoleOptions(info.Tab, info.RoleName, info.AssignInfo.AssignCountRule);
    public static void SetupRoleOptions(TabGroup tab, CustomRoles role, IntegerValueRule assignCountRule = null, CustomGameMode customGameMode = CustomGameMode.Standard)
    {
        if (role.IsVanilla()) return;
        assignCountRule ??= new(1, 15, 1);

        string roleInfo = "";
        if (role.IsNormalVanillaRole())
        {
            roleInfo = Translator.GetString(Enum.GetName(typeof(CustomRoles), role.VanillaRoleConversion()) + "Blurb");
        }
        else
        {
            roleInfo = Translator.GetString(role.ToString() + "Info");
        }

        var spawnOption = IntegerOptionItem.Create(role.ToString(), new(0, 100, 10), 0, tab, false)
            .SetColor(Utils.GetRoleColor(role))
            .SetValueFormat(OptionFormat.Percent)
            .SetHeader(true, roleInfo)
            .SetGameMode(customGameMode)
            .SetEnabled(() => RoleSet.Has(role)) as IntegerOptionItem;
        var countOption = IntegerOptionItem.Create("Maximum", assignCountRule, assignCountRule.Step, tab, false)
            .SetParent(spawnOption)
            .SetValueFormat(role.IsPairRole() ? OptionFormat.Pair : OptionFormat.Players)
            .SetFixValue(role.IsFixedCountRole())
            .SetGameMode(customGameMode);

        CustomRoleSpawnChances.Add(role, spawnOption);
        CustomRoleCounts.Add(role, countOption);
        // 役職ごとの「一緒に出る役職」「一緒に出ない役職」(通常モードの役職だけ)
        if (customGameMode == CustomGameMode.Standard && role < CustomRoles.StartAddon)
            RoleAssignManager.SetupRoleCombo(role, spawnOption, tab);
    }

    public static void SetUpAddOnOptions(CustomRoles PlayerRole, TabGroup tab, CustomRoles parentRole = CustomRoles.NotAssigned, bool addRoleName = false)
    {
        if (parentRole == CustomRoles.NotAssigned) parentRole = PlayerRole;

        if (!addRoleName)
        {
            AddOnBuffAssign[PlayerRole] = StringOptionItem.Create("AddOnBuffAssign", new string[] { "ColoredOff", "ColoredOn" }, 0, tab, false).SetParent(CustomRoleSpawnChances[parentRole]);
        }
        else
        {
            var roleName = Utils.GetRoleName(PlayerRole);
            Dictionary<string, string> replacementDic = new() { { "%role%", Utils.ColorString(Utils.GetRoleColor(PlayerRole), roleName) } };
            AddOnBuffAssign[PlayerRole] = StringOptionItem.Create("AddOnBuffAssign%role%", new string[] { "ColoredOff", "ColoredOn" }, 0, tab, false).SetParent(CustomRoleSpawnChances[parentRole]);
            AddOnBuffAssign[PlayerRole].ReplacementDictionary = replacementDic;
        }
        foreach (var Addon in Enum.GetValues(typeof(CustomRoles)).Cast<CustomRoles>().Where(x => x.IsBuffAddOn()))
        {
            // 2 人 1 組の属性は、1 人だけに付けても働かない
            if (Addon is CustomRoles.Bipolar or CustomRoles.Exposure or CustomRoles.Mistletoe or CustomRoles.Connecting or CustomRoles.Stack) continue;
            if (Addon == CustomRoles.Loyalty && PlayerRole.IsDontSelectLoyaltyRole()) continue;
            if (Addon == CustomRoles.Revenger && PlayerRole is CustomRoles.MadNimrod) continue;

            SetUpAddOnRoleOption(PlayerRole, tab, Addon, false, AddOnBuffAssign[PlayerRole]);
        }
        PickAddOns(PlayerRole, AddOnBuffAssign[PlayerRole]);

        if (!addRoleName)
        {
            AddOnDebuffAssign[PlayerRole] = StringOptionItem.Create("AddOnDebuffAssign", new string[] { "ColoredOff", "ColoredOn" }, 0, tab, false).SetParent(CustomRoleSpawnChances[parentRole]);
        }
        else
        {
            var roleName = Utils.GetRoleName(PlayerRole);
            Dictionary<string, string> replacementDic = new() { { "%role%", Utils.ColorString(Utils.GetRoleColor(PlayerRole), roleName) } };
            AddOnDebuffAssign[PlayerRole] = StringOptionItem.Create("AddOnDebuffAssign%role%", new string[] { "ColoredOff", "ColoredOn" }, 0, tab, false).SetParent(CustomRoleSpawnChances[parentRole]);
            AddOnDebuffAssign[PlayerRole].ReplacementDictionary = replacementDic;
        }
        foreach (var Addon in Enum.GetValues(typeof(CustomRoles)).Cast<CustomRoles>().Where(x => x.IsDebuffAddOn()))
        {
            SetUpAddOnRoleOption(PlayerRole, tab, Addon, false, AddOnDebuffAssign[PlayerRole]);
        }
        PickAddOns(PlayerRole, AddOnDebuffAssign[PlayerRole]);
    }

    // 属性の ON/OFF は下にずらっと並べず、「付与する」を ON にした時に開く画面で選ぶ (設定の値と保存はこれまでどおり)
    private static void PickAddOns(CustomRoles playerRole, OptionItem parent)
    {
        var list = new List<(CustomRoles role, OptionItem opt)>();
        foreach (var addon in CustomRolesHelper.AllAddOnRoles)
            if (AddOnRoleOptions.TryGetValue((playerRole, addon), out var opt) && opt.Parent == parent) list.Add((addon, opt));
        foreach (var (_, opt) in list) opt.SetHidden(true);
        parent.PickToggles = () => list.FindAll(x => RoleSet.Has(x.role));
    }
    public static void SetUpAddOnRoleOption(CustomRoles PlayerRole, TabGroup tab, CustomRoles role, bool defaultValue = false, OptionItem parent = null)
    {
        // 親オプションが指定されていなければデフォルトの親を使用
        if (parent == null && CustomRoleSpawnChances.ContainsKey(PlayerRole))
        {
            parent = CustomRoleSpawnChances[PlayerRole];
        }

        string roleNameKey = Translator.GetString(role.ToString());

        string colorAddonName = Utils.ColorString(Utils.GetRoleColor(role), Utils.GetRoleName(role));
        string addonAbilityInfo = Utils.GetAddonAbilityInfo(role);

        Dictionary<string, string> replacementDic = new()
        {
            { roleNameKey,  $"{colorAddonName} {addonAbilityInfo}" }
        };

        var key = (PlayerRole, role);

        if (!AddOnRoleOptions.ContainsKey(key))
        {
            var newOption = StringOptionItem.Create(role.ToString(), new[] { "ColoredOff", "ColoredOn" }, defaultValue ? 1 : 0, tab, false);
            if (parent != null)
            {
                newOption.SetParent(parent);
            }

            AddOnRoleOptions[key] = newOption;
            TownOfHostL.Roles.AddOns.AddOnValues.SetupForRole(PlayerRole, role, tab, newOption);
        }

        AddOnRoleOptions[key].ReplacementDictionary = replacementDic;
    }

    public class OverrideTasksData
    {
        public static Dictionary<CustomRoles, OverrideTasksData> AllData = new();
        public CustomRoles Role { get; private set; }
        public OptionItem doOverride;
        public OptionItem assignCommonTasks;
        public OptionItem numLongTasks;
        public OptionItem numShortTasks;

        public OverrideTasksData(TabGroup tab, CustomRoles role, OptionItem option = null, bool addRoleName = false, (bool defo, int common, int Long, int Short)? tasks = null)
        {
            this.Role = role;

            if (option == null) option = CustomRoleSpawnChances[role];
            if (!addRoleName)
            {
                doOverride = StringOptionItem.Create("doOverride", new string[] { "ColoredOff", "ColoredOn" }, tasks?.defo == true ? 1 : 0, tab, false).SetParent(option)
                    .SetValueFormat(OptionFormat.None);
            }
            else
            {
                var roleName = Utils.GetRoleName(role);
                Dictionary<string, string> replacementDic = new() { { "%role%", Utils.ColorString(Utils.GetRoleColor(role), roleName) } };
                doOverride = StringOptionItem.Create("doOverride%role%", new string[] { "ColoredOff", "ColoredOn" }, tasks?.defo == true ? 1 : 0, tab, false).SetParent(option);
                doOverride.ReplacementDictionary = replacementDic;
            }

            assignCommonTasks = IntegerOptionItem.Create("assignCommonTasks", new(0, 99, 1), tasks?.common ?? 0, tab, false).KeepRule().SetParent(doOverride)
                .SetValueFormat(OptionFormat.Pieces);
            numLongTasks = IntegerOptionItem.Create("roleLongTasksNum", new(0, 99, 1), tasks?.Long ?? 3, tab, false).KeepRule().SetParent(doOverride)
                .SetValueFormat(OptionFormat.Pieces);
            numShortTasks = IntegerOptionItem.Create("roleShortTasksNum", new(0, 99, 1), tasks?.Short ?? 3, tab, false).KeepRule().SetParent(doOverride)
                .SetValueFormat(OptionFormat.Pieces);

            if (!AllData.ContainsKey(role)) AllData.Add(role, this);
            else Logger.Warn("重複したCustomRolesを対象とするOverrideTasksDataが作成されました", "OverrideTasksData");
        }
        public static OverrideTasksData Create(TabGroup tab, CustomRoles role)
        {
            return new OverrideTasksData(tab, role);
        }
        public static OverrideTasksData Create(SimpleRoleInfo roleInfo, OptionItem option = null, CustomRoles setRole = CustomRoles.NotAssigned)
        {
            bool addRoleName = false;
            if (setRole == CustomRoles.NotAssigned) setRole = roleInfo.RoleName;
            else addRoleName = true;

            return new OverrideTasksData(roleInfo.Tab, setRole, option, addRoleName);
        }
        /// <summary>別名の役職の形式 (rolename: 別名の役職, tasks: 初期値)</summary>
        public static OverrideTasksData Create(SimpleRoleInfo roleInfo, CustomRoles rolename, (bool defo, int common, int Long, int Short)? tasks = null, OptionItem parent = null)
        {
            var setRole = rolename == CustomRoles.NotAssigned ? roleInfo.RoleName : rolename;
            return new OverrideTasksData(roleInfo.Tab, setRole, parent ?? CustomRoleSpawnChances[roleInfo.RoleName], setRole != roleInfo.RoleName, tasks);
        }
        public OptionItem numCommonTasks => assignCommonTasks;
    }

    /// <summary>役職の帯 (SimpleRoleInfo の configId)。設定画面と設定一覧での役職の並び順にだけ使う</summary>
    public enum offsetId
    {
        UnitSpecial = 1000,
        UnitImp = 2000,
        UnitCrew = 4000,
        UnitMix = 6000,

        ImpSpecial = 10000,
        ImpDefault = 11000,
        ImpTOH = 12000,
        ImpY = 20000,
        ImpPorted = 24000,
        ImpL = 26000,

        MadTOH = 28000,
        MadY = 28500,
        MadL = 29500,

        CrewSpecial = 30000,
        CrewDefault = 31000,
        CrewSheriff = 32000,
        CrewTOH = 33000,
        CrewY = 40000,
        CrewPorted = 44000,
        CrewL = 46000,

        NeuJackal = 51000,
        NeuFox = 51800,
        NeuTOH = 52000,
        NeuY = 60000,
        NeuL = 62000,


        // TownOfHost-hamo から移した役職。hamo の番号をそのまま足す (陣営ごとの並びは hamo の番号の順)
        Hamo = 3000000,
    }
}