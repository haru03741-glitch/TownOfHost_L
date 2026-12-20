using System;
using System.Collections.Generic;
using System.Text;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

// 役職の持ち味。設定画面の一覧を、陣営の中で「何をする役職か」ごとにまとめて並べ、絞り込むために使う (遊び方には関わらない)
internal enum RoleStyle
{
    Basic,     // 本編のままの役職・能力を足して使う役職
    Kill,      // キルする・キルが強くなる
    Blast,     // 離れた所・まとめて倒す
    Guise,     // 姿を変える・隠れる・だます
    Move,      // 移動
    Control,   // 相手を操る・妨害する
    Info,      // 情報を得る
    Meeting,   // 会議と投票
    Guard,     // 守る・生き残る
    Revenge,   // 倒された時に効く
    Ally,      // 仲間を作る・組んで戦う
    Task,      // タスクと修理
    Win,       // 独自の条件で勝つ
    Quirk,     // 変わった決まりを持つ
    Drawback,  // 付いた人が不利になる (属性)
    Other,     // まだ分けていない役職
}

internal static class RoleStyles
{
    private static readonly Dictionary<CustomRoles, RoleStyle> Map = new();
    // 持ち味の絵でなく、その役職に合う絵を使う物
    private static readonly Dictionary<CustomRoles, string> OwnIcon = new();

    private static void Put(RoleStyle style, params CustomRoles[] roles)
    {
        foreach (var r in roles) Map[r] = style;
    }

    private static void Draw(string icon, params CustomRoles[] roles)
    {
        foreach (var r in roles) OwnIcon[r] = icon;
    }

