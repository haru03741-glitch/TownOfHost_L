using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using HarmonyLib;
using UnityEngine;
using TownOfHostL.Core;
using TownOfHostL.Core.Modes;
using TownOfHostL.Core.Win;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Class;
using TownOfHostL.Modules;
using static TownOfHostL.Translator;

namespace TownOfHostL;

public static partial class Options
{
    public static OptionItem SnowWolves, SnowTimeLimit, SnowFires, SnowCrates, SnowLogTime, SnowColdTime, SnowHungerTime,
        SnowGatherTime, SnowCarry, SnowBlizzardEvery, SnowBlizzardLength, SnowBlizzardCold, SnowBlizzardVision,
        SnowWolfCold, SnowTrickCooldown, SnowPoison, SnowJobs;

    static void SetupSnowMountainOptions()
    {
        SnowWolves = Count("SnowWolves", 1, 3, 2, OptionFormat.Players).SetHeader(true);
        SnowTimeLimit = Seconds("SnowTimeLimit", 0f, 1800f, 30f, 720f).SetZeroNotation(OptionZeroNotation.Infinity);
        SnowFires = Count("SnowFires", 1, 5, 3, OptionFormat.Pieces);
        SnowCrates = Count("SnowCrates", 1, 4, 2, OptionFormat.Pieces);
        SnowLogTime = Seconds("SnowLogTime", 10f, 120f, 5f, 40f);
        SnowColdTime = Seconds("SnowColdTime", 60f, 600f, 10f, 150f);
        SnowHungerTime = Seconds("SnowHungerTime", 60f, 900f, 10f, 240f);
        SnowGatherTime = Seconds("SnowGatherTime", 1f, 15f, 0.5f, 3f);
        SnowCarry = Count("SnowCarry", 1, 6, 3, OptionFormat.Pieces);
        SnowBlizzardEvery = Seconds("SnowBlizzardEvery", 0f, 300f, 5f, 90f).SetZeroNotation(OptionZeroNotation.Off);
        SnowBlizzardLength = Seconds("SnowBlizzardLength", 10f, 90f, 5f, 30f).SetParent(SnowBlizzardEvery);
        SnowBlizzardCold = Rate("SnowBlizzardCold", 1f, 4f, 0.25f, 2f).SetParent(SnowBlizzardEvery);
        SnowBlizzardVision = Rate("SnowBlizzardVision", 0.1f, 1f, 0.05f, 0.5f).SetParent(SnowBlizzardEvery);
        SnowWolfCold = Rate("SnowWolfCold", 0f, 1f, 0.05f, 0.5f);
        SnowTrickCooldown = Seconds("SnowTrickCooldown", 5f, 120f, 5f, 30f);
        SnowPoison = Look(BooleanOptionItem.Create("SnowPoison", true, TabGroup.ModMainSettings, false));
        SnowJobs = Look(BooleanOptionItem.Create("SnowJobs", true, TabGroup.ModMainSettings, false));

        static OptionItem Look(OptionItem o) => o.SetColor(SnowMountain.ModeColor).SetGameMode(CustomGameMode.SnowMountain);
        static OptionItem Count(string key, int min, int max, int def, OptionFormat format)
            => Look(IntegerOptionItem.Create(key, new(min, max, 1), def, TabGroup.ModMainSettings, false).SetValueFormat(format));
        static OptionItem Seconds(string key, float min, float max, float step, float def)
            => Look(FloatOptionItem.Create(key, new(min, max, step), def, TabGroup.ModMainSettings, false).SetValueFormat(OptionFormat.Seconds));
        static OptionItem Rate(string key, float min, float max, float step, float def)
            => Look(FloatOptionItem.Create(key, new(min, max, step), def, TabGroup.ModMainSettings, false).SetValueFormat(OptionFormat.Multiplier));
    }
}

public sealed class SnowMountainMode : GameMode
{
    public override CustomGameMode Id => CustomGameMode.SnowMountain;
    public override (string Key, Color Color)? Label => ("SnowMountain", SnowMountain.ModeColor);
}

public static class SnowMountain
{
    public static readonly Color ModeColor = new Color32(140, 205, 255, 255);
    const string WolfColor = "#ff5a5a", ColdColor = "#7fc8ff", WarmColor = "#ffb04d", FoodColor = "#8fe08f", NoteColor = "#c9d6e6", EmptyColor = "#3a4450";
    const string SpeedKey = "SnowMountain";
    const float Reach = 2.2f, MaxLogs = 5f, WarmSeconds = 18f, MedicRange = 2f, RefreshInterval = 2f, NoticeSeconds = 6f;

