using System.Collections.Generic;
using AmongUs.GameOptions;
using TownOfHostL.Core;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Class;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Impostor;

/// <summary>煙の玉を置いておき、好きな時にまとめて煙を上げる</summary>
public sealed class SmokeMaker : PortedRole, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(SmokeMaker),
            player => new SmokeMaker(player),
            CustomRoles.SmokeMaker,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 993800,
            SetupOptionItem,
            "sm"
        );
    public SmokeMaker(PlayerControl player) : base(RoleInfo, player) => SetPetAction(OnPet);

    static OptionItem OptionPlaceCooldown;
    static OptionItem OptionSmokeCooldown;
    static OptionItem OptionSmokeDuration;
    static OptionItem OptionSmokeSize;
    static OptionItem OptionMaxCount;
    static OptionItem OptionSwapControls;

    enum OptionName
    {
        SmokeMakerPlaceCooldown, SmokeMakerSmokeCooldown, SmokeMakerSmokeDuration, SmokeMakerSmokeSize, SmokeMakerMaxDummies, SmokeMakerSwapControls,
    }

    static void SetupOptionItem()
    {
        OptionPlaceCooldown = FloatOptionItem.Create(RoleInfo, OptionName.SmokeMakerPlaceCooldown, new(1f, 60f, 1f), 5f, false).SetValueFormat(OptionFormat.Seconds);
        OptionSmokeCooldown = FloatOptionItem.Create(RoleInfo, OptionName.SmokeMakerSmokeCooldown, new(1f, 60f, 1f), 15f, false).SetValueFormat(OptionFormat.Seconds);
        OptionSmokeDuration = FloatOptionItem.Create(RoleInfo, OptionName.SmokeMakerSmokeDuration, new(1f, 60f, 1f), 10f, false).SetValueFormat(OptionFormat.Seconds);
        OptionSmokeSize = IntegerOptionItem.Create(RoleInfo, OptionName.SmokeMakerSmokeSize, new(100, 650, 50), 150, false).SetValueFormat(OptionFormat.Percent);
        // 絵は全員へ送るので、一度に上げる煙は 5 個まで (多いと、ホスト以外の人が落ちる)
        OptionMaxCount = IntegerOptionItem.Create(RoleInfo, OptionName.SmokeMakerMaxDummies, new(1, 5, 1), 3, false).SetValueFormat(OptionFormat.Pieces);
        OptionSwapControls = BooleanOptionItem.Create(RoleInfo, OptionName.SmokeMakerSwapControls, false, false);
    }

    /// <summary>置いた煙の玉。置いた人にだけ見え、上げると全員に見える煙になる</summary>
    sealed class Smoke : PortedObject
    {
        public float? Left { get; private set; }
        public Smoke(Vector2 position, byte ownerId) => Place(Ball, position, CustomNetObject.ColorBlack, pc => pc.PlayerId != ownerId);
        Smoke(Vector2 position, float seconds, float width)
        {
            Place(Cloud(width), position);
            Left = seconds;
        }
        public Smoke Raise(float seconds, float width)
        {
            var at = Position;
            Despawn();
            return new Smoke(at, seconds, width);
        }
        public bool Tick(float seconds) => Left is { } left && (Left = left - seconds) <= 0f;
    }

    static readonly string Ball = new VectorArt().Dot(0f, 0f, 0.42f, "#333").Dot(0f, 0f, 0.34f, "#777").Bar(0.12f, 0.22f, 0.07f, 0.12f, "#333").Build();
    // もくもくの煙。濃さの違う丸を重ねる
    static string Cloud(float width)
    {
        float r = width;
        return new VectorArt()
            .Dot(-0.28f * r, -0.08f * r, 0.56f * r, "#777D")
            .Dot(0.28f * r, -0.1f * r, 0.54f * r, "#777D")
            .Dot(0f, 0.16f * r, 0.62f * r, "#888D")
            .Dot(-0.17f * r, 0.05f * r, 0.5f * r, "#999D")
            .Dot(0.18f * r, 0.06f * r, 0.48f * r, "#999D")
            .Dot(0f, -0.14f * r, 0.5f * r, "#AAAD")
            .Build();
    }

    readonly List<Smoke> balls = new();
    readonly List<Smoke> clouds = new();
    float petCooldown;
    int shownCooldown = -1;

    static bool Swapped => OptionSwapControls.GetBool();
    static float PetCooldown => (Swapped ? OptionSmokeCooldown : OptionPlaceCooldown).GetFloat();
    bool IUsePhantomButton.IsresetAfterKill => false;
    public override void ApplyGameOptions(IGameOptions opt)
        => AURoleOptions.PhantomCooldown = (Swapped ? OptionPlaceCooldown : OptionSmokeCooldown).GetFloat();
    public override void Add() => petCooldown = PetCooldown;

    void OnPet()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || petCooldown > 0f || !(Swapped ? Raise() : PlaceBall())) return;
        petCooldown = PetCooldown;
        Utils.NotifyRoles(SpecifySeer: Player);
    }
    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        ResetCooldown = false;
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || !(Swapped ? PlaceBall() : Raise())) return;
        ResetCooldown = true;
        Utils.NotifyRoles(SpecifySeer: Player);
    }
    // 上がっている煙も数に入れる (次々に足して、絵が増えすぎないように)
    bool PlaceBall()
    {
        if (balls.Count + clouds.Count >= OptionMaxCount.GetInt()) return false;
        balls.Add(new Smoke(Player.GetTruePosition(), Player.PlayerId));
        return true;
    }
    bool Raise()
    {
        if (balls.Count == 0) return false;
        float seconds = OptionSmokeDuration.GetFloat(), width = OptionSmokeSize.GetInt() / 50f;
        foreach (var ball in balls) clouds.Add(ball.Raise(seconds, width));
        balls.Clear();
        return true;
    }
    void Clear()
    {
        foreach (var smoke in balls) smoke.Despawn();
        foreach (var smoke in clouds) smoke.Despawn();
        balls.Clear();
        clouds.Clear();
    }

    protected override void OnTick(float seconds)
    {
        if (!GameStates.IsInTask || GameStates.Intro) return;
        for (int i = clouds.Count - 1; i >= 0; i--)
        {
            if (!clouds[i].Tick(seconds)) continue;
            clouds[i].Despawn();
            clouds.RemoveAt(i);
            Utils.NotifyRoles(SpecifySeer: Player);
        }
        if (petCooldown <= 0f || !Player.IsAlive()) return;
        petCooldown = Mathf.Max(0f, petCooldown - seconds);
        int now = Mathf.CeilToInt(petCooldown);
        if (now == shownCooldown) return;
        shownCooldown = now;
        Utils.NotifyRoles(SpecifySeer: Player);
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target) => Clear();
    public override void OnStartMeeting() => Clear();
    public override void OnDestroy() => Clear();
    public override void AfterMeetingTasks() => petCooldown = PetCooldown;

    public override string GetProgressText(bool comms = false)
        => !Player.IsAlive() ? "" : petCooldown > 0f ? $"<color=#888888>({Mathf.CeilToInt(petCooldown)}s)</color>"
            : $"<color=#aaaaaa>({balls.Count}/{OptionMaxCount.GetInt()})</color>";
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen) || !Player.IsAlive()) return "";
        var text = Utils.ColorString(RoleInfo.RoleColor, GetString(Swapped ? "SmokeMakerLowerSwapped" : "SmokeMakerLower"));
        return isForHud ? text : $"<size=60%>{text}</size>";
    }
    public override string GetAbilityButtonText() => GetString(Swapped ? "SmokeMakerPlace" : "SmokeMakerRaise");
}