    static RoleStyles()
    {
        Put(RoleStyle.Basic,
            CustomRoles.NormalImpostor, CustomRoles.NormalShapeshifter, CustomRoles.NormalPhantom, CustomRoles.NormalViper, CustomRoles.CustomImpostor, CustomRoles.EvilAddoer,
            CustomRoles.NormalDetective, CustomRoles.NormalEngineer, CustomRoles.NormalJudge, CustomRoles.NormalNoisemaker, CustomRoles.NormalScientist, CustomRoles.NormalTracker,
            CustomRoles.CustomCrewmate, CustomRoles.NiceAddoer, CustomRoles.HomeSecurityGuard, CustomRoles.GuardianAngel, CustomRoles.Madmate);

        Put(RoleStyle.Kill,
            CustomRoles.Evolver, CustomRoles.Maestro, CustomRoles.Berserker, CustomRoles.EvilChainer, CustomRoles.Ghoul, CustomRoles.Destroyer, CustomRoles.Reloader, CustomRoles.Evilgambler,
            CustomRoles.OverKiller, CustomRoles.Penguin, CustomRoles.Pusher, CustomRoles.Mare, CustomRoles.SerialKiller, CustomRoles.BountyHunter, CustomRoles.Mafia, CustomRoles.Vampire,
            CustomRoles.Witch, CustomRoles.Limiter, CustomRoles.HateKiller, CustomRoles.SilentKiller, CustomRoles.Ambitioner, CustomRoles.Charger, CustomRoles.Escalationer,
            CustomRoles.Scavenger, CustomRoles.Telekinetic, CustomRoles.Jack, CustomRoles.MadProxy, CustomRoles.MadSheriff,
            CustomRoles.Sheriff, CustomRoles.SillySheriff, CustomRoles.Stray, CustomRoles.Hunter,
            CustomRoles.Jackal, CustomRoles.JackalWolf, CustomRoles.Eater, CustomRoles.AntiHero, CustomRoles.DarkHide, CustomRoles.Dracula, CustomRoles.Ogre, CustomRoles.PavlovDog,
            CustomRoles.RaccoonParent, CustomRoles.RaccoonChild);

        Put(RoleStyle.Blast,
            CustomRoles.Sniper, CustomRoles.HadouHo, CustomRoles.Nova, CustomRoles.Samurai, CustomRoles.SelfBomber, CustomRoles.FireWorks, CustomRoles.Ballooner, CustomRoles.Bomber,
            CustomRoles.EvilIgnition, CustomRoles.SheriffHadouHo, CustomRoles.JackalHadouHo);

        Put(RoleStyle.Guise,
            CustomRoles.EvilBusker, CustomRoles.Framer, CustomRoles.Tairou, CustomRoles.Pacemaker, CustomRoles.ShapeMaster, CustomRoles.ShapeKiller, CustomRoles.MadMagic,
            CustomRoles.Busker, CustomRoles.Gemini, CustomRoles.JackalBusker);

        Put(RoleStyle.Move, CustomRoles.EvilLinker, CustomRoles.Chaser, CustomRoles.SpeedBooster, CustomRoles.Express, CustomRoles.Speeding, CustomRoles.Opener);

        Put(RoleStyle.Control,
            CustomRoles.Thief, CustomRoles.Magician, CustomRoles.SlaveDriver, CustomRoles.Confiner, CustomRoles.Dollmaster, CustomRoles.Kamikakushi, CustomRoles.Puppeteer, CustomRoles.Warlock,
            CustomRoles.AntiReporter, CustomRoles.EvilBlender, CustomRoles.Stealth, CustomRoles.TimeSleeper, CustomRoles.CharismaStar, CustomRoles.MadCharisma, CustomRoles.MadCorrode, CustomRoles.MadChanger);

        Put(RoleStyle.Info,
            CustomRoles.EvilWatcher, CustomRoles.Insider, CustomRoles.EvilTracker, CustomRoles.EvilHacker, CustomRoles.AntiAdminer, CustomRoles.EvilDiviner,
            CustomRoles.MadSnitch, CustomRoles.MadConnecter, CustomRoles.MadScientist, CustomRoles.jO,
            CustomRoles.Merlin, CustomRoles.NiceHacker, CustomRoles.Doctor, CustomRoles.NiceWatcher, CustomRoles.Seer, CustomRoles.Snitch, CustomRoles.Analyzer, CustomRoles.Detector,
            CustomRoles.FortuneTeller, CustomRoles.Psychic, CustomRoles.Archivist, CustomRoles.Rabbit, CustomRoles.SeeingOff, CustomRoles.TaskManager, CustomRoles.LoyalDoggy, CustomRoles.Lighter,
            CustomRoles.AddWatch, CustomRoles.AddLight, CustomRoles.Moon, CustomRoles.AddSeer, CustomRoles.Autopsy, CustomRoles.Management, CustomRoles.Sending, CustomRoles.Loyalty);

        Put(RoleStyle.Meeting,
            CustomRoles.Assassin, CustomRoles.Ruiner, CustomRoles.TimeThief, CustomRoles.EvilGuesser, CustomRoles.MadMayor, CustomRoles.PresentThief, CustomRoles.MadDictator, CustomRoles.MadGuesser,
            CustomRoles.Repeater, CustomRoles.Antithesis, CustomRoles.Truant, CustomRoles.Stargazer, CustomRoles.PoisonTaster, CustomRoles.Signaler, CustomRoles.GoPlayer, CustomRoles.RunningMate, CustomRoles.Stamper, CustomRoles.Waymarker, CustomRoles.Notary, CustomRoles.Witness, CustomRoles.Balancer, CustomRoles.MeetingSheriff, CustomRoles.Dictator, CustomRoles.NiceGuesser,
            CustomRoles.TimeManager, CustomRoles.Walkure, CustomRoles.Mayor, CustomRoles.Chairman,
            CustomRoles.TieBreaker, CustomRoles.PlusVote, CustomRoles.Guesser);

        Put(RoleStyle.Guard,
            CustomRoles.Guardian, CustomRoles.King, CustomRoles.Sage, CustomRoles.Elder, CustomRoles.MadGuardian,
            CustomRoles.Spectre, CustomRoles.God, CustomRoles.Muter, CustomRoles.Spelunker, CustomRoles.TheFirstLittlePig, CustomRoles.TheSecondLittlePig, CustomRoles.TheThirdLittlePig,
            CustomRoles.Tuna, CustomRoles.Opportunist, CustomRoles.Pursuer, CustomRoles.SchrodingerCat, CustomRoles.SchrodingerCatKiller,
            CustomRoles.Guarding, CustomRoles.Refusing, CustomRoles.MagicBarrier);

        Put(RoleStyle.Revenge,
            CustomRoles.NekoKabocha, CustomRoles.CursedWolf, CustomRoles.EvilNekomata, CustomRoles.MadNimrod,
            CustomRoles.Trapper, CustomRoles.Bait, CustomRoles.Blinder, CustomRoles.Nekomata, CustomRoles.Nimrod, CustomRoles.Pukupuku,
            CustomRoles.VIP, CustomRoles.Revenger, CustomRoles.AddBait, CustomRoles.Revealer);

        Put(RoleStyle.Ally,
            CustomRoles.EvilCommander, CustomRoles.Surrogate, CustomRoles.ParentWolf, CustomRoles.Sacrificer, CustomRoles.BestieWolf, CustomRoles.Telepathisters,
            CustomRoles.ChildWolf, CustomRoles.MadDevote, CustomRoles.MadBanana, CustomRoles.VillageChief, CustomRoles.Sympathizer, CustomRoles.JackOLantern,
            CustomRoles.PavlovOwner, CustomRoles.PavlovDogImprint, CustomRoles.Tama, CustomRoles.JClient, CustomRoles.JSidekick, CustomRoles.Onmyoji, CustomRoles.Shikigami, CustomRoles.SpectreFollower,
            CustomRoles.SpectreImmoralist, CustomRoles.StandMaster, CustomRoles.Stand, CustomRoles.Gang, CustomRoles.Pirate, CustomRoles.PlatonicLover, CustomRoles.Freeter, CustomRoles.Zombie,
            CustomRoles.Lovers, CustomRoles.Exposure, CustomRoles.Mistletoe, CustomRoles.Bipolar);

        Put(RoleStyle.Task,
            CustomRoles.MadAvenger, CustomRoles.MadWorker, CustomRoles.SabotageMaster, CustomRoles.NiceWorkaholic, CustomRoles.Hero, CustomRoles.Mourner, CustomRoles.VentManager,
            CustomRoles.Lantern, CustomRoles.Terrorist, CustomRoles.Workaholic, CustomRoles.CompleteCrew, CustomRoles.Workhorse);

        Put(RoleStyle.Win,
            CustomRoles.MadJester, CustomRoles.Jester, CustomRoles.Depraver, CustomRoles.KillMe, CustomRoles.Yandere, CustomRoles.Egoist, CustomRoles.PlagueDoctor, CustomRoles.Lawyer,
            CustomRoles.Vulture, CustomRoles.Arsonist, CustomRoles.Executioner, CustomRoles.AntiComplete, CustomRoles.LoveCutter, CustomRoles.Totocalcio, CustomRoles.Archenemy);

        Put(RoleStyle.Quirk,
            CustomRoles.StrayWolf, CustomRoles.Whiteshark, CustomRoles.MadKaiser, CustomRoles.Melos, CustomRoles.UltraStar, CustomRoles.Fanatic, CustomRoles.Sinner, CustomRoles.Bakery,
            CustomRoles.Rainbow, CustomRoles.ShiftApprove, CustomRoles.ChainShifter, CustomRoles.ChainShifterAddon, CustomRoles.LastImpostor);

        Put(RoleStyle.Drawback,
            CustomRoles.Sunglasses, CustomRoles.Clumsy, CustomRoles.InfoPoor, CustomRoles.NonReport, CustomRoles.Locker, CustomRoles.MechanicalDeafness, CustomRoles.Suspect, CustomRoles.Minimum,
            CustomRoles.Notvoter, CustomRoles.Elector, CustomRoles.Transparent, CustomRoles.Water, CustomRoles.Slacker);

        Draw(VanillaArt.Impostor, CustomRoles.NormalImpostor, CustomRoles.CustomImpostor, CustomRoles.EvilAddoer, CustomRoles.Madmate, CustomRoles.LastImpostor);
        Draw(VanillaArt.Shapeshifter, CustomRoles.NormalShapeshifter);
        Draw(VanillaArt.Phantom, CustomRoles.NormalPhantom);
        Draw(VanillaArt.Viper, CustomRoles.NormalViper, CustomRoles.Vampire, CustomRoles.Dracula, CustomRoles.Ghoul, CustomRoles.Eater, CustomRoles.Vulture, CustomRoles.Evolver,
            CustomRoles.Scavenger, CustomRoles.PavlovDog, CustomRoles.Zombie, CustomRoles.Whiteshark, CustomRoles.Tuna, CustomRoles.Pukupuku);
        Draw(VanillaArt.Detective, CustomRoles.NormalDetective);
        Draw(VanillaArt.Engineer, CustomRoles.NormalEngineer);
        Draw(VanillaArt.Judge, CustomRoles.NormalJudge);
        Draw(VanillaArt.Noisemaker, CustomRoles.NormalNoisemaker);
        Draw(VanillaArt.Scientist, CustomRoles.NormalScientist, CustomRoles.Doctor, CustomRoles.MadScientist, CustomRoles.Pacemaker, CustomRoles.Autopsy, CustomRoles.PlagueDoctor);
        Draw(VanillaArt.Tracker, CustomRoles.NormalTracker, CustomRoles.EvilTracker, CustomRoles.LoyalDoggy, CustomRoles.Rabbit, CustomRoles.Telepathisters, CustomRoles.BountyHunter);
        Draw(VanillaArt.Angel, CustomRoles.GuardianAngel);
        Draw(VanillaArt.Admin, CustomRoles.EvilHacker, CustomRoles.NiceHacker, CustomRoles.AntiAdminer);
        Draw(VanillaArt.Ghost, CustomRoles.EvilBusker, CustomRoles.Busker, CustomRoles.JackalBusker, CustomRoles.Psychic, CustomRoles.Kamikakushi);
        Draw(VanillaArt.Clock, CustomRoles.TimeThief, CustomRoles.TimeManager, CustomRoles.TimeSleeper, CustomRoles.Limiter, CustomRoles.SerialKiller);
        Draw(VanillaArt.Sabotage, CustomRoles.SabotageMaster, CustomRoles.EvilBlender);
        Draw(VanillaArt.Report, CustomRoles.Bait, CustomRoles.AddBait, CustomRoles.Chairman, CustomRoles.ShapeKiller, CustomRoles.Maestro);
        Draw(VanillaArt.Block, CustomRoles.AntiReporter);
        Draw(VanillaArt.Heart, CustomRoles.Lovers, CustomRoles.PlatonicLover, CustomRoles.Yandere, CustomRoles.Depraver, CustomRoles.LoveCutter, CustomRoles.Mistletoe);
        Draw(VanillaArt.Camera, CustomRoles.Seer, CustomRoles.AddSeer, CustomRoles.VIP);
        Draw(VanillaArt.Crowd, CustomRoles.Gemini, CustomRoles.EvilLinker);
        Draw(VanillaArt.Star, CustomRoles.UltraStar, CustomRoles.Rainbow, CustomRoles.Hero);
    }

