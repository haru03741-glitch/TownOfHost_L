using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;

using TownOfHostL.Roles.Core;

using static TownOfHostL.Translator;

namespace TownOfHostL;

public sealed class ChatCommandContext
{
    public readonly string[] Args;
    public readonly PlayerControl Player;
    /// <summary>ホストのチャット欄。他の人の /cmd では null</summary>
    public readonly ChatController Chat;
    /// <summary>取り消した後にチャット欄へ戻す文字</summary>
    public string CancelText = "";

    public ChatCommandContext(string[] args, PlayerControl player, ChatController chat)
    {
        Args = args;
        Player = player;
        Chat = chat;
    }
    public string Arg(int index) => index < Args.Length ? Args[index] : "";
}

/// <summary>
/// 1 つのコマンド。動く場面ごとに処理を持つ。
/// Local は打った本人の画面だけで動く (ホストでなくても使える)。Host はホストが打った時、Remote は他の人が送った時にホストの側で動く
/// (先頭の /cmd は有っても無くてもよい)。
/// </summary>
public sealed class ChatCommand
{
    public readonly string[] Names;
    public Action<ChatCommandContext> Local;
    public Action<ChatCommandContext> Host;
    public Action<ChatCommandContext> Remote;
    /// <summary>
    /// 打った文を他の人に見せたくないコマンド (耳打ちなど)。/cmd を付けずに送られた時は、本編がもう全員に配っているので、
    /// 大きな空白でチャット欄から押し出す。/cmd 付きは本編のサーバーがホストにしか届けないので押し出さない
    /// </summary>
    public bool Hidden;
    /// <summary>引数の書き方 (翻訳のキー)。チャット欄で名前の後ろに薄く出す</summary>
    public string Usage;
    /// <summary>モデレーター (Modules/Moderators) が送った時も Host の処理を行う。返事はホストの画面とモデレーター本人へ出る</summary>
    public bool ForModerator;
    /// <summary>
    /// 通常モードの役職と試合の仕組みが動いていない間 (本編のかくれんぼ) も使える。役職・会議・試合の勝ち負けに触れないコマンドだけに付ける。
    /// 付けていないコマンドは、その間は無い物として扱う (<see cref="ChatCommandTable.FindLive"/>)
    /// </summary>
    public bool AnyMode;
    /// <summary>ホストの設定で、他の人 (Remote) に使わせないようにできる</summary>
    public bool Restrictable;
    /// <summary>開発者の目印が付く人だけのコマンド。個別に止める設定は作らず、一覧にもその人にだけ見せる</summary>
    public bool DeveloperOnly;
    public OptionItem RestrictOption;
    public ChatCommand(params string[] names) => Names = names;
    /// <summary>モデレーターに使わせない設定 (ForModerator のコマンドだけ)</summary>
    public OptionItem ModeratorRestrictOption;
    /// <summary>ミニモデレーターに使わせない設定</summary>
    public OptionItem MiniRestrictOption;
    /// <summary>他の人がこのコマンドを使えないよう、ホストが止めているか</summary>
    public bool IsRestricted => RestrictOption != null && RestrictOption.GetBool();
    /// <summary>その人 (モデレーターかミニモデレーター) がこのコマンドを使えないか</summary>
    public bool StoppedFor(PlayerControl pc) => Modules.Moderators.LevelOf(pc) switch
    {
        Modules.Moderators.Level.Full => ModeratorRestrictOption != null && ModeratorRestrictOption.GetBool(),
        // ミニモデレーターは、選ぶ設定が OFF でも初めの決まりで絞る
        Modules.Moderators.Level.Mini => MiniRestrictOption == null || (ChatCommandTable.MiniHead?.GetBool() == true ? MiniRestrictOption.IsOn : MiniRestrictOption.DefaultValue != 0),
        _ => true,
    };
    public string UsageText => Usage == null ? "" : GetString(Usage);
    /// <summary>/help の一覧に出す説明 (翻訳のキー CmdHelp.名前)</summary>
    public string HelpText
    {
        get
        {
            var key = "CmdHelp." + Names[0].TrimStart('/');
            return Translator.HasString(key) ? GetString(key) : "";
        }
    }
}

/// <summary>チャットコマンドの登録表。名前は大文字小文字を区別しない。</summary>
public static class ChatCommandTable
{
    private static readonly ChatCommand[] All = Build().Concat(HamoCommands.Build()).ToArray();
    private static readonly Dictionary<string, ChatCommand> byName = BuildMap();

    /// <summary>今のモードで使えるコマンドを名前から探す。通常モードの仕組みが休んでいる間は <see cref="ChatCommand.AnyMode"/> の物だけ</summary>
    public static ChatCommand FindLive(string name)
    {
        var command = Find(name);
        return command == null || command.AnyMode || TownOfHostL.Core.Modes.PatchBundleSet.StandardLive ? command : null;
    }

    /// <summary>
    /// 試合中 (会議中も) に死んだ人 (幽霊) が打ったか。幽霊の言葉や運で決まる結果は、生きている人に見せない。
    /// ロビーと試合が終わった後は生死を問わない
    /// </summary>
    public static bool SpeaksAsGhost(PlayerControl speaker)
        => speaker != null && GameStates.IsInGame && !GameStates.IsLobby && !GameStates.IsEnded && !speaker.IsAlive();

    /// <summary>
    /// 打った人の結果 (サイコロ・/8ball など) を全員へ出す時の送り先。幽霊が打った時 (<see cref="SpeaksAsGhost"/>) は
    /// 死んだ人 (幽霊) へ 1 人ずつ送り、それ以外は全員 (byte.MaxValue) へ 1 度だけ送る
    /// </summary>
    public static void SendToSpeakerAudience(PlayerControl speaker, Action<byte> send)
    {
        if (!SpeaksAsGhost(speaker))
        {
            send(byte.MaxValue);
            return;
        }
        foreach (var pc in Main.AllPlayerControls)
            if (pc != null && pc.Data != null && !pc.Data.Disconnected && !pc.IsAlive()) send(pc.PlayerId);
    }

    public static ChatCommand Find(string name) => name != null && byName.TryGetValue(name, out var cmd) ? cmd : (HamoCommands.IsDice(name) ? byName.GetValueOrDefault("/dice") : null);