    enum Job { None, Leader, Cook, Medic, Lumberjack, Climber, Guide, Stoker, Radio }

    sealed class Fire : PortedObject
    {
        static readonly string[] Sprites =
        {
            new VectorArt().Bar(0f, -0.1f, 0.62f, 0.13f, "#4A3222").Bar(0f, 0.02f, 0.4f, 0.11f, "#5C4030").Dot(0f, -0.02f, 0.16f, "#777").Build(),
            Flame(0.26f), Flame(0.4f), Flame(0.56f),
        };
        static string Flame(float size) => new VectorArt()
            .Bar(0f, -0.14f, 0.66f, 0.14f, "#4A3222").Bar(0f, -0.04f, 0.44f, 0.12f, "#6B4730")
            .Dot(0f, size * 0.42f, size, "#C8401E").Dot(0f, size * 1.0f, size * 0.55f, "#C8401E")
            .Dot(0f, size * 0.32f, size * 0.62f, "#F0A030").Dot(0f, size * 0.22f, size * 0.32f, "#F7DC7A").Build();

        public readonly string Room;
        public float Logs = 2.5f;
        int shown;
        public Fire(Vector2 position)
        {
            Room = ReplayRecorder.RoomAt(position, null) ?? "";
            shown = Level;
            Place(Sprites[shown], position);
        }
        public bool Burning => Logs > 0f;
        int Level => Logs <= 0f ? 0 : Logs <= 1f ? 1 : Logs <= 3f ? 2 : 3;
        public void Burn(float logs)
        {
            if (Logs > 0f) Logs = Mathf.Max(0f, Logs - logs);
            if (shown == Level) return;
            shown = Level;
            ChangeSprite(Sprites[shown]);
        }
        public bool Near(PlayerControl pc) => Vector2.Distance(pc.GetTruePosition(), Position) <= Reach;
    }

    sealed class Crate : PortedObject
    {
        static readonly string Sprite = new VectorArt()
            .Bar(0f, 0f, 0.66f, 0.5f, "#3B2A1C").Bar(0f, 0.13f, 0.58f, 0.15f, "#A9794A").Bar(0f, -0.04f, 0.58f, 0.15f, "#96683C")
            .Dot(-0.14f, 0.33f, 0.2f, "#B9C0C8").Dot(0.1f, 0.32f, 0.2f, "#C85A44").Build();
        public byte PoisonedBy = byte.MaxValue;
        public Crate(Vector2 position) => Place(Sprite, position);
        public bool Near(PlayerControl pc) => Vector2.Distance(pc.GetTruePosition(), Position) <= Reach * 0.7f;
    }

    sealed class Body
    {
        public Job Job;
        public float Heat = 100f, Food = 100f, Gather, TrickLeft, NoticeLeft, RefreshLeft;
        public int Logs;
        public bool Slowed;
        public string Notice = "", Shown = "";
        public Vector3? Arrow;
    }

    static readonly List<Fire> fires = new();
    static readonly List<Crate> crates = new();
    static readonly Dictionary<byte, Body> bodies = new();
    static float timeLeft, untilStorm, stormLeft, tick, introLeft;
    static bool placed, timeUp, radioTold;

    public static bool Active => Options.CurrentGameMode == CustomGameMode.SnowMountain;
    static bool Storm => stormLeft > 0f;

    [Attributes.GameModuleInitializer]
    public static void Init()
    {
        fires.Clear();
        crates.Clear();
        bodies.Clear();
        placed = timeUp = radioTold = false;
        stormLeft = tick = 0f;
        introLeft = 25f;
        if (!Active) return;
        timeLeft = Options.SnowTimeLimit.GetFloat();
        untilStorm = Options.SnowBlizzardEvery.GetFloat();
    }

    static bool IsPlayer(PlayerControl pc) => pc != null && !pc.Is(CustomRoles.GM) && !CustomNetObject.Is(pc);
    static bool IsWolf(PlayerControl pc) => pc.Is(CustomRoleTypes.Impostor);

    public static int AdjustImpostorCount(int count, int players)
        => Active ? Mathf.Clamp(Options.SnowWolves.GetInt(), 1, Mathf.Max(1, (players - 1) / 3)) : count;

