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
            CustomRoles.CustomCrewmate, CustomRoles.NiceAddoer, CustomRoles.GuardianAngel, CustomRoles.Madmate,
            CustomRoles.BeginnerImpostor,
            CustomRoles.HomeSecurityGuard);

        Put(RoleStyle.Kill, CustomRoles.Predator, CustomRoles.Betrayer, CustomRoles.Frust, CustomRoles.Huntman, CustomRoles.Vanity, CustomRoles.Soulbinder,
            CustomRoles.Serial, CustomRoles.MagicHand, CustomRoles.Powerful, CustomRoles.BerserkerAddon, CustomRoles.Murder,
            CustomRoles.Evolver, CustomRoles.Maestro, CustomRoles.Berserker, CustomRoles.EvilChainer, CustomRoles.Ghoul, CustomRoles.Destroyer, CustomRoles.Reloader, CustomRoles.Evilgambler,
            CustomRoles.Penguin, CustomRoles.Pusher, CustomRoles.Mare, CustomRoles.SerialKiller, CustomRoles.BountyHunter, CustomRoles.Mafia, CustomRoles.Vampire,
            CustomRoles.Witch, CustomRoles.Limiter, CustomRoles.HateKiller, 
            CustomRoles.MadProxy, CustomRoles.MadSheriff,
            CustomRoles.Sheriff, CustomRoles.Hunter,
            CustomRoles.Jackal, CustomRoles.JackalWolf, CustomRoles.Eater, CustomRoles.AntiHero, CustomRoles.DarkHide, CustomRoles.Dracula, CustomRoles.Ogre, CustomRoles.PavlovDog,
            CustomRoles.RaccoonParent, CustomRoles.RaccoonChild,
            CustomRoles.DoubleKiller, CustomRoles.QuickKiller, CustomRoles.BorderKiller, CustomRoles.ProgressKiller, CustomRoles.Decrescendo, CustomRoles.EarnestWolf, CustomRoles.MassMurder, CustomRoles.VillainWolf,
            CustomRoles.Bloodlust, CustomRoles.ArchVillain, CustomRoles.Infect, CustomRoles.Minimalist, CustomRoles.Survivor, CustomRoles.Hyde, CustomRoles.HydeImp, CustomRoles.WolfBoy,
            CustomRoles.CountKiller, CustomRoles.GrimReaper, CustomRoles.Remotekiller, CustomRoles.DarkSheriff, CustomRoles.JackalMafia, CustomRoles.JackalAlien, CustomRoles.Obolus, CustomRoles.Banker,
            CustomRoles.Curser, CustomRoles.CurseMaker, CustomRoles.Alien, CustomRoles.AlienHijack, CustomRoles.Trauma,
            CustomRoles.OverKiller, CustomRoles.SilentKiller, CustomRoles.Ambitioner, CustomRoles.Charger, CustomRoles.Escalationer, CustomRoles.Scavenger, CustomRoles.Telekinetic, CustomRoles.Jack, CustomRoles.SillySheriff, CustomRoles.Stray);

        Put(RoleStyle.Blast,
            CustomRoles.Sniper, CustomRoles.HadouHo, CustomRoles.Nova, CustomRoles.Samurai, CustomRoles.SelfBomber, CustomRoles.FireWorks, CustomRoles.Ballooner, CustomRoles.Bomber,
            CustomRoles.SheriffHadouHo, CustomRoles.JackalHadouHo,
            CustomRoles.Archer, CustomRoles.Gimlet, CustomRoles.Rocket, CustomRoles.StepBomber, CustomRoles.TimeBomber, CustomRoles.Conjurer, CustomRoles.Jumper, CustomRoles.ProBowler,
            CustomRoles.EvilIgnition);

        Put(RoleStyle.Guise, CustomRoles.Juggler, CustomRoles.SmokeMaker, CustomRoles.Decolor,
            CustomRoles.Framer, CustomRoles.Tairou, CustomRoles.Pacemaker, CustomRoles.ShapeMaster, CustomRoles.ShapeKiller, CustomRoles.MadMagic,
            CustomRoles.Gemini,
            CustomRoles.Camouflager, CustomRoles.Swooper, CustomRoles.DoppelGanger, CustomRoles.MadInvisible, CustomRoles.Chameleon, CustomRoles.FakeJester, CustomRoles.Mermaid, CustomRoles.Jekyll,
            CustomRoles.JekyllandHyde, CustomRoles.MagicalGirl, CustomRoles.PhantomThief, CustomRoles.Monochromer, CustomRoles.SpeedStar,
            CustomRoles.EvilBusker, CustomRoles.Busker, CustomRoles.JackalBusker);

        Put(RoleStyle.Move, CustomRoles.Speeding, CustomRoles.Opener, CustomRoles.AntiTeleporter, CustomRoles.DemonicVenter,
            CustomRoles.EvilLinker, CustomRoles.Chaser, CustomRoles.SpeedBooster, CustomRoles.Express,
            CustomRoles.Teleporter, CustomRoles.NiceTeleporter, CustomRoles.EvilMoving, CustomRoles.Moving, CustomRoles.NiceLinker, CustomRoles.Mole, CustomRoles.TeleportKiller, CustomRoles.EvilStandMaster,
            CustomRoles.VentOpener, CustomRoles.VentMaster, CustomRoles.Walker, CustomRoles.Astel);

        Put(RoleStyle.Control, CustomRoles.Siren,
            CustomRoles.GhostReseter, CustomRoles.GhostNoiseSender, CustomRoles.GhostSaboteur, CustomRoles.DemonicCrusher, CustomRoles.DemonicSupporter,
            CustomRoles.Thief, CustomRoles.Magician, CustomRoles.Confiner, CustomRoles.Kamikakushi, CustomRoles.Puppeteer, CustomRoles.Warlock,
            CustomRoles.AntiReporter, CustomRoles.EvilBlender, CustomRoles.Stealth, CustomRoles.TimeSleeper, CustomRoles.CharismaStar, CustomRoles.MadCharisma, CustomRoles.MadCorrode, CustomRoles.MadChanger, CustomRoles.NiceHypnotist, CustomRoles.MadHypnotist,
            CustomRoles.Spider, CustomRoles.Slugger, CustomRoles.Eraser, CustomRoles.NiceEraser, CustomRoles.Cleaner, CustomRoles.Abductor, CustomRoles.Clockworker, CustomRoles.BlackVisioner,
            CustomRoles.NiceTrapper, CustomRoles.Jailer, CustomRoles.Typewriter, CustomRoles.Abuser, CustomRoles.MadScream, CustomRoles.MadHacker, CustomRoles.MadPsycho, CustomRoles.Locksmith,
            CustomRoles.Catalyst, CustomRoles.Conductor, CustomRoles.Lupin,
            CustomRoles.SlaveDriver, CustomRoles.Dollmaster);

        Put(RoleStyle.Info, CustomRoles.NoisePsychic, CustomRoles.Gatekeeper, CustomRoles.Sentry, CustomRoles.Sweetgifter,
            CustomRoles.Moon, CustomRoles.Symbol, CustomRoles.Reporting, CustomRoles.GhostRumour, CustomRoles.GhostFloodlight, CustomRoles.DemonicTracker, CustomRoles.GhostInfluencer,
            CustomRoles.Insider, CustomRoles.EvilTracker, CustomRoles.EvilHacker, 
            CustomRoles.MadSnitch, 
            CustomRoles.Merlin, CustomRoles.NiceHacker, CustomRoles.Doctor, CustomRoles.Seer, CustomRoles.Snitch, CustomRoles.Analyzer, 
            CustomRoles.FortuneTeller, CustomRoles.Psychic, CustomRoles.Archivist, CustomRoles.Rabbit, CustomRoles.Lighter,
            CustomRoles.AddWatch, CustomRoles.AddLight, CustomRoles.AddSeer, CustomRoles.Autopsy, CustomRoles.Management, CustomRoles.Sending, CustomRoles.Loyalty,
            CustomRoles.EvilTeller, CustomRoles.EvilSatellite, CustomRoles.Notifier, CustomRoles.Administer, CustomRoles.ConnectSaver, CustomRoles.LighthouseKeeper, CustomRoles.MadTeller, CustomRoles.MadTracker, CustomRoles.AmateurTeller,
            CustomRoles.PonkotuTeller, CustomRoles.SuspiciousTeller, CustomRoles.Satellite, CustomRoles.Observer, CustomRoles.ShrineMaiden, CustomRoles.Medium, CustomRoles.WhiteHacker, CustomRoles.Inspector,
            CustomRoles.NiceLogger, CustomRoles.Coroner, CustomRoles.MemoryRestorer, CustomRoles.Tomorrow, CustomRoles.InSender, CustomRoles.Messenger, CustomRoles.Sender, CustomRoles.MadSender,
            CustomRoles.Jizo, CustomRoles.Snowman, CustomRoles.Arcana,
            CustomRoles.EvilWatcher, CustomRoles.AntiAdminer, CustomRoles.EvilDiviner, CustomRoles.MadConnecter, CustomRoles.MadScientist, CustomRoles.jO, CustomRoles.NiceWatcher, CustomRoles.Detector, CustomRoles.SeeingOff, CustomRoles.TaskManager, CustomRoles.LoyalDoggy);

        Put(RoleStyle.Meeting, CustomRoles.Moira,
            CustomRoles.BetrayGuesser, CustomRoles.Ghostbuttoner,
            CustomRoles.Assassin, CustomRoles.Ruiner, CustomRoles.NgWorder, CustomRoles.TimeThief, CustomRoles.EvilGuesser, CustomRoles.MadMayor, CustomRoles.PresentThief, 
            CustomRoles.Repeater, CustomRoles.Antithesis, CustomRoles.Truant, CustomRoles.Stargazer, CustomRoles.PoisonTaster, CustomRoles.Signaler, CustomRoles.GoPlayer, CustomRoles.RunningMate, CustomRoles.Stamper, CustomRoles.Waymarker, CustomRoles.Notary, CustomRoles.Witness, CustomRoles.Balancer, CustomRoles.MeetingSheriff, CustomRoles.Dictator, CustomRoles.NiceGuesser,
            CustomRoles.TimeManager, CustomRoles.Walkure, CustomRoles.Mayor, 
            CustomRoles.TieBreaker, CustomRoles.PlusVote, CustomRoles.Guesser,
            CustomRoles.EvilButtoner, CustomRoles.President, CustomRoles.Resulter, CustomRoles.Reversal, CustomRoles.Corexis, CustomRoles.Comebacker, CustomRoles.Missioneer, CustomRoles.Chatter,
            CustomRoles.MadDictator, CustomRoles.MadGuesser, CustomRoles.Chairman);

        Put(RoleStyle.Guard,
            CustomRoles.Absorb, CustomRoles.ToughGuy, CustomRoles.Damudo, CustomRoles.LastCrewmate, CustomRoles.GhostGuardianAngel, CustomRoles.AsistingAngel,
            CustomRoles.Guardian, CustomRoles.King, CustomRoles.Sage, CustomRoles.MadGuardian,
            CustomRoles.God, CustomRoles.Muter, CustomRoles.Spelunker, CustomRoles.TheFirstLittlePig, CustomRoles.TheSecondLittlePig, CustomRoles.TheThirdLittlePig,
            CustomRoles.Tuna, CustomRoles.Opportunist, CustomRoles.Pursuer, CustomRoles.SchrodingerCat, CustomRoles.SchrodingerCatKiller,
            CustomRoles.Guarding, CustomRoles.Refusing, CustomRoles.MagicBarrier,
            CustomRoles.GuardMaster, CustomRoles.Fugitive, CustomRoles.BlackSanta, CustomRoles.LifeSaver, CustomRoles.StrayCat, CustomRoles.Fox, CustomRoles.BakeCat, CustomRoles.Autocrat,
            CustomRoles.Elder, CustomRoles.Spectre);

        Put(RoleStyle.Revenge, CustomRoles.MadPukupuku,
            CustomRoles.NekoKabocha, 
            CustomRoles.Trapper, CustomRoles.Bait, CustomRoles.Nimrod, CustomRoles.Pukupuku,
            CustomRoles.VIP, CustomRoles.Revenger, CustomRoles.AddBait, CustomRoles.Revealer,
            CustomRoles.NiceNekomata, CustomRoles.BlackCat, CustomRoles.MadBait, CustomRoles.MadSuicide, CustomRoles.Gasp, CustomRoles.LegendStar, CustomRoles.MadParasite, CustomRoles.Infected,
            CustomRoles.Stolener, CustomRoles.Strawdoll, CustomRoles.Flatfish,
            CustomRoles.CursedWolf, CustomRoles.EvilNekomata, CustomRoles.MadNimrod, CustomRoles.Blinder, CustomRoles.Nekomata);

        Put(RoleStyle.Ally, CustomRoles.SoulSlave, CustomRoles.DollBetrayer,
            CustomRoles.Connecting, CustomRoles.Faction, CustomRoles.Twins, CustomRoles.Triplets, CustomRoles.RedLovers, CustomRoles.YellowLovers, CustomRoles.BlueLovers, CustomRoles.GreenLovers, CustomRoles.WhiteLovers, CustomRoles.PurpleLovers, CustomRoles.OneLove, CustomRoles.Inheritance,
            CustomRoles.EvilCommander, CustomRoles.Surrogate, CustomRoles.ParentWolf, CustomRoles.Sacrificer, 
            CustomRoles.ChildWolf, CustomRoles.MadDevote, CustomRoles.MadBanana, CustomRoles.MadContractor, CustomRoles.VillageChief, 
            CustomRoles.PavlovOwner, CustomRoles.PavlovDogImprint, CustomRoles.Tama, CustomRoles.Jackaldoll, CustomRoles.Onmyoji, CustomRoles.Shikigami, 
            CustomRoles.StandMaster, CustomRoles.Stand, CustomRoles.Gang, CustomRoles.Pirate, CustomRoles.Freeter, CustomRoles.Zombie,
            CustomRoles.Lovers, CustomRoles.Exposure, CustomRoles.Mistletoe, CustomRoles.Bipolar,
            CustomRoles.EvilMaker, CustomRoles.LonelyWolf, CustomRoles.BlackMadMate, CustomRoles.Driver, CustomRoles.Braid, CustomRoles.Fool, CustomRoles.Nue, CustomRoles.Surmount,
            CustomRoles.Victim, CustomRoles.Vega, CustomRoles.Altair, CustomRoles.Romeo, CustomRoles.Juliet, CustomRoles.Cupid, CustomRoles.Madonna, CustomRoles.LoversBreaker,
            CustomRoles.Connector, CustomRoles.Daoshi, CustomRoles.Santa, CustomRoles.SantaClaus, CustomRoles.Fortuner, CustomRoles.UnFortuner, CustomRoles.Apprentice, CustomRoles.MassMedia,
            CustomRoles.BestieWolf, CustomRoles.Telepathisters, CustomRoles.Sympathizer, CustomRoles.JackOLantern, CustomRoles.JClient, CustomRoles.JSidekick, CustomRoles.SpectreFollower, CustomRoles.SpectreImmoralist, CustomRoles.PlatonicLover);

        Put(RoleStyle.Task,
            CustomRoles.MadAvenger, CustomRoles.MadWorker, CustomRoles.SabotageMaster, CustomRoles.NiceWorkaholic, 
            CustomRoles.Terrorist, CustomRoles.Workaholic, CustomRoles.CompleteCrew, CustomRoles.Workhorse,
            CustomRoles.TaskStar, CustomRoles.Efficient, CustomRoles.Staff, CustomRoles.Android, CustomRoles.ToiletFan, CustomRoles.VentHunter, CustomRoles.Cakeshop, CustomRoles.Milkman,
            CustomRoles.MadWare, CustomRoles.MadReduced, CustomRoles.MadCount,
            CustomRoles.Hero, CustomRoles.Mourner, CustomRoles.VentManager, CustomRoles.Lantern);

        Put(RoleStyle.Win, CustomRoles.Shyboy, CustomRoles.PokerFace, CustomRoles.Dancer,
            CustomRoles.Amanojaku, CustomRoles.Comorbidity, CustomRoles.LastNeutral,
            CustomRoles.MadJester, CustomRoles.Jester, CustomRoles.Depraver, CustomRoles.KillMe, CustomRoles.Egoist, CustomRoles.PlagueDoctor, CustomRoles.Lawyer,
            CustomRoles.Vulture, CustomRoles.Arsonist, CustomRoles.Executioner, CustomRoles.Archenemy, CustomRoles.MovieDirector, CustomRoles.TreasureHunter, CustomRoles.Pacifist,
            CustomRoles.Pharaoh, CustomRoles.HathorSekhmet, CustomRoles.Monika, CustomRoles.Ruler, CustomRoles.Amateras, CustomRoles.Suicider, CustomRoles.Duelist, CustomRoles.Chef,
            CustomRoles.Emptiness, CustomRoles.Informant, CustomRoles.Nautilus, CustomRoles.Parity, CustomRoles.BatGirl, CustomRoles.Turncoat, CustomRoles.Scratcher, CustomRoles.Drifter, CustomRoles.Gambler, CustomRoles.Mario,
            CustomRoles.Sleeper,
            CustomRoles.Yandere, CustomRoles.AntiComplete, CustomRoles.LoveCutter, CustomRoles.Totocalcio);

        Put(RoleStyle.Quirk,
            CustomRoles.Stack, CustomRoles.Jumbo, CustomRoles.OneWolf,
            CustomRoles.Whiteshark, CustomRoles.MadKaiser, CustomRoles.Melos, CustomRoles.UltraStar, CustomRoles.Fanatic, CustomRoles.Bakery,
            CustomRoles.ShiftApprove, CustomRoles.LastImpostor,
            CustomRoles.Amnesiac, CustomRoles.Null, CustomRoles.Experiencer, CustomRoles.Professional, CustomRoles.AllArounder, CustomRoles.MadBetrayer, CustomRoles.MadKind, CustomRoles.BoostLighter, CustomRoles.CandleLighter,
            CustomRoles.StrayWolf, CustomRoles.Sinner, CustomRoles.Rainbow, CustomRoles.ChainShifter, CustomRoles.ChainShifterAddon);

        Put(RoleStyle.Drawback, CustomRoles.Border, CustomRoles.Medicalrecord,
            CustomRoles.Amnesia, CustomRoles.Notvoter, CustomRoles.Elector, CustomRoles.Securer, CustomRoles.Sealer, CustomRoles.Slacker, CustomRoles.Water, CustomRoles.Transparent, CustomRoles.SilverBuzzer, CustomRoles.News, CustomRoles.Notice, CustomRoles.Surrender, CustomRoles.Stamina, CustomRoles.Surviving, CustomRoles.SlowStarter,
            CustomRoles.Sunglasses, CustomRoles.Clumsy, CustomRoles.InfoPoor, CustomRoles.NonReport, CustomRoles.Locker, CustomRoles.MechanicalDeafness, CustomRoles.Suspect, CustomRoles.Minimum);

        Draw(VanillaArt.Impostor, CustomRoles.NormalImpostor, CustomRoles.CustomImpostor, CustomRoles.EvilAddoer, CustomRoles.Madmate, CustomRoles.LastImpostor);
        Draw(VanillaArt.Shapeshifter, CustomRoles.NormalShapeshifter);
        Draw(VanillaArt.Phantom, CustomRoles.NormalPhantom);
        Draw(VanillaArt.Viper, CustomRoles.NormalViper, CustomRoles.Vampire, CustomRoles.Dracula, CustomRoles.Ghoul, CustomRoles.Eater, CustomRoles.Vulture, CustomRoles.Evolver,
            CustomRoles.PavlovDog, CustomRoles.Zombie, CustomRoles.Whiteshark, CustomRoles.Tuna, CustomRoles.Pukupuku, CustomRoles.Scavenger);
        Draw(VanillaArt.Detective, CustomRoles.NormalDetective);
        Draw(VanillaArt.Engineer, CustomRoles.NormalEngineer);
        Draw(VanillaArt.Judge, CustomRoles.NormalJudge);
        Draw(VanillaArt.Noisemaker, CustomRoles.NormalNoisemaker);
        Draw(VanillaArt.Scientist, CustomRoles.NormalScientist, CustomRoles.Doctor, CustomRoles.Pacemaker, CustomRoles.Autopsy, CustomRoles.PlagueDoctor, CustomRoles.MadScientist);
        Draw(VanillaArt.Tracker, CustomRoles.NormalTracker, CustomRoles.EvilTracker, CustomRoles.Rabbit, CustomRoles.BountyHunter, CustomRoles.LoyalDoggy, CustomRoles.Telepathisters);
        Draw(VanillaArt.Angel, CustomRoles.GuardianAngel, CustomRoles.GhostGuardianAngel, CustomRoles.AsistingAngel);
        Draw(VanillaArt.Admin, CustomRoles.EvilHacker, CustomRoles.NiceHacker, CustomRoles.AntiAdminer);
        Draw(VanillaArt.Ghost, CustomRoles.Psychic, CustomRoles.Kamikakushi, CustomRoles.EvilBusker, CustomRoles.Busker, CustomRoles.JackalBusker);
        Draw(VanillaArt.Clock, CustomRoles.TimeThief, CustomRoles.TimeManager, CustomRoles.TimeSleeper, CustomRoles.Limiter, CustomRoles.SerialKiller);
        Draw(VanillaArt.Sabotage, CustomRoles.SabotageMaster, CustomRoles.EvilBlender);
        Draw(VanillaArt.Report, CustomRoles.Bait, CustomRoles.AddBait, CustomRoles.ShapeKiller, CustomRoles.Maestro, CustomRoles.Chairman);
        Draw(VanillaArt.Block, CustomRoles.AntiReporter);
        Draw(VanillaArt.Heart, CustomRoles.Lovers, CustomRoles.RedLovers, CustomRoles.YellowLovers, CustomRoles.BlueLovers, CustomRoles.GreenLovers, CustomRoles.WhiteLovers, CustomRoles.PurpleLovers, CustomRoles.OneLove, CustomRoles.Depraver, CustomRoles.Mistletoe, CustomRoles.PlatonicLover, CustomRoles.Yandere, CustomRoles.LoveCutter);
        Draw(VanillaArt.Camera, CustomRoles.Seer, CustomRoles.AddSeer, CustomRoles.VIP, CustomRoles.MovieDirector);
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
