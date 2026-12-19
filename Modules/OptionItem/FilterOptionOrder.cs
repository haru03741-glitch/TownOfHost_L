namespace TownOfHostL;

public partial class FilterOptionItem
{
    // v1.0.7 と v1.0.8 の、役職を選ぶ設定の並び。この頃までの保存・プリセット・共有コードは「並びの何番目か」だけで役職を表しているので、
    // 読む時にこの並びで役職の名前へ直す。今の並びが変わっても、ここは変えない
    private static readonly string[] OrderV108 = (
        "NotAssigned Crewmate Impostor Shapeshifter Phantom Viper NormalImpostor NormalShapeshifter NormalPhantom NormalViper CustomImpostor EvilWatcher " +
        "BountyHunter FireWorks Mafia SerialKiller ShapeMaster Sniper Vampire Witch Warlock Mare Penguin Puppeteer TimeThief EvilTracker Stealth NekoKabocha " +
        "Insider EvilNekomata AntiAdminer CursedWolf Ambitioner Scavenger EvilDiviner Telepathisters ShapeKiller StrayWolf EvilIgnition Escalationer BestieWolf " +
        "EvilGuesser SelfBomber Charger Chaser CharismaStar EvilHacker Telekinetic Jack Madmate MadGuardian MadSnitch MadSheriff MadDictator MadNimrod " +
        "MadScientist MadJester MadGuesser MadConnecter MadProxy jO SKMadmate Engineer GuardianAngel Scientist Tracker Noisemaker Detective Judge " +
        "NormalEngineer NormalScientist NormalTracker NormalNoisemaker NormalDetective NormalJudge CustomCrewmate NiceWatcher Bait Lighter Mayor SabotageMaster " +
        "Sheriff Snitch SpeedBooster Trapper Dictator Doctor Seer TimeManager Bakery TaskManager SillySheriff Hunter Nekomata Chairman Express SeeingOff " +
        "Rainbow Sympathizer Blinder FortuneTeller Psychic Nimrod Detector LoyalDoggy Rabbit VentManager NiceGuesser Elder Lantern Arsonist Egoist Jester " +
        "Opportunist SchrodingerCat SchrodingerCatKiller Terrorist Executioner Jackal JSidekick JClient AntiComplete Workaholic DarkHide LoveCutter " +
        "PlatonicLover Lawyer Pursuer Totocalcio God Ogre Pirate Gang ChainShifter Evilgambler Samurai HadouHo Pusher HateKiller Framer Surrogate Maestro " +
        "TimeSleeper Bomber EvilLinker Tairou EvilBlender Ballooner AntiReporter EvilAddoer SlaveDriver Assassin EvilCommander Magician Evolver Destroyer Nova " +
        "Reloader Whiteshark Limiter MadMagic MadKaiser MadAvenger MadWorker MadChanger Sage MeetingSheriff Balancer VillageChief NiceHacker Guardian Walkure " +
        "King Repeater NiceWorkaholic SheriffHadouHo Analyzer UltraStar NiceAddoer Merlin Fanatic Pukupuku Spelunker Tuna Vulture PavlovDog PavlovOwner " +
        "PavlovDogImprint JackalHadouHo Tama Onmyoji Shikigami Freeter AntiHero StandMaster Stand Zombie JackalWolf Eater Spectre SpectreFollower " +
        "SpectreImmoralist PlagueDoctor Muter EvilBusker Busker JackalBusker Dracula SilentKiller Stray Hero Sinner Mourner OverKiller HomeSecurityGuard " +
        "TheFirstLittlePig TheSecondLittlePig TheThirdLittlePig Berserker Confiner Kamikakushi Dollmaster Pacemaker Truant Gemini Ghoul EvilChainer Ruiner " +
        "ParentWolf ChildWolf Sacrificer TimeBomber MadCorrode MadCharisma MadMayor MadDevote PresentThief Antithesis Melos Yandere Depraver ShiftApprove " +
        "KillMe LighthouseKeeper Gambler Drifter Stargazer Archivist Thief MadBanana Null RaccoonParent RaccoonChild JackOLantern LastImpostor CompleteCrew " +
        "Lovers Workhorse AddWatch AddLight AddSeer Autopsy VIP Revenger Management Sending TieBreaker Loyalty PlusVote Guarding AddBait Refusing Revealer " +
        "Sunglasses Clumsy InfoPoor NonReport Archenemy ChainShifterAddon Guesser Locker MechanicalDeafness Bipolar Suspect MagicBarrier Exposure Minimum " +
        "Mistletoe BountyGuesser").Split(' ');
}