    public static RoleStyle Of(CustomRoles role) => Map.TryGetValue(role, out var s) ? s : RoleStyle.Other;

    public static string Name(RoleStyle style) => Translator.GetString("RoleStyle." + style);

    public static string Icon(RoleStyle style) => style switch
    {
        RoleStyle.Basic => VanillaArt.Lobby,
        RoleStyle.Kill => VanillaArt.Impostor,
        RoleStyle.Blast => VanillaArt.Noisemaker,
        RoleStyle.Guise => VanillaArt.Shapeshifter,
        RoleStyle.Move => VanillaArt.Runner,
        RoleStyle.Control => VanillaArt.Sabotage,
        RoleStyle.Info => VanillaArt.Detective,
        RoleStyle.Meeting => VanillaArt.Judge,
        RoleStyle.Guard => VanillaArt.Angel,
        RoleStyle.Revenge => VanillaArt.Phantom,
        RoleStyle.Ally => VanillaArt.Crowd,
        RoleStyle.Task => VanillaArt.Engineer,
        RoleStyle.Win => VanillaArt.Star,
        RoleStyle.Quirk => VanillaArt.Turn,
        RoleStyle.Drawback => VanillaArt.Block,
        _ => VanillaArt.Turn,
    };

    public static string Icon(CustomRoles role) => OwnIcon.TryGetValue(role, out var i) ? i : Icon(Of(role));

