using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using TownOfHostL.Modules.Net;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 開発者の名前の上に、ロビーの間だけ付ける目印。見た目だけで、権限は何も付かない。
/// 開発者は PUID の SHA-256 で見分ける。PUID を確かめられるのは公式サーバーだけなので、ほかのサーバーでは出さない
/// </summary>
public static class DevTag
{
    // PUID の SHA-256 → 呼び名。値は入室のログの HashedPUID と同じ物。アカウントが違えば値も違うので、1 人で何行でも書ける
    private static readonly Dictionary<string, string> Developers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["f7182769fe9be10a7f0db7972bcf72b5627fd3136c04b7f1c5dae01368e717bf"] = "waffle",
    };

    // フォントと縁取りは本編に入っている物なので、MOD なしのクライアントでも出る。VCR SDF は英数字と記号だけ
    private const string Label =
        "<font=\"VCR SDF\" material=\"VCR Black Outline\"><#58e07a>></color><#ffff00>dev</color><#58e07a>_</color></font>";
    // ホスト: 名前の上の 1 行 (上にバージョンの行が付くことがある)
    private const string HostTag = Label + "\r\n";
    // 客: 行の高さを 0 にし、見えない字の行で名前の位置を決めてから、目印だけを上へ浮かせる。
    // 普通に 2 行にすると、客の書き込みの吹き出しで名前が下がり、本文に重なる
    private const string GuestTag =
        "<line-height=0><alpha=#00>I<alpha=#FF>\n<voffset=0.95em>" + Label + "</voffset>\n</line-height>";

    private const float JoinDelay = 2f;

    private static readonly Dictionary<string, bool> known = new();
    // 自分で隠した人 (PUID)。部屋が変わるまで覚える
    private static readonly HashSet<string> hidden = new();
    // 接続 ID → その人に付けてよくなる時刻
    private static readonly Dictionary<int, float> readyAt = new();

    public static void OnGameJoined(bool newRoom)
    {
        if (newRoom) hidden.Clear();
        readyAt.Clear();
    }

    private static string PuidOf(PlayerControl pc)
    {
        var puid = pc.GetClient()?.ProductUserId;
        return string.IsNullOrEmpty(puid) ? pc.Data?.Puid ?? "" : puid;
    }

    private static bool IsDeveloper(string puid)
    {
        if (string.IsNullOrEmpty(puid)) return false;
        if (!known.TryGetValue(puid, out var dev))
            known[puid] = dev = Developers.ContainsKey(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(puid))));
        return dev;
    }

    public static bool IsDeveloper(PlayerControl pc) => pc != null && OfficialServer.IsActive && IsDeveloper(PuidOf(pc));

    /// <summary>名前から目印を取り除く。ロビーの名前を人の名前として使う所は、これを通す</summary>
    public static string Strip(string name)
    {
        name = StripTitle(name);
        return PlayerIdTag.Strip(ReadyCheck.Strip(name != null && name.Contains(Label, StringComparison.Ordinal) ? name.Replace(HostTag, "").Replace(GuestTag, "") : name)?.Replace(ModeratorMark, "").Replace(MiniMark, ""));
    }

    // ---- 二つ名 (Modules/TitleSystem) ----
    // TOHL を入れていない人にも見えるよう、ホストがロビーの間だけ名前ごと送る。客の開発者の目印と同じく、
    // 行の高さを 0 にした見えない字の行の上へ浮かせて、名前の位置と吹き出しを動かさない。
    // 見えない字を T にして開発者の目印 (I) と見分け、外す時はこの形で探す
    private const string TitleStart = "<line-height=0><alpha=#00>T<alpha=#FF>\n<voffset=";
    private static readonly System.Text.RegularExpressions.Regex TitleTagPattern =
        new("<line-height=0><alpha=#00>T<alpha=#FF>\n<voffset=[^>]*>.*?</voffset>\n</line-height>", System.Text.RegularExpressions.RegexOptions.Singleline);
    private static string TitleTag(string title, bool dev)
        => $"{TitleStart}{(dev ? "1.9em" : "0.95em")}><size=80%>{title}</size></voffset>\n</line-height>";

    public static string StripTitle(string name)
        => name != null && name.Contains(TitleStart, StringComparison.Ordinal) ? TitleTagPattern.Replace(name, "") : name;

    /// <summary>名前に二つ名が載っているか (載っていれば、TOHL の人の画面で重ねて出さない)</summary>
    public static bool HasTitle(string name) => name != null && name.Contains(TitleStart, StringComparison.Ordinal);

    /// <summary>ホストの名前の上の開発者の印の行を外す (チャットの吹き出しで 1 行にする時)</summary>
    public static string StripHostTag(string name) => name?.Replace(HostTag, "");

    /// <summary>モデレーターの印。ホストが名前ごと送るので、Mod を入れていない人にも見える</summary>
    private const string ModeratorMark = "<color=#ffd84d>★</color>", MiniMark = "<color=#9fd8ff>☆</color>";

    /// <summary>吹き出しで名前が占める行の数を数える時の名前。客の目印は行を増やさない</summary>
    public static string StripGuest(string name) => name?.Replace(GuestTag, "");

    /// <summary>名前に目印を付ける (付けない人ならそのまま)</summary>
    public static string Decorate(PlayerControl pc, string name)
    {
        // ボイスチャットのツールと一緒に使う時は印を付けない (ツールは名前で人を見分けるので、印の付け外しで「抜けた」ことになる)。
        // 付いている印は UpdateGuests が外す
        if (VoiceChatTools.Enabled) return name;
        // モデレーターは名前のすぐ前に★・ミニモデレーターは☆ (ロビーだけ。試合の名前は Strip で外してから覚える)
        if (name != null && GameStates.IsLobby && Moderators.LevelOf(pc) is var level and not Moderators.Level.None) name = (level == Moderators.Level.Full ? ModeratorMark : MiniMark) + name;
        // 設定「プレイヤーの ID を名前に付ける」(ロビーだけ。試合の名前は Strip で外してから覚え、表示の所で付ける)
        if (name != null && GameStates.IsLobby && PlayerIdTag.On) name = PlayerIdTag.Tag(pc.PlayerId) + name;
        // 準備OK の印 (Modules/ReadyCheck) も、名前を合わせるこの流れで付ける
        name = ReadyCheck.Decorate(pc, name);
        bool dev = IsDeveloper(pc) && !hidden.Contains(PuidOf(pc));
        if (dev) name = (pc.AmOwner ? HostTag : GuestTag) + name;
        // 二つ名はロビーの間だけ、一番外側 (目印より上) に付ける
        var title = name != null && GameStates.IsLobby ? TitleSystem.NameTagOf(pc) : null;
        return title != null ? TitleTag(title, dev && !pc.AmOwner) + name : name;
    }

    /// <summary>ホストがロビーの間、客の名前を合わせる。違っている時だけ送る</summary>
    public static void UpdateGuests()
    {
        if (!AmongUsClient.Instance.AmHost || HostLobbyExit.Pending) return;
        if (AmongUsClient.Instance.IsGameStarted || !GameStates.IsLobby)
        {
            readyAt.Clear();
            return;
        }
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc.AmOwner || pc.Data == null || pc.Data.Disconnected) continue;
            if (pc.CurrentOutfitType != PlayerOutfitType.Default) continue;
            var now = pc.Data.PlayerName;
            // 名前が届く前 (入室の直後) は空か "???"
            if (string.IsNullOrEmpty(now) || now == "???") continue;
            var want = Decorate(pc, Strip(now));
            if (want == now) continue;
            if (!readyAt.TryGetValue(pc.OwnerId, out var time))
                readyAt[pc.OwnerId] = time = Time.realtimeSinceStartup + JoinDelay;
            if (Time.realtimeSinceStartup < time) continue;
            pc.RpcSetName(want);
        }
    }

    /// <summary>全員の名前から目印を外す。試合の始まりの、本当の名前を覚える前と、本編のかくれんぼへ替える時に呼ぶ</summary>
    public static void RemoveAll()
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc.Data == null) continue;
            var now = pc.Data.PlayerName;
            // ホストの名前の上のモード・GM の行 (Utils.ApplySuffix) もロビーだけの物なので外す (行は印より外側にある)
            var plain = Strip(pc.AmOwner ? Utils.StripLobbyHeader(now) : now);
            if (plain != now) pc.RpcSetName(plain);
        }
    }

    /// <summary>/devtag: 開発者本人が、自分の目印を隠す・出す。開発者でない人が送っても何も起きない</summary>
    public static void Command(ChatCommandContext c)
    {
        if (!GameStates.IsLobby || !IsDeveloper(c.Player)) return;
        var puid = PuidOf(c.Player);
        var hide = hidden.Add(puid);
        if (!hide) hidden.Remove(puid);
        Utils.SendMessage(GetString(hide ? "DevTag.Hidden" : "DevTag.Shown"), c.Player.PlayerId);
    }
}