    public static void AfterAssign()
    {
        CustomRoleManager.LowerOthers.Add(GetLowerTextOthers);
        GameEndChecker.SetPredicateTo(Rules);
        var players = Main.AllPlayerControls.Where(IsPlayer).ToList();
        var jobs = new List<Job>();
        foreach (var pc in players)
        {
            if (jobs.Count == 0) jobs.AddRange(System.Enum.GetValues<Job>().Where(j => j != Job.None && (j != Job.Radio || Options.SnowBlizzardEvery.GetFloat() > 0f)));
            var job = Options.SnowJobs.GetBool() ? jobs[IRandom.Instance.Next(jobs.Count)] : Job.None;
            jobs.Remove(job);
            bodies[pc.PlayerId] = new Body { Job = job };
            Logger.Info($"{pc.Data?.PlayerName} => {(IsWolf(pc) ? "人狼" : "隊員")}・{job}", "SnowMountain");
        }
    }

    static void PlaceAll()
    {
        placed = true;
        var spots = RandomSpawn.ForCurrentMap()?.Positions.Values.ToList();
        if (spots == null || spots.Count == 0) return;
        var used = new List<Vector2>();
        Vector2 Next()
        {
            var left = spots.Where(p => !used.Contains(p)).ToList();
            if (left.Count == 0) return spots[0];
            var pick = used.Count == 0
                ? left[IRandom.Instance.Next(left.Count)]
                : left.OrderByDescending(p => used.Min(u => Vector2.Distance(u, p)) + IRandom.Instance.Next(0, 40) / 10f).First();
            used.Add(pick);
            return pick;
        }
        for (var i = Options.SnowFires.GetInt(); i > 0 && used.Count < spots.Count; i--) fires.Add(new Fire(Next()));
        for (var i = Options.SnowCrates.GetInt(); i > 0 && used.Count < spots.Count; i--) crates.Add(new Crate(Next()));
        Logger.Info($"焚き火 {string.Join(" ", fires.Select(f => f.Position))}・物資 {string.Join(" ", crates.Select(c => c.Position))}", "SnowMountain");
    }

    public static void OnFixedUpdate()
    {
        if (!Active || !HamoModes.IntroDone || !GameStates.IsInTask || GameEndChecker.EndingStarted) return;
        tick += Time.fixedDeltaTime;
        if (tick < 0.25f) return;
        var seconds = tick;
        tick = 0f;
        if (!placed) PlaceAll();
        introLeft -= seconds;
        if (Options.SnowTimeLimit.GetFloat() > 0f && (timeLeft -= seconds) <= 0f) timeUp = true;
        StormTick(seconds);
        foreach (var fire in fires) fire.Burn(seconds / Options.SnowLogTime.GetFloat());
        foreach (var pc in Main.AllAlivePlayerControls.ToArray())
            if (bodies.TryGetValue(pc.PlayerId, out var body)) BodyTick(pc, body, seconds);
    }

    static void StormTick(float seconds)
    {
        if (Options.SnowBlizzardEvery.GetFloat() <= 0f) return;
        if (Storm)
        {
            if ((stormLeft -= seconds) > 0f) return;
            untilStorm = Options.SnowBlizzardEvery.GetFloat();
            radioTold = false;
            Utils.MarkEveryoneDirtySettings();
            TellAll("SnowMountain.StormEnd");
            return;
        }
        untilStorm -= seconds;
        if (!radioTold && untilStorm <= 15f)
        {
            radioTold = true;
            foreach (var body in bodies.Values.Where(b => b.Job == Job.Radio)) Tell(body, GetString("SnowMountain.StormSoon"));
        }
        if (untilStorm > 0f) return;
        stormLeft = Options.SnowBlizzardLength.GetFloat();
        Utils.MarkEveryoneDirtySettings();
        TellAll("SnowMountain.StormStart");
    }

    static void Tell(Body body, string text)
    {
        body.Notice = text;
        body.NoticeLeft = NoticeSeconds;
    }
    static void TellAll(string key)
    {
        foreach (var body in bodies.Values) Tell(body, GetString(key));
    }

