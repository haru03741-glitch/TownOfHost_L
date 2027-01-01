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
    public readonly ChatController Chat;
    public string CancelText = "";

    public ChatCommandContext(string[] args, PlayerControl player, ChatController chat)
    {
        Args = args;
        Player = player;
        Chat = chat;
    }
    public string Arg(int index) => index < Args.Length ? Args[index] : "";
}

public sealed class ChatCommand
{
    public readonly string[] Names;
    public Action<ChatCommandContext> Local;
    public Action<ChatCommandContext> Host;
    public Action<ChatCommandContext> Remote;
    public bool Hidden;
    public string Usage;
    public bool ForModerator;
    public bool NotesToUser;
    /// 役職の仕組みが要る (役職の能力・配役)。無いモードでは理由を返す。付けない物は全部のモードで使える。
    public bool NeedsRoles;
    public bool Usable => !NeedsRoles || TownOfHostL.Core.Modes.PatchBundleSet.StandardLive;
    public bool Restrictable;
    public bool DeveloperOnly;
    public OptionItem RestrictOption;
    public ChatCommand(params string[] names) => Names = names;
    public OptionItem ModeratorRestrictOption;
    public OptionItem MiniRestrictOption;
    public bool IsRestricted => RestrictOption != null && RestrictOption.IsOn;
    public bool StoppedFor(PlayerControl pc) => StoppedFor(Modules.Moderators.LevelOf(pc));
    public bool StoppedFor(Modules.Moderators.Level level) => level switch
    {
        Modules.Moderators.Level.Full => ModeratorRestrictOption != null && ModeratorRestrictOption.IsOn,
        Modules.Moderators.Level.Mini when ChatCommandTable.MiniSame?.GetBool() == true => ModeratorRestrictOption != null && ModeratorRestrictOption.IsOn,
        Modules.Moderators.Level.Mini => MiniRestrictOption == null || MiniRestrictOption.IsOn,
        _ => true,
    };
    public string UsageText => Usage == null ? "" : GetString(Usage);
    public string HelpText
    {
        get
        {
            var key = "CmdHelp." + Names[0].TrimStart('/');
            return Translator.HasString(key) ? GetString(key) : "";
        }
    }
}

public sealed class CommandPick
{
    public readonly List<(ChatCommand cmd, OptionItem opt)> Items = new();
    public Func<string> Note;
    public int CanCount => Items.Count(x => !x.opt.IsOn);
    public bool Changed => Items.Any(x => x.opt.CurrentValue != x.opt.DefaultValue);
    public string Summary => string.Format(GetString("CommandPick.Summary"), CanCount, Items.Count);
    public void Sort()
    {
        var sorted = Items.OrderBy(x => ChatCommandTable.CategoryOf(x.cmd.Names[0])).ToArray();
        Items.Clear();
        Items.AddRange(sorted);
    }
}

public static class ChatCommandTable
{
    private static readonly ChatCommand[] All = Build().Concat(HamoCommands.Build()).ToArray();
    private static readonly Dictionary<string, ChatCommand> byName = BuildMap();

    public static bool SpeaksAsGhost(PlayerControl speaker)
        => speaker != null && GameStates.IsInGame && !GameStates.IsLobby && !GameStates.IsEnded && !speaker.IsAlive();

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

    private static OptionItem PowerHead(string name, bool keep) => StringOptionItem.Create(name, new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, keep)
        .SetColor(Palette.CrewmateBlue)
        .SetGameMode(CustomGameMode.All)
        .SetAnyMode(withChildren: false);

    private static OptionItem Power(string prefix, ChatCommand cmd, OptionItem parent, bool can)
    {
        var label = string.Join(" ", cmd.Names);
        var option = StringOptionItem.Create(prefix + cmd.Names[0].TrimStart('/'), new string[] { "ModeratorPower.Can", "ModeratorPower.Cannot" }, can ? 0 : 1, TabGroup.ModMainSettings, parent.IsSingleValue)
            .SetParent(parent)
            .SetHidden(true)
            .SetOptionName(() => cmd.HelpText is { Length: > 0 } help ? $"{help} <size=70%>{cmd.Names[0]}</size>" : label)
            .SetGameMode(CustomGameMode.All);
        if (!cmd.NeedsRoles) option.SetAnyMode(withChildren: false);
        parent.Commands ??= new();
        parent.Commands.Items.Add((cmd, option));
        return option;
    }

