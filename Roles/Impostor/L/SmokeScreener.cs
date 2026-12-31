using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Core;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Class;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

public sealed class SmokeScreener : PortedRole, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(SmokeScreener),
            player => new SmokeScreener(player),
            CustomRoles.SmokeScreener,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpL + 1400,
            SetupOptionItem,
            "smsc"
        );

    public SmokeScreener(PlayerControl player) : base(RoleInfo, player) => SetPetAction(OnPet);

    static OptionItem OptionKillCooldown, OptionPlaceCooldown, OptionStartCooldown, OptionMaxCanisters, OptionTotalCanisters,
        OptionStartMode, OptionCanisterVisibility, OptionKeepCanisters, OptionSwapControls,
        OptionSpreadDelay, OptionDuration, OptionRadius, OptionColor, OptionVision, OptionRecoverTime,
        OptionBlindSelf, OptionBlindImpostors, OptionBlindMadmates,
        OptionToxic, OptionToxicChance, OptionToxicTime, OptionToxicKeepTime, OptionToxicColor, OptionToxicWarning, OptionToxicMaxKills,
        OptionToxicPierce, OptionToxicSelf, OptionToxicImpostors, OptionToxicMadmates;

    enum OptionName
    {
        SmokeScreenerPlaceCooldown, SmokeScreenerStartCooldown, SmokeScreenerMaxCanisters, SmokeScreenerTotalCanisters,
        SmokeScreenerStartMode, SmokeScreenerCanisterVisibility, SmokeScreenerKeepCanisters, SmokeScreenerSwapControls,
        SmokeScreenerSpreadDelay, SmokeScreenerDuration, SmokeScreenerRadius, SmokeScreenerColor, SmokeScreenerVision, SmokeScreenerRecoverTime,
        SmokeScreenerBlindSelf, SmokeScreenerBlindImpostors, SmokeScreenerBlindMadmates,
        SmokeScreenerToxic, SmokeScreenerToxicChance, SmokeScreenerToxicTime, SmokeScreenerToxicKeepTime, SmokeScreenerToxicColor,
        SmokeScreenerToxicWarning, SmokeScreenerToxicMaxKills, SmokeScreenerToxicPierce,
        SmokeScreenerToxicSelf, SmokeScreenerToxicImpostors, SmokeScreenerToxicMadmates,
    }

    static readonly string[] StartModes = { "SmokeScreenerStartAll", "SmokeScreenerStartOldest", "SmokeScreenerStartNearest" };
    static readonly string[] CanisterVisibilities = { "SmokeScreenerSeenBySelf", "SmokeScreenerSeenByImpostors", "SmokeScreenerSeenByAll" };
    static readonly string[] ColorNames =
    {
        "SmokeScreenerGray", "SmokeScreenerWhite", "SmokeScreenerBlack", "SmokeScreenerGreen", "SmokeScreenerPurple", "SmokeScreenerRed", "SmokeScreenerYellow",
    };
    static readonly (string dark, string middle, string light)[] Palettes =
    {
        ("#777D", "#999D", "#AAAD"), ("#BBBD", "#DDDD", "#EEED"), ("#111D", "#222D", "#333D"),
        ("#373D", "#4A4D", "#6B5D"), ("#527D", "#73AD", "#95BD"), ("#722D", "#933D", "#B55D"), ("#871D", "#A92D", "#CB4D"),
    };

    static void SetupOptionItem()
    {
        FloatValueRule cooldown = new(0f, 180f, 0.5f);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, cooldown, 30f, false).SetValueFormat(OptionFormat.Seconds);
        OptionPlaceCooldown = FloatOptionItem.Create(RoleInfo, OptionName.SmokeScreenerPlaceCooldown, cooldown, 10f, false).SetValueFormat(OptionFormat.Seconds);
        OptionStartCooldown = FloatOptionItem.Create(RoleInfo, OptionName.SmokeScreenerStartCooldown, cooldown, 20f, false).SetValueFormat(OptionFormat.Seconds);
        OptionMaxCanisters = IntegerOptionItem.Create(RoleInfo, OptionName.SmokeScreenerMaxCanisters, new(1, 5, 1), 2, false).SetValueFormat(OptionFormat.Pieces);
        OptionTotalCanisters = IntegerOptionItem.Create(RoleInfo, OptionName.SmokeScreenerTotalCanisters, new(0, 30, 1), 0, false).SetValueFormat(OptionFormat.Pieces);
        OptionStartMode = StringOptionItem.Create(RoleInfo, OptionName.SmokeScreenerStartMode, StartModes, 0, false);
        OptionCanisterVisibility = StringOptionItem.Create(RoleInfo, OptionName.SmokeScreenerCanisterVisibility, CanisterVisibilities, 1, false);
        OptionKeepCanisters = BooleanOptionItem.Create(RoleInfo, OptionName.SmokeScreenerKeepCanisters, false, false);
        OptionSwapControls = BooleanOptionItem.Create(RoleInfo, OptionName.SmokeScreenerSwapControls, false, false);
        OptionSpreadDelay = FloatOptionItem.Create(RoleInfo, OptionName.SmokeScreenerSpreadDelay, new(0f, 10f, 0.5f), 0f, false).SetValueFormat(OptionFormat.Seconds);
        OptionDuration = FloatOptionItem.Create(RoleInfo, OptionName.SmokeScreenerDuration, new(1f, 60f, 1f), 15f, false).SetValueFormat(OptionFormat.Seconds);
        OptionRadius = FloatOptionItem.Create(RoleInfo, OptionName.SmokeScreenerRadius, new(0.5f, 5f, 0.25f), 2f, false).SetValueFormat(OptionFormat.Multiplier);
        OptionColor = StringOptionItem.Create(RoleInfo, OptionName.SmokeScreenerColor, ColorNames, 0, false);
        OptionVision = FloatOptionItem.Create(RoleInfo, OptionName.SmokeScreenerVision, new(0f, 1f, 0.05f), 0.25f, false).SetValueFormat(OptionFormat.Multiplier);
        OptionRecoverTime = FloatOptionItem.Create(RoleInfo, OptionName.SmokeScreenerRecoverTime, new(0f, 10f, 0.5f), 0.5f, false).SetValueFormat(OptionFormat.Seconds);
        OptionBlindSelf = BooleanOptionItem.Create(RoleInfo, OptionName.SmokeScreenerBlindSelf, false, false);
        OptionBlindImpostors = BooleanOptionItem.Create(RoleInfo, OptionName.SmokeScreenerBlindImpostors, false, false);
        OptionBlindMadmates = BooleanOptionItem.Create(RoleInfo, OptionName.SmokeScreenerBlindMadmates, true, false);
        OptionToxic = BooleanOptionItem.Create(RoleInfo, OptionName.SmokeScreenerToxic, true, false);
        OptionToxicChance = IntegerOptionItem.Create(RoleInfo, OptionName.SmokeScreenerToxicChance, new(0, 100, 5), 15, false, OptionToxic).SetValueFormat(OptionFormat.Percent);
        OptionToxicTime = FloatOptionItem.Create(RoleInfo, OptionName.SmokeScreenerToxicTime, new(1f, 60f, 0.5f), 5f, false, OptionToxic).SetValueFormat(OptionFormat.Seconds);
        OptionToxicKeepTime = BooleanOptionItem.Create(RoleInfo, OptionName.SmokeScreenerToxicKeepTime, false, false, OptionToxic);
        OptionToxicColor = StringOptionItem.Create(RoleInfo, OptionName.SmokeScreenerToxicColor, ColorNames, 3, false, OptionToxic);
        OptionToxicWarning = BooleanOptionItem.Create(RoleInfo, OptionName.SmokeScreenerToxicWarning, true, false, OptionToxic);
        OptionToxicMaxKills = IntegerOptionItem.Create(RoleInfo, OptionName.SmokeScreenerToxicMaxKills, new(0, 15, 1), 0, false, OptionToxic).SetValueFormat(OptionFormat.Players);
        OptionToxicPierce = BooleanOptionItem.Create(RoleInfo, OptionName.SmokeScreenerToxicPierce, false, false, OptionToxic);
        OptionToxicSelf = BooleanOptionItem.Create(RoleInfo, OptionName.SmokeScreenerToxicSelf, false, false, OptionToxic);
        OptionToxicImpostors = BooleanOptionItem.Create(RoleInfo, OptionName.SmokeScreenerToxicImpostors, false, false, OptionToxic);
        OptionToxicMadmates = BooleanOptionItem.Create(RoleInfo, OptionName.SmokeScreenerToxicMadmates, true, false, OptionToxic);
    }

    static readonly string CanisterSprite = new VectorArt()
        .Dot(0f, 0f, 0.42f, "#2B2B2B").Dot(0f, 0f, 0.34f, "#5F6B5F").Bar(0f, 0f, 0.3f, 0.09f, "#C9C9C9").Bar(0.12f, 0.22f, 0.07f, 0.12f, "#2B2B2B").Build();

    static string CloudSprite(float radius, bool toxic)
    {
        int color = (toxic ? OptionToxicColor : OptionColor).GetValue();
        if (toxic && color == OptionColor.GetValue()) color = color == 3 ? 4 : 3;
        var (dark, middle, light) = Palettes[color];
        float r = radius / 0.56f;
        return new VectorArt()
            .Dot(-0.28f * r, -0.08f * r, 0.56f * r, dark)
            .Dot(0.28f * r, -0.1f * r, 0.54f * r, dark)
            .Dot(0f, 0.2f * r, 0.62f * r, dark)
            .Dot(0f, -0.26f * r, 0.56f * r, dark)
            .Dot(-0.17f * r, 0.07f * r, 0.5f * r, middle)
            .Dot(0.18f * r, 0.06f * r, 0.48f * r, middle)
            .Dot(0f, -0.14f * r, 0.5f * r, light)
            .Build();
    }

    sealed class Canister : PortedObject
    {
        public float? Fuse;
        public Canister(Vector2 position, PlayerControl owner)
        {
            byte ownerId = owner.PlayerId;
            int seenBy = OptionCanisterVisibility.GetValue();
            Place(CanisterSprite, position, CustomNetObject.ColorBlack,
                seenBy == 2 ? null : pc => pc.PlayerId != ownerId && !(seenBy == 1 && pc.Is(CustomRoleTypes.Impostor)));
        }
    }

    sealed class Cloud : PortedObject
    {
        public readonly bool Toxic;
        public float Left;
        public int Kills;
        public readonly Dictionary<byte, float> Breathed = new();
        public Cloud(Vector2 position, bool toxic)
        {
            Toxic = toxic;
            Left = OptionDuration.GetFloat();
            Place(CloudSprite(OptionRadius.GetFloat(), toxic), position);
        }
        public bool Contains(PlayerControl pc)
            => pc.IsAlive() && !pc.inVent && Vector2.Distance(pc.GetTruePosition(), Position) <= OptionRadius.GetFloat();
    }

    static readonly HashSet<(byte owner, byte target)> Blinded = new();
    static readonly Dictionary<byte, int> DeathCountdown = new();

    [GameModuleInitializer]
    public static void InitGame()
    {
        Blinded.Clear();
        DeathCountdown.Clear();
    }

    public static void ApplyVisionByOther(byte id, IGameOptions opt)
    {
        if (Blinded.Count == 0 || !Blinded.Any(b => b.target == id)) return;
        opt.SetFloat(FloatOptionNames.CrewLightMod, OptionVision.GetFloat());
        opt.SetFloat(FloatOptionNames.ImpostorLightMod, OptionVision.GetFloat());
    }

    readonly List<Canister> canisters = new();
    readonly List<Cloud> clouds = new();
    readonly Dictionary<byte, float> blindLeft = new();
    float petCooldown;
    int placed;
    int shownCooldown = -1;

    static bool Swapped => OptionSwapControls.GetBool();
    static float PetCooldown => (Swapped ? OptionStartCooldown : OptionPlaceCooldown).GetFloat();
    int Remaining => OptionTotalCanisters.GetInt() is var total && total == 0 ? int.MaxValue : Mathf.Max(0, total - placed);

    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();
    bool IUsePhantomButton.IsresetAfterKill => false;
    public override void ApplyGameOptions(IGameOptions opt)
        => AURoleOptions.PhantomCooldown = (Swapped ? OptionPlaceCooldown : OptionStartCooldown).GetFloat();
    public override void Add()
    {
        petCooldown = PetCooldown;
        Holdings.Subscribe(CustomRoleManager.LowerOthers, GetVictimText);
    }

    void OnPet()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || petCooldown > 0f || !(Swapped ? StartSmoke() : PlaceCanister())) return;
        petCooldown = PetCooldown;
        Utils.NotifyRoles(SpecifySeer: Player);
    }
    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        ResetCooldown = false;
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || !(Swapped ? PlaceCanister() : StartSmoke())) return;
        ResetCooldown = true;
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    bool PlaceCanister()
    {
        if (Remaining == 0 || canisters.Count + clouds.Count >= OptionMaxCanisters.GetInt()) return false;
        canisters.Add(new Canister(Player.GetTruePosition(), Player));
        placed++;
        return true;
    }

    bool StartSmoke()
    {
        var ready = canisters.Where(c => c.Fuse == null).ToList();
        if (ready.Count == 0) return false;
        var chosen = OptionStartMode.GetValue() switch
        {
            1 => ready.Take(1),
            2 => ready.OrderBy(c => Vector2.Distance(c.Position, Player.GetTruePosition())).Take(1),
            _ => ready,
        };
        foreach (var canister in chosen.ToList()) canister.Fuse = OptionSpreadDelay.GetFloat();
        Spread(0f);
        return true;
    }

    void Spread(float seconds)
    {
        for (int i = canisters.Count - 1; i >= 0; i--)
        {
            var canister = canisters[i];
            if (canister.Fuse is not { } fuse) continue;
            canister.Fuse = fuse - seconds;
            if (canister.Fuse > 0f) continue;
            canisters.RemoveAt(i);
            canister.Despawn();
            bool toxic = OptionToxic.GetBool() && IRandom.Instance.Next(0, 100) < OptionToxicChance.GetInt();
            clouds.Add(new Cloud(canister.Position, toxic));
            Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()}: 煙を出す (毒: {toxic})", nameof(SmokeScreener));
            Utils.NotifyRoles(SpecifySeer: Player);
        }
    }

    bool Affects(PlayerControl pc, OptionItem self, OptionItem impostors, OptionItem madmates)
    {
        if (Is(pc)) return self.GetBool();
        if (pc.Is(CustomRoleTypes.Impostor)) return impostors.GetBool();
        return !pc.Is(CustomRoleTypes.Madmate) || madmates.GetBool();
    }

    protected override void OnTick(float seconds)
    {
        if (!GameStates.IsInTask || GameStates.Intro) return;
        Spread(seconds);
        for (int i = clouds.Count - 1; i >= 0; i--)
        {
            if ((clouds[i].Left -= seconds) > 0f) continue;
            clouds[i].Despawn();
            clouds.RemoveAt(i);
            Utils.NotifyRoles(SpecifySeer: Player);
        }
        UpdateBlind(seconds);
        UpdateToxic(seconds);
        if (petCooldown <= 0f || !Player.IsAlive()) return;
        petCooldown = Mathf.Max(0f, petCooldown - seconds);
        int now = Mathf.CeilToInt(petCooldown);
        if (now == shownCooldown) return;
        shownCooldown = now;
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    void UpdateBlind(float seconds)
    {
        if (clouds.Count > 0)
            foreach (var pc in Main.AllAlivePlayerControls)
            {
                if (!clouds.Any(c => c.Contains(pc)) || !Affects(pc, OptionBlindSelf, OptionBlindImpostors, OptionBlindMadmates)) continue;
                bool entered = !blindLeft.ContainsKey(pc.PlayerId);
                blindLeft[pc.PlayerId] = OptionRecoverTime.GetFloat() + seconds;
                if (!entered) continue;
                Blinded.Add((Player.PlayerId, pc.PlayerId));
                pc.MarkDirtySettings();
            }
        foreach (var id in blindLeft.Keys.ToArray())
        {
            if ((blindLeft[id] -= seconds) >= 0f && Utils.GetPlayerById(id).IsAlive()) continue;
            EndBlind(id);
        }
    }

    void EndBlind(byte id)
    {
        blindLeft.Remove(id);
        Blinded.Remove((Player.PlayerId, id));
        if (Utils.GetPlayerById(id) is { } pc) pc.MarkDirtySettings();
    }

    void UpdateToxic(float seconds)
    {
        var countdown = new Dictionary<byte, int>();
        float limit = OptionToxicTime.GetFloat();
        int maxKills = OptionToxicMaxKills.GetInt();
        foreach (var cloud in clouds.ToArray())
        {
            if (!cloud.Toxic || (maxKills > 0 && cloud.Kills >= maxKills)) continue;
            foreach (var pc in Main.AllAlivePlayerControls.ToArray())
            {
                byte id = pc.PlayerId;
                if (!Affects(pc, OptionToxicSelf, OptionToxicImpostors, OptionToxicMadmates)) continue;
                if (!cloud.Contains(pc))
                {
                    if (!OptionToxicKeepTime.GetBool()) cloud.Breathed.Remove(id);
                    continue;
                }
                float breathed = cloud.Breathed.GetValueOrDefault(id) + seconds;
                if (breathed < limit)
                {
                    cloud.Breathed[id] = breathed;
                    int left = Mathf.CeilToInt(limit - breathed);
                    countdown[id] = countdown.TryGetValue(id, out int other) ? Mathf.Min(other, left) : left;
                    continue;
                }
                cloud.Breathed.Remove(id);
                if (!Kill.Attempt(pc, pc, realKiller: Player, deathReason: CustomDeathReason.Smoke, killPower: OptionToxicPierce.GetBool() ? 10 : 1)) continue;
                Logger.Info($"{pc.GetNameWithRole().RemoveHtmlTags()} が煙で死ぬ", nameof(SmokeScreener));
                cloud.Kills++;
                if (maxKills > 0 && cloud.Kills >= maxKills) break;
            }
        }
        ShowCountdown(countdown);
    }

    readonly HashSet<byte> warned = new();
    void ShowCountdown(Dictionary<byte, int> countdown)
    {
        if (!OptionToxicWarning.GetBool()) return;
        foreach (var id in warned.Where(id => !countdown.ContainsKey(id)).ToArray())
        {
            warned.Remove(id);
            DeathCountdown.Remove(id);
            if (Utils.GetPlayerById(id) is { } pc) Utils.NotifyRoles(SpecifySeer: pc);
        }
        foreach (var (id, left) in countdown)
        {
            warned.Add(id);
            if (DeathCountdown.TryGetValue(id, out int shown) && shown == left) continue;
            DeathCountdown[id] = left;
            Utils.NotifyRoles(SpecifySeer: Utils.GetPlayerById(id));
        }
    }

    void Clear(bool keepCanisters)
    {
        foreach (var cloud in clouds) cloud.Despawn();
        clouds.Clear();
        if (keepCanisters) foreach (var canister in canisters) canister.Fuse = null;
        else
        {
            foreach (var canister in canisters) canister.Despawn();
            canisters.Clear();
        }
        foreach (var id in blindLeft.Keys.ToArray()) EndBlind(id);
        foreach (var id in warned) DeathCountdown.Remove(id);
        warned.Clear();
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target) => Clear(KeepsCanisters);
    public override void OnStartMeeting() => Clear(KeepsCanisters);
    public override void OnDestroy() => Clear(false);
    public override void AfterMeetingTasks()
    {
        petCooldown = PetCooldown;
        if (!KeepsCanisters) Clear(false);
    }
    bool KeepsCanisters => OptionKeepCanisters.GetBool() && Player.IsAlive();

    static string GetVictimText(PlayerControl seer, PlayerControl seen, bool isForMeeting, bool isForHud)
    {
        seen ??= seer;
        if (isForMeeting || seer != seen || !seer.IsAlive() || !DeathCountdown.TryGetValue(seer.PlayerId, out int left)) return "";
        return Utils.ColorString(Color.red, string.Format(GetString("SmokeScreenerVictim"), left));
    }

    public override string GetProgressText(bool comms = false)
    {
        if (!Player.IsAlive()) return "";
        if (petCooldown > 0f) return $"<color=#888888>({Mathf.CeilToInt(petCooldown)}s)</color>";
        string left = OptionTotalCanisters.GetInt() == 0 ? "" : $" {string.Format(GetString("SmokeScreenerLeft"), Remaining)}";
        return $"<color=#aaaaaa>({canisters.Count}/{OptionMaxCanisters.GetInt()}{left})</color>";
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen) || !Player.IsAlive()) return "";
        string key = clouds.Any(c => c.Toxic) ? "SmokeScreenerToxicNow" : Swapped ? "SmokeScreenerLowerSwapped" : "SmokeScreenerLower";
        var text = Utils.ColorString(RoleInfo.RoleColor, GetString(key));
        return isForHud ? text : $"<size=60%>{text}</size>";
    }
    public override string GetAbilityButtonText() => GetString(Swapped ? "SmokeScreenerPlace" : "SmokeScreenerStart");
}