    static void BodyTick(PlayerControl pc, Body body, float seconds)
    {
        var wolf = IsWolf(pc);
        body.TrickLeft = Mathf.Max(0f, body.TrickLeft - seconds);
        body.NoticeLeft -= seconds;
        body.RefreshLeft -= seconds;
        body.Food = Mathf.Max(0f, body.Food - 100f / Options.SnowHungerTime.GetFloat() * seconds);

        if (!pc.inVent && fires.Any(f => f.Burning && f.Near(pc))) body.Heat = Mathf.Min(100f, body.Heat + 100f / WarmSeconds * seconds);
        else
        {
            var loss = 100f / Options.SnowColdTime.GetFloat() * seconds;
            if (Storm) loss *= Options.SnowBlizzardCold.GetFloat();
            if (body.Food <= 0f) loss *= 2f;
            if (wolf) loss *= Options.SnowWolfCold.GetFloat();
            if (body.Job == Job.Climber) loss *= 0.7f;
            if (NearMedic(pc)) loss *= 0.6f;
            body.Heat -= loss;
        }

        if (body.Heat <= 0f)
        {
            body.Heat = 0f;
            var reason = body.Food <= 0f ? CustomDeathReason.Starved : CustomDeathReason.Frozen;
            if (!Kill.Attempt(pc, pc, deathReason: reason, killPower: 10)) return;
            Logger.Info($"{pc.Data?.PlayerName} が {reason} で死ぬ", "SnowMountain");
            return;
        }

        var slow = body.Heat < (body.Slowed ? 35f : 25f);
        if (slow != body.Slowed)
        {
            body.Slowed = slow;
            if (slow) PlayerSpeed.Multiply(pc.PlayerId, SpeedKey, 0.75f);
            else PlayerSpeed.Remove(pc.PlayerId, SpeedKey);
            pc.MarkDirtySettings();
        }

        GatherTick(pc, body, wolf, seconds);
        ArrowTick(pc, body);
        if (body.RefreshLeft > 0f) return;
        var text = Text(pc, body);
        if (text == body.Shown) return;
        body.Shown = text;
        body.RefreshLeft = RefreshInterval;
        Utils.NotifyRoles(SpecifySeer: pc);
    }

    static bool NearMedic(PlayerControl pc)
    {
        foreach (var (id, body) in bodies)
        {
            if (body.Job != Job.Medic || Utils.GetPlayerById(id) is not { } medic || !medic.IsAlive()) continue;
            if (Vector2.Distance(medic.GetTruePosition(), pc.GetTruePosition()) <= MedicRange) return true;
        }
        return false;
    }

    static void GatherTick(PlayerControl pc, Body body, bool wolf, float seconds)
    {
        var crate = pc.inVent ? null : crates.FirstOrDefault(c => c.Near(pc));
        var limit = Options.SnowCarry.GetInt();
        if (crate == null || (body.Logs >= limit && body.Food > 90f))
        {
            body.Gather = 0f;
            return;
        }
        if ((body.Gather += seconds) < Options.SnowGatherTime.GetFloat()) return;
        body.Gather = 0f;
        body.Logs = Mathf.Min(limit, body.Logs + (body.Job == Job.Lumberjack ? 2 : 1));
        body.Food = Mathf.Min(100f, body.Food + (body.Job == Job.Cook ? 70f : 35f));
        if (wolf || crate.PoisonedBy == byte.MaxValue) return;
        Logger.Info($"{pc.Data?.PlayerName} が {crate.PoisonedBy} の毒入りの缶詰を食べる", "SnowMountain");
        crate.PoisonedBy = byte.MaxValue;
        body.Heat = Mathf.Max(8f, body.Heat - 45f);
        Tell(body, GetString("SnowMountain.Poisoned"));
    }

    static void ArrowTick(PlayerControl pc, Body body)
    {
        Vector3? want = null;
        if (body.Job == Job.Guide || body.Heat <= 40f || body.Logs > 0)
        {
            var near = fires.Where(f => f.Burning || body.Logs > 0).OrderBy(f => Vector2.Distance(f.Position, pc.GetTruePosition())).FirstOrDefault();
            if (near != null && !near.Near(pc)) want = near.Position;
        }
        else if (body.Food <= 20f)
        {
            var near = crates.OrderBy(c => Vector2.Distance(c.Position, pc.GetTruePosition())).FirstOrDefault();
            if (near != null && !near.Near(pc)) want = near.Position;
        }
        if (want == body.Arrow) return;
        if (body.Arrow is { } old) GetArrow.Remove(pc.PlayerId, old);
        body.Arrow = want;
        if (want is { } next) GetArrow.Add(pc.PlayerId, next);
    }

