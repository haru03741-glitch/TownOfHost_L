using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using AmongUs.GameOptions;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using UnityEngine;

[assembly: AssemblyFileVersionAttribute(TownOfHostL.Main.PluginVersion)]
[assembly: AssemblyInformationalVersionAttribute(TownOfHostL.Main.PluginVersion)]
namespace TownOfHostL;

[BepInPlugin(PluginGuid, "Town Of Host_L", PluginVersion)]
[BepInIncompatibility("com.yumenopai.townofhosty")]
[BepInIncompatibility("jp.ykundesu.supernewroles")]
[BepInIncompatibility("com.emptybottle.townofhost")]
[BepInIncompatibility("com.AsumuAkaguma.townofhostfore")]
[BepInIncompatibility("com.kymario.townofhost-k")]
[BepInProcess("Among Us.exe")]
public partial class Main : BasePlugin
{
    // == プログラム設定 / Program Config ==
    // modの名前 / Mod Name (Default: Town Of Host)
    public static readonly string ModName = "Town Of Host_L";
    // modの色 / Mod Color (Default: #00bfff)
    public static readonly string ModColor = "#ffff00";
    // フォークID / ForkId (Default: OriginalTOH)
    public static readonly string ForkId = "TOH_L";
    // Discordボタンを表示するか / Show Discord Button (Default: true)
    public static readonly bool ShowDiscordButton = true;
    // Discordサーバーの招待リンク / Discord Server Invite URL (Default: https://discord.gg/W5ug6hXB9V)
    public static readonly string DiscordInviteUrl = "https://discord.gg/Bv8XRBvCXW";
    // 本家の ForkId。古い版の本家は版の通信に ForkId を載せないので、その時はこの値として読む (本家の値と同じでないと見分けが狂う)
    public const string OriginalForkId = "OriginalTOH";
    // == 認証設定 / Authentication Config ==
    // デバッグキーの認証インスタンス
    public static HashAuth DebugKeyAuth { get; private set; }
    // デバッグキーのハッシュ値
    public const string DebugKeyHash = "c0fd562955ba56af3ae20d7ec9e64c664f0facecef4b3e366e109306adeae29d";
    // デバッグキーのソルト
    public const string DebugKeySalt = "59687b";
    // デバッグキーのコンフィグ入力
    public static ConfigEntry<string> DebugKeyInput { get; private set; }

    //Sorry for many Japanese comments.
    public const string PluginGuid = "6bc9fc19-1629-412a-989d-acf4e12140ff";
    public const string PluginVersion = "10.0.1";
    /// <summary>配っていない手元の版 (0.0.0)。公開中の版より古く見えるので、更新の確認と BepInEx 一式の取り寄せをしない</summary>
    public static bool IsPrivateBuild => PluginVersion == "0.0.0";
    public static readonly string LowestSupportedVersion = "2026.9.29";
    public static bool IsPrerelease { get; } = false;
    public const string PluginSubVersion = "β";
    public const string PluginVersionName = "";

    public Harmony Harmony { get; } = new Harmony(PluginGuid);
    public static Version version = Version.Parse(PluginVersion);
    public static BepInEx.Logging.ManualLogSource Logger;
    public static bool hasArgumentException = false;
    public static string ExceptionMessage;
    public static bool ExceptionMessageIsShown = false;
    public static string credentialsText;
    public static NormalGameOptionsV12 NormalOptions => GameOptionsManager.Instance.currentNormalGameOptions;
    public static HideNSeekGameOptionsV12 HideNSeekOptions => GameOptionsManager.Instance.currentHideNSeekGameOptions;

