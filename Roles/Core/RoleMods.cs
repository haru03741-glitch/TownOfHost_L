using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;

namespace TownOfHostL;

/// <summary>どの役職が、どの役職パック (TOH-L・TOH-Pko・TOH-hamo) に入るか。役職パックはこの表で役職を出す</summary>
/// <remarks>From (元になった MOD) ではなく、その MOD で実際に遊べた役職かどうかで決める。役職を足したら、居た MOD の一覧へ入れる (どれにも無ければ TOH-L だけの役職)</remarks>
public static class RoleMods
{
    [Flags]
    public enum Mods { None = 0, L = 1, Pko = 2, HM = 4, All = L | Pko | HM }

    private static Dictionary<CustomRoles, Mods> table;

    /// <summary>その役職が居た MOD</summary>
    public static Mods Of(CustomRoles role) => (table ??= Make()).GetValueOrDefault(role, Mods.L);

    /// <summary>その MOD に居た役職の数。L だけの役職は表に無いので、今ある役職から数える</summary>
    public static int CountOf(Mods mod) => CustomRoleManager.AllRolesInfo.Keys.Count(r => (Of(r) & mod) != 0 && Array.IndexOf(Shared, r) < 0 && Packs.OwnerOf(r) == null);

    private static Dictionary<CustomRoles, Mods> Make()
    {
        var map = new Dictionary<CustomRoles, Mods>();
        void Add(CustomRoles[] roles, Mods mods) { foreach (var r in roles) map[r] = mods | Mods.L; }
        Add(PkoAndHamo, Mods.Pko | Mods.HM);
        Add(PkoOnly, Mods.Pko);
        Add(HamoOnly, Mods.HM);
        Add(Shared, Mods.All);
        foreach (var r in NotInL) map[r] &= ~Mods.L;
        return map;
    }

