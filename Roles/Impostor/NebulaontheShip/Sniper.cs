using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;
using TownOfHostL.Core;

namespace TownOfHostL.Roles.Impostor;
public sealed class Sniper : RoleBase, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Sniper),
            player => new Sniper(player),
            CustomRoles.Sniper,
            () => RoleTypes.Shapeshifter,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpTOH + 900,
            SetupOptionItem,
            "スナイパー"
        );
    public Sniper(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        MaxBulletCount = SniperBulletCount.GetInt();
        PrecisionShooting = SniperPrecisionShooting.GetBool();
        AimAssist = SniperAimAssist.GetBool();
        AimAssistOneshot = SniperAimAssistOnshot.GetBool();

        Holdings.Subscribe(CustomRoleManager.MarkOthers, GetMarkOthers);
    }

    // 同じ役職が複数いる時に、1 人の作成や破棄で他の持ち主の分まで消さないよう、共有の一覧は試合の開始で空にし、破棄では自分の分だけ外す
    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void Init() => Snipers.Clear();
    static OptionItem SniperBulletCount;
    static OptionItem SniperPrecisionShooting;
    static OptionItem SniperAimAssist;
    static OptionItem SniperAimAssistOnshot;
    static OptionItem OptionCooldown, OptionDuration, OptionCanKill, OptionCanShapeshift, OptionFriendlyFire, OptionShowRifle;
    enum OptionName
    {
        SniperBulletCount,
        SniperPrecisionShooting,
        SniperAimAssist,
        SniperAimAssistOneshot,
        SniperCanKill,
        SniperCanShapeshift,
        SniperFriendlyFire,
        SniperShowRifle
    }
    Vector3 SnipeBasePosition;
    Vector3 LastPosition;
    int BulletCount;
    List<byte> ShotNotify = new();
    bool IsAim;
    float AimTime;

    static HashSet<Sniper> Snipers = new();

    int MaxBulletCount;
    bool PrecisionShooting;
    bool AimAssist;
    bool AimAssistOneshot;

    bool MeetingReset;
    public static void SetupOptionItem()
    {
        SniperBulletCount = IntegerOptionItem.Create(RoleInfo, OptionName.SniperBulletCount, new(1, 5, 1), 2, false)
            .SetValueFormat(OptionFormat.Pieces);
        SniperPrecisionShooting = BooleanOptionItem.Create(RoleInfo, OptionName.SniperPrecisionShooting, false, false);
        SniperAimAssist = BooleanOptionItem.Create(RoleInfo, OptionName.SniperAimAssist, false, false);
        SniperAimAssistOnshot = BooleanOptionItem.Create(RoleInfo, OptionName.SniperAimAssistOneshot, false, false, SniperAimAssist);
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0f, 180f, 0.5f), 0f, false)
            .SetZeroNotation(OptionZeroNotation.Off).SetValueFormat(OptionFormat.Seconds);
        OptionDuration = FloatOptionItem.Create(RoleInfo, GeneralOption.Duration, new(0f, 180f, 0.5f), 0f, false)
            .SetZeroNotation(OptionZeroNotation.Off).SetValueFormat(OptionFormat.Seconds);
        OptionCanKill = BooleanOptionItem.Create(RoleInfo, OptionName.SniperCanKill, false, false);
        OptionCanShapeshift = BooleanOptionItem.Create(RoleInfo, OptionName.SniperCanShapeshift, true, false);
        OptionFriendlyFire = BooleanOptionItem.Create(RoleInfo, OptionName.SniperFriendlyFire, true, false);
        OptionShowRifle = BooleanOptionItem.Create(RoleInfo, OptionName.SniperShowRifle, true, false);
    }
    public override void Add()
    {
        SnipeBasePosition = new();
        LastPosition = new();
        BulletCount = MaxBulletCount;
        ShotNotify.Clear();
        IsAim = false;
        AimTime = 0f;
        MeetingReset = false;

        Snipers.Add(this);
    }
    public bool CanUseKillButton()
    {
        return Player.IsAlive() && (BulletCount <= 0 || OptionCanKill.GetBool());
    }
    /// <summary>
    /// 狙撃の場合死因設定
    /// </summary>
    /// <param name="info"></param>
    public override void ApplyGameOptions(AmongUs.GameOptions.IGameOptions opt)
    {
        if (OptionCooldown.GetFloat() > 0f) AURoleOptions.ShapeshifterCooldown = OptionCooldown.GetFloat();
        if (OptionDuration.GetFloat() > 0f) AURoleOptions.ShapeshifterDuration = OptionDuration.GetFloat();
        if (BulletCount <= 0 && !OptionCanShapeshift.GetBool()) AURoleOptions.ShapeshifterCooldown = 255f;
    }
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        //AttemptKillerは自分確定
        //スナイパーがAppearanceKillerだった場合は狙撃じゃない
        //ターゲットが自殺扱いなら狙撃
        if (!Is(info.AppearanceKiller) && info.IsFakeSuicide)
        {
            PlayerState.GetByPlayerId(info.AttemptTarget.PlayerId).DeathReason = CustomDeathReason.Sniped;
        }
    }

    Dictionary<PlayerControl, float> GetSnipeTargets()
    {
        var targets = new Dictionary<PlayerControl, float>();
        //変身開始地点→解除地点のベクトル
        var snipeBasePos = SnipeBasePosition;
        var snipePos = Player.transform.position;
        var dir = (snipePos - snipeBasePos).normalized;

        //至近距離で外す対策に一歩後ろから判定を開始する
        snipePos -= dir;

        foreach (var target in Main.AllAlivePlayerControls)
        {
            //自分には当たらない
            if (target.PlayerId == Player.PlayerId) continue;
            if (!OptionFriendlyFire.GetBool() && Player.IsTeammate(target)) continue;
            var target_pos = target.transform.position - snipePos;
            //自分より後ろの場合はあたらない
            if (target_pos.magnitude < 1) continue;
            var target_dir = target_pos.normalized;
            var target_dot = Vector3.Dot(dir, target_dir);

            if (target_dot < 0.995) continue;

            if (PrecisionShooting)
            {
                //射線との誤差確認
                //単位ベクトルとの外積をとれば大きさ=誤差になる。
                var err = Vector3.Cross(dir, target_pos).magnitude;
                if (err < 0.5)
                {
                    targets.Add(target, err);
                }
            }
            else
            {
                var err = target_pos.magnitude;
                targets.Add(target, err);
            }
        }
        return targets;

    }
    public override void OnShapeshift(PlayerControl target)
    {
        var shapeshifting = Player.PlayerId != target.PlayerId;

        if (BulletCount <= 0) return;

        if (shapeshifting)
        {
            MeetingReset = false;

            SnipeBasePosition = Player.transform.position;

            LastPosition = Player.transform.position;
            IsAim = true;
            AimTime = 0f;

            return;
        }

        IsAim = false;
        AimTime = 0f;
        lastAimMarkVisible = false;

        //ミーティングによる変身解除なら射撃しない
        if (MeetingReset)
        {
            MeetingReset = false;
            return;
        }

        BulletCount--;
        if (BulletCount <= 0 && !OptionCanShapeshift.GetBool()) Player.RpcResetAbilityCooldown(sync: true);

        //命中判定はホストのみ行う
        if (!AmongUsClient.Instance.AmHost) return;

        ShowTracer();

        var targets = GetSnipeTargets();

        if (targets.Count != 0)
        {
            var snipedTarget = targets.OrderBy(c => c.Value).First().Key;
            CustomRoleManager.OnCheckMurder(
                Player, snipedTarget,       // sniperがsnipedTargetを打ち抜く
                snipedTarget, snipedTarget  // 表示上はsnipedTargetの自爆
            );

            Player.RpcProtectedMurderPlayer();

            targets.Remove(snipedTarget);
            var snList = ShotNotify;
            snList.Clear();
            foreach (var otherPc in targets.Keys)
            {
                snList.Add(otherPc.PlayerId);
                Utils.NotifyRoles(SpecifySeer: otherPc);
            }
            _ = new LateTask(
                () =>
                {
                    snList.Clear();
                    if (targets.Count != 0)
                    {
                        foreach (var otherPc in targets.Keys)
                        {
                            Utils.NotifyRoles(SpecifySeer: otherPc);
                        }
                    }
                },
                0.5f, "Sniper shot Notify"
                );
        }
    }
    // ===== 狙っている間、本人の画面にだけ出すライフルと照準線 (CNO)。組み方は Core.VectorArt =====
    // 向きは射線と同じ、変身した所から今いる所へ。まだほとんど動いていない間は向きが決まらないので出さない
    const float RifleMinMove = 0.3f;
    // 絵の切り替えは全 CNO で 0.2 秒に 1 回なので、向きは 3 度ごとにまとめる
    const float RifleGap = 0.1f, TracerTime = 0.45f;
    const int RifleAngleStep = 3;
    readonly TownOfHostL.Core.OwnerMark rifle = new(""), aimLine = new("");
    float nextRifleAt, tracerUntil;
    bool rifleMade;

    void ClearRifle()
    {
        tracerUntil = 0f;
        rifleMade = false;
        rifle.Set(null, null);
        aimLine.Set(null, null);
    }

    void UpdateRifle()
    {
        if (!AmongUsClient.Instance.AmHost || Time.time < tracerUntil || Time.time < nextRifleAt) return;
        nextRifleAt = Time.time + RifleGap;
        Vector2 at = Player.transform.position, move = at - (Vector2)SnipeBasePosition;
        if (!OptionShowRifle.GetBool() || !IsAim || BulletCount <= 0 || !GameStates.IsInTask || !Player.IsAlive() || move.magnitude < RifleMinMove)
        {
            // 狙うたびに出し直すと通信が多いので、1 度出したら会議までしまっておいて使い回す
            if (OptionShowRifle.GetBool() && GameStates.IsInTask && Player.IsAlive() && (IsAim || rifleMade) && (BulletCount > 0 || rifleMade))
            {
                rifleMade = true;
                rifle.Park(Player);
                aimLine.Park(Player);
            }
            else if (rifleMade) ClearRifle();
            return;
        }
        rifleMade = true;
        int angle = RifleAngle(move);
        rifle.SetSprite(RifleArt(angle));
        aimLine.SetSprite(AimArt(angle));
        rifle.Set(Player, at + Vector2.up * 0.1f);
        aimLine.Set(Player, at + Vector2.up * 0.12f);
    }

    static int RifleAngle(Vector2 dir) => Mathf.RoundToInt(Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg / RifleAngleStep) * RifleAngleStep;

    // 撃った弾の筋を少しだけ見せて、ライフルをしまう
    void ShowTracer()
    {
        Vector2 move = Player.transform.position - SnipeBasePosition;
        if (!AmongUsClient.Instance.AmHost || !OptionShowRifle.GetBool() || move.magnitude < RifleMinMove) return;
        aimLine.SetSprite(TracerArt(RifleAngle(move)));
        tracerUntil = Time.time + TracerTime;
    }

    // 左へ向ける時は、銃が上下逆さまにならないよう縦に裏返す
    internal static string RifleArt(int angle)
    {
        switch (TownOfHostL.Modules.ArtStyles.Sniper)
        {
            case TownOfHostL.Modules.ArtStyles.SniperStyle.Star:
                return new TownOfHostL.Core.VectorArt(angle).Star(0.35f, 0.02f, 0.34f, "#000").Star(0.35f, 0.02f, 0.25f, "#FD0")
                    .Star(1f, 0.02f, 0.74f, "#000").Star(1f, 0.02f, 0.62f, "#F34").Star(1f, 0.02f, 0.3f, "#FFF").Build();
            case TownOfHostL.Modules.ArtStyles.SniperStyle.Arrow:
                return new TownOfHostL.Core.VectorArt(angle).RotatedBar(0.55f, 0.02f, 0.2f, "#000").Glyph('>', 1.12f, 0.02f, 0.61f, 0.7f, "#000")
                    .RotatedBar(0.55f, 0.02f, 0.13f, "#F34").Glyph('>', 1.1f, 0.02f, 0.5f, 0.576f, "#F34").Build();
        }
        float up = Mathf.Cos(angle * Mathf.Deg2Rad) < 0f ? -1f : 1f;
        return new TownOfHostL.Core.VectorArt(angle)
            // 銃床・胴・銃身・銃口
            .Dot(-0.45f, -0.07f * up, 0.3f, "#000")
            .RotatedBar(0f, 0f, 0.19f, "#000")
            .RotatedBar(0.65f, 0.02f * up, 0.09f, "#000")
            .RotatedBar(0.98f, 0.02f * up, 0.09f, "#000")
            .RotatedPost(1.2f, 0.02f * up, 0.2f, "#000")
            // 弾倉とスコープ
            .RotatedPost(0.12f, -0.17f * up, 0.24f, "#000")
            .RotatedBar(0.1f, 0.2f * up, 0.12f, "#000")
            .Dot(0.4f, 0.2f * up, 0.2f, "#000")
            .Dot(-0.45f, -0.07f * up, 0.2f, "#853")
            .RotatedBar(0.05f, 0f, 0.1f, "#444")
            .Dot(0.42f, 0.2f * up, 0.11f, "#5CF")
            .Build();
    }

    // 銃口から先へ、遠いほど薄い点線
    internal static string AimArt(int angle)
    {
        var art = new TownOfHostL.Core.VectorArt(angle);
        var look = TownOfHostL.Modules.ArtStyles.Sniper;
        if (look != TownOfHostL.Modules.ArtStyles.SniperStyle.Rifle)
        {
            for (int i = 0; i < 8; i++)
            {
                float x = 1.75f + 0.68f * i;
                var c = i < 2 ? "#F34" : i < 4 ? "#F34C" : i < 6 ? "#F348" : "#F344";
                if (look == TownOfHostL.Modules.ArtStyles.SniperStyle.Star) art.Star(x, 0.02f, 0.26f, c);
                else art.Glyph('>', x, 0.02f, 0.217f, 0.25f, c);
            }
            return art.Build();
        }
        for (int i = 0; i < 9; i++) art.RotatedBar(1.7f + 0.62f * i, 0.02f, 0.05f, i < 1 ? "#F34" : i < 4 ? "#F34C" : i < 7 ? "#F348" : "#F344");
        return art.Build();
    }

    internal static string TracerArt(int angle) => TownOfHostL.Modules.ArtStyles.Sniper == TownOfHostL.Modules.ArtStyles.SniperStyle.Star ? StarTracer(angle) : new TownOfHostL.Core.VectorArt(angle)
        .RotatedRow(1.3f, 7.1f, 0.02f, 0.42f, "#FA37")
        .RotatedRow(1.3f, 7.1f, 0.02f, 0.24f, "#FFD")
        .Dot(1.35f, 0.02f, 0.5f, "#FA3").Dot(1.35f, 0.02f, 0.3f, "#FFF")
        .Build();

    static string StarTracer(int angle)
    {
        var art = new TownOfHostL.Core.VectorArt(angle).RotatedRow(1.3f, 7.1f, 0.02f, 0.42f, "#FA37");
        for (int i = 0; i < 7; i++) art.Star(1.5f + 0.85f * i, 0.02f, 0.55f - 0.04f * i, i % 2 == 0 ? "#FD0" : "#FFF");
        return art.Build();
    }

    public override void OnDestroy()
    {
        ClearRifle();
        Snipers.Remove(this);
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        UpdateRifle();
        if (!Player.IsAlive()) return;

        if (!AimAssist) return;

        if (!IsAim) return;

        if (!GameStates.IsInTask)
        {
            IsAim = false;
            AimTime = 0f;
            lastAimMarkVisible = false;
            return;
        }

        var pos = Player.transform.position;
        if (pos != LastPosition)
        {
            AimTime = 0f;
            LastPosition = pos;
        }
        else
        {
            AimTime += Time.fixedDeltaTime;
        }
        // 印 (◎) の出る・消えるが変わった時だけ名前を組み直す (止まっている間ずっと組み直すと重い)。
        // 狙える人の判定は全員を見るので 0.1 秒ごとにする
        if (Time.time < nextAimCheckAt) return;
        nextAimCheckAt = Time.time + AimCheckInterval;
        var visible = IsAimMarkVisible();
        if (visible != lastAimMarkVisible)
        {
            lastAimMarkVisible = visible;
            Utils.NotifyRoles(SpecifySeer: Player);
        }
    }
    bool lastAimMarkVisible;
    const float AimCheckInterval = 0.1f;
    float nextAimCheckAt;
    /// <summary>エイムアシストの印を出すか。止まって 0.5 秒を過ぎ (1 回だけの設定なら 1 秒まで)、狙える人がいる間</summary>
    bool IsAimMarkVisible()
        => AimAssist && 0.5f < AimTime && (!AimAssistOneshot || AimTime < 1.0f) && GetSnipeTargets().Count > 0;
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        MeetingReset = true;
        ClearRifle();
    }
    public override int? UsesRemaining => BulletCount;
    public override string GetProgressText(bool comms = false)
    {
        return Utils.ColorString(Color.yellow, $"[{BulletCount}]");
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!Is(seer) || !Is(seen)) return "";

        if (AimAssist)
        {
            if (lastAimMarkVisible)
                return "<color=#FF3550>━<size=170%>◉</size>━</color>";
        }
        return "";
    }
    public static string GetMarkOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        //各スナイパーから
        foreach (var sniper in Snipers)
        {
            var snList = sniper.ShotNotify;
            if (snList.Count > 0 && snList.Contains(seer.PlayerId))
            {
                return "<size=170%><color=#FF4A3A>⚠</color></size>";
            }
        }
        return "";
    }
    public override string GetAbilityButtonText()
    {
        return GetString(BulletCount <= 0 ? "DefaultShapeshiftText" : "SniperSnipeButtonText");
    }
}