    public static ConfigEntry<string> HideName { get; private set; }
    public static ConfigEntry<string> HideColor { get; private set; }
    public static ConfigEntry<bool> ForceJapanese { get; private set; }
    public static ConfigEntry<bool> JapaneseRoleName { get; private set; }
    public static ConfigEntry<bool> IsMuteLobbyBGM { get; private set; }
    public static ConfigEntry<bool> ModMusic { get; private set; }
    public static ConfigEntry<bool> SleepAccountMenu { get; private set; }
    public static ConfigEntry<bool> OnlyTohlLobbies { get; private set; }
    public static ConfigEntry<bool> CompactCrewMeter { get; private set; }
    public static ConfigEntry<string> SettingsStyle { get; private set; }
    /// <summary>OFF にしてある UI パック (コンマ区切り)</summary>
    public static ConfigEntry<string> UiPacksOff { get; private set; }
    public static ConfigEntry<string> MessageStyle { get; private set; }
    /// <summary>役職辞典で、役職の使い方の動く絵を見せる</summary>
    /// <summary>会議の画面の文字をどの画面パックの形で出すか (空なら L)</summary>
    public static ConfigEntry<string> MeetingStyle { get; private set; }
    public static ConfigEntry<bool> RoleAnim { get; private set; }
    public static ConfigEntry<bool> UseAddons { get; private set; }
    public static ConfigEntry<bool> CompactRoleCards { get; private set; }
    /// <summary>冬の雪を出さない</summary>
    public static ConfigEntry<bool> HideSnow { get; private set; }
    /// <summary>番犬 (Among Us が落ちた・固まった時に起動し直す外の見張り役) を動かすか</summary>
    public static ConfigEntry<bool> CrashWatchdog { get; private set; }
    public static ConfigEntry<bool> GuestReportHostLog { get; private set; }
    public static ConfigEntry<bool> HostLogNoticeShown { get; private set; }
    public static ConfigEntry<float> MessageWait { get; private set; }
    public static ConfigEntry<bool> KillFlashAfterDeadByHost { get; private set; }

    public static Dictionary<byte, PlayerVersion> playerVersion = new();
    public static ConfigEntry<string> Preset1 { get; private set; }
    public static ConfigEntry<string> Preset2 { get; private set; }
    public static ConfigEntry<string> Preset3 { get; private set; }
    public static ConfigEntry<string> Preset4 { get; private set; }
    public static ConfigEntry<string> Preset5 { get; private set; }
    public static ConfigEntry<string> WebhookURL { get; private set; }
    public static ConfigEntry<bool> WebhookSendResult { get; private set; }
    /// <summary>試合の結果を 1 枚の画像にする (Modules/MatchCard)</summary>
    public static ConfigEntry<bool> MatchCardImage { get; private set; }
    /// <summary>コメントを読む YouTube の配信の URL (止めたら空)</summary>
    public static ConfigEntry<string> YouTubeStreamUrl { get; private set; }
    public static ConfigEntry<string> BetaBuildURL { get; private set; }
    public static ConfigEntry<float> LastKillCooldown { get; private set; }
    public static ConfigEntry<float> LastShapeshifterCooldown { get; private set; }
    public static OptionBackupData RealOptionsData;
    public static Dictionary<byte, string> AllPlayerNames;
    public static Dictionary<(byte, byte), string> LastNotifyNames;
    public static Dictionary<byte, Color32> PlayerColors = new();
    public static Dictionary<byte, CustomDeathReason> AfterMeetingDeathPlayers = new();
    public static List<byte> winnerList;
    public static List<int> clientIdList;
    public static List<(string, byte, string, bool)> MessagesToSend;
    public static bool isChatCommand = false;
    public static Dictionary<byte, float> AllPlayerKillCooldown = new();
    public static HashSet<string> KillFlashAfterDead = new();
    public const float MinSpeed = 0.0001f;
    public static int AliveImpostorCount;
    public static int SKMadmateNowCount;
    public static Dictionary<byte, bool> CheckShapeshift = new();
    public static Dictionary<byte, byte> ShapeshiftTarget = new();
    public static bool VisibleTasksCount;
    public static string nickName = "";
    public static bool introDestroyed = false;
    // イントロが終わった時刻。キル履歴を試合の経過時間で出すのに使う
    public static DateTime IntroEndTime = DateTime.MinValue;
    public static bool SetRoleOverride = true;
    public static bool IsroleAssigned
        => !SetRoleOverride || SelectRolesPatch.roleAssigned;
    public static float DefaultCrewmateVision;
    public static float DefaultImpostorVision;
    public const float RoleTextSize = 2f;
    public static HashSet<byte> ShowRoleInfoAtMeeting = new();
    public static HashSet<byte> ShowChangeMainRole = new();
    public static bool IsSetRoleFinished = false;//廃村条件用