    // TOH-Pko と TOH-hamo の両方に居る (元の TOH-K の物も)
    private static readonly CustomRoles[] PkoAndHamo =
    {
        CustomRoles.NoisePsychic, CustomRoles.NotAssigned, CustomRoles.Crewmate, CustomRoles.BountyHunter, CustomRoles.FireWorks, CustomRoles.Mafia,
        CustomRoles.SerialKiller, CustomRoles.ShapeMaster, CustomRoles.Sniper, CustomRoles.Vampire, CustomRoles.Witch, CustomRoles.Warlock, CustomRoles.Mare,
        CustomRoles.Penguin, CustomRoles.Puppeteer, CustomRoles.TimeThief, CustomRoles.EvilTracker, CustomRoles.Stealth, CustomRoles.NekoKabocha,
        CustomRoles.Insider, CustomRoles.ShapeKiller, CustomRoles.CharismaStar, CustomRoles.EvilHacker, CustomRoles.Madmate, CustomRoles.MadGuardian,
        CustomRoles.MadSnitch, CustomRoles.MadJester, CustomRoles.Bait, CustomRoles.Lighter, CustomRoles.Mayor, CustomRoles.SabotageMaster, CustomRoles.Sheriff,
        CustomRoles.Snitch, CustomRoles.SpeedBooster, CustomRoles.Trapper, CustomRoles.Dictator, CustomRoles.Doctor, CustomRoles.Seer, CustomRoles.TimeManager,
        CustomRoles.Bakery, CustomRoles.Express, CustomRoles.FortuneTeller, CustomRoles.Arsonist, CustomRoles.Egoist, CustomRoles.Jester,
        CustomRoles.Opportunist, CustomRoles.SchrodingerCat, CustomRoles.Terrorist, CustomRoles.Executioner, CustomRoles.Jackal, CustomRoles.Workaholic,
        CustomRoles.Evilgambler, CustomRoles.Bomber, CustomRoles.Tairou, CustomRoles.EvilBlender, CustomRoles.Ballooner, CustomRoles.AntiReporter,
        CustomRoles.EvilAddoer, CustomRoles.Assassin, CustomRoles.Magician, CustomRoles.Reloader, CustomRoles.Limiter, CustomRoles.MadAvenger,
        CustomRoles.MadWorker, CustomRoles.MadChanger, CustomRoles.MeetingSheriff, CustomRoles.Balancer, CustomRoles.King, CustomRoles.Analyzer,
        CustomRoles.UltraStar, CustomRoles.NiceAddoer, CustomRoles.Merlin, CustomRoles.Vulture, CustomRoles.JackalWolf, CustomRoles.PlagueDoctor,
        CustomRoles.TeleportKiller, CustomRoles.Notifier, CustomRoles.Decrescendo, CustomRoles.Curser, CustomRoles.Alien, CustomRoles.AlienHijack,
        CustomRoles.SpeedStar, CustomRoles.EvilTeller, CustomRoles.ProgressKiller, CustomRoles.Mole, CustomRoles.Jumper, CustomRoles.EarnestWolf,
        CustomRoles.Amnesiac, CustomRoles.ConnectSaver, CustomRoles.EvilSatellite, CustomRoles.ProBowler, CustomRoles.EvilMaker, CustomRoles.Eraser,
        CustomRoles.QuickKiller, CustomRoles.BorderKiller, CustomRoles.Archer, CustomRoles.UnFortuner, CustomRoles.MadTeller, CustomRoles.MadBait,
        CustomRoles.MadReduced, CustomRoles.MadTracker, CustomRoles.MadSuicide, CustomRoles.MadBetrayer, CustomRoles.Nue, CustomRoles.MadHacker,
        CustomRoles.MadWare, CustomRoles.Gasp, CustomRoles.VentMaster, CustomRoles.ToiletFan, CustomRoles.TaskStar, CustomRoles.PonkotuTeller,
        CustomRoles.GuardMaster, CustomRoles.ShrineMaiden, CustomRoles.Comebacker, CustomRoles.WhiteHacker, CustomRoles.WolfBoy, CustomRoles.InSender,
        CustomRoles.Staff, CustomRoles.Efficient, CustomRoles.NiceLogger, CustomRoles.Android, CustomRoles.AmateurTeller, CustomRoles.Cakeshop,
        CustomRoles.Snowman, CustomRoles.Stolener, CustomRoles.VentOpener, CustomRoles.VentHunter, CustomRoles.Walker, CustomRoles.CandleLighter,
        CustomRoles.Inspector, CustomRoles.Fortuner, CustomRoles.AllArounder, CustomRoles.Observer, CustomRoles.Satellite, CustomRoles.Remotekiller,
        CustomRoles.Chef, CustomRoles.JackalMafia, CustomRoles.CountKiller, CustomRoles.GrimReaper, CustomRoles.Madonna, CustomRoles.Jackaldoll,
        CustomRoles.DoppelGanger, CustomRoles.MassMedia, CustomRoles.Chameleon, CustomRoles.Banker, CustomRoles.BakeCat, CustomRoles.Emptiness,
        CustomRoles.JackalAlien, CustomRoles.CurseMaker, CustomRoles.PhantomThief, CustomRoles.Fox, CustomRoles.Turncoat, CustomRoles.SantaClaus,
        CustomRoles.Missioneer, CustomRoles.Strawdoll, CustomRoles.Fool, CustomRoles.Driver, CustomRoles.Braid, CustomRoles.Vega, CustomRoles.Altair,
        CustomRoles.HASFox, CustomRoles.HASTroll, CustomRoles.LastImpostor, CustomRoles.Lovers, CustomRoles.Workhorse, CustomRoles.AddWatch,
        CustomRoles.AddLight, CustomRoles.AddSeer, CustomRoles.Autopsy, CustomRoles.Revenger, CustomRoles.Management, CustomRoles.TieBreaker,
        CustomRoles.PlusVote, CustomRoles.Guarding, CustomRoles.Sunglasses, CustomRoles.Clumsy, CustomRoles.InfoPoor, CustomRoles.NonReport,
        CustomRoles.Guesser, CustomRoles.MadonnaLovers, CustomRoles.Ghostbuttoner, CustomRoles.GhostNoiseSender, CustomRoles.GhostReseter,
        CustomRoles.GhostRumour, CustomRoles.GhostGuardianAngel, CustomRoles.GhostInfluencer, CustomRoles.AsistingAngel, CustomRoles.DemonicTracker,
        CustomRoles.DemonicCrusher, CustomRoles.DemonicVenter, CustomRoles.DemonicSupporter, CustomRoles.OneWolf, CustomRoles.SlowStarter,
        CustomRoles.LastNeutral, CustomRoles.Amanojaku, CustomRoles.Faction, CustomRoles.Twins, CustomRoles.RedLovers, CustomRoles.YellowLovers,
        CustomRoles.BlueLovers, CustomRoles.GreenLovers, CustomRoles.WhiteLovers, CustomRoles.PurpleLovers, CustomRoles.OneLove, CustomRoles.Speeding,
        CustomRoles.Opener, CustomRoles.Moon, CustomRoles.Powerful, CustomRoles.MagicHand, CustomRoles.Serial, CustomRoles.Absorb, CustomRoles.Connecting,
        CustomRoles.Stack, CustomRoles.Amnesia, CustomRoles.Notvoter, CustomRoles.Elector, CustomRoles.Slacker, CustomRoles.Water, CustomRoles.Transparent,
        CustomRoles.News, CustomRoles.Huntman, CustomRoles.EvilGuesser, CustomRoles.SelfBomber, CustomRoles.Chaser, CustomRoles.Nimrod, CustomRoles.Rabbit,
        CustomRoles.NiceGuesser, CustomRoles.God, CustomRoles.Samurai, CustomRoles.HadouHo, CustomRoles.HateKiller, CustomRoles.TimeSleeper,
        CustomRoles.EvilLinker, CustomRoles.Evolver, CustomRoles.Whiteshark, CustomRoles.Sage, CustomRoles.VillageChief, CustomRoles.Walkure,
        CustomRoles.NiceWorkaholic, CustomRoles.SheriffHadouHo, CustomRoles.Fanatic, CustomRoles.Pukupuku, CustomRoles.Spelunker, CustomRoles.Tuna,
        CustomRoles.PavlovDog, CustomRoles.PavlovOwner, CustomRoles.JackalHadouHo, CustomRoles.Tama, CustomRoles.Onmyoji, CustomRoles.Shikigami,
        CustomRoles.Freeter, CustomRoles.StandMaster, CustomRoles.Stand, CustomRoles.Zombie, CustomRoles.Eater, CustomRoles.DoubleKiller, CustomRoles.Rocket,
        CustomRoles.EvilMoving, CustomRoles.Teleporter, CustomRoles.Minimalist, CustomRoles.Conjurer, CustomRoles.Swooper, CustomRoles.Spider,
        CustomRoles.Camouflager, CustomRoles.MassMurder, CustomRoles.EvilStandMaster, CustomRoles.BeginnerImpostor, CustomRoles.BlackSanta,
        CustomRoles.MadPsycho, CustomRoles.Santa, CustomRoles.NiceTrapper, CustomRoles.Moving, CustomRoles.NiceTeleporter, CustomRoles.MagicalGirl,
        CustomRoles.SuspiciousTeller, CustomRoles.NiceNekomata, CustomRoles.NiceEraser, CustomRoles.Medium, CustomRoles.NiceLinker, CustomRoles.Apprentice,
        CustomRoles.Milkman, CustomRoles.Jailer, CustomRoles.BoostLighter, CustomRoles.Jizo, CustomRoles.Cupid, CustomRoles.Autocrat, CustomRoles.Suicider,
        CustomRoles.Duelist, CustomRoles.Monochromer, CustomRoles.Chatter, CustomRoles.BatGirl, CustomRoles.Scratcher, CustomRoles.Mermaid,
        CustomRoles.Amateras, CustomRoles.Ruler, CustomRoles.Romeo, CustomRoles.Juliet, CustomRoles.LoversBreaker, CustomRoles.Abuser, CustomRoles.Victim,
        CustomRoles.CupidLovers, CustomRoles.GhostFloodlight, CustomRoles.GhostSaboteur, CustomRoles.Triplets, CustomRoles.Damudo, CustomRoles.Securer,
        CustomRoles.Sealer, CustomRoles.SilverBuzzer, CustomRoles.Stamina, CustomRoles.Jumbo,
    };