    public static void SetupGuestOption()
    {
        var head = PowerHead("RestrictGuestCommands", false);
        foreach (var cmd in All)
            if (cmd.Remote != null && !cmd.DeveloperOnly) cmd.RestrictOption = Power("RestrictCommand.", cmd, head, true);
        head.Commands.Sort();
    }

    public static void SetupCustomOption()
    {
        var powers = All.Where(cmd => cmd.ForModerator && cmd.Host != null).ToArray();
        var modHead = PowerHead("RestrictModeratorCommands", true);
        foreach (var cmd in powers) cmd.ModeratorRestrictOption = Power("RestrictModCommand.", cmd, modHead, !Strong(cmd.Names[0]));
        modHead.Commands.Sort();
        MiniSame = PowerHead("MiniModeratorCommandsSame", true);
        var miniHead = PowerHead("MiniModeratorCommands", true);
        foreach (var cmd in powers) cmd.MiniRestrictOption = Power("MiniModCommand.", cmd, miniHead, MiniCan(cmd.Names[0]));
        miniHead.Commands.Sort();
        miniHead.Commands.Note = () => MiniSame.GetBool() ? GetString("CommandPick.SameNow") : null;
        ModeratorHeads = new[] { modHead, MiniSame, miniHead };
    }

    public static OptionItem MiniSame { get; private set; }
    public static OptionItem[] ModeratorHeads { get; private set; } = Array.Empty<OptionItem>();
    public static bool IsModeratorOption(OptionItem option) => Array.IndexOf(ModeratorHeads, option.Parent ?? option) >= 0;

    internal static bool Strong(string command) => command is "/sr" or "/rev" or "/exile" or "/kill" or "/minimod";

    internal static IEnumerable<string> PowersOf(PlayerControl pc) => All.Where(c => c.ForModerator && c.Host != null && !c.StoppedFor(pc)).Select(c => c.Names[0]);