    public static bool IsValentine = DateTime.Now.Month == 13 && DateTime.Now.Day is 9 or 10 or 11 or 12 or 13 or 14 or 15;
    public static bool IsWhiteDay = DateTime.Now.Month == 13 && (DateTime.Now.Day >= 13 && DateTime.Now.Day <= 16);
    public static bool IsAprilFool = DateTime.Now.Month == 13 && DateTime.Now.Day == 1;
    public static bool IsHalloween = DateTime.Now.Month == 11 && DateTime.Now.Day <= 8;
    public static bool IsInitialRelease = DateTime.Now.Month == 11 && DateTime.Now.Day >= 1 && DateTime.Now.Day <= 8;
    public static bool IsChristmas = DateTime.Now.Month == 13 && DateTime.Now.Day <= 25;

    public static IEnumerable<PlayerControl> AllPlayerControls => TownOfHostL.Core.Players.All;
    public static IEnumerable<PlayerControl> AllAlivePlayerControls => TownOfHostL.Core.Players.Alive;
    public static IEnumerable<PlayerControl> AllDeadPlayerControls => TownOfHostL.Core.Players.Dead;

    public static Main Instance;

    public override void Load()
    {
        Instance = this;
        TownOfHostL.Logger.MainThreadId = System.Environment.CurrentManagedThreadId;
        // 起動ごとのログを最初に作る (ここから後の行は、落ちても強制終了しても残る)
        TownOfHostL.Modules.LogStore.Start(System.IO.Path.Combine(UnityEngine.Application.persistentDataPath, "TownOfHost_L", "Logs"));
        TownOfHostL.Modules.IncrementalGcGate.Apply();
        TownOfHostL.Modules.OptionSaver.Initialize(); // オプション保存用ディレクトリ・ファイルを起動時に作成

        HideName = Config.Bind("Client Options", "Hide Game Code Name", "TOH_L");
        HideColor = Config.Bind("Client Options", "Hide Game Code Color", $"{ModColor}");
        ForceJapanese = Config.Bind("Client Options", "Force Japanese", false);
        JapaneseRoleName = Config.Bind("Client Options", "Japanese Role Name", true);
        IsMuteLobbyBGM = Config.Bind("Client Options", "Mute Lobby BGM", false);
        ModMusic = Config.Bind("Client Options", "Mod Music", true,
            "Play TOHL's own music in the lobby, during tasks, in meetings and on the result screen (only for scenes that have tracks).");
        SleepAccountMenu = Config.Bind("Client Options", "Sleep Account Menu", true,
            "Hide the account panel on the main menu until login finishes, so the menu can be used right after start-up.");
        OnlyTohlLobbies = Config.Bind("Client Options", "Only TOHL Lobbies", true,
            "Find Game lists only lobbies hosted with TOHL (official servers only). When off, TOHL lobbies are not listed.");
        CompactCrewMeter = Config.Bind("Client Options", "Compact Crew Meter", false,
            "Role cards in the settings menu show up to 3 crew figures and write larger counts as a number, instead of lining up to 15 small figures.");
        UseAddons = Config.Bind("Client Options", "Use Addons", true,
            "Use the add-ons made by the TOHL developers (each one can also be turned off in the settings screen).");
        SettingsStyle = Config.Bind("Client Options", "Settings Screen Style", "",
            "Which UI pack draws the settings screen (UIHM or UIK). Empty = the TOH-L screen.");
        UiPacksOff = Config.Bind("Client Options", "UI Packs Off", "",
            "UI packs that are installed but turned off, separated by commas (UIHM, UIK).");
        MessageStyle = Config.Bind("Client Options", "System Message Style", "",
            "Which UI pack draws the system messages (UIHM or UIK). Empty = the TOH-L style.");
        MeetingStyle = Config.Bind("Client Options", "Meeting Screen Style", "",
            "Which UI pack writes the day and the reason on the meeting screen of rooms you host (UIHM). Empty = the TOH-L style.");
        RoleAnim = Config.Bind("Client Options", "Role Animations", true,
            "Show how a role works as a short animation in the role dictionary (needs the Role Animation Pack).");
        CompactRoleCards = Config.Bind("Client Options", "Compact Role Cards", false,
            "Role cards in the settings menu show only the icon, the switch and the name, so more roles fit on the screen.");
        HideSnow = Config.Bind("Client Options", "Hide Snow", false,
            "Do not show the winter snow on the title screen and in the lobby.");
        CrashWatchdog = Config.Bind("Client Options", "Crash Watchdog", false,
            "Run a watchdog outside Among Us (Windows only) that relaunches the game when it crashes or freezes, and re-hosts the room.");
        GuestReportHostLog = Config.Bind("Client Options", "Guest Report Host Log", true,
            "When a guest reports a bug with /bug in a room you host, attach your game log to the report sent to the TOHL developers.");
        // 試合の記録の送信を知らせに書き足したので、見た人にももう 1 度出すよう鍵を変えた
        HostLogNoticeShown = Config.Bind("Client Options", "Host Log Notice Shown 2", false,
            "Set once the notice about attaching the host's log to guest reports, and about the game records sent at the end of hosted games, has been shown.");
        DebugKeyInput = Config.Bind("Authentication", "Debug Key", "");

        Logger = BepInEx.Logging.Logger.CreateLogSource("TOH_L");
        TownOfHostL.Logger.Enable();
        TownOfHostL.Modules.ConsoleQuickEdit.Disable();
        // 止めるタグは設定ファイルに持たせ、/log で切り替えた分も次の起動に残す
        TownOfHostL.Logger.LoadDisabledTags(Config.Bind("Logging", "Disabled Tags", TownOfHostL.Logger.DefaultDisabledTags,
            "Log tags that are not written. Comma separated. Developers can change this in game with /log."));

        DebugKeyAuth = new HashAuth(DebugKeyHash, DebugKeySalt);

        DebugModeManager.Auth(DebugKeyAuth, DebugKeyInput.Value);

        winnerList = new();
        VisibleTasksCount = false;
        MessagesToSend = new List<(string, byte, string, bool)>();

        Preset1 = Config.Bind("Preset Name Options", "Preset1", "Preset_1");
        Preset2 = Config.Bind("Preset Name Options", "Preset2", "Preset_2");
        Preset3 = Config.Bind("Preset Name Options", "Preset3", "Preset_3");
        Preset4 = Config.Bind("Preset Name Options", "Preset4", "Preset_4");
        Preset5 = Config.Bind("Preset Name Options", "Preset5", "Preset_5");
        WebhookURL = Config.Bind("Other", "WebhookURL", "none");
        WebhookSendResult = Config.Bind("Other", "WebhookSendResult", false);
        MatchCardImage = Config.Bind("Other", "MatchCardImage", true);
        YouTubeStreamUrl = Config.Bind("Other", "YouTubeStreamUrl", "");
        TownOfHostL.Modules.Streaming.StreamHub.BindConfig(Config);
        BetaBuildURL = Config.Bind("Other", "BetaBuildURL", "");
        MessageWait = Config.Bind("Other", "MessageWait", 0.5f);
        KillFlashAfterDeadByHost = Config.Bind("Other", "KillFlashAfterDeadByHost", false);
        LastKillCooldown = Config.Bind("Other", "LastKillCooldown", (float)30);
        LastShapeshifterCooldown = Config.Bind("Other", "LastShapeshifterCooldown", (float)30);

        var bootWatch = System.Diagnostics.Stopwatch.StartNew();
        // 役職パックは、役職・初期化・パッチを集めるより前に読む
        TownOfHostL.Modules.Packs.Load();
        PluginModuleInitializerAttribute.InitializeAll();
        long bootInit = bootWatch.ElapsedMilliseconds;

        IRandom.SetInstance(new NetRandomWrapper());

        hasArgumentException = false;
        ExceptionMessage = "";
        try
        {
            var type = typeof(RoleBase);
            var roleClassArray =
            CustomRoleManager.AllRolesClassType = TownOfHostL.Modules.Packs.AllTypes
                .Where(x => x.IsSubclassOf(type)).ToArray();

            TownOfHostL.Modules.Packs.CollectRoles(roleClassArray);
        }
        catch (Exception ex) when (ex is ArgumentException || ex.InnerException is ArgumentException)
        {
            TownOfHostL.Logger.Error("エラー:Dictionaryの値の重複を検出しました", "LoadDictionary");
            TownOfHostL.Logger.Exception(ex, "LoadDictionary");
            hasArgumentException = true;
            ExceptionMessage = ex.Message;
            ExceptionMessageIsShown = false;
        }
        // 役職の分類の表は、全役職クラスの RoleInfo が揃ってから組む (登録で重複が出ても組む)
        TownOfHostL.Core.RoleCatalog.Build();
        long bootRoles = bootWatch.ElapsedMilliseconds;
        TownOfHostL.Logger.Info($"{Application.version}", "AmongUs Version");

        var handler = TownOfHostL.Logger.Handler("GitVersion");
        handler.Info($"{nameof(ThisAssembly.Git.Branch)}: {ThisAssembly.Git.Branch}");
        handler.Info($"{nameof(ThisAssembly.Git.BaseTag)}: {ThisAssembly.Git.BaseTag}");
        handler.Info($"{nameof(ThisAssembly.Git.Commit)}: {ThisAssembly.Git.Commit}");
        handler.Info($"{nameof(ThisAssembly.Git.Commits)}: {ThisAssembly.Git.Commits}");
        handler.Info($"{nameof(ThisAssembly.Git.IsDirty)}: {ThisAssembly.Git.IsDirty}");
        handler.Info($"{nameof(ThisAssembly.Git.Sha)}: {ThisAssembly.Git.Sha}");
        handler.Info($"{nameof(ThisAssembly.Git.Tag)}: {ThisAssembly.Git.Tag}");

        ClassInjector.RegisterTypeInIl2Cpp<ErrorText>();
        ClassInjector.RegisterTypeInIl2Cpp<BooleanOptionItem.BooleanGameSetting>();
        ClassInjector.RegisterTypeInIl2Cpp<TownOfHostL.Modules.Recording.RecordTap>();
        TownOfHostL.Modules.Recording.ScreenRecorder.Init(Config);
        AddComponent<TownOfHostL.Modules.Recording.ScreenRecorderHost>();

        // かくれんぼの間に休ませる仕組みと delegate 型のキャッシュは、TOHL の Harmony を外しても残る別の Harmony に置く
        TownOfHostL.Core.VanillaHideAndSeek.Init(this);
        // ホストの操作盤 (左下のボタンから開く)
        AddComponent<TownOfHostL.Modules.HostPanel>();
        AddComponent<TownOfHostL.Modules.HostPanelButton>();
        AddComponent<TownOfHostL.Modules.RoleDictionary>();
        AddComponent<TownOfHostL.Modules.ReportWindow>();
        // TOHL のキー操作の割り当て (本編のキーボード割り当ての画面の横に出す)
        TownOfHostL.Modules.ModHotkeys.Init(Config);
        AddComponent<TownOfHostL.Modules.ModHotkeys.Panel>();
        TownOfHostL.Modules.SpawnEditor.TohlSpawnEditor.Init();
        AddComponent<TownOfHostL.Modules.SpawnEditor.SpawnPinEditor>();
        // 配信の重ね表示 (観客席・コメントの板・マップ投票)
        AddComponent<TownOfHostL.Modules.Streaming.StreamOverlay>();
        // 番犬の心拍と、終了の検知
        TownOfHostL.Modules.Watchdog.Init();
        AddComponent<TownOfHostL.Modules.Watchdog>();
        TownOfHostL.Core.Modes.PatchBundleSet.Init(Harmony);
        TownOfHostL.Core.Modes.DeferredPatches.Enabled = true;
        try { TownOfHostL.Core.Modes.PatchBundleSet.Apply(TownOfHostL.Core.Modes.ModeCatalog.Standard.LiveBundles); }
        finally { TownOfHostL.Core.Modes.DeferredPatches.Enabled = false; }
        TownOfHostL.Logger.Info($"init={bootInit}ms roles={bootRoles - bootInit}ms rest={bootWatch.ElapsedMilliseconds - bootRoles}ms", "BootTime");
        // まとめて保存する設定を、終了前に書き切る
        Application.quitting += new Action(TownOfHostL.Modules.OptionSaver.Flush);
        // ログは最後に閉じる (ほかの終了処理のログも残す)
        Application.quitting += new Action(TownOfHostL.Modules.LogStore.Stop);
    }
}
public enum CustomDeathReason
{
    Kill,
    Vote,
    Suicide,
    Spell,
    FollowingSuicide,
    Bite,
    Bombed,
    Misfire,
    Torched,
    Sniped,
    Shot,
    Revenge,
    Execution,
    Disconnected,
    Fall,
    Poisoning,
    Clean,
    NotGather,
    Senility,
    CounterAttack,
    Telekinesis,
    IgnitionBombed,

