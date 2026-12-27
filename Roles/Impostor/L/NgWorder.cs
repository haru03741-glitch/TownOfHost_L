using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

// NGワーダー: ランダムな言葉が NGワードに決まり、会議のチャットでそれを言った人が死ぬ。
// みんなにどこまで知らせるか (秘匿・文字数・そのまま出すなど) は設定で決める。
public sealed class NgWorder : RoleBase, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(NgWorder),
            player => new NgWorder(player),
            CustomRoles.NgWorder,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpL + 1300,
            SetupOptionItem,
            "ngw"
        );

    public NgWorder(PlayerControl player)
    : base(RoleInfo, player)
    {
        rerolls = OptionRerolls.GetInt();
    }

    #region 設定
    private static OptionItem OptionCanKill, OptionKillCooldown;
    private static OptionItem OptionLevel, OptionCount, OptionChange, OptionMatch, OptionRerolls;
    private static OptionItem OptionPerMeeting, OptionPerGame, OptionStartWait, OptionTiming, OptionDelay, OptionAfterDeath;
    private static OptionItem OptionHitImpostor, OptionHitMadmate, OptionHitSelf, OptionShield;
    private static OptionItem OptionHint, OptionAnnounce, OptionTellVictim, OptionHideReason, OptionImpostorSees, OptionMadmateSees;
    private enum OptionName
    {
        NgWorderCanKill,
        NgWorderLevel,
        NgWorderCount,
        NgWorderChange,
        NgWorderMatch,
        NgWorderRerolls,
        NgWorderPerMeeting,
        NgWorderPerGame,
        NgWorderStartWait,
        NgWorderTiming,
        NgWorderDelay,
        NgWorderAfterDeath,
        NgWorderHitImpostor,
        NgWorderHitMadmate,
        NgWorderHitSelf,
        NgWorderShield,
        NgWorderHint,
        NgWorderAnnounce,
        NgWorderTellVictim,
        NgWorderHideReason,
        NgWorderImpostorSees,
        NgWorderMadmateSees,
    }
    private static readonly string[] Levels =
        { "NgWorderLevel.Often", "NgWorderLevel.Sometimes", "NgWorderLevel.Rare", "NgWorderLevel.All", "NgWorderLevel.File" };
    private static readonly string[] WordKeys = { "NgWorderWords.Often", "NgWorderWords.Sometimes", "NgWorderWords.Rare" };
    private const int LevelSometimes = 1, LevelAll = 3, LevelFile = 4;
    private static readonly string[] Changes = { "NgWorderChange.Meeting", "NgWorderChange.Hit", "NgWorderChange.Never" };
    private const int ChangeMeeting = 0, ChangeHit = 1;
    private static readonly string[] Matches = { "NgWorderMatch.Contains", "NgWorderMatch.Exact" };
    private const int MatchExact = 1;
    private static readonly string[] Timings = { "NgWorderTiming.Now", "NgWorderTiming.AfterMeeting" };
    private const int TimingAfterMeeting = 1;
    private static readonly string[] Hints =
        { "NgWorderHint.Secret", "NgWorderHint.Exists", "NgWorderHint.Length", "NgWorderHint.First", "NgWorderHint.Word" };
    private const int HintSecret = 0, HintExists = 1, HintLength = 2, HintFirst = 3;
    private static readonly string[] Announces =
        { "NgWorderAnnounce.Secret", "NgWorderAnnounce.Death", "NgWorderAnnounce.Reason", "NgWorderAnnounce.Word" };
    private const int AnnounceSecret = 0, AnnounceDeath = 1, AnnounceReason = 2, AnnounceWord = 3;

    private static void SetupOptionItem()
    {
        OptionCanKill = BooleanOptionItem.Create(RoleInfo, OptionName.NgWorderCanKill, true, false);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 30f, false, OptionCanKill)
            .SetValueFormat(OptionFormat.Seconds);

        ObjectOptionitem.Create(RoleInfo, "NgWorderWordSetting", true, null);
        OptionLevel = StringOptionItem.Create(RoleInfo, OptionName.NgWorderLevel, Levels, LevelSometimes, false);
        OptionCount = IntegerOptionItem.Create(RoleInfo, OptionName.NgWorderCount, new(1, 5, 1), 1, false).KeepRule()
            .SetValueFormat(OptionFormat.Pieces);
        OptionChange = StringOptionItem.Create(RoleInfo, OptionName.NgWorderChange, Changes, ChangeMeeting, false);
        OptionMatch = StringOptionItem.Create(RoleInfo, OptionName.NgWorderMatch, Matches, 0, false);
        OptionRerolls = IntegerOptionItem.Create(RoleInfo, OptionName.NgWorderRerolls, new(0, 15, 1), 1, false)
            .SetValueFormat(OptionFormat.Times)
            .SetZeroNotation(OptionZeroNotation.Off);

        ObjectOptionitem.Create(RoleInfo, "NgWorderHitSetting", true, null);
        OptionPerMeeting = IntegerOptionItem.Create(RoleInfo, OptionName.NgWorderPerMeeting, new(0, 15, 1), 1, false)
            .SetValueFormat(OptionFormat.Players)
            .SetZeroNotation(OptionZeroNotation.Infinity);
        OptionPerGame = IntegerOptionItem.Create(RoleInfo, OptionName.NgWorderPerGame, new(0, 15, 1), 0, false)
            .SetValueFormat(OptionFormat.Players)
            .SetZeroNotation(OptionZeroNotation.Infinity);
        OptionStartWait = FloatOptionItem.Create(RoleInfo, OptionName.NgWorderStartWait, new(0f, 180f, 1f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionTiming = StringOptionItem.Create(RoleInfo, OptionName.NgWorderTiming, Timings, 0, false);
        OptionDelay = FloatOptionItem.Create(RoleInfo, OptionName.NgWorderDelay, new(0f, 60f, 1f), 0f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionAfterDeath = BooleanOptionItem.Create(RoleInfo, OptionName.NgWorderAfterDeath, false, false);
        OptionHitImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.NgWorderHitImpostor, false, false);
        OptionHitMadmate = BooleanOptionItem.Create(RoleInfo, OptionName.NgWorderHitMadmate, false, false);
        OptionHitSelf = BooleanOptionItem.Create(RoleInfo, OptionName.NgWorderHitSelf, false, false);
        OptionShield = BooleanOptionItem.Create(RoleInfo, OptionName.NgWorderShield, true, false);

        ObjectOptionitem.Create(RoleInfo, "NgWorderSecretSetting", true, null);
        OptionHint = StringOptionItem.Create(RoleInfo, OptionName.NgWorderHint, Hints, HintExists, false);
        OptionAnnounce = StringOptionItem.Create(RoleInfo, OptionName.NgWorderAnnounce, Announces, AnnounceWord, false);
        OptionTellVictim = BooleanOptionItem.Create(RoleInfo, OptionName.NgWorderTellVictim, true, false);
        OptionHideReason = BooleanOptionItem.Create(RoleInfo, OptionName.NgWorderHideReason, false, false);
        OptionImpostorSees = BooleanOptionItem.Create(RoleInfo, OptionName.NgWorderImpostorSees, true, false);
        OptionMadmateSees = BooleanOptionItem.Create(RoleInfo, OptionName.NgWorderMadmateSees, false, false);
    }
    #endregion

    #region 言葉
    /// <summary>1 つの NGワード。書き方が違うだけの物 (だれ・誰) は 1 つにまとめ、どれを言っても当たる</summary>
    private sealed class Word
    {
        /// <summary>読み。文字数や最初の文字のヒントは、これで数える</summary>
        public string Base;
        public string Shown;
        private readonly List<string> forms = new();
        private readonly List<Regex> latin = new();

        /// <summary>「だれ/誰」のように / で区切った 1 行を読む。使えない行は null</summary>
        public static Word Parse(string line)
        {
            var parts = line.Split('/').Select(p => p.Trim()).Where(p => RoleSearch.Normalize(p).Length > 0).ToArray();
            if (parts.Length == 0) return null;
            var word = new Word { Base = parts[0], Shown = parts.Length > 1 ? $"{parts[0]} ({string.Join("・", parts.Skip(1))})" : parts[0] };
            foreach (var part in parts)
            {
                // 英語などは、別の単語の途中 (the の中の he など) で当たらないよう、単語の区切りも見る
                if (part.All(c => c < 0x250)) latinAdd(word, part);
                else word.forms.Add(RoleSearch.Normalize(part));
            }
            return word;
            static void latinAdd(Word w, string part)
                => w.latin.Add(new Regex($@"(?<![a-z0-9]){Regex.Escape(Plain(part))}(?![a-z0-9])", RegexOptions.CultureInvariant));
        }

        public bool Hits(string text, bool exact)
        {
            var plain = Plain(text);
            var kana = RoleSearch.Normalize(text);
            if (!exact) return forms.Any(kana.Contains) || latin.Any(r => r.IsMatch(plain));
            return forms.Contains(kana) || latin.Any(r => RoleSearch.Normalize(r.Replace(plain, "", 1)).Length == 0 && r.IsMatch(plain));
        }

        private static string Plain(string text)
        {
            try { text = text.Normalize(NormalizationForm.FormKC); } catch { }
            return text.Trim().ToLowerInvariant();
        }
    }

    private const string WordsPath = "./TOHL_DATA/NgWords.txt";

    private static List<Word> LoadWords()
    {
        int level = OptionLevel.GetValue();
        if (level == LevelFile)
        {
            var own = LoadFile();
            if (own.Count > 0) return own;
            Logger.Warn("NgWords.txt に言葉が無いので、用意した言葉を使う", nameof(NgWorder));
            level = LevelSometimes;
        }
        var keys = level == LevelAll ? WordKeys : new[] { WordKeys[level] };
        return keys.SelectMany(k => GetString(k).Split('\n')).Select(Word.Parse).Where(w => w != null).ToList();
    }

    private static List<Word> LoadFile()
    {
        try
        {
            if (!File.Exists(WordsPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(WordsPath));
                File.WriteAllText(WordsPath, "# NGワーダーの言葉 (1 行に 1 つ)。書き方が違うだけの物は / で並べる (例: だれ/誰)\n");
            }
            return File.ReadAllLines(WordsPath).Where(l => !l.TrimStart().StartsWith('#')).Select(Word.Parse).Where(w => w != null).ToList();
        }
        catch (Exception ex)
        {
            Logger.Exception(ex, nameof(NgWorder));
            return new();
        }
    }

    private readonly List<Word> words = new();
    private readonly HashSet<string> used = new();
    private int rerolls;

    private string WordsText => string.Join("・", words.Select(w => w.Shown));

    private void Draw(int count)
    {
        var all = LoadWords();
        for (int i = 0; i < count; i++)
        {
            var left = all.Where(w => words.All(x => x.Base != w.Base) && !used.Contains(w.Base)).ToList();
            // 出し尽くしたら、また最初から選ぶ
            if (left.Count == 0)
            {
                used.Clear();
                left = all.Where(w => words.All(x => x.Base != w.Base)).ToList();
            }
            if (left.Count == 0) break;
            var word = left[IRandom.Instance.Next(left.Count)];
            words.Add(word);
            used.Add(word.Base);
        }
        Logger.Info($"{Player.GetNameWithRole()} の NGワード: {WordsText}", nameof(NgWorder));
    }

    private void DrawAll()
    {
        words.Clear();
        Draw(OptionCount.GetInt());
    }

    public override void Add()
    {
        if (AmongUsClient.Instance.AmHost) DrawAll();
    }
    #endregion

    #region 会議 (ホストのみ)
    private sealed class Victim
    {
        public PlayerControl Player;
        public Word Word;
    }
    // 引っかかって、まだ死んでいない人
    private readonly List<Victim> waiting = new();
    private int hitsThisMeeting, hitsThisGame;
    private float meetingStartedAt;

    // 言った言葉がみんなの画面に出てから倒す
    private const float MinDelay = 0.6f;

    private static string Title => Utils.ColorString(RoleInfo.RoleColor, GetString("NgWorder"));
    private bool Active => words.Count > 0 && (Player.IsAlive() || OptionAfterDeath.GetBool());
    private static bool CanStillKill => GameStates.IsMeeting && MeetingHud.Instance.state is not (MeetingHud.MeetingStates.Results or MeetingHud.MeetingStates.Proceeding);

    public override void OnStartMeeting()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        waiting.Clear();
        hitsThisMeeting = 0;
        meetingStartedAt = Time.time;
        if (!Active) return;
        foreach (var pc in Main.AllAlivePlayerControls.Where(SeesWord))
            RoleHooks.MeetingStartMessages.Add((pc.PlayerId, string.Format(GetString("NgWorderTell"), WordsText), Title));
    }

    public override string MeetingAddMessage() => Active && OptionHint.GetValue() != HintSecret ? HintText() : "";

    private string HintText()
    {
        var hints = words.Select(w => OptionHint.GetValue() switch
        {
            HintLength => string.Format(GetString("NgWorderHintLength"), w.Base.Length),
            HintFirst => string.Format(GetString("NgWorderHintFirst"), w.Base[..1], w.Base.Length),
            _ => w.Shown,
        });
        return OptionHint.GetValue() == HintExists
            ? GetString("NgWorderHintExists")
            : string.Format(GetString("NgWorderHintText"), string.Join("・", hints));
    }

    /// <summary>会議の途中で言葉が変わった時、知っているはずの人へ新しい言葉やヒントを知らせる</summary>
    private void TellNewWords()
    {
        foreach (var pc in Main.AllAlivePlayerControls.Where(SeesWord))
            Utils.SendMessage(string.Format(GetString("NgWorderTellNew"), WordsText), pc.PlayerId, Title);
        if (OptionHint.GetValue() > HintExists) Utils.SendMessage(HintText(), title: Title);
    }

    /// <summary>生きている人の書き込み (コマンドは除く) を受けた時に呼ぶ</summary>
    public static void OnChat(PlayerControl speaker, string text)
    {
        if (!AmongUsClient.Instance.AmHost || speaker == null || string.IsNullOrWhiteSpace(text) || !CanStillKill || !speaker.IsAlive()) return;
        foreach (var role in CustomRoleManager.AllActiveRoles.Values.OfType<NgWorder>().ToArray())
        {
            try { role.Check(speaker, text); }
            catch (Exception ex) { Logger.Exception(ex, nameof(NgWorder)); }
        }
    }

    private void Check(PlayerControl speaker, string text)
    {
        if (!Active || !CanHit(speaker) || Time.time - meetingStartedAt < OptionStartWait.GetFloat() || !SelfVoteManager.Canuseability()) return;
        if (Main.AfterMeetingDeathPlayers.ContainsKey(speaker.PlayerId) || waiting.Any(v => v.Player.PlayerId == speaker.PlayerId)) return;
        if (Full(OptionPerMeeting, hitsThisMeeting) || Full(OptionPerGame, hitsThisGame)) return;
        var word = words.FirstOrDefault(w => w.Hits(text, OptionMatch.GetValue() == MatchExact));
        if (word == null) return;

        hitsThisMeeting++;
        hitsThisGame++;
        var victim = new Victim { Player = speaker, Word = word };
        waiting.Add(victim);
        Logger.Info($"{speaker.GetNameWithRole()} が NGワード「{word.Shown}」を言った", nameof(NgWorder));
        Utils.AddGameLog(nameof(NgWorder), string.Format(GetString("NgWorderLog"), speaker.ColoredName(), word.Shown));
        Utils.SendMessage(string.Format(GetString("NgWorderHitSelfText"), speaker.ColoredName(), word.Shown), Player.PlayerId, Title);
        if (OptionTiming.GetValue() != TimingAfterMeeting)
            _ = After(() => Fall(victim), Mathf.Max(MinDelay, OptionDelay.GetFloat()), "NgWorder Fall");

        if (OptionChange.GetValue() != ChangeHit) return;
        words.Remove(word);
        Draw(1);
        TellNewWords();
    }

    private static bool Full(OptionItem limit, int count) => limit.GetInt() > 0 && count >= limit.GetInt();

    private bool CanHit(PlayerControl pc)
    {
        if (Is(pc)) return OptionHitSelf.GetBool();
        if (SuddenDeath.Active) { if (Player.IsTeammate(pc) && !OptionHitImpostor.GetBool()) return false; }
        else if (pc.Is(CustomRoleTypes.Impostor)) { if (!OptionHitImpostor.GetBool()) return false; }
        else if (pc.Is(CustomRoleTypes.Madmate) && !OptionHitMadmate.GetBool()) return false;
        return !OptionShield.GetBool()
            || !(Crewmate.King.IsGuessImmune(pc) || MagicBarrier.Has(pc) || GuessShield.Of(pc, Player) != GuessShield.Mode.None);
    }

    private static CustomDeathReason Reason => OptionHideReason.GetBool() ? CustomDeathReason.Kill : CustomDeathReason.NgWord;

    private void Fall(Victim victim)
    {
        // 票の締めの後なら、もう会議の後の死に回してある
        if (!CanStillKill || !waiting.Remove(victim) || victim.Player == null || !victim.Player.IsAlive()) return;
        GuessCommand.Kill(Player, victim.Player, Reason);
        if (OptionAnnounce.GetValue() != AnnounceSecret) Utils.SendMessage(AnnounceText(victim), title: Title);
        // 言葉までみんなに出した時は、同じ物を 2 通送らない
        if (OptionAnnounce.GetValue() != AnnounceWord) TellVictim(victim);
    }

    private static string AnnounceText(Victim victim) => OptionAnnounce.GetValue() switch
    {
        AnnounceDeath => string.Format(GetString("NgWorderAnnounceDeath"), victim.Player.ColoredName()),
        AnnounceReason => string.Format(GetString("NgWorderAnnounceReason"), victim.Player.ColoredName()),
        _ => string.Format(GetString("NgWorderAnnounceWord"), victim.Player.ColoredName(), victim.Word.Shown),
    };

    private static void TellVictim(Victim victim)
    {
        if (OptionTellVictim.GetBool())
            Utils.SendMessage(string.Format(GetString("NgWorderTellVictimText"), victim.Word.Shown), victim.Player.PlayerId, Title);
    }

    // 票の締め: まだ死んでいない人は、会議の後に死ぬ
    public override bool VotingResults(ref NetworkedPlayerInfo exiled, ref bool isTie, Dictionary<byte, int> vote, byte[] mostVotedPlayers, bool clearAndExile)
    {
        foreach (var victim in waiting.ToArray())
        {
            if (victim.Player == null || !victim.Player.IsAlive()) continue;
            if (exiled != null && exiled.PlayerId == victim.Player.PlayerId) continue;
            victim.Player.SetRealKiller(Player, true);
            MeetingHudPatch.TryAddAfterMeetingDeathPlayers(Reason, victim.Player.PlayerId);
            TellVictim(victim);
            // みんなへの発表は、次の会議の始めに出す
            if (OptionAnnounce.GetValue() != AnnounceSecret)
                RoleHooks.MeetingStartMessages.Add((byte.MaxValue, AnnounceText(victim), Title));
        }
        waiting.Clear();
        return false;
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost || OptionChange.GetValue() != ChangeMeeting) return;
        DrawAll();
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override bool CheckVoteAsVoter(PlayerControl votedFor)
    {
        if (!AmongUsClient.Instance.AmHost || votedFor == null || !Is(votedFor) || !CanReroll) return true;
        rerolls--;
        DrawAll();
        TellNewWords();
        Utils.SendMessage(rerolls > 0 ? string.Format(GetString("NgWorderRerollsLeft"), rerolls) : GetString("NgWorderNoRerolls"), Player.PlayerId, Title);
        return false;
    }
    private bool CanReroll => rerolls > 0 && Player.IsAlive() && SelfVoteManager.Canuseability();
    #endregion

    #region キルと表示
    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();
    public bool CanUseKillButton() => Player.IsAlive() && OptionCanKill.GetBool();

    private bool SeesWord(PlayerControl pc)
    {
        if (Is(pc)) return true;
        if (SuddenDeath.Active) return OptionImpostorSees.GetBool() && Player.IsTeammate(pc);
        return (pc.Is(CustomRoleTypes.Impostor) && OptionImpostorSees.GetBool()) || (pc.Is(CustomRoleTypes.Madmate) && OptionMadmateSees.GetBool());
    }

    // 名前の下は狭いので、読みだけを出す
    private string SuffixText => string.Format(GetString("NgWorderSuffix"), string.Join("・", words.Select(w => w.Base)));

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!Is(seer) || !Is(seen) || !Active) return "";
        if (!isForMeeting) return Utils.ColorString(RoleInfo.RoleColor, SuffixText);
        // 会議の間は名前を書き直せない。途中で変わりうる言葉は出さず、チャットの知らせに任せる
        if (CanReroll) return Utils.ColorString(RoleInfo.RoleColor, $"<size=60%>{GetString("NgWorderRerollGuide")}</size>");
        return OptionChange.GetValue() == ChangeHit ? "" : Utils.ColorString(RoleInfo.RoleColor, $"<size=60%>{SuffixText}</size>");
    }

    public override string GetProgressText(bool comms = false)
    {
        int limit = OptionPerGame.GetInt();
        return limit > 0 ? Utils.ColorString(hitsThisGame < limit ? RoleInfo.RoleColor : Color.gray, $"({limit - hitsThisGame})") : "";
    }
    #endregion
}