    // TOH-Pko にだけ居る
    private static readonly CustomRoles[] PkoOnly =
    {
        CustomRoles.Shyboy, CustomRoles.Hunter, CustomRoles.Blinder, CustomRoles.Lawyer, CustomRoles.Pursuer, CustomRoles.Dracula, CustomRoles.SilentKiller,
        CustomRoles.Stray, CustomRoles.Hero, CustomRoles.Sinner, CustomRoles.Mourner, CustomRoles.TheFirstLittlePig, CustomRoles.TheSecondLittlePig,
        CustomRoles.TheThirdLittlePig, CustomRoles.Gatekeeper, CustomRoles.Sentry, CustomRoles.Sweetgifter, CustomRoles.Juggler, CustomRoles.Predator,
        CustomRoles.Siren, CustomRoles.SmokeMaker, CustomRoles.Soulbinder, CustomRoles.SoulSlave, CustomRoles.PokerFace, CustomRoles.Betrayer,
        CustomRoles.Dancer, CustomRoles.Decolor, CustomRoles.Frust, CustomRoles.DollBetrayer, CustomRoles.Moira, CustomRoles.Vanity, CustomRoles.MadPukupuku,
        CustomRoles.Medicalrecord, CustomRoles.Border,
    };

    // TOH-hamo にだけ居る
    private static readonly CustomRoles[] HamoOnly =
    {
        CustomRoles.MadSheriff, CustomRoles.MadProxy, CustomRoles.DarkHide, CustomRoles.Pusher, CustomRoles.Framer, CustomRoles.Surrogate, CustomRoles.Maestro,
        CustomRoles.EvilCommander, CustomRoles.Destroyer, CustomRoles.Nova, CustomRoles.MadMagic, CustomRoles.MadKaiser, CustomRoles.NiceHacker,
        CustomRoles.Guardian, CustomRoles.Repeater, CustomRoles.AntiHero, CustomRoles.Muter, CustomRoles.Null, CustomRoles.RaccoonParent,
        CustomRoles.RaccoonChild, CustomRoles.Experiencer, CustomRoles.Professional, CustomRoles.VillainWolf, CustomRoles.BlackVisioner, CustomRoles.StepBomber,
        CustomRoles.Infect, CustomRoles.Survivor, CustomRoles.HydeImp, CustomRoles.Administer, CustomRoles.ArchVillain, CustomRoles.LonelyWolf,
        CustomRoles.Clockworker, CustomRoles.Abductor, CustomRoles.Bloodlust, CustomRoles.EvilButtoner, CustomRoles.Slugger, CustomRoles.Cleaner,
        CustomRoles.Gimlet, CustomRoles.BlackCat, CustomRoles.Hyde, CustomRoles.MadCount, CustomRoles.BlackMadMate, CustomRoles.MadKind, CustomRoles.MadScream,
        CustomRoles.MadParasite, CustomRoles.Infected, CustomRoles.MadInvisible, CustomRoles.MadSender, CustomRoles.Jekyll, CustomRoles.JekyllandHyde,
        CustomRoles.Arcana, CustomRoles.President, CustomRoles.Locksmith, CustomRoles.Coroner, CustomRoles.Typewriter, CustomRoles.Astel,
        CustomRoles.LegendStar, CustomRoles.Nautilus, CustomRoles.Resulter, CustomRoles.Corexis, CustomRoles.Tomorrow, CustomRoles.Reversal,
        CustomRoles.Messenger, CustomRoles.Fugitive, CustomRoles.MemoryRestorer, CustomRoles.Sender, CustomRoles.FakeJester, CustomRoles.Pharaoh,
        CustomRoles.DarkSheriff, CustomRoles.Monika, CustomRoles.Connector, CustomRoles.Sleeper, CustomRoles.Daoshi, CustomRoles.HathorSekhmet,
        CustomRoles.Mario, CustomRoles.Obolus, CustomRoles.Flatfish, CustomRoles.Lupin, CustomRoles.Parity, CustomRoles.Informant, CustomRoles.LifeSaver,
        CustomRoles.Trauma, CustomRoles.Surmount, CustomRoles.Catalyst, CustomRoles.Conductor, CustomRoles.BountyGuesser, CustomRoles.Jiangshi,
        CustomRoles.Arsene, CustomRoles.Symbol, CustomRoles.LastCrewmate, CustomRoles.Inheritance, CustomRoles.Murder, CustomRoles.BetrayGuesser,
        CustomRoles.BerserkerAddon, CustomRoles.ToughGuy, CustomRoles.AntiTeleporter, CustomRoles.Comorbidity, CustomRoles.Reporting, CustomRoles.Notice,
        CustomRoles.Surrender, CustomRoles.Surviving,
    };