    // TownOfHost-hamo から移植
    Counter,
    Infected,
    Grim,
    Magic,
    Guess,
    TeleportKill,
    Trap,
    Hit,
    Suffocation,
    Swallowed,
    Poisoned,
    Launch,
    Compression,
    Evaporation,
    Retaliation,
    RuleViolation,
    MagicC,
    // 妖狐 (Nebula) の餓死
    Starved,
    // NGワーダーの言葉を言った
    NgWord,
    //セイレーンに誘われた部屋へ間に合わなかった
    Drowning,

    Win,
    etc = -1
}
public enum CustomWinner
{
    Draw = -1,
    Default = -2,
    None = -3,
    Impostor = CustomRoles.Impostor,
    Crewmate = CustomRoles.Crewmate,
    Jester = CustomRoles.Jester,
    Terrorist = CustomRoles.Terrorist,
    Lovers = CustomRoles.Lovers,
    Executioner = CustomRoles.Executioner,
    Arsonist = CustomRoles.Arsonist,
    Egoist = CustomRoles.Egoist,
    Jackal = CustomRoles.Jackal,

    AntiComplete = CustomRoles.AntiComplete,
    DarkHide = CustomRoles.DarkHide,
    NBakery = CustomRoles.Bakery,
    Workaholic = CustomRoles.Workaholic,
    LoveCutter = CustomRoles.LoveCutter,
    Lawyer = CustomRoles.Lawyer,
    God = CustomRoles.God,
    Pirate = CustomRoles.Pirate,