    public static void OnPet(PlayerControl pc)
    {
        if (!Active || !GameStates.IsInTask || !pc.IsAlive() || !bodies.TryGetValue(pc.PlayerId, out var body)) return;
        var wolf = IsWolf(pc);
        if (fires.FirstOrDefault(f => f.Near(pc)) is { } fire)
        {
            if (body.Logs > 0)
            {
                if (fire.Logs > MaxLogs - 0.5f) { Tell(body, GetString("SnowMountain.FireFull")); return; }
                body.Logs--;
                fire.Logs = Mathf.Min(MaxLogs, fire.Logs + (body.Job == Job.Stoker ? 1.6f : 1f));
                fire.Burn(0f);
                Tell(body, GetString("SnowMountain.Fed"));
            }
            else if (wolf && fire.Burning && Ready(body))
            {
                fire.Burn(2f);
                Tell(body, GetString("SnowMountain.Doused"));
                Logger.Info($"{pc.Data?.PlayerName} が焚き火を弱める (残り {fire.Logs:0.0})", "SnowMountain");
            }
            return;
        }
        if (!wolf || !Options.SnowPoison.GetBool() || crates.FirstOrDefault(c => c.Near(pc)) is not { } crate || crate.PoisonedBy != byte.MaxValue || !Ready(body)) return;
        crate.PoisonedBy = pc.PlayerId;
        Tell(body, GetString("SnowMountain.PoisonSet"));
    }

    static bool Ready(Body body)
    {
        if (body.TrickLeft > 0f)
        {
            Tell(body, string.Format(GetString("SnowMountain.TrickWait"), Mathf.CeilToInt(body.TrickLeft)));
            return false;
        }
        body.TrickLeft = Options.SnowTrickCooldown.GetFloat();
        return true;
    }

    public static void AfterMeeting()
    {
        if (!Active) return;
        foreach (var body in bodies.Values)
        {
            body.Heat = Mathf.Max(60f, body.Heat);
            body.Food = Mathf.Max(30f, body.Food);
            body.Gather = 0f;
            body.Shown = "";
        }
    }

    public static void ApplyGameOptions(PlayerControl player, IGameOptions opt)
    {
        if (!Active || !Storm || !player.IsAlive() || GameStates.IsMeeting) return;
        var rate = Options.SnowBlizzardVision.GetFloat();
        opt.SetFloat(FloatOptionNames.CrewLightMod, Main.DefaultCrewmateVision * rate);
        opt.SetFloat(FloatOptionNames.ImpostorLightMod, Main.DefaultImpostorVision * Mathf.Min(1f, rate + 0.2f));
    }

    static string Paint(string color, string text) => $"<color={color}>{text}</color>";

    static string Bar(float value, string color)
    {
        var filled = Mathf.Clamp(Mathf.CeilToInt(value / 20f), 0, 5);
        return Paint(color, new string('■', filled)) + Paint(EmptyColor, new string('■', 5 - filled));
    }

    static string Text(PlayerControl pc, Body body)
    {
        var wolf = IsWolf(pc);
        var name = Paint(wolf ? WolfColor : ColdColor, GetString(wolf ? "SnowMountain.Wolf" : "SnowMountain.Crew"));
        if (body.Job != Job.None) name += Paint(NoteColor, "・" + GetString("SnowMountain.Job." + body.Job));
        if (Options.SnowTimeLimit.GetFloat() > 0f)
        {
            var left = timeLeft > 60f
                ? string.Format(GetString("SnowMountain.Minutes"), Mathf.CeilToInt(timeLeft / 60f))
                : string.Format(GetString("SnowMountain.Seconds"), Mathf.Max(0, Mathf.CeilToInt(timeLeft / 10f) * 10));
            name += Paint(timeLeft > 60f ? NoteColor : WolfColor, "  " + left);
        }
        if (Storm) name += Paint(ColdColor, "  " + GetString("SnowMountain.Storm"));

        var state = $"{GetString("SnowMountain.Heat")}{Bar(body.Heat, body.Heat <= 40f ? ColdColor : WarmColor)} {GetString("SnowMountain.Food")}{Bar(body.Food, FoodColor)} {GetString("SnowMountain.Logs")}{body.Logs}";

        string note;
        if (introLeft > 12f) note = GetString(wolf ? "SnowMountain.GuideWolf" : "SnowMountain.GuideCrew");
        else if (introLeft > 0f) note = body.Job == Job.None ? GetString("SnowMountain.GuideCrate") : GetString("SnowMountain.JobInfo." + body.Job);
        else if (body.NoticeLeft > 0f) note = body.Notice;
        else if (body.Heat <= 25f) note = Paint(WolfColor, GetString("SnowMountain.Freezing"));
        else if (body.Logs > 0 && fires.Any(f => f.Near(pc) && f.Logs <= MaxLogs - 0.5f)) note = GetString("SnowMountain.CanFeed");
        else if (body.Food <= 0f) note = Paint(WolfColor, GetString("SnowMountain.Starving"));
        else if (body.Job == Job.Leader) note = string.Join(" ", fires.Select(f => $"{f.Room}{Paint(f.Logs <= 1f ? WolfColor : WarmColor, Mathf.CeilToInt(f.Logs).ToString())}"));
        else note = "";
        return $"<size={(pc.AmOwner ? 100 : 75)}%>{name}\n{state}{(note.Length > 0 ? "\n" + Paint(NoteColor, note) : "")}</size>";
    }