    /// <summary>
    /// コマンドを個別に止める設定。
    /// ・プレイヤーのコマンド: 他の人が送って動くコマンド (Remote を持つ物) を全部
    /// ・モデレーターのコマンド: モデレーターが使えるコマンド (ForModerator) を全部
    /// ホストだけのコマンドと、打った人の手元だけで動くコマンドは止めようがないので並べない
    /// </summary>
    public static void SetupCustomOption()
    {
        // 見出しはどのモードでも出し、子は本編のかくれんぼでも使えるコマンド (AnyMode) の物だけをかくれんぼの画面に出す
        var head = StringOptionItem.Create("RestrictGuestCommands", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Palette.CrewmateBlue)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode(withChildren: false);
        foreach (var cmd in All)
        {
            if (cmd.Remote == null || cmd.DeveloperOnly) continue;
            var label = string.Join(" ", cmd.Names);
            cmd.RestrictOption = StringOptionItem.Create("RestrictCommand." + cmd.Names[0].TrimStart('/'), new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
                .SetParent(head)
                .SetOptionName(() => string.Format(GetString("RestrictCommand"), label))
                .SetGameMode(CustomGameMode.All);
            if (cmd.AnyMode) cmd.RestrictOption.SetAnyMode(withChildren: false);
        }
        // モデレーターとミニモデレーターにできることは、1 つずつ「できる・できない」で選ぶ (0 = できる)
        OptionItem PowerHead(string name) => StringOptionItem.Create(name, new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Palette.CrewmateBlue)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode(withChildren: false);
        OptionItem Power(string prefix, ChatCommand cmd, OptionItem parent, bool can)
        {
            var label = string.Join(" ", cmd.Names);
            var option = StringOptionItem.Create(prefix + cmd.Names[0].TrimStart('/'), new string[] { "ModeratorPower.Can", "ModeratorPower.Cannot" }, can ? 0 : 1, TabGroup.ModMainSettings, false)
                .SetParent(parent)
                .SetOptionName(() => cmd.HelpText is { Length: > 0 } help ? $"{help} <size=70%>{cmd.Names[0]}</size>" : label)
                .SetGameMode(CustomGameMode.All);
            if (cmd.AnyMode) option.SetAnyMode(withChildren: false);
            return option;
        }
        var powers = All.Where(cmd => cmd.ForModerator && cmd.Host != null).ToArray();
        var modHead = PowerHead("RestrictModeratorCommands");
        foreach (var cmd in powers) cmd.ModeratorRestrictOption = Power("RestrictModCommand.", cmd, modHead, true);
        MiniHead = PowerHead("MiniModeratorCommands");
        foreach (var cmd in powers) cmd.MiniRestrictOption = Power("MiniModCommand.", cmd, MiniHead, MiniCan(cmd.Names[0]));
    }

    /// <summary>ミニモデレーターにできることを自分で選ぶ設定</summary>
    public static OptionItem MiniHead { get; private set; }

    // ミニモデレーターが初めから使えるコマンド (部屋の見回りと投票だけ。試合を始める・終える、追い出す、設定を変えるは使えない)
    private static bool MiniCan(string command) => command is "/mute" or "/unmute" or "/say" or "/kp" or "/aj" or "/poll" or "/pv" or "/pe" or "/timer" or "/rule" or "/brackout" or "/cstop";

    /// <summary>
    /// 打ちかけの名前 (/ から空白の前まで) に合う、今の自分が使えるコマンド。同じ名前があればそれ、無ければ表の順で前方が一致する最初の名前。
    /// ホストは Host と Local、それ以外は Remote と Local を持つコマンドだけを候補にする
    /// </summary>
    public static bool Suggest(string typed, out string name, out string usage)
    {
        name = null; usage = "";
        if (string.IsNullOrEmpty(typed) || typed.Length < 2) return false;
        bool host = AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost;
        bool Usable(ChatCommand c) => c.Local != null || (host ? c.Host != null : c.Remote != null);
        var exact = Find(typed);
        if (exact != null && Usable(exact))
        {
            name = typed; usage = exact.UsageText;
            return true;
        }
        foreach (var c in All)
        {
            if (!Usable(c)) continue;
            foreach (var n in c.Names)
                if (n.StartsWith(typed, StringComparison.OrdinalIgnoreCase)) { name = n; usage = c.UsageText; return true; }
        }
        return false;
    }

    private static Dictionary<string, ChatCommand> BuildMap()
    {
        var map = new Dictionary<string, ChatCommand>(StringComparer.OrdinalIgnoreCase);
        foreach (var cmd in All)
            foreach (var name in cmd.Names)
                if (!map.TryAdd(name, cmd)) Logger.Error($"コマンド {name} が二重に登録されています", "ChatCommandTable");
        return map;
    }

    private static ChatCommand[] Build() => new ChatCommand[]
    {
        new("/dump") { AnyMode = true, Local = Modules.DevCommands.Dump },
        new("/log") { AnyMode = true, Local = Modules.DevCommands.LogCommand },
        new("/dev") { AnyMode = true, Local = Modules.DevCommands.DevCommand },
        new("/v", "/version") { AnyMode = true, Local = _ => ShowVersions() },
        // 設定画面のチュートリアル (開いていれば今・無ければ次に開いた時に出す)
        new("/tutorial", "/tut", "/チュートリアル") { AnyMode = true, Local = SettingsUI.SettingsTour.Command },
        new("/addon", "/addons", "/アドオン") { AnyMode = true, Usage = "CommandUsage.Addon", ForModerator = true, Host = Modules.Addons.Command },
        new("/sr", "/setrole") { Usage = "CommandUsage.SelectRoles", Host = c => ChatCommands.SelectRolesCommand(c.Args) },
        new("/id", "/ids")
        {
            AnyMode = true,
            Restrictable = true,
            Host = _ => Modules.HostNote.Post(PlayerIdList()),
            Remote = c => Utils.SendMessageAutoSplit(PlayerIdList(), true, sendTo: c.Player.PlayerId),
        },
        new("/start") { AnyMode = true, Usage = "CommandUsage.Start", ForModerator = true, Host = StartCommand },
        new("/rehost", "/remake", "/立て直し") { AnyMode = true, Usage = "CommandUsage.Start", ForModerator = true, Host = Modules.RoomRebuild.Command },
        new("/end", "/abort", "/fe", "/forceend") { ForModerator = true, Host = c => EndAsDraw(c.Player) },
        new("/mt", "/endmeeting", "/mf", "/ms") { ForModerator = true, Host = _ => { if (GameStates.IsMeeting) MeetingHud.Instance.RpcClose(); } },
        new("/kick") { AnyMode = true, Usage = "CommandUsage.Kick", ForModerator = true, Host = c => ChatCommands.KickCommand(c.Args, ban: false, c.Player) },
        new("/mute") { AnyMode = true, Usage = "CommandUsage.Mute", ForModerator = true, Host = Modules.ChatMute.MuteCommand },
        new("/unmute") { AnyMode = true, Usage = "CommandUsage.Kick", ForModerator = true, Host = Modules.ChatMute.UnmuteCommand },
        new("/ban") { AnyMode = true, Usage = "CommandUsage.Ban", ForModerator = true, Host = c => ChatCommands.KickCommand(c.Args, ban: true, c.Player) },
        // 前の試合に居た人の再入室: 見つけた人を一括キック / このロビーだけ許す
        new("/kp", "/kickprevious", "/kickprev") { AnyMode = true, ForModerator = true, Host = _ => Modules.JoinGuard.KickDetected() },
        new("/aj", "/allowjoin") { AnyMode = true, ForModerator = true, Host = _ => Modules.JoinGuard.AllowThisLobby() },
        // 試合の結果を送る Discord の Webhook (URL・on・off・test)
        new("/webhook") { AnyMode = true, Usage = "CommandUsage.Webhook", Local = Modules.DiscordWebhook.Command },
        // Discord の VC bot (近接 VC と試合結果) へ様子を送る (Modules/Net/VcBotLink)
        new("/vc") { AnyMode = true, Usage = "CommandUsage.Vc", Local = Modules.Net.VcBotLink.Command },
        // 配信の YouTube のコメントを読む (URL・stop) と、視聴者の干渉の管理
        new("/yt", "/youtube") { AnyMode = true, Usage = "CommandUsage.YouTube", Local = Modules.Streaming.Audience.YouTubeCommand },
        new("/audience") { AnyMode = true, Usage = "CommandUsage.Audience", Local = Modules.Streaming.Audience.AudienceCommand },
        new("/mod", "/moderator") { AnyMode = true, Usage = "CommandUsage.PlayerId", Host = Modules.Moderators.Command },
        new("/minimod", "/mmod", "/minimoderator") { AnyMode = true, Usage = "CommandUsage.PlayerId", Host = Modules.Moderators.MiniCommand },
        // 設定を名前で探して変える (ロビーだけ)
        new("/cs", "/changesetting") { AnyMode = true, Usage = "CommandUsage.ChangeSetting", ForModerator = true, Host = Modules.SettingCommand.Command },
        new("/rs", "/roleset", "/役職設定") { Usage = "CommandUsage.RoleSetting", ForModerator = true, Host = Modules.RoleSettingCommand.Command },
        new("/poll") { Usage = "CommandUsage.Poll", ForModerator = true, Host = Modules.LobbyPoll.PollCommand },
        // 設定を番号で渡す・もらう / 前の試合と同じ設定に戻す
        new("/share") { AnyMode = true, Usage = "CommandUsage.Share", Host = Modules.SettingShare.Command },
        new("/again", "/lastsettings") { AnyMode = true, Usage = "CommandUsage.Again", Host = Modules.SettingRewind.Command },
        new("/pdesc", "/presetdesc") { AnyMode = true, Usage = "CommandUsage.PresetDesc", Host = Modules.PresetDescription.Command },
        new("/pv", "/presetvote") { ForModerator = true, Host = c => Modules.LobbyPoll.StartPresetVote(c.Player) },
        new("/pe", "/pollend") { ForModerator = true, Host = _ => Modules.LobbyPoll.Finish() },
        new("/offhat") { Usage = "CommandUsage.OffSkin", Host = c => SkinControle.ClearCommand(c, true, false, false, false) },
        new("/offskin") { Usage = "CommandUsage.OffSkin", Host = c => SkinControle.ClearCommand(c, false, true, false, false) },
        new("/offvisor") { Usage = "CommandUsage.OffSkin", Host = c => SkinControle.ClearCommand(c, false, false, true, false) },
        new("/offpet") { Usage = "CommandUsage.OffSkin", Host = c => SkinControle.ClearCommand(c, false, false, false, true) },
        new("/offskinall") { Usage = "CommandUsage.OffSkin", Host = c => SkinControle.ClearCommand(c, true, true, true, true) },
        new("/win", "/winner")
        {
            Host = _ => Utils.SendMessageAutoSplit("Winner: " + string.Join(",", Main.winnerList.Select(b => Main.AllPlayerNames[b])), true),
        },
        new("/l", "/lastresult")
        {
            Restrictable = true,
            Host = _ => Utils.ShowLastResult(),
            Remote = c => Utils.ShowLastResult(c.Player.PlayerId),
        },
        // バグ・要望の報告 (誰でも)。ホストの PC に書き足し、Webhook があれば送る
        // サイトのアカウントと Among Us を結ぶコードを、打った人にだけ出す (打ったことはログに残さない)
        new("/link")
        {
            Usage = "CommandUsage.Link",
            Local = Modules.WebLink.LocalCommand,
            Remote = Modules.WebLink.RemoteCommand,
        },
        // 二つ名 (Modules/TitleSystem): 一覧・番号で付ける・off で外す。TOHL を入れていない人はホストが代わりに鯖へ送る
        new("/title", "/ti", "/二つ名") { AnyMode = true, Usage = "CommandUsage.Title", Local = Modules.TitleSystem.LocalCommand, Remote = Modules.TitleSystem.RemoteCommand },
        // 二つ名のコマンドの使い方 (/ti h と同じ)。/ti の一覧の下に並べていた使い方をここへまとめた
        new("/tih", "/二つ名の使い方") { AnyMode = true, Local = Modules.TitleSystem.HelpLocal, Remote = Modules.TitleSystem.HelpRemote },
        // 運営のアンケート (Modules/Survey): 一覧・番号で中身・番号と選んだ番号か文で答える。TOHL を入れていない人はホストが代わりに鯖へ送る
        new("/survey", "/enq", "/アンケート") { Usage = "CommandUsage.Survey", Local = Modules.Survey.LocalCommand, Remote = Modules.Survey.RemoteCommand },
        // 役職のレアリティのアンケート (Modules/RoleRarity): 試合の後に、付いた役職・属性を S・A・B・C で答える
        new("/rr", "/rarity", "/レアリティ") { AnyMode = true, Usage = "CommandUsage.RoleRarity", Local = Modules.RoleRarity.LocalCommand, Remote = Modules.RoleRarity.RemoteCommand },
        // 役職アンケート (Modules/RolePoll): Discord の /poll roles で「ゲームでも答える」を ON にした物に、ほしい / いらない で答える
        new("/rolepoll", "/rpoll", "/役職アンケート") { Usage = "CommandUsage.RolePoll", Local = Modules.RolePoll.LocalCommand, Remote = Modules.RolePoll.RemoteCommand },
        // ウェルカムメッセージの見え方を見る (中身は運営が鯖で決める)
        new("/welcome", "/wm") { AnyMode = true, Host = Modules.WelcomeMessage.Command },
        // ロビーの準備OK (Modules/ReadyCheck)。ホストの設定で「コマンドで準備OK」が ON の時だけ効く
        // 配信 (OBS) に出す字をファイルへ書く (Modules/ObsOutput)。打った本人の PC だけ
        new("/obs") { AnyMode = true, Usage = "CommandUsage.Obs", Local = Modules.ObsOutput.Command },
        // ロビーの変身 (Modules/LobbyShapeshift)。ホストの設定で ON の時だけ効く
        new("/ss", "/変身") { AnyMode = true, Usage = "CommandUsage.LobbyShapeshift", Host = Modules.LobbyShapeshift.Command, Remote = Modules.LobbyShapeshift.Command },
        new("/ready", "/rd", "/準備") { AnyMode = true, Usage = "CommandUsage.Ready", Host = Modules.ReadyCheck.Command, Remote = Modules.ReadyCheck.Command },
        new("/bug", "/report", "/req") { AnyMode = true, Usage = "CommandUsage.Report", Host = Modules.BugReport.Host, Remote = Modules.BugReport.Remote },
        // 荒らしの通報 (Modules/TrollReport)。運営にだけ届き、相手には知らせない
        // 部屋のルールへの同意 (Modules/RoomRules)
        new("/agree", "/同意") { AnyMode = true, Host = Modules.RoomRules.Agree, Remote = Modules.RoomRules.Agree },
        new("/rp", "/troll", "/通報") { AnyMode = true, Usage = "CommandUsage.Troll", Host = Modules.TrollReport.Host, Remote = Modules.TrollReport.Remote },
        new("/co") { Restrictable = true, Usage = "CommandUsage.Co", Host = CoLog.Co, Remote = CoLog.Co },
        new("/colist", "/cl") { Restrictable = true, Host = CoLog.List, Remote = CoLog.List },
        new("/aco") { Restrictable = true, Usage = "CommandUsage.Aco", Host = CoLog.Aco, Remote = CoLog.Aco },
        new("/acl") { Restrictable = true, Host = CoLog.AddonList, Remote = CoLog.AddonList },
        // 試合や部屋で起きた出来事 (暗転・アンチチート・キック・BAN・変な切断) の控え (Modules/Incidents)
        new("/inc", "/incident", "/出来事") { AnyMode = true, Host = Modules.Incidents.Command },
        new("/kl", "/killlog")
        {
            Restrictable = true,
            Host = c => Utils.ShowKillLog(killsOnly: c.Arg(1).ToLowerInvariant() is "k" or "kill"),
            Remote = c => Utils.ShowKillLog(c.Player.PlayerId, c.Arg(1).ToLowerInvariant() is "k" or "kill"),
        },
        // 名前の変更は EHR 系に合わせて /rn。/r は EHR 系と同じく役職の説明に使う
        // 本編の入力欄では < > も [ ] も打てないので、(red)名前(/red) の書き方でも色や太字を付けられる (Modules/GuestRename)
        new("/rn", "/rename", "/name") { AnyMode = true, Usage = "CommandUsage.Rename", Host = c => Main.nickName = Modules.GuestRename.HostName(c), Remote = Modules.GuestRename.Remote },
        new("/r", "/hr")
        {
            Restrictable = true,
            Usage = "CommandUsage.Role",
            Host = c => ShowRoleInfo(Words(c), 1, byte.MaxValue, ShowActiveRoles),
            Remote = c => ShowRoleInfo(Words(c), 1, c.Player.PlayerId, ShowActiveRoles),
        },
        new("/hn", "/hidename")
        {
            Host = c =>
            {
                Main.HideName.Value = c.Args.Length > 1 ? c.Args.Skip(1).Join(delimiter: " ") : Main.HideName.DefaultValue.ToString();
                GameStartManagerPatch.HideName.text = Main.HideName.Value;
            },
        },
        new("/n", "/now")
        {
            Restrictable = true,
            Usage = "CommandUsage.Now",
            Host = c => ShowNow(c, byte.MaxValue),
            Remote = c => ShowNow(c, c.Player.PlayerId),
        },
        // 長くて途中で止めた返事の続き (/n などが上限の通数を超えた時に案内が出る)
        new("/more", "/続き")
        {
            Host = _ => { if (Utils.SendReplyRest(byte.MaxValue) is { } note) Utils.SendRawChat(note, PlayerControl.LocalPlayer.PlayerId); },
            Remote = c => { if (Utils.SendReplyRest(c.Player.PlayerId) is { } note) Utils.SendRawChat(note, c.Player.PlayerId); },
        },
        new("/mode") { Usage = "CommandUsage.Mode", Host = c => Core.VanillaHideAndSeek.Command(c.Args) },
        new("/sp")
        {
            Hidden = true,
            Usage = "CommandUsage.Spirit",
            Host = c => Roles.Crewmate.Medium.Command(c.Player, c.Arg(1)),
            Remote = c => Roles.Crewmate.Medium.Command(c.Player, c.Arg(1)),
        },
        new("/sh") { Hidden = true, Host = c => Roles.Neutral.Scratcher.Command(c.Player, false), Remote = c => Roles.Neutral.Scratcher.Command(c.Player, false) },
        new("/sha") { Hidden = true, Host = c => Roles.Neutral.Scratcher.Command(c.Player, true), Remote = c => Roles.Neutral.Scratcher.Command(c.Player, true) },
        new("/w") { Usage = "CommandUsage.ForceWin", Host = ForceWin },
        new("/dis") { Host = ForceDisconnectEnd },
        new("/h", "/help")
        {
            Restrictable = true,
            Usage = "CommandUsage.Help",
            Host = c => ShowHelp(c, byte.MaxValue, showGeneralHelp: true),
            Remote = c => ShowHelp(c, c.Player.PlayerId, showGeneralHelp: false),
        },
        // 自分の戦績 (ホストの手元に記録した分)
        new("/me", "/stats") { Restrictable = true, Host = Modules.PlayerStats.Command, Remote = Modules.PlayerStats.Command },
        new("/devtag") { DeveloperOnly = true, Host = Modules.DevTag.Command, Remote = Modules.DevTag.Command },
        new("/rw", "/rolewin") { Restrictable = true, Usage = "CommandUsage.RoleWin", Host = Modules.PlayerStats.RoleWinCommand, Remote = Modules.PlayerStats.RoleWinCommand },
        new("/m", "/myrole") { Restrictable = true, Host = ShowMyRole, Remote = ShowMyRole },
        // 第三陣営の勝利優先度の一覧 (/wp all で無効な役も)
        new("/wp", "/winpriority", "/優先度")
        {
            Restrictable = true,
            Usage = "CommandUsage.WinPriority",
            Host = c => WinPriority.Command(c, byte.MaxValue),
            Remote = c => WinPriority.Command(c, c.Player.PlayerId),
        },
        // 送っている途中のコマンドの返事を止める (長い一覧などを途中で切る)。ホストとモデレーターだけ
        new("/cstop") { AnyMode = true, ForModerator = true, Host = StopReplies },
        new("/mc")
        {
            Hidden = true,
            Host = c => Roles.Neutral.Muter.HandleRemainingChatCommand(PlayerControl.LocalPlayer),
            Remote = c => Roles.Neutral.Muter.HandleRemainingChatCommand(c.Player),
        },
        // 支配者のルールを選ぶ
        new("/ruler") { Hidden = true, Host = c => Roles.Neutral.Ruler.HandleRuleCommand(c.Player, c.Args), Remote = c => Roles.Neutral.Ruler.HandleRuleCommand(c.Player, c.Args) },
        // アマテラスに願いを伝える
        new("/wi", "/wish") { Hidden = true, Host = c => Roles.Neutral.Amateras.HandleWishCommand(c.Player, c.Args), Remote = c => Roles.Neutral.Amateras.HandleWishCommand(c.Player, c.Args) },
        // エクスペリエンサーのエンチャント
        new("/en")
        {
            Hidden = true,
            Host = c => { if (int.TryParse(c.Arg(1), out var id)) Roles.Impostor.Experiencer.Tryentrant(id, c.Player); },
            Remote = c => { if (int.TryParse(c.Arg(1), out var id)) Roles.Impostor.Experiencer.Tryentrant(id, c.Player); },
        },
        // ロミオとジュリエットの内緒話
        new("/rj", "/rjchat") { Hidden = true, Host = c => Roles.Neutral.RomeoJuliet.TrySendChat(c.Player, c.Args), Remote = c => Roles.Neutral.RomeoJuliet.TrySendChat(c.Player, c.Args) },
        // メッセンジャーの伝言
        new("/mes")
        {
            Hidden = true,
            Host = c => (c.Player.GetRoleClass() as Roles.Crewmate.Messenger)?.HandleCommand(c.Args),
            Remote = c => (c.Player.GetRoleClass() as Roles.Crewmate.Messenger)?.HandleCommand(c.Args),
        },
        // マッドマジックの変身先を選ぶ (会議で自投票した後)
        new("/mm")
        {
            Hidden = true,
            Host = c => (PlayerControl.LocalPlayer.GetRoleClass() as Roles.Madmate.MadMagic)?.HandleCommand(c.Args),
            Remote = c => (c.Player.GetRoleClass() as Roles.Madmate.MadMagic)?.HandleCommand(c.Args),
        },
        new("/t", "/template")
        {
            AnyMode = true,
            Restrictable = true,
            Usage = "CommandUsage.Template",
            Host = c =>
            {
                if (c.Args.Length > 1) TemplateManager.SendTemplate(c.Args[1]);
                else Modules.HostNote.Post($"{GetString("ForExample")}:\n{c.Args[0]} test");
            },
            Remote = c =>
            {
                if (c.Args.Length > 1) TemplateManager.SendTemplate(c.Args[1], c.Player.PlayerId);
                else Utils.SendMessageAutoSplit($"{GetString("ForExample")}:\n{c.Args[0]} test", true, sendTo: c.Player.PlayerId);
            },
        },
        new("/mw", "/messagewait")
        {
            AnyMode = true,
            Usage = "CommandUsage.MessageWait",
            Host = c =>
            {
                // 0・負・NaN だと送信待ちの列が毎フレーム送り、公式鯖に切られうるので 0.1 秒以上に丸める (設定に残るので)
                if (c.Args.Length > 1 && float.TryParse(c.Args[1], out float sec) && !float.IsNaN(sec) && !float.IsInfinity(sec))
                {
                    sec = Math.Max(0.1f, sec);
                    Main.MessageWait.Value = sec;
                    Utils.SendMessageAutoSplit(string.Format(GetString("Message.SetToSeconds"), sec), true, sendTo: 0);
                }
                else Utils.SendMessageAutoSplit($"{GetString("Message.MessageWaitHelp")}\n{GetString("ForExample")}:\n{c.Args[0]} 3", true, sendTo: 0);
            },
        },
        new("/say")
        {
            AnyMode = true,
            Usage = "CommandUsage.Say",
            ForModerator = true,
            Host = c =>
            {
                if (c.Args.Length <= 1) return;
                var title = c.Player == null || c.Player.AmOwner
                    ? $"<color=#ff0000>{GetString("MessageFromTheHost")}</color>"
                    : $"<color=#ffaa00>{string.Format(GetString(Modules.Moderators.LevelOf(c.Player) == Modules.Moderators.Level.Mini ? "MessageFromMiniModerator" : "MessageFromModerator"), c.Player.GetPlainName())}</color>";
                Utils.SendMessageAutoSplit(c.Args.Skip(1).Join(delimiter: " "), true, title);
            },
        },
        new("/exile")
        {
            Usage = "CommandUsage.PlayerId",
            Host = c => { if (c.Args.Length > 1 && int.TryParse(c.Args[1], out int id)) Utils.GetPlayerById(id)?.RpcExileV3(CustomDeathReason.etc, keepExisting: true); },
        },
        new("/kill")
        {
            Usage = "CommandUsage.PlayerId",
            Host = c => { if (c.Args.Length > 1 && int.TryParse(c.Args[1], out int id)) TownOfHostL.Roles.Core.Kill.Suicide(Utils.GetPlayerById(id)); },
        },
        new("/vo", "/voice") { Restrictable = true, Host = HostVoice, Remote = RemoteVoice },
        new("/killFlash", "/kf")
        {
            Restrictable = true,
            Host = c => Utils.SetKillFlashAfterDead(c.Player, true),
            Remote = c => Utils.SetKillFlashAfterDead(c.Player),
        },
        new("/ws", "/whisper")
        {
            Restrictable = true,
            Usage = "CommandUsage.Whisper",
            Hidden = true,
            Host = Modules.Whisper.Command,
            Remote = Modules.Whisper.Command,
        },
        new("/time")
        {
            // 打った人が分かると役職が割れるので、他の人のチャット欄から押し出す
            Hidden = true,
            Host = c => Modules.MeetingTimeManager.UseRoleAbility(c.Player),
            Remote = c => Modules.MeetingTimeManager.UseRoleAbility(c.Player),
        },
        new("/psy", "/psychic")
        {
            // 打った人が分かると霊媒師だと割れるので、他の人のチャット欄から押し出す
            Hidden = true,
            Usage = "CommandUsage.PlayerId",
            Host = Roles.Crewmate.Psychic.MeetingCommand,
            Remote = Roles.Crewmate.Psychic.MeetingCommand,
        },
        // 秘匿を統一している時の陣営チャット (自分の陣営へだけ届く)
        new("/c")
        {
            Usage = "CommandUsage.TeamChat",
            Hidden = true,
            Host = Modules.TeamChat.CommonCommand,
            Remote = Modules.TeamChat.CommonCommand,
        },
        new("/tc", "/teamchat")
        {
            Usage = "CommandUsage.TeamChat",
            Hidden = true,
            Host = Modules.TeamChat.ImpostorCommand,
            Remote = Modules.TeamChat.ImpostorCommand,
        },
        new("/lc", "/loverschat")
        {
            Usage = "CommandUsage.TeamChat",
            Hidden = true,
            Host = Modules.TeamChat.LoversCommand,
            Remote = Modules.TeamChat.LoversCommand,
        },
        new("/jc", "/jackalchat")
        {
            Usage = "CommandUsage.TeamChat",
            Hidden = true,
            Host = Modules.TeamChat.JackalCommand,
            Remote = Modules.TeamChat.JackalCommand,
        },
        new("/pc", "/pavlovchat")
        {
            Usage = "CommandUsage.TeamChat",
            Hidden = true,
            Host = Modules.TeamChat.PavlovCommand,
            Remote = Modules.TeamChat.PavlovCommand,
        },
        new("/fc", "/freeterchat")
        {
            Usage = "CommandUsage.TeamChat",
            Hidden = true,
            Host = Modules.TeamChat.FreeterCommand,
            Remote = Modules.TeamChat.FreeterCommand,
        },
        new("/sc", "/standchat")
        {
            Usage = "CommandUsage.TeamChat",
            Hidden = true,
            Host = Modules.TeamChat.StandCommand,
            Remote = Modules.TeamChat.StandCommand,
        },
        // 暗転・画面の固まりから戻す (Modules/Net/ScreenRescue)。ホストとモデレーターは全員か 1 人、他の人は自分
        new("/brackout", "/bo")
        {
            Usage = "CommandUsage.Brackout",
            ForModerator = true,
            Host = Modules.Net.ScreenRescue.HostCommand,
            Remote = Modules.Net.ScreenRescue.SelfCommand,
        },
    };

    private static void ShowVersions()
    {
        string versionText = "";
        foreach (var kvp in Main.playerVersion.OrderBy(pair => pair.Key))
            versionText += $"{kvp.Key}:{Utils.GetPlayerById(kvp.Key)?.GetPlainName()}:{kvp.Value.forkId}/{kvp.Value.version}({kvp.Value.tag})\n";
        if (versionText != "") Modules.HostNote.Post(versionText);
    }

    /// <summary>「ID: 名前」を ID の順に並べた一覧。/sr /kick /ws などで相手を ID で指すため</summary>
    internal static string PlayerIdList()
        => string.Join("\n", Main.AllPlayerControls
            .Where(pc => pc != null && pc.Data != null)
            .OrderBy(pc => pc.PlayerId)
            .Select(pc => $"{pc.PlayerId}: {pc.GetPlainName()}" + (pc.AmOwner ? " " + Translator.GetString("Message.IdListYou") : "")));

    /// <summary>
    /// /start: 開始のカウントダウンを始める。/start 秒数 で残りをその秒数 (60 秒まで) に、/start c でカウントダウンを取りやめる (ロビーだけ)
    /// </summary>
    private static void StartCommand(ChatCommandContext c)
    {
        if (!GameStates.IsLobby || !GameStartManager.InstanceExists) return;
        var gsm = GameStartManager.Instance;
        var arg = c.Arg(1).ToLowerInvariant();
        if (arg is "c" or "cancel")
        {
            if (GameStates.IsCountDown) gsm.ResetStartState();
            return;
        }
        if (!GameStates.IsCountDown) gsm.BeginGame();
        if (GameStates.IsCountDown && float.TryParse(arg, out var sec) && sec >= 0f)
            gsm.countDownTimer = Math.Min(sec, 60f);
    }

    /// <summary>/end: 廃村にする (Shift+Enter+L と同じ)</summary>
    internal static void EndAsDraw(PlayerControl by = null) => EndWith(CustomWinner.Draw, by);

    /// <summary>勝者を決めて試合を終える (/end・/sw)。鬼の体の差し替えの窓の間は GameManager が無いので何もしない</summary>
    internal static void EndWith(CustomWinner winner, PlayerControl by = null)
    {
        if (!GameStates.IsInGame || !Main.IsSetRoleFinished || !GameManager.Instance) return;
        Logger.Info($"コマンドで試合を終える: {winner} (打った人: {(by != null ? by.GetRealName() : "ホスト")})", "EndGame");
        CustomWinnerHolder.ResetAndSetWinner(winner);
        GameManager.Instance.LogicFlow.CheckEndCriteria();
    }

    /// <summary>
    /// /cstop: まだ送っていないコマンドの返事を捨てる (ホストとモデレーターだけ)。
    /// 自分宛てと全員宛て (ホストのコマンドの返事は全員へ出る物が多い)、「/cstop all」なら送信待ちを全部
    /// </summary>
    private static void StopReplies(ChatCommandContext c)
    {
        var id = c.Player.PlayerId;
        var all = c.Arg(1).Equals("all", StringComparison.OrdinalIgnoreCase);
        int removed = Main.MessagesToSend.RemoveAll(m => all || m.Item2 == id || m.Item2 == byte.MaxValue);
        Logger.Info($"/cstop: {c.Player.GetRealName()} が送信待ちを {removed} 件止めた (all={all})", "ChatCommand");
        Utils.SendMessageAutoSplit(string.Format(GetString("ChatStop.Stopped"), removed), false, sendTo: id);
    }

    private static void ShowMyRole(ChatCommandContext c)
    {
        if (AmongUsClient.Instance.IsGameStarted) Utils.ShowMyRoleInfo(c.Player, c.Player.PlayerId);
    }

    // 空白が続いて空の引数が挟まっても (「/n  r 役職」) 読めるように、空でない語だけを見る
    private static string[] Words(ChatCommandContext c) => c.Args.Where(a => a.Length > 0).ToArray();

    /// <summary>
    /// words[from] 以降を役職名として説明を返す (/r 役職名・/n r 役職名・/h r 役職名)。役職名が無い時は emptyAction
    /// </summary>
    private static void ShowRoleInfo(string[] words, int from, byte sendTo, Action<byte> emptyAction)
    {
        var role = string.Join(" ", words.Skip(from)).Trim();
        if (role.Length == 0) emptyAction(sendTo);
        else ChatCommands.GetRolesInfo(role, sendTo);
    }

    // 役職名が無い /r と /n r は有効な役職の一覧、/h r は使い方
    private static void ShowActiveRoles(byte sendTo) => Utils.ShowActiveRoles(sendTo);
    private static void ShowRoleHelp(byte sendTo) => Utils.ShowRoleHelpIndex(sendTo);

    private static void ShowNow(ChatCommandContext c, byte sendTo)
    {
        var words = Words(c);
        switch (words.ElementAtOrDefault(1)?.ToLowerInvariant())
        {
            case "r":
            case "roles":
                ShowRoleInfo(words, 2, sendTo, ShowActiveRoles);
                break;
            case "v":
            case "vanilla":
                Utils.ShowVanillaSetting(sendTo);
                break;
            case "s":
            case "settings":
                // 設定だけ (役職の確率は /n r)
                Utils.ShowActiveSettings(sendTo, settingsOnly: true);
                break;
            // 区分ごとの役職と設定 (全部の一覧は長く、途中で切れるので)
            case "i":
            case "imp":
            case "impostor":
                Utils.ShowActiveRolesOf(TabGroup.ImpostorRoles, sendTo);
                break;
            case "m":
            case "mad":
            case "madmate":
                Utils.ShowActiveRolesOf(TabGroup.MadmateRoles, sendTo);
                break;
            case "c":
            case "crew":
            case "crewmate":
                Utils.ShowActiveRolesOf(TabGroup.CrewmateRoles, sendTo);
                break;
            case "ne":
            case "neutral":
                Utils.ShowActiveRolesOf(TabGroup.NeutralRoles, sendTo);
                break;
            case "u":
            case "unit":
                Utils.ShowActiveRolesOf(TabGroup.UnitRoles, sendTo);
                break;
            case "a":
            case "addon":
            case "addons":
                Utils.ShowActiveRolesOf(TabGroup.Addons, sendTo);
                break;
            case "g":
            case "ghost":
                Utils.ShowActiveRolesOf(TabGroup.GhostRoles, sendTo);
                break;
            default:
                Utils.ShowActiveSettings(sendTo);
                break;
        }
    }

    private static void ShowHelp(ChatCommandContext c, byte sendTo, bool showGeneralHelp)
    {
        var words = Words(c);
        switch (words.ElementAtOrDefault(1)?.ToLowerInvariant())
        {
            case "r":
            case "roles":
                ShowRoleInfo(words, 2, sendTo, ShowRoleHelp);
                break;
            case "n":
            case "now":
                // 有効な役職の長い説明を全部並べるので、ホストが打っても全員へは送らない (数百通になり、他の返事や会議の案内が詰まる)。
                // 他の人は自分で /h n を打てば見られる
                Utils.ShowActiveSettingsHelp(sendTo == byte.MaxValue ? (c.Player ?? PlayerControl.LocalPlayer).PlayerId : sendTo);
                break;
            case null:
                ShowCommandList(c.Player, showGeneralHelp, null);
                break;
            default:
                ShowCommandList(c.Player, showGeneralHelp, string.Join(" ", words.Skip(1)));
                break;
        }
    }

    /// <summary>
    /// その人に見せるコマンドを、誰が使えるか (0 みんな / 1 ホストとモデレーター / 2 ホストだけ) → 種類 の順にまとめる。
    /// ホストは全部、他の人はホストが止めていない物 (モデレーターはモデレーターの物も)。/h の目次・種類・1 つの説明で同じ物を使う
    /// </summary>
    private static List<(int who, int cat, List<ChatCommand> cmds)> VisibleCommands(PlayerControl to, bool asHost)
    {
        var moderator = !asHost && Modules.Moderators.Is(to);
        var groups = new SortedDictionary<(int who, int cat), List<ChatCommand>>();
        foreach (var cmd in All)
        {
            // 開発者だけのコマンドは、開発者にだけ見せる
            if (cmd.Names[0] is "/dev" or "/log" && !DebugModeManager.AmDebugger) continue;
            if (cmd.DeveloperOnly && !Modules.DevTag.IsDeveloper(to)) continue;
            // 陣営チャットは、統一していればラバーズ以外を /c にまとめ、していなければ /c を出さない
            if (Modules.TeamChat.HidesInHelp(cmd.Names[0])) continue;
            int who;
            if (asHost)
            {
                if (cmd.Host == null && cmd.Local == null) continue;
                who = AudienceOf(cmd);
            }
            else
            {
                if (moderator && ForModeratorOnly(cmd)) { if (cmd.StoppedFor(to)) continue; who = 1; }
                else if (cmd.Remote == null || cmd.IsRestricted) continue;
                else who = 0;
            }
            var key = (who, CategoryOf(cmd.Names[0]));
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = new();
            list.Add(cmd);
        }
        return groups.Select(kv => (kv.Key.who, kv.Key.cat, kv.Value)).ToList();
    }

    private static bool ForModeratorOnly(ChatCommand cmd) => cmd.ForModerator && cmd.Host != null && cmd.Remote == null;
    // 他の人が送って動く物だけを「みんな」にする (手元だけで動く配信・開発用などはホストの所に出す)
    private static int AudienceOf(ChatCommand cmd) => ForModeratorOnly(cmd) ? 1 : cmd.Remote != null ? 0 : 2;

    /// <summary>
    /// /h: 打った人が使えるコマンドを、その人にだけ出す。表から作るので、足したコマンドもそのまま載る。
    /// ・/h … 目次 (種類ごとに番号とコマンドの名前だけ。チャットが流れないよう短く)
    /// ・/h 番号 / /h 種類の名前 … その種類のコマンドを、書き方と説明つきで
    /// ・/h /kl (/h kl) … そのコマンド 1 つの説明
    /// ・/h all … 全部を説明つきで
    /// </summary>
    private static void ShowCommandList(PlayerControl to, bool asHost, string query)
    {
        if (to == null) return;
        var groups = VisibleCommands(to, asHost);
        // 字は少し大きく、行の間は詰める (hamo の /h に近い見え方。小さい字が詰まって見えづらいという声があった)
        const string Format = "<size=78%><line-height=2.18pic>";
        string CatName(int cat) => GetString("CmdCat." + CategoryKeys[cat]);

        var q = (query ?? "").Trim();
        var lower = q.ToLowerInvariant();
        string Title() => $"<#ffd84a>【{GetString("CommandList").TrimEnd(':', '：')}】</color>";

        // /h: 使えるコマンドを、誰が使えるか → 種類の見出しの下に 1 コマンド 1 行 (名前と短い説明) で。
        // ホストは「みんな」の分だけを説明つきにし、ホスト・モデレーター用は種類ごとに名前だけ並べる (全部を説明つきにすると何十通にもなって流れる)。
        // /h ホスト … ホスト・モデレーター用を説明つきで / /h all … 全部を説明つきで。
        // 誰が使えるかと種類の見出しは、その最初のコマンドと同じまとまりにする (見出しだけが前の通の終わりに残らないように)
        bool all = lower is "all" or "a" or "全部" or "ぜんぶ" or "すべて";
        bool hostOnly = lower is "host" or "ホスト" or "ほすと" or "mod" or "モデレーター";
        if (q.Length == 0 || all || hostOnly)
        {
            var blocks = new List<string>();
            int last = -1;
            bool folded = false;
            for (int i = 0; i < groups.Count; i++)
            {
                var (who, cat, cmds) = groups[i];
                if (hostOnly && who == 0) continue;
                var head = $"<#{CategoryColors[cat]}><b>■ {i + 1} {CatName(cat)}</b></color>\n";
                if (who != last) head = AudienceHead(who) + head;
                last = who;
                // /h だけのホスト: ホスト・モデレーター用は名前だけ
                if (q.Length == 0 && asHost && who > 0)
                {
                    blocks.Add(head + $"<#7fdcff>{string.Join("  ", cmds.Select(x => x.Names[0]))}</color>");
                    folded = true;
                    continue;
                }
                for (int k = 0; k < cmds.Count; k++) blocks.Add((k == 0 ? head : "") + Compact(cmds[k]));
            }
            if (blocks.Count == 0)
            {
                Utils.SendMessageAutoSplit(string.Format(GetString("CommandList.NotFound"), q), true, sendTo: to.PlayerId);
                return;
            }
            if (folded) blocks.Add("<#ffd84a>" + GetString("CommandList.HostFolded") + "</color>");
            blocks.Add("<#bdbdbd>" + GetString("CommandList.Footer") + "</color>");
            Utils.SendBlocks(blocks, Title(), to.PlayerId, Format);
            return;
        }

        // /h 目次: 種類ごとに番号とコマンドの名前だけ (短く見たい時)
        if (lower is "目次" or "もくじ" or "index" or "i")
        {
            // 誰が使えるかの見出しと、その最初の種類は同じまとまりにする
            var blocks = new List<string>();
            int last = -1;
            for (int i = 0; i < groups.Count; i++)
            {
                var (who, cat, cmds) = groups[i];
                var line = $"<#{CategoryColors[cat]}><b>■ {i + 1} {CatName(cat)}</b></color>  <#7fdcff>{string.Join("  ", cmds.Select(x => x.Names[0]))}</color>";
                if (who != last) line = AudienceHead(who) + line;
                last = who;
                blocks.Add(line);
            }
            blocks.Add("<#e6e6e6>" + GetString("CommandList.Footer") + "</color>");
            Utils.SendBlocks(blocks, Title(), to.PlayerId, Format);
            return;
        }

        if (int.TryParse(q, out var number) && number >= 1 && number <= groups.Count)
        {
            SendGroup(number - 1);
            return;
        }
        // /付きならコマンドを先に、無ければ種類の名前を先に見る (「c」が「チャット」に当たらないよう、種類は 2 字以上)
        if (q.StartsWith('/') && TrySendCommand(q)) return;
        var nq = SettingsSearch.Normalize(q);
        if (nq.Length >= 2)
        {
            bool any = false;
            for (int i = 0; i < groups.Count; i++)
            {
                var cat = groups[i].cat;
                if (SettingsSearch.Normalize(CatName(cat)).Contains(nq, StringComparison.Ordinal) || CategoryKeys[cat].ToLowerInvariant() == lower)
                {
                    SendGroup(i);
                    any = true;
                }
            }
            if (any) return;
        }
        if (TrySendCommand("/" + q.TrimStart('/'))) return;
        Utils.SendMessageAutoSplit(string.Format(GetString("CommandList.NotFound"), q), true, sendTo: to.PlayerId);

        // その種類のコマンドを、1 つずつ「名前 別名 書き方」「　説明」の 2 行で
        void SendGroup(int index)
        {
            var (who, cat, cmds) = groups[index];
            var blocks = cmds.Select(Entry).ToList();
            var title = $"<#{CategoryColors[cat]}><b>{index + 1} {CatName(cat)}</b></color> <size=80%><#{AudienceColors[who]}>({GetString(AudienceKeys[who])})</color></size>";
            Utils.SendBlocks(blocks, title, to.PlayerId, Format);
        }

        bool TrySendCommand(string name)
        {
            var cmd = Find(name.Split(' ')[0]);
            if (cmd == null) return false;
            var group = groups.FirstOrDefault(g => g.cmds.Contains(cmd));
            if (group.cmds == null) return false;
            var sb = new System.Text.StringBuilder();
            if (cmd.Names.Length > 1) sb.Append(GetString("CommandList.Aliases")).Append(": ").Append(string.Join(" ", cmd.Names.Skip(1))).Append('\n');
            var usage = cmd.UsageText;
            sb.Append(GetString("CommandList.Usage")).Append(": <#ffe08c>").Append(cmd.Names[0]).Append(usage != "" ? " " + usage : "").Append("</color>\n");
            if (cmd.HelpText != "") sb.Append(cmd.HelpText).Append('\n');
            sb.Append(GetString("CommandList.Who")).Append(": <#").Append(AudienceColors[group.who]).Append('>').Append(GetString(AudienceKeys[group.who])).Append("</color>");
            sb.Append(" ・ <#").Append(CategoryColors[group.cat]).Append('>').Append(CatName(group.cat)).Append("</color>");
            Utils.SendMessageAutoSplit(Format + sb, true, $"<#7fdcff><b>{cmd.Names[0]}</b></color>", to.PlayerId, Format);
            return true;
        }
    }

    // 誰が使えるかの見出し (hamo の「【~~~ 全員 ~~~】」と同じ形)
    private static string AudienceHead(int who)
        => $"<size=110%><#{AudienceColors[who]}><b>【~~~ {GetString(AudienceKeys[who])} ~~~】</b></color></size>\n";

    // 短い別名 (一覧に添える。長い物と、名前と同じ読みの物は /h /now で見る)
    private static string ShortAliases(ChatCommand cmd)
    {
        var shorts = cmd.Names.Skip(1).Where(n => n.Length <= 5).Take(2).Select(n => n.TrimStart('/')).ToList();
        return shorts.Count == 0 ? "" : $" <#c8c8c8>({string.Join(" ", shorts)})</color>";
    }

    // /h の全部の一覧の 1 行: 「/now (n)  説明」(hamo の形。書き方は /h /now で見る)。
    // 名前を目立たせ、説明は薄い色で、括弧の補足を外して短くする (補足は /h /now の 1 つの説明に出る)
    private static string Compact(ChatCommand cmd)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("<#7fdcff><b>").Append(cmd.Names[0]).Append("</b></color>").Append(ShortAliases(cmd));
        var help = ShortHelp(cmd.HelpText);
        if (help != "") sb.Append("  <#d8d8d8>").Append(help).Append("</color>");
        return sb.ToString();
    }