    private static bool MiniCan(string command) => command is "/mute" or "/unmute" or "/say" or "/kp" or "/aj" or "/poll" or "/pv" or "/mv" or "/pe" or "/timer" or "/rule" or "/brackout" or "/cstop";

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
        new("/dump") { Local = Modules.DevCommands.Dump },
        new("/log") { Local = Modules.DevCommands.LogCommand },
        new("/dev") { Local = Modules.DevCommands.DevCommand },
        new("/v", "/version") { Local = _ => ShowVersions() },
        new("/tutorial", "/tut", "/チュートリアル") { Local = SettingsUI.SettingsTour.Command },
        new("/addon", "/addons", "/アドオン") { Usage = "CommandUsage.Addon", ForModerator = true, Host = Modules.Addons.Command },
        new("/sr", "/setrole") { NeedsRoles = true, ForModerator = true, NotesToUser = true, Usage = "CommandUsage.SelectRoles", Host = c => ChatCommands.SelectRolesCommand(c.Args, c.Player) },
        new("/id", "/ids")
        {
            Restrictable = true,
            Host = _ => Modules.HostNote.Post(PlayerIdList()),
            Remote = c => Utils.SendMessageAutoSplit(PlayerIdList(), true, sendTo: c.Player.PlayerId),
        },
        new("/start") { Usage = "CommandUsage.Start", ForModerator = true, Host = StartCommand },
        new("/rehost", "/remake", "/立て直し") { Usage = "CommandUsage.Start", ForModerator = true, Host = Modules.RoomRebuild.Command },
        new("/end", "/abort", "/fe", "/forceend") { ForModerator = true, Host = c => EndAsDraw(c.Player) },
        new("/mt", "/endmeeting", "/mf", "/ms") { ForModerator = true, Host = _ => { if (GameStates.IsMeeting) MeetingHud.Instance.RpcClose(); } },
        new("/kick") { Usage = "CommandUsage.Kick", ForModerator = true, Host = c => ChatCommands.KickCommand(c.Args, ban: false, c.Player) },
        new("/mute") { Usage = "CommandUsage.Mute", ForModerator = true, Host = Modules.ChatMute.MuteCommand },
        new("/unmute") { Usage = "CommandUsage.Kick", ForModerator = true, Host = Modules.ChatMute.UnmuteCommand },
        new("/ban") { Usage = "CommandUsage.Ban", ForModerator = true, Host = c => ChatCommands.KickCommand(c.Args, ban: true, c.Player) },
        new("/kp", "/kickprevious", "/kickprev") { ForModerator = true, Host = _ => Modules.JoinGuard.KickDetected() },
        new("/aj", "/allowjoin") { ForModerator = true, Host = _ => Modules.JoinGuard.AllowThisLobby() },
        new("/webhook") { Usage = "CommandUsage.Webhook", Local = Modules.DiscordWebhook.Command },
        new("/vc") { Usage = "CommandUsage.Vc", Local = Modules.Net.VcBotLink.Command },
        new("/yt", "/youtube") { Usage = "CommandUsage.YouTube", Local = Modules.Streaming.Audience.YouTubeCommand },
        new("/audience") { Usage = "CommandUsage.Audience", Local = Modules.Streaming.Audience.AudienceCommand },
        new("/mod", "/moderator") { Usage = "CommandUsage.PlayerId", Host = Modules.Moderators.Command },
        new("/minimod", "/mmod", "/minimoderator") { ForModerator = true, NotesToUser = true, Usage = "CommandUsage.PlayerId", Host = Modules.Moderators.MiniCommand },
        new("/cs", "/changesetting") { Usage = "CommandUsage.ChangeSetting", ForModerator = true, Host = Modules.SettingCommand.Command },
        new("/rs", "/roleset", "/役職設定") { Usage = "CommandUsage.RoleSetting", ForModerator = true, Host = Modules.RoleSettingCommand.Command },
        new("/poll") { Usage = "CommandUsage.Poll", ForModerator = true, Host = Modules.LobbyPoll.PollCommand },
        new("/getpacks", "/getpack") { Local = Modules.Net.PackNotice.Command },
        new("/share") { ForModerator = true, NotesToUser = true, Usage = "CommandUsage.Share", Host = Modules.SettingShare.Command },
        new("/again", "/lastsettings") { ForModerator = true, NotesToUser = true, Usage = "CommandUsage.Again", Host = Modules.SettingRewind.Command },
        new("/pdesc", "/presetdesc") { ForModerator = true, NotesToUser = true, Usage = "CommandUsage.PresetDesc", Host = Modules.PresetDescription.Command },
        new("/pv", "/presetvote") { ForModerator = true, Usage = "CommandUsage.PresetVote", Host = Modules.LobbyPoll.PresetVoteCommand },
        new("/mv", "/mapvote", "/マップ投票") { ForModerator = true, Usage = "CommandUsage.MapVote", Host = Modules.MapPoll.Command },
        new("/draft", "/dr", "/ドラフト") { ForModerator = true, Usage = "CommandUsage.Draft", Host = Modules.RoleDraft.Command },
        new("/craft", "/工房") { ForModerator = true, Usage = "CommandUsage.Craft", Host = Modules.Craft.Command },
        new("/bn", "/banrole", "/禁止") { NeedsRoles = true, Restrictable = true, Usage = "CommandUsage.BanRole", Host = Modules.RoleDraft.BanCommand, Remote = Modules.RoleDraft.BanCommand },
        new("/preset", "/pr", "/プリセット") { Usage = "CommandUsage.Preset", ForModerator = true, Host = Modules.PresetCommand.Command },
        new("/pe", "/pollend") { ForModerator = true, Host = _ => Modules.LobbyPoll.Finish() },
        new("/offhat") { ForModerator = true, NotesToUser = true, Usage = "CommandUsage.OffSkin", Host = c => SkinControle.ClearCommand(c, true, false, false, false) },
        new("/offskin") { ForModerator = true, NotesToUser = true, Usage = "CommandUsage.OffSkin", Host = c => SkinControle.ClearCommand(c, false, true, false, false) },
        new("/offvisor") { ForModerator = true, NotesToUser = true, Usage = "CommandUsage.OffSkin", Host = c => SkinControle.ClearCommand(c, false, false, true, false) },
        new("/offpet") { ForModerator = true, NotesToUser = true, Usage = "CommandUsage.OffSkin", Host = c => SkinControle.ClearCommand(c, false, false, false, true) },
        new("/offskinall") { ForModerator = true, NotesToUser = true, Usage = "CommandUsage.OffSkin", Host = c => SkinControle.ClearCommand(c, true, true, true, true) },
        new("/win", "/winner")
        {
            ForModerator = true,
            NotesToUser = true,
            Host = _ => Utils.SendMessageAutoSplit("Winner: " + string.Join(",", Main.winnerList.Select(b => Main.AllPlayerNames[b])), true),
        },
        new("/l", "/lastresult")
        {
            Restrictable = true,
            Host = _ => Utils.ShowLastResult(),
            Remote = c => Utils.ShowLastResult(c.Player.PlayerId),
        },
        new("/link")
        {
            Usage = "CommandUsage.Link",
            Local = Modules.WebLink.LocalCommand,
            Remote = Modules.WebLink.RemoteCommand,
        },
        new("/title", "/ti", "/二つ名") { Usage = "CommandUsage.Title", Local = Modules.TitleSystem.LocalCommand, Remote = Modules.TitleSystem.RemoteCommand },
        new("/tih", "/二つ名の使い方") { Local = Modules.TitleSystem.HelpLocal, Remote = Modules.TitleSystem.HelpRemote },
        new("/survey", "/enq", "/アンケート") { Usage = "CommandUsage.Survey", Local = Modules.Survey.LocalCommand, Remote = Modules.Survey.RemoteCommand },
        new("/rr", "/rarity", "/レアリティ") { Usage = "CommandUsage.RoleRarity", Local = Modules.RoleRarity.LocalCommand, Remote = Modules.RoleRarity.RemoteCommand },
        new("/rolepoll", "/rpoll", "/役職アンケート") { Usage = "CommandUsage.RolePoll", Local = Modules.RolePoll.LocalCommand, Remote = Modules.RolePoll.RemoteCommand },
        new("/welcome", "/wm") { Host = Modules.WelcomeMessage.Command },
        new("/layout", "/配置") { Local = Modules.LookLayout.Command },
        new("/obs") { Usage = "CommandUsage.Obs", Local = Modules.ObsOutput.Command },
        new("/ss", "/変身") { Usage = "CommandUsage.LobbyShapeshift", Host = Modules.LobbyShapeshift.Command, Remote = Modules.LobbyShapeshift.Command },
        new("/ready", "/rd", "/準備") { Usage = "CommandUsage.Ready", Host = Modules.ReadyCheck.Command, Remote = Modules.ReadyCheck.Command },
        new("/bug", "/report", "/req") { Usage = "CommandUsage.Report", Host = Modules.BugReport.Host, Remote = Modules.BugReport.Remote },
        new("/agree", "/同意") { Host = Modules.RoomRules.Agree, Remote = Modules.RoomRules.Agree },
        new("/rp", "/troll", "/通報") { Usage = "CommandUsage.Troll", Host = Modules.TrollReport.Host, Remote = Modules.TrollReport.Remote },
        new("/co") { Restrictable = true, Usage = "CommandUsage.Co", Host = CoLog.Co, Remote = CoLog.Co },
        new("/colist", "/cl") { Restrictable = true, Host = CoLog.List, Remote = CoLog.List },
        new("/aco") { Restrictable = true, Usage = "CommandUsage.Aco", Host = CoLog.Aco, Remote = CoLog.Aco },
        new("/acl") { Restrictable = true, Host = CoLog.AddonList, Remote = CoLog.AddonList },
        // 試合や部屋で起きた出来事 (暗転・アンチチート・キック・BAN・変な切断) の控え (Modules/Incidents)
        new("/inc", "/incident", "/出来事") { Host = Modules.Incidents.Command },
        new("/kl", "/killlog")
        {
            Restrictable = true,
            Host = c => Utils.ShowKillLog(killsOnly: c.Arg(1).ToLowerInvariant() is "k" or "kill"),
            Remote = c => Utils.ShowKillLog(c.Player.PlayerId, c.Arg(1).ToLowerInvariant() is "k" or "kill"),
        },
        new("/rn", "/rename", "/name") { Usage = "CommandUsage.Rename", Host = c => Main.nickName = Modules.GuestRename.HostName(c), Remote = Modules.GuestRename.Remote },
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
        new("/more", "/続き")
        {
            Host = _ => { if (Utils.SendReplyRest(byte.MaxValue) is { } note) Utils.SendRawChat(note, PlayerControl.LocalPlayer.PlayerId); },
            Remote = c => { if (Utils.SendReplyRest(c.Player.PlayerId) is { } note) Utils.SendRawChat(note, c.Player.PlayerId); },
        },
        new("/mode") { ForModerator = true, NotesToUser = true, Usage = "CommandUsage.Mode", Host = c => Core.VanillaHideAndSeek.Command(c.Args) },
        new("/sp")
        {
            NeedsRoles = true,
            Hidden = true,
            Usage = "CommandUsage.Spirit",
            Host = c => Roles.Crewmate.Medium.Command(c.Player, c.Arg(1)),
            Remote = c => Roles.Crewmate.Medium.Command(c.Player, c.Arg(1)),
        },
        new("/sh") { NeedsRoles = true, Hidden = true, Host = c => Roles.Neutral.Scratcher.Command(c.Player, false), Remote = c => Roles.Neutral.Scratcher.Command(c.Player, false) },
        new("/sha") { NeedsRoles = true, Hidden = true, Host = c => Roles.Neutral.Scratcher.Command(c.Player, true), Remote = c => Roles.Neutral.Scratcher.Command(c.Player, true) },
        new("/w") { Usage = "CommandUsage.ForceWin", Host = ForceWin },
        new("/dis") { Host = ForceDisconnectEnd },
        new("/h", "/help")
        {
            Restrictable = true,
            Usage = "CommandUsage.Help",
            Host = c => ShowHelp(c, byte.MaxValue, showGeneralHelp: true),
            Remote = c => ShowHelp(c, c.Player.PlayerId, showGeneralHelp: false),
        },
        new("/me", "/stats") { Restrictable = true, Host = Modules.PlayerStats.Command, Remote = Modules.PlayerStats.Command },
        new("/devtag") { DeveloperOnly = true, Host = Modules.DevTag.Command, Remote = Modules.DevTag.Command },
        new("/rw", "/rolewin") { Restrictable = true, Usage = "CommandUsage.RoleWin", Host = Modules.PlayerStats.RoleWinCommand, Remote = Modules.PlayerStats.RoleWinCommand },
        new("/m", "/myrole") { Restrictable = true, Host = ShowMyRole, Remote = ShowMyRole },
        new("/wp", "/winpriority", "/優先度")
        {
            Restrictable = true,
            Usage = "CommandUsage.WinPriority",
            Host = c => WinPriority.Command(c, byte.MaxValue),
            Remote = c => WinPriority.Command(c, c.Player.PlayerId),
        },
        new("/cstop") { ForModerator = true, Host = StopReplies },
        new("/mc")
        {
            NeedsRoles = true,
            Hidden = true,
            Host = c => Roles.Neutral.Muter.HandleRemainingChatCommand(PlayerControl.LocalPlayer),
            Remote = c => Roles.Neutral.Muter.HandleRemainingChatCommand(c.Player),
        },
        new("/ruler") { NeedsRoles = true, Hidden = true, Host = c => Roles.Neutral.Ruler.HandleRuleCommand(c.Player, c.Args), Remote = c => Roles.Neutral.Ruler.HandleRuleCommand(c.Player, c.Args) },
        new("/wi", "/wish") { NeedsRoles = true, Hidden = true, Host = c => Roles.Neutral.Amateras.HandleWishCommand(c.Player, c.Args), Remote = c => Roles.Neutral.Amateras.HandleWishCommand(c.Player, c.Args) },
        new("/en")
        {
            NeedsRoles = true,
            Hidden = true,
            Host = c => { if (int.TryParse(c.Arg(1), out var id)) Roles.Impostor.Experiencer.Tryentrant(id, c.Player); },
            Remote = c => { if (int.TryParse(c.Arg(1), out var id)) Roles.Impostor.Experiencer.Tryentrant(id, c.Player); },
        },
        new("/rj", "/rjchat") { NeedsRoles = true, Hidden = true, Host = c => Roles.Neutral.RomeoJuliet.TrySendChat(c.Player, c.Args), Remote = c => Roles.Neutral.RomeoJuliet.TrySendChat(c.Player, c.Args) },
        new("/mes")
        {
            NeedsRoles = true,
            Hidden = true,
            Host = c => (c.Player.GetRoleClass() as Roles.Crewmate.Messenger)?.HandleCommand(c.Args),
            Remote = c => (c.Player.GetRoleClass() as Roles.Crewmate.Messenger)?.HandleCommand(c.Args),
        },
        new("/mm")
        {
            NeedsRoles = true,
            Hidden = true,
            Host = c => (PlayerControl.LocalPlayer.GetRoleClass() as Roles.Madmate.MadMagic)?.HandleCommand(c.Args),
            Remote = c => (c.Player.GetRoleClass() as Roles.Madmate.MadMagic)?.HandleCommand(c.Args),
        },
        new("/t", "/template")
        {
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
            Usage = "CommandUsage.MessageWait",
            Host = c =>
            {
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
            Usage = "CommandUsage.Say",
            ForModerator = true,
            Host = c =>
            {
                if (c.Args.Length <= 1) return;
                var title = c.Player == null || c.Player.AmOwner
                    ? $"<color=#ff0000>{GetString("MessageFromTheHost")}</color>"
                    : $"<color=#ffaa00>{string.Format(GetString(Modules.Moderators.LevelOf(c.Player) == Modules.Moderators.Level.Mini ? "MessageFromMiniModerator" : "MessageFromModerator"), c.Player.GetPlainName())}</color>";
                using (Modules.Net.CensorSafe.PlayerWords()) Utils.SendMessageAutoSplit(c.Args.Skip(1).Join(delimiter: " "), true, title);
            },
        },
        new("/exile")
        {
            ForModerator = true,
            NotesToUser = true,
            Usage = "CommandUsage.PlayerId",
            Host = c => { if (GameStates.IsInGame && c.Args.Length > 1 && int.TryParse(c.Args[1], out int id)) Utils.GetPlayerById(id)?.RpcExileV3(CustomDeathReason.etc, keepExisting: true); },
        },
        new("/kill")
        {
            ForModerator = true,
            NotesToUser = true,
            Usage = "CommandUsage.PlayerId",
            Host = c => { if (GameStates.IsInGame && c.Args.Length > 1 && int.TryParse(c.Args[1], out int id)) TownOfHostL.Roles.Core.Kill.Suicide(Utils.GetPlayerById(id)); },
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
            NeedsRoles = true,
            Hidden = true,
            Host = c => Modules.MeetingTimeManager.UseRoleAbility(c.Player),
            Remote = c => Modules.MeetingTimeManager.UseRoleAbility(c.Player),
        },
        new("/zeus", "/zs")
        {
            NeedsRoles = true,
            Hidden = true,
            Host = RoleCommand,
            Remote = RoleCommand,
        },
        new("/psy", "/psychic")
        {
            NeedsRoles = true,
            Hidden = true,
            Usage = "CommandUsage.PlayerId",
            Host = Roles.Crewmate.Psychic.MeetingCommand,
            Remote = Roles.Crewmate.Psychic.MeetingCommand,
        },
        new("/c")
        {
            NeedsRoles = true,
            Usage = "CommandUsage.TeamChat",
            Hidden = true,
            Host = Modules.TeamChat.CommonCommand,
            Remote = Modules.TeamChat.CommonCommand,
        },
        new("/tc", "/teamchat")
        {
            NeedsRoles = true,
            Usage = "CommandUsage.TeamChat",
            Hidden = true,
            Host = Modules.TeamChat.ImpostorCommand,
            Remote = Modules.TeamChat.ImpostorCommand,
        },
        new("/lc", "/loverschat")
        {
            NeedsRoles = true,
            Usage = "CommandUsage.TeamChat",
            Hidden = true,
            Host = Modules.TeamChat.LoversCommand,
            Remote = Modules.TeamChat.LoversCommand,
        },
        new("/jc", "/jackalchat")
        {
            NeedsRoles = true,
            Usage = "CommandUsage.TeamChat",
            Hidden = true,
            Host = Modules.TeamChat.JackalCommand,
            Remote = Modules.TeamChat.JackalCommand,
        },
        new("/pc", "/pavlovchat")
        {
            NeedsRoles = true,
            Usage = "CommandUsage.TeamChat",
            Hidden = true,
            Host = Modules.TeamChat.PavlovCommand,
            Remote = Modules.TeamChat.PavlovCommand,
        },
        new("/fc", "/freeterchat")
        {
            NeedsRoles = true,
            Usage = "CommandUsage.TeamChat",
            Hidden = true,
            Host = Modules.TeamChat.FreeterCommand,
            Remote = Modules.TeamChat.FreeterCommand,
        },
        new("/sc", "/standchat")
        {
            NeedsRoles = true,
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
            versionText += $"{kvp.Key}:{Utils.GetPlayerById(kvp.Key)?.GetPlainName()}:{kvp.Value.forkId}/{kvp.Value.version}\n";
        if (versionText != "") Modules.HostNote.Post(versionText);
    }

    internal static string PlayerIdList()
        => string.Join("\n", Main.AllPlayerControls
            .Where(pc => pc != null && pc.Data != null)
            .OrderBy(pc => pc.PlayerId)
            .Select(pc => $"{pc.PlayerId}: {pc.GetPlainName()}" + (pc.AmOwner ? " " + Translator.GetString("Message.IdListYou") : "")));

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

    internal static void EndAsDraw(PlayerControl by = null) => EndWith(CustomWinner.Draw, by);

    internal static void EndWith(CustomWinner winner, PlayerControl by = null)
    {
        if (winner == CustomWinner.Draw ? !GameEndChecker.CanAbort : !GameStates.IsInGame || !Main.IsSetRoleFinished || !GameManager.Instance) return;
        Logger.Info($"コマンドで試合を終える: {winner.Key()} (打った人: {(by != null ? by.GetRealName() : "ホスト")})", "EndGame");
        if (winner == CustomWinner.Draw)
        {
            GameEndChecker.Abort();
            return;
        }
        if (!TownOfHostL.Core.Modes.PatchBundleSet.StandardLive)
        {
            if (winner == CustomWinner.None) GameEndChecker.Abort();
            else TownOfHostL.Core.Modes.VanillaHnsGameEnd.End(winner == CustomWinner.Crewmate ? GameOverReason.HideAndSeek_CrewmatesByTimer : GameOverReason.HideAndSeek_ImpostorsByKills);
            return;
        }
        CustomWinnerHolder.ResetAndSetWinner(winner);
        GameManager.Instance.LogicFlow.CheckEndCriteria();
    }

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

    private static string[] Words(ChatCommandContext c) => c.Args.Where(a => a.Length > 0).ToArray();

    private static void ShowRoleInfo(string[] words, int from, byte sendTo, Action<byte> emptyAction)
    {
        var role = string.Join(" ", words.Skip(from)).Trim();
        if (role.Length == 0) emptyAction(sendTo);
        else ChatCommands.GetRolesInfo(role, sendTo);
    }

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
                Utils.ShowActiveSettings(sendTo, settingsOnly: true);
                break;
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

    private static List<(int who, int cat, List<ChatCommand> cmds)> VisibleCommands(PlayerControl to, bool asHost)
    {
        var moderator = !asHost && Modules.Moderators.Is(to);
        var groups = new SortedDictionary<(int who, int cat), List<ChatCommand>>();
        foreach (var cmd in All)
        {
            if (cmd.Names[0] is "/dev" or "/log" && !DebugModeManager.AmDebugger) continue;
            if (cmd.DeveloperOnly && !Modules.DevTag.IsDeveloper(to)) continue;
            if (!cmd.Usable) continue;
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
    private static int AudienceOf(ChatCommand cmd) => ForModeratorOnly(cmd) ? 1 : cmd.Remote != null ? 0 : 2;

    private static void ShowCommandList(PlayerControl to, bool asHost, string query)
    {
        if (to == null) return;
        var groups = VisibleCommands(to, asHost);
        const string Format = "<size=78%><line-height=2.18pic>";
        string CatName(int cat) => GetString("CmdCat." + CategoryKeys[cat]);

        var q = (query ?? "").Trim();
        var lower = q.ToLowerInvariant();
        string Title() => $"<#ffd84a>【{GetString("CommandList").TrimEnd(':', '：')}】</color>";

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

        if (lower is "目次" or "もくじ" or "index" or "i")
        {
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

    private static string AudienceHead(int who)
        => $"<size=110%><#{AudienceColors[who]}><b>【~~~ {GetString(AudienceKeys[who])} ~~~】</b></color></size>\n";

    private static string ShortAliases(ChatCommand cmd)
    {
        var shorts = cmd.Names.Skip(1).Where(n => n.Length <= 5).Take(2).Select(n => n.TrimStart('/')).ToList();
        return shorts.Count == 0 ? "" : $" <#c8c8c8>({string.Join(" ", shorts)})</color>";
    }

    private static string Compact(ChatCommand cmd)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("<#7fdcff><b>").Append(cmd.Names[0]).Append("</b></color>").Append(ShortAliases(cmd));
        var help = ShortHelp(cmd.HelpText);
        if (help != "") sb.Append("  <#d8d8d8>").Append(help).Append("</color>");
        return sb.ToString();
    }

    private static string ShortHelp(string help)
    {
        if (string.IsNullOrEmpty(help)) return "";
        var t = help.TrimEnd();
        if (!t.EndsWith(')') && !t.EndsWith('）')) return t;
        int open = Math.Max(t.LastIndexOf(" ("), t.LastIndexOf('（'));
        if (open < 6) return t;
        return t[..open].TrimEnd(' ', '、', ',', '・');
    }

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
        public int Audience;
        public string AudienceName;
        public string AudienceColor;
        public string CategoryName;
        public string CategoryColor;
    }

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

    private static readonly string[] CategoryKeys = { "Info", "Role", "Chat", "Account", "Room", "Game", "Player", "Vote", "Stream", "Fun", "Other", "Dev" };
    private static readonly string[] CategoryColors = { "8cffff", "ffb0b0", "b7ff8c", "ffd27f", "a8c8ff", "ff8c8c", "ffb86c", "d9a3ff", "ff9ae8", "ffe08c", "cccccc", "9a9a9a" };
    internal static int CategoryOf(string name) => name.ToLowerInvariant() switch
    {
        "/h" or "/n" or "/more" or "/r" or "/m" or "/l" or "/kl" or "/win" or "/id" or "/v" or "/rule" or "/timer" or "/colist" or "/acl" or "/inc" or "/wp" or "/tutorial" => 0,
        "/bt" or "/psy" or "/zeus" or "/time" or "/mc" or "/mm" or "/co" or "/aco" or "/killflash" => 1,
        "/c" or "/tc" or "/lc" or "/jc" or "/pc" or "/sc" or "/ws" or "/t" or "/say" or "/vo" or "/mw" or "/nc" or "/ns" or "/hn" or "/cstop" => 2,
        "/me" or "/rw" or "/title" or "/tih" or "/link" or "/survey" or "/rolepoll" or "/rr" => 3,
        "/bug" or "/rp" or "/brackout" or "/agree" or "/ready" or "/welcome" or "/addon" => 4,
        "/start" or "/rehost" or "/end" or "/mt" or "/w" or "/dis" or "/exile" or "/kill" or "/rev" or "/fm" or "/apt" or "/kc" or "/sw" or "/mode" or "/sr" or "/s" or "/d" or "/cs" => 5,
        "/kick" or "/mute" or "/unmute" or "/ban" or "/kp" or "/aj" or "/mod" or "/minimod" or "/rn" or "/offhat" or "/offskin" or "/offvisor" or "/offpet" or "/offskinall" => 6,
        "/poll" or "/pv" or "/mv" or "/pe" or "/draft" or "/bn" => 7,
        "/pdesc" or "/preset" or "/share" or "/again" => 5,
        "/webhook" or "/vc" or "/yt" or "/audience" or "/obs" => 8,
        "/8ball" or "/dice" => 9,
        "/dump" or "/log" or "/dev" or "/devtag" => 11,
        _ => 10,
    };

    private static void RoleCommand(ChatCommandContext c)
    {
        var player = c.Player ?? PlayerControl.LocalPlayer;
        if (player.GetRoleClass() is Roles.Core.Interfaces.IRoleCommand role && Find(c.Args[0]) == Find(role.RoleCommand)) role.OnRoleCommand(c);
        else Utils.SendMessage(GetString("RoleCommand.NotYours"), player.PlayerId);
    }

    private static void ForceWin(ChatCommandContext c)
    {
        if (!GameStates.IsInGame) return;
        if (!TownOfHostL.Core.Modes.PatchBundleSet.StandardLive)
        {
            if (c.Arg(1) is not ("crewmate" or "impostor" or "none"))
            {
                Modules.HostNote.Post("crewmate | impostor | none");
                c.CancelText = "/w";
                return;
            }
            EndWith(c.Arg(1) switch { "crewmate" => CustomWinner.Crewmate, "impostor" => CustomWinner.Impostor, _ => CustomWinner.None }, c.Player);
            return;
        }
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
        if (!Core.Modes.PatchBundleSet.StandardLive && c.Arg(1) is "crewmate" or "impostor")
        {
            Core.Modes.VanillaHnsGameEnd.End(c.Arg(1) == "crewmate" ? GameOverReason.CrewmateDisconnect : GameOverReason.ImpostorDisconnect);
            return;
        }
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
