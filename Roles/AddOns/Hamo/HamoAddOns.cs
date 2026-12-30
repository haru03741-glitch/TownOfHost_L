using System;
using System.Collections.Generic;
using System.Linq;

using TownOfHostL.Attributes;
using TownOfHostL.Core.Modes;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.AddOns.Hamo;

public static class HamoAddOns
{
    public static readonly OneWolfAddOn OneWolf = new();
    public static readonly SlowStarterAddOn SlowStarter = new();
    public static readonly SymbolAddOn Symbol = new();
    public static readonly LastCrewmateAddOn LastCrewmate = new();
    public static readonly InheritanceAddOn Inheritance = new();
    public static readonly MurderAddOn Murder = new();
    public static readonly BetrayGuesserAddOn BetrayGuesser = new();
    public static readonly LastNeutralAddOn LastNeutral = new();
    public static readonly AmanojakuAddOn Amanojaku = new();
    public static readonly FactionAddOn Faction = new();
    public static readonly SiblingsAddOn Twins = new(CustomRoles.Twins, "#80cf48", 2, "TwinsDiefollow", "TwinsAddWin");
    public static readonly SiblingsAddOn Triplets = new(CustomRoles.Triplets, "#5fbf7a", 3, "TripletsDiefollow", "TripletsAddWin");

    public static readonly SpeedingAddOn Speeding = new();
    public static readonly OpenerAddOn Opener = new();
    public static readonly MoonAddOn Moon = new();
    public static readonly PowerfulAddOn Powerful = new();
    public static readonly MagicHandAddOn MagicHand = new();
    public static readonly SerialAddOn Serial = new();
    public static readonly BerserkerAddOn Berserker = new();
    public static readonly AbsorbAddOn Absorb = new();
    public static readonly ToughGuyAddOn ToughGuy = new();
    public static readonly DamudoAddOn Damudo = new();
    public static readonly AntiTeleporterAddOn AntiTeleporter = new();
    public static readonly ConnectingAddOn Connecting = new();
    public static readonly ComorbidityAddOn Comorbidity = new();
    public static readonly StackAddOn Stack = new();

    public static readonly MedicalrecordAddOn Medicalrecord = new();

    public static readonly AmnesiaAddOn Amnesia = new();
    public static readonly NotvoterAddOn Notvoter = new();
    public static readonly ElectorAddOn Elector = new();
    public static readonly SecurerAddOn Securer = new();
    public static readonly SealerAddOn Sealer = new();
    public static readonly SlackerAddOn Slacker = new();
    public static readonly WaterAddOn Water = new();
    public static readonly TransparentAddOn Transparent = new();
    public static readonly ReportingAddOn Reporting = new();
    public static readonly SilverBuzzerAddOn SilverBuzzer = new();
    public static readonly NewsAddOn News = new();
    public static readonly NoticeAddOn Notice = new();
    public static readonly SurrenderAddOn Surrender = new();
    public static readonly StaminaAddOn Stamina = new();
    public static readonly JumboAddOn Jumbo = new();
    public static readonly BorderAddOn Border = new();
    public static readonly SurvivingAddOn Surviving = new();

    public static readonly HamoAddOn[] All =
    {
        OneWolf, SlowStarter,
        Symbol, LastCrewmate, Inheritance, Murder, BetrayGuesser,
        LastNeutral, Amanojaku, Faction, Twins, Triplets,
        Speeding, Opener, Moon, Powerful, MagicHand, Serial, Berserker, Absorb, ToughGuy, Damudo, AntiTeleporter, Connecting, Comorbidity, Stack, Medicalrecord,
        Amnesia, Notvoter, Elector, Securer, Sealer, Slacker, Water, Transparent, Reporting, SilverBuzzer, News, Notice, Surrender, Stamina, Jumbo, Border, Surviving,
    };

    public static IEnumerable<AddOnInfo> Infos => All.Select(a => a.Info);

    [GameModuleInitializer]
    public static void Init()
    {
        foreach (var addOn in All) addOn.Reset();
        CustomRoleManager.OnPlayerDeadOthers.Add((_, _) => { Surviving.NoteDeaths(); Twins.Follow(); Triplets.Follow(); });
        CustomRoleManager.OnMurderPlayerOthers.Add(OnMurder);
    }

    private static bool Works => AmongUsClient.Instance.AmHost && ModeCatalog.Current is StandardMode;

    private static void Each(Action<HamoAddOn> action, string tag)
    {
        if (!Works) return;
        foreach (var addOn in All)
        {
            try { action(addOn); }
            catch (Exception ex) { Logger.Exception(ex, $"{tag}.{addOn.Role.Key()}"); }
        }
    }

    public static void AssignAll(List<PlayerControl> players)
    {
        Each(a => { if (a != Amnesia) a.Assign(players); }, "Assign");
        Each(a => { if (a == Amnesia) a.Assign(players); }, "Assign");
        SilverBuzzer.CloseInitial();
    }
    public static void OnReport(PlayerControl reporter, NetworkedPlayerInfo body) => Each(a => a.OnReport(reporter, body), "OnReport");
    public static void OnMeetingStart() => Each(a => a.OnMeetingStart(), "OnMeetingStart");
    public static void AfterMeeting(int endedDay) => Each(a => a.AfterMeeting(endedDay), "AfterMeeting");
    public static void OnTask(PlayerControl pc) => Each(a => a.OnTask(pc), "OnTask");
    public static void OnAliveChanged()
    {
        if (GameStates.IsInGame) Each(a => a.OnAliveChanged(), "OnAliveChanged");
    }
    public static void CheckWin(GameOverReason reason) => Each(a => a.CheckWin(reason), "CheckWin");

    private static void OnMurder(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;
        OneWolf.OnMurder(killer, target);
        Berserker.OnKill(killer.PlayerId);
        Amnesia.OnKill(killer);
        Damudo.OnKill(killer);
        Surrender.OnMurder(killer, target);
    }

    public static bool NoKill(PlayerControl pc) => SlowStarter.Blocks(pc);
    public static bool ForgetfulImpostor(PlayerControl pc) => Amnesia.Forgets(pc.PlayerId) && pc.Is(CustomRoleTypes.Impostor);
    public static bool NoVent(PlayerControl pc) => Sealer.Has(pc);
    public static bool NoSabotage(PlayerControl pc) => Securer.Has(pc);
    public static int VoteCount(byte voter, int votes) => Notvoter.Has(voter) ? 0 : votes;

    public static void AdjustKillCooldown(PlayerControl pc)
    {
        LastNeutral.AdjustKillCooldown(pc);
        Serial.AdjustKillCooldown(pc);
        Berserker.AdjustKillCooldown(pc);
        Border.AdjustKillCooldown(pc);
        Amnesia.AdjustKillCooldown(pc);
    }

    public static bool CanFix(PlayerControl pc, SystemTypes system) => system switch
    {
        SystemTypes.Electrical => !Water.Has(pc) && Amanojaku.CanFixLights(pc),
        SystemTypes.Comms => Amanojaku.CanFixComms(pc),
        _ => !Slacker.Has(pc),
    };
}