    // 説明の終わりの「(…)」の補足を外す。外すと短くなりすぎる物 (補足が本体の物) はそのまま
    private static string ShortHelp(string help)
    {
        if (string.IsNullOrEmpty(help)) return "";
        var t = help.TrimEnd();
        if (!t.EndsWith(')') && !t.EndsWith('）')) return t;
        int open = Math.Max(t.LastIndexOf(" ("), t.LastIndexOf('（'));
        if (open < 6) return t;
        return t[..open].TrimEnd(' ', '、', ',', '・');
    }

    // /h の種類の中の 1 つのコマンド: 「/now (別名) - 説明」と、書き方があれば次の行に「例: /now 書き方」
    private static string Entry(ChatCommand cmd)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("<#7fdcff><b>").Append(cmd.Names[0]).Append("</b></color>");
        if (cmd.Names.Length > 1) sb.Append(" <#c8c8c8>(").Append(string.Join(" ", cmd.Names.Skip(1).Select(n => n.TrimStart('/')))).Append(")</color>");
        var help = cmd.HelpText;
        if (help != "") sb.Append("\n　<#d8d8d8>").Append(help).Append("</color>");
        var usage = cmd.UsageText;
        if (usage != "") sb.Append("\n　<#ffe08c>").Append(GetString("CommandList.Usage")).Append(": ").Append(cmd.Names[0]).Append(' ').Append(usage).Append("</color>");
        return sb.ToString();
    }

    private static readonly string[] AudienceKeys = { "CmdCat.Everyone", "CmdCat.ModeratorOnly", "CmdCat.HostOnly" };
    private static readonly string[] AudienceColors = { "8cffff", "7ee0a0", "ffd84a" };

    public sealed class DictionaryCommand
    {
        public string Name;
        public string[] Aliases;
        public string Usage;
        public string Help;
        /// <summary>0 みんな / 1 ホストとモデレーター / 2 ホストだけ</summary>
        public int Audience;
        public string AudienceName;
        public string AudienceColor;
        public string CategoryName;
        public string CategoryColor;
    }

    /// <summary>
    /// 役職辞典のコマンドの欄の中身。誰が使えるか (みんな / ホストとモデレーター / ホストだけ) → 種類の順に、全部のコマンドを並べる。
    /// 分け方はホストの /h と同じ
    /// </summary>
    /// <param name="forWeb">Web サイトの一覧に書き出す時。開発者用・隠しコマンドは入れない</param>
    public static List<DictionaryCommand> ForDictionary(bool forWeb = false)
    {
        var list = new List<(DictionaryCommand cmd, int cat, int order)>();
        int order = 0;
        foreach (var cmd in All)
        {
            order++;
            if (forWeb && (cmd.Hidden || cmd.DeveloperOnly || cmd.Names[0] is "/dev" or "/log")) continue;
            if (cmd.Names[0] is "/dev" or "/log" && !DebugModeManager.AmDebugger) continue;
            if (cmd.DeveloperOnly && !Modules.DevTag.IsDeveloper(PlayerControl.LocalPlayer)) continue;
            if (cmd.Host == null && cmd.Local == null && cmd.Remote == null) continue;
            int who = AudienceOf(cmd);
            int cat = CategoryOf(cmd.Names[0]);
            list.Add((new DictionaryCommand
            {
                Name = cmd.Names[0],
                Aliases = cmd.Names.Skip(1).ToArray(),
                Usage = cmd.UsageText,
                Help = cmd.HelpText,
                Audience = who,
                AudienceName = GetString(AudienceKeys[who]),
                AudienceColor = AudienceColors[who],
                CategoryName = GetString("CmdCat." + CategoryKeys[cat]),
                CategoryColor = CategoryColors[cat],
            }, cat, order));
        }
        return list.OrderBy(x => x.cmd.Audience).ThenBy(x => x.cat).ThenBy(x => x.order).Select(x => x.cmd).ToList();
    }

    // /h の一覧のまとまり (並びもこの順)。どこにも当てはまらないコマンドは「その他」
    private static readonly string[] CategoryKeys = { "Info", "Role", "Chat", "Account", "Room", "Game", "Player", "Vote", "Stream", "Fun", "Other", "Dev" };
    private static readonly string[] CategoryColors = { "8cffff", "ffb0b0", "b7ff8c", "ffd27f", "a8c8ff", "ff8c8c", "ffb86c", "d9a3ff", "ff9ae8", "ffe08c", "cccccc", "9a9a9a" };
    private static int CategoryOf(string name) => name.ToLowerInvariant() switch
    {
        // 情報 (試合・設定・役職を見る)
        "/h" or "/n" or "/more" or "/r" or "/m" or "/l" or "/kl" or "/win" or "/id" or "/v" or "/rule" or "/timer" or "/colist" or "/acl" or "/inc" or "/wp" or "/tutorial" => 0,
        "/bt" or "/psy" or "/time" or "/mc" or "/mm" or "/co" or "/aco" or "/killflash" => 1,
        "/c" or "/tc" or "/lc" or "/jc" or "/pc" or "/sc" or "/ws" or "/t" or "/say" or "/vo" or "/mw" or "/nc" or "/ns" or "/hn" or "/cstop" => 2,
        "/me" or "/rw" or "/title" or "/tih" or "/link" or "/survey" or "/rolepoll" or "/rr" => 3,
        "/bug" or "/rp" or "/brackout" or "/agree" or "/ready" or "/welcome" or "/addon" => 4,
        // ゲームの操作 (ホスト・モデレーター)
        "/start" or "/rehost" or "/end" or "/mt" or "/w" or "/dis" or "/exile" or "/kill" or "/rev" or "/fm" or "/apt" or "/kc" or "/sw" or "/mode" or "/sr" or "/s" or "/d" or "/cs" => 5,
        "/kick" or "/mute" or "/unmute" or "/ban" or "/kp" or "/aj" or "/mod" or "/minimod" or "/rn" or "/offhat" or "/offskin" or "/offvisor" or "/offpet" or "/offskinall" => 6,
        "/poll" or "/pv" or "/pe" => 7,
        "/pdesc" or "/share" or "/again" => 5,
        "/webhook" or "/vc" or "/yt" or "/audience" or "/obs" => 8,
        "/8ball" or "/dice" => 9,
        "/dump" or "/log" or "/dev" or "/devtag" => 11,
        _ => 10,
    };

    private static void ForceWin(ChatCommandContext c)
    {
        if (!GameStates.IsInGame) return;
        switch (c.Arg(1))
        {
            case "crewmate":
                GameManager.Instance.enabled = false;
                CustomWinnerHolder.WinnerTeam = CustomWinner.Crewmate;
                foreach (var player in Main.AllPlayerControls.Where(pc => pc.Is(CustomRoleTypes.Crewmate)))
                    CustomWinnerHolder.WinnerIds.Add(player.PlayerId);
                GameEndChecker.StartEndGame(GameOverReason.CrewmatesByTask);
                break;
            case "impostor":
                GameManager.Instance.enabled = false;
                CustomWinnerHolder.WinnerTeam = CustomWinner.Impostor;
                foreach (var player in Main.AllPlayerControls.Where(pc => pc.Is(CustomRoleTypes.Impostor) || pc.Is(CustomRoleTypes.Madmate)))
                    CustomWinnerHolder.WinnerIds.Add(player.PlayerId);
                GameEndChecker.StartEndGame(GameOverReason.ImpostorsByKill);
                break;
            case "none":
                GameManager.Instance.enabled = false;
                CustomWinnerHolder.WinnerTeam = CustomWinner.None;
                GameEndChecker.StartEndGame(GameOverReason.ImpostorsByKill);
                break;
            case "jackal":
                GameManager.Instance.enabled = false;
                CustomWinnerHolder.WinnerTeam = CustomWinner.Jackal;
                GameEndChecker.StartEndGame(GameOverReason.ImpostorsByKill);
                break;
            default:
                Modules.HostNote.Post("crewmate | impostor | jackal | none");
                c.CancelText = "/w";
                break;
        }
        ShipStatus.Instance.RpcUpdateSystem(SystemTypes.Admin, 0);
    }

    private static void ForceDisconnectEnd(ChatCommandContext c)
    {
        if (!GameStates.IsInGame) return;
        switch (c.Arg(1))
        {
            case "crewmate":
                GameManager.Instance.enabled = false;
                GameManager.Instance.RpcEndGame(GameOverReason.CrewmateDisconnect, false);
                break;
            case "impostor":
                GameManager.Instance.enabled = false;
                GameManager.Instance.RpcEndGame(GameOverReason.ImpostorDisconnect, false);
                break;
            default:
                Modules.HostNote.Post("crewmate | impostor");
                c.CancelText = "/dis";
                break;
        }
        ShipStatus.Instance.RpcUpdateSystem(SystemTypes.Admin, 0);
    }

    private static void HostVoice(ChatCommandContext c)
    {
        if (!VoiceReader.Enabled)
            Utils.SendMessageAutoSplit(GetString("Message.VoiceNotAvailable"), true, sendTo: 0);
        else if (c.Arg(1) == "reset")
            VoiceReader.ResetVoiceNo();
        else if (c.Arg(1) == "random")
            VoiceReader.SetRandomVoiceNo();
        else if (c.Args.Length > 1 && int.TryParse(c.Args[1], out int voiceNo))
        {
            var name = VoiceReader.SetHostVoiceNo(voiceNo);
            if (!string.IsNullOrEmpty(name))
                Utils.SendMessageAutoSplit(string.Format(GetString("Message.VoiceChangeHost"), name), true, sendTo: 0);
        }
        else
            Utils.SendMessageAutoSplit(VoiceReader.GetVoiceIdxMsg(VoiceListPage(c)), true, sendTo: 0);
    }

    private static void RemoteVoice(ChatCommandContext c)
    {
        var to = c.Player.PlayerId;
        var colorId = VoiceReader.OwnColor(c.Player);
        var color = Palette.GetColorName(colorId);
        if (!VoiceReader.Enabled)
            Utils.SendMessageAutoSplit(string.Format(GetString("Message.VoiceNotAvailable")), true, sendTo: to);
        else if (c.Arg(1) == "n")
            Utils.SendMessageAutoSplit(string.Format(GetString("Message.VoiceNow"), color, VoiceReader.GetVoiceName(colorId)), true, sendTo: to);
        else if (c.Args.Length > 1 && int.TryParse(c.Args[1], out int voiceNo))
        {
            var name = VoiceReader.SetVoiceNo(colorId, voiceNo);
            if (!string.IsNullOrEmpty(name))
                Utils.SendMessageAutoSplit(string.Format(GetString("Message.VoiceChange"), color, name), true, sendTo: to);
            else
                Utils.SendMessageAutoSplit(string.Format(GetString("Message.VoiceChangeFailed"), color), true, sendTo: to);
        }
        else
            Utils.SendMessageAutoSplit(VoiceReader.GetVoiceIdxMsg(VoiceListPage(c)), true, sendTo: to);
    }
    private static int VoiceListPage(ChatCommandContext c)
        => c.Arg(1) is "l" or "list" && int.TryParse(c.Arg(2), out int page) ? page : 1;
}