    static string GetLowerTextOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting, bool isForHud)
    {
        seen ??= seer;
        if (!Active || isForMeeting || seer != seen || seer.AmOwner && !isForHud) return "";
        return CurrentText(seer);
    }

    static string CurrentText(PlayerControl seer)
    {
        if (!seer.IsAlive() || !HamoModes.IntroDone || !bodies.TryGetValue(seer.PlayerId, out var body)) return "";
        var text = body.Shown.Length > 0 ? body.Shown : Text(seer, body);
        if (body.Arrow is { } to) text += Paint(WarmColor, GetArrow.GetArrows(seer, to));
        return text;
    }

    static TMPro.TextMeshPro hud;
    public static void UpdateHud()
    {
        var text = Active && GameStates.IsInGame && AmongUsClient.Instance.AmHost && !GameStates.IsMeeting && !ExileController.Instance && PlayerControl.LocalPlayer
            ? CurrentText(PlayerControl.LocalPlayer) : "";
        if (!hud)
        {
            if (text.Length == 0) return;
            var source = HudManager.Instance.roomTracker.text;
            hud = Object.Instantiate(source, HudManager.Instance.transform);
            hud.name = "SnowMountainHud";
            hud.gameObject.SetActive(true);
            hud.alignment = TMPro.TextAlignmentOptions.Bottom;
            hud.enableWordWrapping = false;
            hud.enableAutoSizing = false;
            hud.fontSize = 1.9f;
            hud.color = Color.white;
            hud.rectTransform.pivot = new Vector2(0.5f, 0f);
            hud.rectTransform.sizeDelta = new Vector2(8f, 1f);
            hud.transform.localPosition = new Vector3(0f, -2.12f, source.transform.localPosition.z);
        }
        TextWriteCache.SetText(hud, text);
        hud.enabled = text.Length > 0;
    }

    public static bool TryGetRoleName(CustomRoles role, out string name)
    {
        name = Active ? role switch
        {
            CustomRoles.Impostor => GetString("SnowMountain.Wolf"),
            CustomRoles.Crewmate => GetString("SnowMountain.Crew"),
            _ => null,
        } : null;
        return name != null;
    }

    public static readonly GameEndRuleSet Rules = new(GameEndRules.ByLivingPlayers, GameEndRules.ByTask, GameEndRules.BySabotage, ByTime);

    static bool ByTime(out GameOverReason reason)
    {
        reason = GameOverReason.ImpostorsBySabotage;
        if (!timeUp) return false;
        CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Impostor);
        return true;
    }

    static void SetIntroText(IntroCutscene intro, bool wolf)
    {
        if (!Active) return;
        intro.TeamTitle.text = GetString(wolf ? "SnowMountain.Wolf" : "SnowMountain.Crew");
        intro.ImpostorText.gameObject.SetActive(true);
        intro.ImpostorText.text = GetString(wolf ? "SnowMountain.IntroWolf" : "SnowMountain.IntroCrew");
    }

    [HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.BeginCrewmate))]
    [PatchBundle(PatchBundles.Standard)]
    static class IntroCrew
    {
        [HarmonyPriority(Priority.Last)]
        static void Postfix(IntroCutscene __instance) => SetIntroText(__instance, false);
    }

    [HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.BeginImpostor))]
    [PatchBundle(PatchBundles.Standard)]
    static class IntroImpostor
    {
        [HarmonyPriority(Priority.Last)]
        static void Postfix(IntroCutscene __instance) => SetIntroText(__instance, true);
    }

    [HarmonyPatch(typeof(ExileController), nameof(ExileController.WrapUp))]
    [PatchBundle(PatchBundles.Standard)]
    static class AfterMeetingPatch
    {
        static void Postfix() { if (AmongUsClient.Instance.AmHost) AfterMeeting(); }
    }
}