    // ---- カードに出す「何をする役職か」の短い文。長い説明の頭の文から取る ----

    private static readonly Dictionary<CustomRoles, string> Shorts = new();
    private static HashSet<string> _common;   // 何役職もの説明に同じ形で出る文 (「クルーだがインポスターの味方をする。」など)
    private static (SupportedLangs lang, bool forceJapanese) _lang;

    private const int CommonAt = 4;      // これだけの役職に同じ文があれば、見分ける役に立たない文とみなす
    private const int EnoughChars = 26;  // これより短い文だけなら、次の文も足す

    public static string Short(CustomRoles role)
    {
        var lang = (TranslationController.InstanceExists ? TranslationController.Instance.currentLanguage.languageID : SupportedLangs.English, Main.ForceJapanese.Value);
        if (_common == null || lang != _lang)
        {
            _lang = lang;
            Shorts.Clear();
            var seen = new Dictionary<string, int>();
            foreach (var r in Options.CustomRoleSpawnChances.Keys)
                foreach (var s in new HashSet<string>(Sentences(LongText(r))))
                    seen[s] = seen.TryGetValue(s, out int n) ? n + 1 : 1;
            _common = new HashSet<string>();
            foreach (var kv in seen)
                if (kv.Value >= CommonAt) _common.Add(kv.Key);
        }
        if (Shorts.TryGetValue(role, out var text)) return text;
        var all = Sentences(LongText(role));
        var own = all.FindAll(s => !_common.Contains(s));
        if (own.Count == 0) own = all;
        var sb = new StringBuilder();
        foreach (var s in own)
        {
            if (sb.Length > 0)
            {
                if (sb.Length >= EnoughChars) break;
                if (s[0] < 0x80 && sb[^1] < 0x80) sb.Append(' ');
            }
            sb.Append(s);
        }
        // 頭の「(役職名)は」は、すぐ上に名前があるので落とす
        string result = sb.ToString(), name = Utils.GetRoleName(role).RemoveHtmlTags();
        if (result.StartsWith(name + "は", StringComparison.Ordinal) && result.Length > name.Length + 4)
            result = result[(name.Length + 1)..].TrimStart('、', ' ');
        return Shorts[role] = result;
    }

    private static string LongText(CustomRoles role)
    {
        string t = Utils.GetRoleInfoLongWithColor(role);
        // 1 行目は役職の名前
        int nl = t.IndexOf('\n');
        return nl >= 0 ? t[(nl + 1)..] : "";
    }

    // 文に分ける (句点・改行・空白の前のピリオド)。色などの札と、行の頭の記号は落とす
    private static List<string> Sentences(string text)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        text = text.RemoveHtmlTags().Replace("\r", "");
        void Flush()
        {
            var s = sb.ToString().Trim(' ', '　', 'ㅤ', '・', '-', '*');
            sb.Clear();
            if (s.Length >= 4 && s[0] != '※' && s[^1] != ':' && s[^1] != '：') list.Add(s);
        }
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\n') { Flush(); continue; }
            sb.Append(c);
            if (c is '。' or '！' or '？' || c == '.' && (i + 1 >= text.Length || char.IsWhiteSpace(text[i + 1]))) Flush();
        }
        Flush();
        return list;
    }

}