    // TOH-L には居なかった (hamo などから移した)
    private static readonly CustomRoles[] NotInL =
    {
        CustomRoles.NoisePsychic, CustomRoles.Shyboy, CustomRoles.Huntman, CustomRoles.Gatekeeper, CustomRoles.Sentry, CustomRoles.Sweetgifter, CustomRoles.Juggler, CustomRoles.Predator, CustomRoles.Siren, CustomRoles.SmokeMaker, CustomRoles.Soulbinder, CustomRoles.SoulSlave,
        CustomRoles.PokerFace, CustomRoles.Betrayer, CustomRoles.Dancer, CustomRoles.Decolor, CustomRoles.Frust, CustomRoles.DollBetrayer, CustomRoles.Moira, CustomRoles.Vanity, CustomRoles.MadPukupuku, CustomRoles.Medicalrecord, CustomRoles.Border,
        CustomRoles.DoubleKiller, CustomRoles.Rocket, CustomRoles.EvilMoving, CustomRoles.Teleporter, CustomRoles.Minimalist, CustomRoles.Conjurer, CustomRoles.Swooper,
        CustomRoles.Spider, CustomRoles.TeleportKiller, CustomRoles.Notifier, CustomRoles.Decrescendo, CustomRoles.Curser, CustomRoles.Alien, CustomRoles.AlienHijack,
        CustomRoles.SpeedStar, CustomRoles.EvilTeller, CustomRoles.ProgressKiller, CustomRoles.Mole, CustomRoles.Jumper, CustomRoles.EarnestWolf, CustomRoles.Amnesiac,
        CustomRoles.Camouflager, CustomRoles.ConnectSaver, CustomRoles.EvilSatellite, CustomRoles.ProBowler, CustomRoles.EvilMaker, CustomRoles.Eraser,
        CustomRoles.QuickKiller, CustomRoles.BorderKiller, CustomRoles.Archer, CustomRoles.UnFortuner, CustomRoles.MassMurder, CustomRoles.EvilStandMaster,
        CustomRoles.BeginnerImpostor, CustomRoles.Experiencer, CustomRoles.Professional, CustomRoles.VillainWolf, CustomRoles.BlackVisioner, CustomRoles.StepBomber,
        CustomRoles.Infect, CustomRoles.Survivor, CustomRoles.HydeImp, CustomRoles.Administer, CustomRoles.ArchVillain, CustomRoles.LonelyWolf, CustomRoles.Clockworker,
        CustomRoles.Abductor, CustomRoles.Bloodlust, CustomRoles.EvilButtoner, CustomRoles.Slugger, CustomRoles.Cleaner, CustomRoles.Gimlet, CustomRoles.BlackCat,
        CustomRoles.BlackSanta, CustomRoles.MadTeller, CustomRoles.MadBait, CustomRoles.MadReduced, CustomRoles.MadTracker, CustomRoles.MadSuicide,
        CustomRoles.MadBetrayer, CustomRoles.Nue, CustomRoles.MadHacker, CustomRoles.MadWare, CustomRoles.MadPsycho, CustomRoles.Hyde, CustomRoles.MadCount,
        CustomRoles.BlackMadMate, CustomRoles.MadKind, CustomRoles.MadScream, CustomRoles.MadParasite, CustomRoles.Infected, CustomRoles.MadInvisible,
        CustomRoles.MadSender, CustomRoles.Santa, CustomRoles.NiceTrapper, CustomRoles.Moving, CustomRoles.NiceTeleporter, CustomRoles.MagicalGirl,
        CustomRoles.SuspiciousTeller, CustomRoles.NiceNekomata, CustomRoles.Gasp, CustomRoles.VentMaster, CustomRoles.ToiletFan, CustomRoles.TaskStar,
        CustomRoles.PonkotuTeller, CustomRoles.GuardMaster, CustomRoles.ShrineMaiden, CustomRoles.Comebacker, CustomRoles.WhiteHacker, CustomRoles.WolfBoy,
        CustomRoles.InSender, CustomRoles.Staff, CustomRoles.Efficient, CustomRoles.NiceLogger, CustomRoles.NiceEraser, CustomRoles.Android, CustomRoles.AmateurTeller,
        CustomRoles.Cakeshop, CustomRoles.Snowman, CustomRoles.Stolener, CustomRoles.VentOpener, CustomRoles.VentHunter, CustomRoles.Walker, CustomRoles.CandleLighter,
        CustomRoles.Inspector, CustomRoles.Fortuner, CustomRoles.AllArounder, CustomRoles.Observer, CustomRoles.Satellite, CustomRoles.Medium, CustomRoles.NiceLinker,
        CustomRoles.Apprentice, CustomRoles.Milkman, CustomRoles.Jailer, CustomRoles.BoostLighter, CustomRoles.Jizo, CustomRoles.Jekyll, CustomRoles.JekyllandHyde,
        CustomRoles.Arcana, CustomRoles.President, CustomRoles.Locksmith, CustomRoles.Coroner, CustomRoles.Typewriter, CustomRoles.Astel, CustomRoles.LegendStar,
        CustomRoles.Nautilus, CustomRoles.Resulter, CustomRoles.Corexis, CustomRoles.Tomorrow, CustomRoles.Reversal, CustomRoles.Messenger, CustomRoles.Fugitive,
        CustomRoles.MemoryRestorer, CustomRoles.Sender, CustomRoles.Cupid, CustomRoles.Autocrat, CustomRoles.Suicider, CustomRoles.Duelist, CustomRoles.Remotekiller,
        CustomRoles.Chef, CustomRoles.JackalMafia, CustomRoles.CountKiller, CustomRoles.GrimReaper, CustomRoles.Madonna, CustomRoles.Jackaldoll, CustomRoles.Monochromer,
        CustomRoles.DoppelGanger, CustomRoles.MassMedia, CustomRoles.Chameleon, CustomRoles.Banker, CustomRoles.BakeCat, CustomRoles.Emptiness, CustomRoles.JackalAlien,
        CustomRoles.CurseMaker, CustomRoles.PhantomThief, CustomRoles.Fox, CustomRoles.Turncoat, CustomRoles.SantaClaus, CustomRoles.Missioneer, CustomRoles.Strawdoll,
        CustomRoles.Fool, CustomRoles.Chatter, CustomRoles.BatGirl, CustomRoles.Scratcher, CustomRoles.Mermaid, CustomRoles.Amateras, CustomRoles.Ruler,
        CustomRoles.Romeo, CustomRoles.Juliet, CustomRoles.FakeJester, CustomRoles.Pharaoh, CustomRoles.DarkSheriff, CustomRoles.Monika, CustomRoles.LoversBreaker,
        CustomRoles.Connector, CustomRoles.Sleeper, CustomRoles.Daoshi, CustomRoles.HathorSekhmet, CustomRoles.Mario, CustomRoles.Obolus, CustomRoles.Flatfish,
        CustomRoles.Lupin, CustomRoles.Parity, CustomRoles.Informant, CustomRoles.LifeSaver, CustomRoles.Driver, CustomRoles.Braid, CustomRoles.Vega, CustomRoles.Altair,
        CustomRoles.Abuser, CustomRoles.Victim, CustomRoles.Trauma, CustomRoles.Surmount, CustomRoles.Catalyst, CustomRoles.Conductor, CustomRoles.MadonnaLovers,
        CustomRoles.CupidLovers, CustomRoles.Jiangshi, CustomRoles.Arsene, CustomRoles.Ghostbuttoner, CustomRoles.GhostNoiseSender, CustomRoles.GhostReseter,
        CustomRoles.GhostRumour, CustomRoles.GhostFloodlight, CustomRoles.GhostSaboteur, CustomRoles.GhostGuardianAngel, CustomRoles.GhostInfluencer,
        CustomRoles.AsistingAngel, CustomRoles.DemonicTracker, CustomRoles.DemonicCrusher, CustomRoles.DemonicVenter, CustomRoles.DemonicSupporter, CustomRoles.OneWolf,
        CustomRoles.SlowStarter, CustomRoles.Symbol, CustomRoles.LastCrewmate, CustomRoles.Inheritance, CustomRoles.Murder, CustomRoles.BetrayGuesser,
        CustomRoles.LastNeutral, CustomRoles.Amanojaku, CustomRoles.Faction, CustomRoles.Twins, CustomRoles.Triplets, CustomRoles.RedLovers, CustomRoles.YellowLovers,
        CustomRoles.BlueLovers, CustomRoles.GreenLovers, CustomRoles.WhiteLovers, CustomRoles.PurpleLovers, CustomRoles.OneLove, CustomRoles.Speeding, CustomRoles.Opener,
        CustomRoles.Moon, CustomRoles.Powerful, CustomRoles.MagicHand, CustomRoles.Serial, CustomRoles.BerserkerAddon, CustomRoles.Absorb, CustomRoles.ToughGuy,
        CustomRoles.Damudo, CustomRoles.AntiTeleporter, CustomRoles.Connecting, CustomRoles.Comorbidity, CustomRoles.Stack, CustomRoles.Amnesia, CustomRoles.Notvoter,
        CustomRoles.Elector, CustomRoles.Securer, CustomRoles.Sealer, CustomRoles.Slacker, CustomRoles.Water, CustomRoles.Transparent, CustomRoles.Reporting,
        CustomRoles.SilverBuzzer, CustomRoles.News, CustomRoles.Notice, CustomRoles.Surrender, CustomRoles.Stamina, CustomRoles.Jumbo, CustomRoles.Surviving,
    };

    // 本編そのままの役職や、ほかの役職から変わる役職。どのパックでも使える
    private static readonly CustomRoles[] Shared =
    {
        CustomRoles.Archenemy, CustomRoles.GM, CustomRoles.NormalDetective, CustomRoles.NormalEngineer, CustomRoles.NormalImpostor, CustomRoles.NormalJudge,
        CustomRoles.NormalNoisemaker, CustomRoles.NormalPhantom, CustomRoles.NormalScientist, CustomRoles.NormalShapeshifter, CustomRoles.NormalTracker,
        CustomRoles.NormalViper, CustomRoles.PavlovDogImprint, CustomRoles.SKMadmate, CustomRoles.SchrodingerCatKiller, CustomRoles.TaskPlayerB, CustomRoles.Impostor,
        CustomRoles.Shapeshifter, CustomRoles.Phantom, CustomRoles.Viper, CustomRoles.Engineer, CustomRoles.Scientist, CustomRoles.Tracker, CustomRoles.Noisemaker,
        CustomRoles.Detective, CustomRoles.Judge, CustomRoles.GuardianAngel,
    };
}