    RedL = CustomRoles.CCRedLeader,
    BlueL = CustomRoles.CCBlueLeader,
    YellowL = CustomRoles.CCYellowLeader,

    TaskPlayerB = CustomRoles.TaskPlayerB,
    SuddenDeathRed = 9010, SuddenDeathBlue = 9011, SuddenDeathYellow = 9012, SuddenDeathGreen = 9013, SuddenDeathPurple = 9014,

    // TownOfHost-hamo から移植
    Pavlov = CustomRoles.PavlovDog,
    StandMaster = CustomRoles.StandMaster,
    Eater = CustomRoles.Eater,
    Spectre = CustomRoles.Spectre,
    Spelunker = CustomRoles.Spelunker,
    Tuna = CustomRoles.Tuna,
    Vulture = CustomRoles.Vulture,
    Onmyoji = CustomRoles.Onmyoji,
    AntiHero = CustomRoles.AntiHero,
    Zombie = CustomRoles.Zombie,
    PlagueDoctor = CustomRoles.PlagueDoctor,
    CountKiller = CustomRoles.CountKiller,
    FakeJester = CustomRoles.FakeJester,
    Daoshi = CustomRoles.Daoshi,
    Romeo = CustomRoles.Romeo,
    MadonnaLovers = CustomRoles.MadonnaLovers,
    CupidLovers = CustomRoles.CupidLovers,
    RedLovers = CustomRoles.RedLovers,
    YellowLovers = CustomRoles.YellowLovers,
    BlueLovers = CustomRoles.BlueLovers,
    GreenLovers = CustomRoles.GreenLovers,
    WhiteLovers = CustomRoles.WhiteLovers,
    PurpleLovers = CustomRoles.PurpleLovers,
    OneLove = CustomRoles.OneLove,
    Mermaid = CustomRoles.Mermaid,
    Remotekiller = CustomRoles.Remotekiller,
    Chef = CustomRoles.Chef,
    Monochromer = CustomRoles.Monochromer,
    GrimReaper = CustomRoles.GrimReaper,
    MassMedia = CustomRoles.MassMedia,
    SantaClaus = CustomRoles.SantaClaus,
    DoppelGanger = CustomRoles.DoppelGanger,
    CurseMaker = CustomRoles.CurseMaker,
    Fox = CustomRoles.Fox,
    PhantomThief = CustomRoles.PhantomThief,
    MilkyWay = CustomRoles.Vega,
    MadBetrayer = CustomRoles.MadBetrayer,
    Strawdoll = CustomRoles.Strawdoll,
    Missioneer = CustomRoles.Missioneer,
    Flatfish = CustomRoles.Flatfish,
    Lupin = CustomRoles.Lupin,
    Catalyst = CustomRoles.Catalyst,
    Parity = CustomRoles.Parity,
    DarkSheriff = CustomRoles.DarkSheriff,
    Monika = CustomRoles.Monika,
    LoversBreaker = CustomRoles.LoversBreaker,
    Chatter = CustomRoles.Chatter,
    Suicider = CustomRoles.Suicider,
    BatGirl = CustomRoles.BatGirl,
    Scratcher = CustomRoles.Scratcher,
    Victim = CustomRoles.Victim,
    Amateras = CustomRoles.Amateras,
    Ruler = CustomRoles.Ruler,
    Sleeper = CustomRoles.Sleeper,
    Informant = CustomRoles.Informant,
    Typewriter = CustomRoles.Typewriter,
    VillainWolf = CustomRoles.VillainWolf,
    Mario = CustomRoles.Mario,

    MovieDirector = CustomRoles.MovieDirector,
    TreasureHunter = CustomRoles.TreasureHunter,
    Pacifist = CustomRoles.Pacifist,

    // TOH-K・TOH-Pko から
    Shyboy = CustomRoles.Shyboy,
    PokerFace = CustomRoles.PokerFace,
    Dancer = CustomRoles.Dancer,
    Decolor = CustomRoles.Decolor,
    Frust = CustomRoles.Frust,
    Huntman = CustomRoles.Huntman,
    Moira = CustomRoles.Moira,
    Vanity = CustomRoles.Vanity,
}
public enum SuffixModes
{
    None = 0,
    TOH_L,
    Streaming,
    Recording,
    RoomHost,
    OriginalName
}
public enum VoteMode
{
    Default,
    Suicide,
    SelfVote,
    Skip
}

public enum TieMode
{
    Default,
    All,
    Random
}
public enum AddonShowMode
{
    Default,
    All,
    TOH
}
public enum NameChange
{
    None,
    Crew,
    Color
}
public enum SyncColorMode
{
    None,
    Clone,
    fif_fif,
    ThreeCornered,
    Twin,
}