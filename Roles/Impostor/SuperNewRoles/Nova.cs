using System.Collections.Generic;
using System.Linq;
using System.Text;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

// 役職の元: SuperNewRoles の波動砲 (TownOfHost-hamo 経由)
// ノヴァ: 一直線上にビームを放つインポスター(星砲)。波動砲を参考にした作り。
// ファントムのボタンでチャージを始める(チャージ中とビーム中はその場から動けない)。
// チャージ中に歩こうとすると、照準(★)がその方向へ少しずつ回る。チャージが終わった後、もう一度ボタンを押すと向きが決まり、
// 少し待ってからビームが出る。
// ビームは、なめらかな帯の絵をダミーに貼って並べるので、どの角度でもなめらかに見え、MOD を入れていない人にも見える。
// ダミーを動かす通信(テレポート)は多すぎるとサーバーにキックされるので、照準はゆっくり・向きが変わった時だけ動かす。
public sealed class Nova : RoleBase, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Nova),
            player => new Nova(player),
            CustomRoles.Nova,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 992900,
            SetupOptionItem,
            "nv"
        );

    public Nova(PlayerControl player) : base(RoleInfo, player)
    {
        mode = (FireMode)OptionFireMode.GetValue();
        killCooldown = OptionKillCooldown.GetFloat();
        fireCooldown = OptionFireCooldown.GetFloat();
        beamSize = OptionBeamSize.GetFloat();
        beamLength = OptionBeamLength.GetFloat();
        pierceWalls = OptionPierceWalls.GetBool();
        chargeTime = OptionChargeTime.GetFloat();
        fireDelay = OptionFireDelay.GetFloat();
        showCannon = OptionShowCannon.GetBool();
        chargeSeenByAll = OptionChargeSeenByAll.GetBool();
        nearMissOn = OptionNearMiss.GetBool();
        Holdings.Subscribe(CustomRoleManager.LowerOthers, GetLowerOthers);
    }

    public enum FireMode { Free, LeftRight, FourWay }
    private static readonly string[] FireModeKeys = { "NovaFireModeFree", "NovaFireModeLeftRight", "NovaFireModeFourWay" };

    private static OptionItem OptionFireMode;
    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionFireCooldown;
    private static OptionItem OptionBeamSize;
    private static OptionItem OptionChargeTime;
    private static OptionItem OptionFireDelay;
    private static OptionItem OptionBeamLength;
    private static OptionItem OptionPierceWalls;
    private static OptionItem OptionShowCannon;
    private static OptionItem OptionChargeSeenByAll;
    private static OptionItem OptionNearMiss;
    enum OptionName { NovaFireMode, NovaFireCooldown, NovaBeamSize, NovaChargeTime, NovaFireDelay, NovaBeamLength, NovaPierceWalls, NovaShowCannon, NovaChargeSeenByAll, NovaNearMiss }
    private static bool showCannon;
    private static bool chargeSeenByAll;
    private static bool nearMissOn;

    private static FireMode mode;
    private static float killCooldown;
    private static float fireCooldown;
    private static float beamSize;
    private static float chargeTime;
    private static float fireDelay;
    private static float beamLength = 20f;

    private const float BeamTime = 1.5f;
    // ビームの長さは設定で決める(以前は10で、机や箱などの物にも当たって止まっていたので短かった)
    private static bool pierceWalls;
    private const float FullMapLength = 100f;
    private static float BeamLength => pierceWalls ? 45f : beamLength;
    // 今回のビームが届く長さ(壁に当たったらそこまで)
    private float reach = 20f;
    // ビームが自分の体から少し前で始まるように
    // 大砲を出す時は、砲口からビームが出るように見せる (当たりは前と同じで、体の前から全部)
    private static float BeamStart => showCannon ? CannonForward + NovaCannon.Muzzle : 0.5f;
    // チャージ中はほんの少しだけ歩けるようにして、歩こうとした向きを読む
    private const float AimSpeed = 0.15f;
    private const float AimDeadZone = 0.01f;
    // 体がずれると★の円もずれて見えるので、少しずれたらすぐ戻す
    private const float AimLeash = 0.25f;
    // 照準が回る速さ(度/秒)。ちょっとだけ歩こうとすると、ちょっとだけ回るので、細かく合わせられる
    private const float AimTurnSpeed = 90f;
    // 大砲を出す時は、照準を砲口より先に置く (MOD を入れた人の照準も 2.3 先)
    private static float GuideDistance => showCannon ? 2.3f : 1.3f;
    // 大砲の真ん中を、体からどれだけ前に置くか
    private const float CannonForward = 0.85f;
    // ビームと大砲の線が通る所 (体の胸の高さ。そのままだと腰の高さに見える)
    private Vector2 BeamOrigin => (Vector2)Player.transform.position + Vector2.up * 0.15f;
    private Vector2 CannonCenter => BeamOrigin + Dir * CannonForward;
    private const float GuideInterval = 0.1f;
    // 照準を動かし直すのは、向きがこれ以上変わった時だけ
    private const float GuideAngleStep = 1.5f;
    // チャージが終わってから、この秒数ボタンを押さなかったら自動で撃つ(ずっと止まったままにならないように)
    private const float MaxHoldTime = 10f;
    // ビームの棒のダミーの数の上限。長い棒 (「—」) で少なく描く (2026-12-12。ノヴァのダミーは全員分で 14 体まで: NovaDummies)
    private const int MaxTiles = 5;
    // 壁を貫通する時はビームが長いので、2 体多く出す
    private const int MaxTilesPierce = 7;
    private static int TileLimit => pierceWalls ? MaxTilesPierce : MaxTiles;

    private bool charging;
    // 向きを決めてから、ビームが出るまでの待ち
    private bool waiting;
    private float fireAt;
    private const float AlarmInterval = 0.3f;
    private float nextAlarmAt;
    private bool beaming;
    private float chargeUntil;
    private float beamUntil;
    // チャージを始めた場所(ビームはここから撃つ)
    private Vector2 anchor;
    // 照準の★は、今の体の真ん中を中心に回す(足元を中心にすると、下の方へ向けた時だけ遠く見えていた)
    private Vector2 guideBody;
    // 向きを読むために、前に見た場所を覚えておく(はじめの場所からではなく、直前からの動きで向きを決める)
    private Vector2 lastAimPos;
    // 照準を読むための、チャージを始めた時の体の位置(戻す時はここへ戻す)
    private Vector2 aimHome;
    // 戻した直後は、戻す前の位置の通信が遅れて届くことがあるので、少しの間は向きを読まない
    private float ignoreAimUntil;
    // 今の照準の角度(度)と、歩こうとしている向き。0 が右、反時計回り
    private float angle;
    private float aimTarget;
    private float guideAngle;
    private float nextGuideAt;
    private bool slowed;
    // 撃つのを待つ間の照準と、撃っている間のビームの明るさを脈打たせる (CNO の絵の切り替えは全体で 0.2 秒に 1 回なので、それより長く)
    // 名前の書き換えを減らすため 0.3 秒から延ばした (2026-12-12)
    private const float PulseGap = 0.6f;
    private float nextPulseAt;
    private bool pulseAlt;
    private int lastShownSec = -1;
    private int lastShownAngle = int.MinValue;

    private readonly List<NovaBeamTile> tiles = new();
    private bool tilesSpawned;
    // 大砲 (CNO 2 体)。撃ち終わった後は少しの間、冷えた色で残す
    private NovaCannon cannon;
    private float cannonParkAt;
    private NovaCannon.Glow chargeGlow;
    // 周りの人に見せるチャージのゲージ (0〜GaugeSteps) と、発射までの秒
    private const int GaugeSteps = 6;
    private int shownGauge = -1;
    private int shownFireSec = -1;
    // ビームをぎりぎりでかわした人 (名前の下に出す・いつまで)
    private readonly Dictionary<byte, float> nearMiss = new();
    private const float NearMissWidth = 1.2f;
    private const float NearMissTime = 2.5f;

    private static void SetupOptionItem()
    {
        OptionFireMode = StringOptionItem.Create(RoleInfo, OptionName.NovaFireMode, FireModeKeys, 0, false);
        OptionFireCooldown = FloatOptionItem.Create(RoleInfo, OptionName.NovaFireCooldown, new(2.5f, 180f, 2.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionBeamSize = FloatOptionItem.Create(RoleInfo, OptionName.NovaBeamSize, new(0.25f, 5f, 0.25f), 1.25f, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionChargeTime = FloatOptionItem.Create(RoleInfo, OptionName.NovaChargeTime, new(0.5f, 10f, 0.5f), 3f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionFireDelay = FloatOptionItem.Create(RoleInfo, OptionName.NovaFireDelay, new(0f, 5f, 0.25f), 1f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionBeamLength = FloatOptionItem.Create(RoleInfo, OptionName.NovaBeamLength, new(5f, 40f, 2.5f), 20f, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionPierceWalls = BooleanOptionItem.Create(RoleInfo, OptionName.NovaPierceWalls, true, false);
        OptionShowCannon = BooleanOptionItem.Create(RoleInfo, OptionName.NovaShowCannon, true, false);
        OptionChargeSeenByAll = BooleanOptionItem.Create(RoleInfo, OptionName.NovaChargeSeenByAll, true, false);
        OptionNearMiss = BooleanOptionItem.Create(RoleInfo, OptionName.NovaNearMiss, true, false);
    }

    public float CalculateKillCooldown() => killCooldown;
    public override void ApplyGameOptions(IGameOptions opt) => AURoleOptions.PhantomCooldown = fireCooldown;
    public override bool OnEnterVent(PlayerPhysics physics, int ventId) => !(charging || waiting || beaming);

    bool IUsePhantomButton.IsPhantomRole => true;

    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        // チャージ中にもう一度押せるように、始めた時はクールダウンを入れない
        ResetCooldown = false;
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || waiting || beaming) return;
        if (charging)
        {
            // 2回目: チャージが終わっていれば、向きを決めて発射の待ちに入る
            if (Time.time < chargeUntil) return;
            ResetCooldown = true;
            StartWait();
            return;
        }
        // 梯子・ジップライン・移動床の上では使えない(照準を戻す瞬間移動で、体がプルプル震えていた)
        if (OnLadder()) return;
        charging = true;
        chargeUntil = Time.time + chargeTime;
        anchor = Player.GetTruePosition();
        aimHome = Player.transform.position;
        lastAimPos = aimHome;
        ignoreAimUntil = 0f;
        angle = Snap(Player.cosmetics.FlipX ? 180f : 0f);
        aimTarget = angle;
        lastShownSec = -1;
        lastShownAngle = int.MinValue;
        nextGuideAt = 0f;
        guideAngle = float.NaN;
        chargeGlow = NovaCannon.Glow.Dim;
        shownGauge = -1;
        SetSpeed(AimSpeed);
        ShowGuide(NovaBeamTile.Style.Guide);
        ClientEffects.Charge(Player, chargeTime + fireDelay, new Color(0.5f, 0.94f, 1f), TownOfHostL.Core.ChargeAura.Style.Star, Player.cosmetics.FlipX, aura: !showCannon && !NovaBeamTile.IsStar);
        Utils.NotifyRoles(ForceLoop: true);
    }

    private bool OnLadder() => Player.onLadder || Player.inMovingPlat || Player.MyPhysics.Animations.IsPlayingAnyLadderAnimation();

    // チャージ中はほぼ止める(歩こうとした向きだけ読めるくらい)。ビーム中は完全に止める
    private void SetSpeed(float speed)
    {
        slowed = true;
        if (speed <= Main.MinSpeed) Holdings.Freeze(Player.PlayerId, nameof(Nova));
        else Holdings.OverrideSpeed(Player.PlayerId, nameof(Nova), speed);
        Player.MarkDirtySettings();
    }

    private void RestoreSpeed()
    {
        if (!slowed) return;
        Holdings.RemoveSpeed(Player.PlayerId, nameof(Nova));
        slowed = false;
        Player.MarkDirtySettings();
    }

    // 歩こうとした向きを読み、照準をその向きへ少しずつ回す。はじめの場所から離れすぎたら戻す
    private void ReadAim()
    {
        var pos = (Vector2)Player.transform.position;
        if (Time.time < ignoreAimUntil)
        {
            lastAimPos = pos;
            return;
        }
        var delta = pos - lastAimPos;
        var moving = delta.magnitude >= AimDeadZone;
        if (moving)
        {
            lastAimPos = pos;
            aimTarget = Snap(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
        }
        if (mode == FireMode.Free)
        {
            // 歩こうとしている間だけ回る(手を離すとその場で止まる)
            if (moving) angle = Mathf.MoveTowardsAngle(angle, aimTarget, AimTurnSpeed * Time.fixedDeltaTime * 3f);
        }
        else angle = aimTarget;
        if (Vector2.Distance(pos, aimHome) > AimLeash)
        {
            Player.RpcSnapTo(aimHome);
            lastAimPos = aimHome;
            ignoreAimUntil = Time.time + 0.25f;
        }
    }

    private static float Snap(float deg) => mode switch
    {
        FireMode.LeftRight => Mathf.Abs(Mathf.DeltaAngle(deg, 0f)) <= 90f ? 0f : 180f,
        FireMode.FourWay => Mathf.Round(deg / 90f) * 90f,
        _ => deg,
    };

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || player != Player) return;
        if (nearMiss.Count > 0 && nearMiss.Values.Any(t => Time.time >= t))
        {
            foreach (var id in nearMiss.Where(p => Time.time >= p.Value).Select(p => p.Key).ToList()) nearMiss.Remove(id);
            Utils.NotifyRoles(ForceLoop: true);
        }
        if (cannonParkAt > 0f && Time.time >= cannonParkAt)
        {
            cannonParkAt = 0f;
            if (!(charging || waiting || beaming)) cannon?.Park();
        }
        if (!Player.IsAlive())
        {
            hits.Cancel();
            if (charging || waiting || beaming) Stop();
            // 消したら作り直しの印も戻す (生き返った時に、会議を待たずダミーを作り直す)
            if (tilesSpawned) { RemoveTiles(); tilesSpawned = false; }
            return;
        }
        if (GameStates.IsMeeting || GameStates.CalledMeeting)
        {
            hits.Cancel();
            if (charging || waiting || beaming) Stop();
            return;
        }
        hits.Tick(KillHit);
        // ビーム用のダミーは、出すのに時間がかかるので、最初に作って見えない所へ置いておく
        // (出すのは CNO の側で 1 体ずつ、イントロ明けと会議明けの待ちの後)
        if (!tilesSpawned && GameStates.IsInTask)
        {
            tilesSpawned = true;
            NovaBeamTile.SetupBeam(beamSize, BeamLength - BeamStart, TileLimit);
            for (var i = 0; i < TileCount(); i++) tiles.Add(new NovaBeamTile());
            // 大砲はビームの後に作る (ノヴァのダミーは全員分で NovaDummies.Max 体まで。足りない時は大砲が欠ける)
            if (showCannon && !NovaBeamTile.IsStar) cannon = new NovaCannon();
        }
        if ((charging || waiting) && OnLadder())
        {
            Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} が梯子などに乗ったので、ビームを取り消しました", "Nova");
            Stop();
            return;
        }
        if (charging)
        {
            ReadAim();
            var turned = !(Mathf.Abs(Mathf.DeltaAngle(guideAngle, angle)) < GuideAngleStep);
            var bodyMoved = Vector2.Distance(guideBody, Player.transform.position) > 0.06f;
            if (Time.time >= nextGuideAt && (turned || bodyMoved))
            {
                nextGuideAt = Time.time + GuideInterval;
                ShowGuide(NovaBeamTile.Style.Guide);
            }
            if (Time.time >= chargeUntil + MaxHoldTime) { Player.RpcResetAbilityCooldown(); StartWait(); return; }
            var progress = chargeTime <= 0f ? 1f : Mathf.Clamp01(1f - (chargeUntil - Time.time) / chargeTime);
            var glow = progress >= 1f ? NovaCannon.Glow.Ready : progress >= 0.5f ? NovaCannon.Glow.Charge : NovaCannon.Glow.Dim;
            if (glow != chargeGlow) { chargeGlow = glow; ShowCannon(glow); }
            var gauge = Mathf.FloorToInt(progress * GaugeSteps);
            if (chargeSeenByAll && gauge != shownGauge) { shownGauge = gauge; Utils.NotifyRoles(ForceLoop: true); }
            var sec = Mathf.CeilToInt(Mathf.Max(0f, chargeUntil - Time.time));
            var shownAngle = ShownAngle();
            if (sec != lastShownSec || (shownAngle != lastShownAngle && Time.time >= nextGuideAt - GuideInterval * 0.5f))
            {
                lastShownSec = sec;
                lastShownAngle = shownAngle;
                Utils.NotifyRoles(SpecifySeer: Player);
            }
        }
        else if (waiting)
        {
            if (Time.time >= fireAt) { Fire(); return; }
            var fireSec = Mathf.CeilToInt(Mathf.Max(0f, fireAt - Time.time));
            if (fireSec != shownFireSec) { shownFireSec = fireSec; Utils.NotifyRoles(ForceLoop: chargeSeenByAll, SpecifySeer: chargeSeenByAll ? null : Player); }
            if (Time.time >= nextPulseAt && tiles.Count > 0)
            {
                nextPulseAt = Time.time + PulseGap;
                pulseAlt = !pulseAlt;
                tiles[0].SetStyle(NovaBeamTile.Style.Locked, pulseAlt);
            }
            if (Time.time >= nextAlarmAt)
            {
                nextAlarmAt = Time.time + AlarmInterval;
                RPC.PlaySound(byte.MaxValue, Sounds.SabotageAlarm);
            }
        }
        else if (beaming)
        {
            cannon?.TickRing(BeamOrigin + Dir * (BeamStart + NovaBeamTile.NoseLength), Dir, reach - BeamStart - NovaBeamTile.NoseLength);
            ApplyBeamHit();
            if (Time.time >= beamUntil) Stop();
        }
    }

    // ビームを描くのに必要なダミーの数
    private static int TileCount()
        => Mathf.Clamp(Mathf.CeilToInt((BeamLength - BeamStart - NovaBeamTile.NoseLength) / NovaBeamTile.BarLength), 1, TileLimit) + 1;

    private Vector2 Dir => new(Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad));
    private int ShownAngle() => ((Mathf.RoundToInt(angle) % 360) + 360) % 360;

    private void ShowGuide(NovaBeamTile.Style style)
    {
        guideAngle = angle;
        if (!NovaBeamTile.IsStar) ClientEffects.NovaGuide(Player, Player.transform.position, angle, style == NovaBeamTile.Style.Locked);
        if (tiles.Count == 0) return;
        tiles[0].GuideColor = "#" + TownOfHostL.Platform.HtmlColor.ToRgb(Palette.PlayerColors[Player.Data.DefaultOutfit.ColorId]);
        tiles[0].SetStyle(style);
        guideBody = Player.transform.position;
        tiles[0].MoveTo(guideBody + Dir * GuideDistance);
        ShowCannon(style == NovaBeamTile.Style.Locked ? NovaCannon.Glow.Locked : chargeGlow);
    }

    // 大砲を体の前に、今の向きで出す
    private void ShowCannon(NovaCannon.Glow glow)
    {
        if (cannon == null) return;
        cannonParkAt = 0f;
        cannon.Show(CannonCenter, angle, glow);
    }

    // 向きを決めた: その場で完全に止まり、照準の★を赤くして、少し待ってから撃つ
    private void StartWait()
    {
        charging = false;
        waiting = true;
        fireAt = Time.time + fireDelay;
        shownFireSec = -1;
        nextAlarmAt = 0f;
        nextPulseAt = Time.time + PulseGap;
        pulseAlt = false;
        SetSpeed(Main.MinSpeed);
        ShowGuide(NovaBeamTile.Style.Locked);
        if (tiles.Count > 1)
        {
            // 向きはもう変わらないので、棒を出す場所に合わせた見た目を待つ間に送っておく
            var points = BeamPoints(BeamReach());
            var art = NovaBeamTile.BeamName(angle);
            for (var i = 0; i < points.Count; i++) tiles[i + 1].PrepareBar(points[i]);
            NovaBeamTile.ShowBeamAll(tiles.Skip(1), art);
        }
        Utils.NotifyRoles(SpecifySeer: Player);
        if (fireDelay <= 0f) Fire();
    }

    private void Stop()
    {
        // 撃ち終わった時は、大砲を冷えた色にして少し残す。取り消しや会議の時はすぐしまう
        if (beaming && cannon != null && Player.IsAlive() && !GameStates.IsMeeting)
        {
            cannon.Show(CannonCenter, angle, NovaCannon.Glow.Cool);
            cannonParkAt = Time.time + 1.2f;
        }
        else cannon?.Park();
        shownGauge = -1;
        shownFireSec = -1;
        charging = false;
        waiting = false;
        beaming = false;
        RestoreSpeed();
        ClientEffects.ChargeStop(Player);
        ClientEffects.NovaClear(Player);
        foreach (var tile in tiles) tile.Park();
        Utils.NotifyRoles(ForceLoop: true);
    }

    private float BeamReach() => pierceWalls ? ClientEffects.MapReach(anchor, Dir, FullMapLength) : WallDistance(anchor, Dir);

    private void Fire()
    {
        charging = false;
        waiting = false;
        beaming = true;
        hits.Begin();
        beamUntil = Time.time + BeamTime;
        SetSpeed(Main.MinSpeed);
        Utils.AllPlayerKillFlash();
        reach = BeamReach();
        // 照準のダミーは、撃っている間はビームのとがった先にする
        if (tiles.Count > 0) tiles[0].ShowNose(BeamOrigin + Dir * BeamStart, angle);
        ShowCannon(NovaCannon.Glow.Fire);
        if (nearMissOn) MarkNearMiss();
        ClientEffects.ChargeStop(Player);
        ClientEffects.NovaClear(Player);
        if (!NovaBeamTile.IsStar) ClientEffects.Beam(Player, BeamOrigin + Dir * BeamStart, angle, reach - BeamStart, beamSize + 0.9f, BeamTime);
        ClientEffects.Sound(ClientEffects.SoundKind.BeamFire);
        DrawBeam();
        Utils.NotifyRoles(ForceLoop: true);
        ApplyBeamHit();
        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} が {ShownAngle()}度 にビームを撃ちました(届く長さ {reach:F1})", "Nova");
    }

    // 撃つ向きに、壁(扉も)がどこにあるかを少しずつ確かめる。壁より先には届かない
    // 机や箱などの物では止まらないよう、船の壁(ShipOnlyMask)だけを見る
    private static float WallDistance(Vector2 from, Vector2 dir)
    {
        const float step = 0.25f;
        for (var t = step; t <= BeamLength; t += step)
        {
            if (PhysicsHelpers.AnyNonTriggersBetween(from, dir, t, Constants.ShipOnlyMask))
                return Mathf.Max(BeamStart + 0.1f, t - step);
        }
        return BeamLength;
    }

    // ビームの棒 (どれも同じ絵) を、向きに沿って並べる
    private void DrawBeam()
    {
        var points = BeamPoints(reach);
        var count = points.Count;
        NovaBeamTile.ShowBeamAll(tiles.Skip(1).Take(count), NovaBeamTile.BeamName(angle));
        for (var i = 0; i < count; i++) tiles[i + 1].MoveTo(points[i]);
        for (var i = count + 1; i < tiles.Count; i++) tiles[i].Park();
    }

    private List<Vector2> BeamPoints(float reach)
    {
        var dir = Dir;
        var bar = NovaBeamTile.BarLength;
        // 先のとがった所 (tiles[0]) の後ろから並べる
        var start = BeamStart + NovaBeamTile.NoseLength;
        var span = reach - start;
        var count = span <= bar ? 1 : Mathf.CeilToInt(span / bar);
        count = Mathf.Min(count, tiles.Count - 1);
        var first = start + bar * 0.5f;
        // いつも当たる所の端まで描く。棒の数が足りない時 (壁を抜ける長いビームなど) は間隔を広げて並べる
        // (前は隙間を作らないよう届くところまでにしていたが、MOD の無い人にはビームが途中で切れて見え、当たる所と違って見えた。2026-12-16)
        var last = Mathf.Max(first, reach - bar * 0.5f);
        var points = new List<Vector2>();
        for (var i = 0; i < count; i++)
        {
            var t = count == 1 ? first : Mathf.Lerp(first, last, i / (float)(count - 1));
            points.Add(BeamOrigin + dir * t);
        }
        return points;
    }

    // ビームの線の上にいる人をキルする(仲間は巻き込まない)。
    // ジャッカルウルフなど、インポスター以外がノヴァの力を持っている時は、インポスターも当たる
    private void ApplyBeamHit()
    {
        if (!Player.IsAlive()) return;
        var dir = Dir;
        foreach (var target in Main.AllAlivePlayerControls.ToArray())
        {
            if (target == null || target == Player || !target.IsAlive()) continue;
            if (Player.IsTeammate(target)) continue;
            var to = target.GetTruePosition() - anchor;
            var along = Vector2.Dot(to, dir);
            if (along <= 0f || along > reach) continue;
            var side = (to - dir * along).magnitude;
            if (side > beamSize * 0.5f + 0.3f) continue;
            hits.Hit(target);
        }
        hits.Tick(KillHit);
    }

    private readonly BeamHits hits = new();
    private void KillHit(PlayerControl target)
        => CustomRoleManager.OnCheckMurder(Player, target, target, target, true, deathReason: CustomDeathReason.Evaporation);

    private void RemoveTiles()
    {
        foreach (var tile in tiles) tile.Remove();
        tiles.Clear();
        cannon?.Remove();
        cannon = null;
        cannonParkAt = 0f;
    }

    // ビームの帯のすぐ外にいて当たらなかった人を覚える (名前の下に「ニアミス」と出す)
    private void MarkNearMiss()
    {
        var dir = Dir;
        var hit = beamSize * 0.5f + 0.3f;
        var changed = false;
        foreach (var target in Main.AllAlivePlayerControls)
        {
            if (target == null || target == Player || Player.IsTeammate(target)) continue;
            var to = target.GetTruePosition() - anchor;
            var along = Vector2.Dot(to, dir);
            if (along <= 0f || along > reach) continue;
            var side = (to - dir * along).magnitude;
            if (side <= hit || side > hit + NearMissWidth) continue;
            nearMiss[target.PlayerId] = Time.time + NearMissTime;
            changed = true;
        }
        if (changed) Utils.NotifyRoles(ForceLoop: true);
    }

    // ほかの人から見たノヴァの名前の下 (チャージのゲージ・発射の警告・撃っている間) と、ニアミスした人の名前の下
    private string GetLowerOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || seen == null) return "";
        if (nearMiss.TryGetValue(seen.PlayerId, out var until) && Time.time < until && seen.IsAlive())
            return "<#9CF>" + TownOfHostL.Translator.GetString("NovaNearMissText") + "</color>";
        if (!chargeSeenByAll || seen != Player || seer == Player || !Player.IsAlive()) return "";
        if (charging)
        {
            var full = Mathf.Clamp(shownGauge, 0, GaugeSteps);
            if (full >= GaugeSteps) return "<#FFF>" + TownOfHostL.Translator.GetString("NovaSeenMax") + "</color>";
            return "<#5EF>" + string.Format(TownOfHostL.Translator.GetString("NovaSeenCharge"), new string('■', full) + "<#345>" + new string('□', GaugeSteps - full) + "</color>") + "</color>";
        }
        if (waiting) return "<#F24>" + string.Format(TownOfHostL.Translator.GetString("NovaSeenFire"), Mathf.Max(0, shownFireSec)) + "</color>";
        if (beaming) return "<#7FF>" + TownOfHostL.Translator.GetString("NovaSeenBeam") + "</color>";
        return "";
    }

    public override void OnDestroy()
    {
        Holdings.RemoveSpeed(Player.PlayerId, nameof(Nova));
        // 溜めや発射の途中で役職が外れても、MOD を入れた人の画面に演出を残さない
        if (charging || waiting || beaming)
        {
            charging = waiting = beaming = false;
            ClientEffects.ChargeStop(Player);
            ClientEffects.NovaClear(Player);
        }
        RemoveTiles();
    }

    // 会議が始まる前にダミーを消し、会議の後にまた出す
    // (ダミーを残したまま会議に入ると、MOD を入れていない人の画面が会議の最初で暗転していた)
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (charging || waiting || beaming) Stop();
        RemoveTiles();
        tilesSpawned = false;
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seer != Player || seen != Player || isForMeeting || !Player.IsAlive()) return "";
        if (charging)
        {
            var left = Mathf.Max(0f, chargeUntil - Time.time);
            return Utils.ColorString(Palette.ImpostorRed, left > 0f
                ? string.Format(TownOfHostL.Translator.GetString("NovaChargingAim"), left.ToString("F1"), ShownAngle())
                : string.Format(TownOfHostL.Translator.GetString("NovaChargeDone"), ShownAngle()));
        }
        if (waiting) return Utils.ColorString(Palette.ImpostorRed, string.Format(TownOfHostL.Translator.GetString("NovaFireIn"), Mathf.Max(0f, fireAt - Time.time).ToString("F1")));
        if (beaming) return Utils.ColorString(Palette.ImpostorRed, TownOfHostL.Translator.GetString("HadouHoBeaming"));
        if (HidesUsage(isForHud)) return "";
        return Utils.ColorString(RoleInfo.RoleColor, TownOfHostL.Translator.GetString("NovaPhantomHint"));
    }

    public override string GetAbilityButtonText() => TownOfHostL.Translator.GetString("HadouHoFire");
}

/// <summary>
/// ノヴァ (全員分) が使うダミー (CNO)。全体の上限 (80 体) とは別に、ノヴァだけは全員分で <see cref="Max"/> 体までにする
/// (2026-12-15 ユーザーの指示: 全体の上限を戻しても、ノヴァの見た目と負荷は 14 体までの時と同じにする)。
/// 足りない時は null を返す (ビームの棒や大砲の部品が欠ける。14 体の時と同じ)。
/// </summary>
internal static class NovaDummies
{
    public const int Max = 14;
    private static readonly List<TownOfHostL.Core.CustomNetObject> alive = new();

    public static TownOfHostL.Core.CustomNetObject Create(string sprite, Vector2 position, byte bodyColorId)
    {
        // 消えた物 (試合の終わりに CNO の側で全部消える分も) は数えない
        alive.RemoveAll(c => c == null || c.IsGone);
        if (alive.Count >= Max)
        {
            Logger.Info($"ノヴァのダミーは {Max} 体までなので作りません", "Nova");
            return null;
        }
        var cno = TownOfHostL.Core.CustomNetObject.Create(sprite, position, bodyColorId);
        if (cno != null) alive.Add(cno);
        return cno;
    }
}

// ノヴァのビームの棒を貼るダミー (0 番は照準と、撃った時のビームのとがった先)。使わない時はマップの外へ置いておく。
// 絵は CNO (Core.CustomNetObject) の名前の絵で、組み方は Core.VectorArt。棒はどれも同じ絵なので、まとめて 1 つの包みで送る。
public sealed class NovaBeamTile
{
    public enum Style { Hidden, Guide, Locked, Beam, Nose }

    // 体の色 (ビームの水色に近いシアン)。体は画面の外にある
    private const byte BodyColor = 10;
    private static readonly Vector2 ParkPos = new(50f, 50f);

    private readonly TownOfHostL.Core.CustomNetObject cno;
    private Style style = Style.Hidden;

    // ===== ビーム =====
    // 波動砲のビームと同じ、濃いふち・薄い帯・白い芯の 3 段で、先はくさび形にとがる。
    // 回す絵の帯は太さの 5 倍までしか長くできないので、1 本の棒に何枚かずつ並べて描く。帯は隣の棒へ少しだけはみ出させて、ふちの切れ目を隠す
    internal const string EdgeColor = "#0AF", BandColor = "#BEF";
    private const float BandScale = 0.84f, Overhang = 0.14f;
    // 1 本の棒に使える帯の数 (絵は 600 バイトまで)
    private const int MaxBars = 10;
    private static float beamHeight = 1.25f;
    private static int edgeBars = 1;
    /// <summary>棒 1 本の長さ</summary>
    public static float BarLength { get; private set; } = 6f;
    /// <summary>とがった先の長さ</summary>
    public static float NoseLength => TownOfHostL.Core.VectorArt.WedgeRatio * beamHeight;
    internal static float BeamHeight => beamHeight;
    // 芯の太さ。棒が長くて細い帯では足りない時は太くし、太すぎる時は描かない
    private static float CoreHeight
    {
        get
        {
            int left = MaxBars - edgeBars - (edgeBars + 1);
            if (left <= 0) return 0f;
            float height = Mathf.Max(0.16f * beamHeight, (BarLength + 0.5f) / (left * TownOfHostL.Core.VectorArt.BarRatio * 0.98f));
            return height > 0.45f * beamHeight ? 0f : height;
        }
    }
    // 絵の前後は CNO の高さで決まる (低い方が手前)。棒を上げる高さで、絵はその分下げて描く
    private static float beamLift;

    /// <summary>ビームの太さと、描く長さ・使える棒の数に合わせて、棒の長さを決める</summary>
    public static void SetupBeam(float beamSize, float length = 20f, int maxTiles = 5)
    {
        beamHeight = beamSize;
        float one = TownOfHostL.Core.VectorArt.BarRatio * beamHeight * 0.97f;
        edgeBars = Mathf.Clamp(Mathf.CeilToInt((length - NoseLength) / maxTiles / one), 1, 4);
        BarLength = one * edgeBars;
    }

    // 向き (度) に回す絵の中で、上へ lift だけずらす座標 (回す前の向きで書く)
    internal static Vector2 Up(float angle, float lift)
    {
        float rad = angle * Mathf.Deg2Rad;
        return new Vector2(Mathf.Sin(rad), Mathf.Cos(rad)) * lift;
    }

    public static string BeamName(float angle)
    {
        // 下へ撃つ時も、棒が大砲より奥になるようにする
        beamLift = Mathf.Max(0f, -Mathf.Sin(angle * Mathf.Deg2Rad)) * (BarLength * 0.5f + NoseLength + 0.6f) + 0.5f;
        var at = Up(angle, -beamLift);
        float half = BarLength / 2f, core = CoreHeight;
        // hamo のビームは、水色 1 色の帯
        if (IsStar) return new TownOfHostL.Core.VectorArt(angle).RotatedRow(at.x - half - 0.05f, at.x + half + 0.05f, at.y, beamHeight, StarBeamColor).Build();
        var art = new TownOfHostL.Core.VectorArt(angle)
            .RotatedRow(at.x - half, at.x + half, at.y, beamHeight, EdgeColor)
            .RotatedRow(at.x - half - Overhang, at.x + half + Overhang, at.y, beamHeight * BandScale, BandColor);
        if (core > 0f) art.RotatedRow(at.x - half - 0.24f, at.x + half + 0.24f, at.y, core, "#FFF");
        return art.Build();
    }

    /// <summary>見た目に「hamo の★」を選んでいる: 照準は本人の色の★ (向きを決めると赤)、大砲は出さず、ビームは水色の帯</summary>
    internal static bool IsStar => ArtStyles.Nova == ArtStyles.NovaStyle.Star;
    private const string StarBeamColor = "#7EF";

    // とがった先 (棒より奥に置き、つなぎ目を棒で隠す)
    private static float NoseLift(float angle)
        => beamLift + Mathf.Max(0f, Mathf.Sin(angle * Mathf.Deg2Rad)) * (BarLength * 0.5f + NoseLength) + 0.2f;
    internal static string NoseName(float angle)
    {
        var at = Up(angle, -NoseLift(angle));
        float core = CoreHeight;
        if (IsStar) return new TownOfHostL.Core.VectorArt(angle).RotatedRow(at.x, at.x + BarLength, at.y, beamHeight, StarBeamColor).Build();
        var art = new TownOfHostL.Core.VectorArt(angle)
            .RotatedWedge(at.x, at.y, beamHeight, EdgeColor)
            .RotatedWedge(at.x + 0.13f * beamHeight, at.y, beamHeight * 0.8f, BandColor);
        // 芯は先の幅からはみ出さない所から、棒の芯に重なる所まで
        if (core > 0f) art.RotatedRow(at.x + Mathf.Max(0.16f * beamHeight, core), at.x + NoseLength + 0.3f, at.y, core, "#FFF");
        return art.Build();
    }

    public NovaBeamTile()
    {
        cno = NovaDummies.Create("", ParkPos, BodyColor);
        // MOD を入れている人とホストは自前の演出でビームを描くので、CNO は隠す
        if (cno != null) cno.Spawned = c => { if (ClientEffects.BeamOn && !IsStar) ClientEffects.HideDummy(c.NetId); };
    }

    public string GuideColor = "#FFFFFF";
    // 照準: 暗い丸の上に、弓形 2 つの輪と四方の目盛り。向きを決める前は自分の色、決めた後は赤くなって目盛りが閉じたり開いたりする
    internal static string GuideName(bool locked, string color, bool alt = false)
    {
        var ring = locked ? (alt ? "#F6A" : "#F24") : color;
        float r = alt ? 0.31f : 0.36f;
        // hamo の 500% (名前の文字の大きさ 2.3 の 5 倍)。黒いふちは名前の文字のフォントで付く
        if (IsStar) return $"<size=11.5><color={(locked ? "#FF2040" : color)}>★</color></size>";
        return new TownOfHostL.Core.VectorArt()
            .Dot(0f, 0f, 0.5f, "#0004")
            .Glyph('(', -0.2f, 0f, 0.13f, 0.5f, ring)
            .Glyph(')', 0.2f, 0f, 0.13f, 0.5f, ring)
            .Bar(-r, 0f, 0.18f, 0.05f, "#FFF")
            .Bar(r, 0f, 0.18f, 0.05f, "#FFF")
            .Dot(0f, 0f, 0.09f, "#FFF")
            .Glyph('I', 0f, r - 0.03f, 0.05f, 0.18f, "#FFF")
            .Glyph('I', 0f, 0.03f - r, 0.05f, 0.18f, "#FFF")
            .Build();
    }

    /// <summary>砲口 (point) から、ビームのとがった先を出す (<see cref="BeamName"/> の後に呼ぶ)</summary>
    public void ShowNose(Vector2 point, float angle)
    {
        style = Style.Nose;
        cno?.ChangeSprite(NoseName(angle));
        MoveTo(point + Vector2.up * NoseLift(angle));
    }

    public void SetStyle(Style next, bool alt = false)
    {
        style = next;
        var name = next switch
        {
            Style.Guide => GuideName(false, GuideColor),
            Style.Locked => GuideName(true, GuideColor, alt),
            _ => null,
        };
        if (name != null) cno?.ChangeSprite(name);
    }

    // ビームの棒 (どれも同じ絵) をまとめて変える
    public static void ShowBeamAll(IEnumerable<NovaBeamTile> tiles, string art)
    {
        var list = tiles.ToList();
        foreach (var t in list) t.style = Style.Beam;
        TownOfHostL.Core.CustomNetObject.ChangeSpriteAll(list.Where(t => t.cno != null).Select(t => t.cno), art);
    }

    // 絵の真ん中が、point に来るように置く
    public void MoveTo(Vector2 point)
    {
        if (cno == null) return;
        var wanted = style == Style.Beam ? point + Vector2.up * beamLift : point;
        if (Vector2.Distance(cno.Position, wanted) < 0.01f) return;
        cno.MoveTo(wanted);
    }

    /// <summary>撃つ前に、棒を出す場所に合わせた見た目を送っておく (<see cref="BeamName"/> の後に呼ぶ)</summary>
    public void PrepareBar(Vector2 point) => cno?.PrepareAt(point + Vector2.up * beamLift);

    // マップの外へ置く (絵はそのまま。次に使う時に変える)
    public void Park()
    {
        style = Style.Hidden;
        if (cno == null || Vector2.Distance(cno.Position, ParkPos) < 0.02f) return;
        cno.MoveTo(ParkPos);
    }

    public void Remove() => cno?.Despawn();
}

// ノヴァの大砲と、砲口の光の玉。波動砲と同じ黒い大砲を、撃つ向きへ絵ごと回す。組み方は Core.VectorArt。
// MOD を入れていない人にも見える。撃っている間、玉のダミーはビームをくぐって遠ざかる輪にする。
// CNO の絵の包みは全体で 0.2 秒に 1 回しか送れないので、狙っている間の向きは 5 度ごとにまとめ、変わった時だけ描き直す。
public sealed class NovaCannon
{
    public enum Glow { Dim, Charge, Ready, Locked, Fire, Cool }

    /// <summary>大砲の真ん中から砲口までの長さ</summary>
    public const float Muzzle = 0.5f;
    // 玉を大砲より手前に出すため、CNO をこれだけ下に置き、絵はその分上げて描く (前後は CNO の高さで決まる)
    private const float FrontDrop = 0.6f;
    private const int AngleStep = 5;
    private const byte BodyColor = 7;
    private const float RingGap = 0.35f, RingStep = 2.6f;
    private static readonly Vector2 ParkPos = new(50f, 46f);

    private readonly TownOfHostL.Core.CustomNetObject body, orb;
    private int shownAngle = int.MinValue;
    private Glow? shownGlow;
    private Vector2 shownAt;
    private bool parked = true;
    private float nextRingAt;
    private int ringStep;

    public NovaCannon()
    {
        body = NovaDummies.Create("", ParkPos, BodyColor);
        orb = NovaDummies.Create("", ParkPos, BodyColor);
    }

    /// <summary>大砲の真ん中を center に置き、angle (度・0 が右) へ向ける</summary>
    public void Show(Vector2 center, float angle, Glow glow)
    {
        // 向きが決まった後は、ビームとずれないようそのままの角度で描く
        int step = glow is Glow.Dim or Glow.Charge or Glow.Ready ? AngleStep : 1;
        int q = ((Mathf.RoundToInt(angle / step) * step) % 360 + 360) % 360;
        bool turned = parked || q != shownAngle, moved = parked || Vector2.Distance(shownAt, center) >= 0.01f;
        if (turned) body?.ChangeSprite(BodyArt(q));
        if (moved) body?.MoveTo(center);
        if (glow != shownGlow) orb?.ChangeSprite(OrbArt(glow));
        if (glow != Glow.Fire && (turned || moved))
            orb?.MoveTo(center + new Vector2(Mathf.Cos(q * Mathf.Deg2Rad), Mathf.Sin(q * Mathf.Deg2Rad)) * Muzzle + Vector2.down * FrontDrop);
        if (glow == Glow.Fire && shownGlow != Glow.Fire)
        {
            ringStep = 0;
            nextRingAt = Time.time + RingGap;
        }
        shownAngle = q;
        shownGlow = glow;
        shownAt = center;
        parked = false;
    }

    /// <summary>撃っている間、ビームの start から dir の向きへ輪を走らせる</summary>
    public void TickRing(Vector2 start, Vector2 dir, float length)
    {
        if (orb == null || parked || Time.time < nextRingAt) return;
        nextRingAt = Time.time + RingGap;
        // どの棒の上を通る時も手前になるだけ、CNO を下げる (絵はその分上げて描く)
        float drop = Mathf.Abs(dir.y) * NovaBeamTile.BarLength * 0.5f + 0.4f, at = 0.4f + RingStep * ringStep;
        if (at > length) return;
        orb.MoveTo(start + dir * at + Vector2.down * drop);
        if (ringStep++ == 0) orb.ChangeSprite(RingArt(shownAngle, drop));
    }

    public void Park()
    {
        if (parked) return;
        parked = true;
        body?.MoveTo(ParkPos);
        orb?.MoveTo(ParkPos);
    }

    public void Remove()
    {
        body?.Despawn();
        orb?.Despawn();
    }

    internal static string BodyArt(int angle) => new TownOfHostL.Core.VectorArt(angle)
        // 車輪
        .RotatedBar(-0.07f, 0.43f, 0.1f, "#000")
        .RotatedBar(-0.07f, -0.43f, 0.1f, "#000")
        // 砲身 (前ほど細い)。黒いふちの上に鉄の色を重ねる
        .Dot(-0.32f, 0f, 0.6f, "#000").Dot(-0.1f, 0f, 0.58f, "#000").Dot(0.12f, 0f, 0.53f, "#000").Dot(0.31f, 0f, 0.46f, "#000")
        .Dot(-0.31f, 0f, 0.49f, "#333").Dot(-0.09f, 0f, 0.48f, "#333").Dot(0.13f, 0f, 0.43f, "#333")
        .RotatedPost(-0.07f, 0f, 0.9f, "#000")
        .RotatedPost(0.5f, 0f, 0.5f, "#000")
        .Build();

    // 砲口の光の玉。ためるほど大きくなり、向きを決めると赤くなる
    internal static string OrbArt(Glow glow)
    {
        var (size, reach, rim, spark) = glow switch
        {
            Glow.Dim => (0.26f, 1f, "#08D", "#9DF"),
            Glow.Charge => (0.42f, 0.8f, "#08D", "#9DF"),
            Glow.Ready => (0.6f, 0.66f, "#08D", "#9DF"),
            Glow.Locked => (0.6f, 0.66f, "#E12", "#F99"),
            _ => (0f, 0f, "", ""),
        };
        if (size == 0f) return "";
        var art = new TownOfHostL.Core.VectorArt().Dot(0f, FrontDrop, size + 0.09f, rim).Dot(0f, FrontDrop, size, "#FFF");
        for (int i = 0; i < 8; i++)
        {
            float a = (20f + 45f * i) * Mathf.Deg2Rad, r = (i % 2 == 0 ? 0.68f : 0.52f) * reach;
            art.Dot(Mathf.Cos(a) * r, FrontDrop + Mathf.Sin(a) * r, i % 2 == 0 ? 0.075f : 0.055f, i % 2 == 0 ? spark : "#FFF");
        }
        return art.Build();
    }

    internal static string RingArt(int angle, float drop)
    {
        float height = NovaBeamTile.BeamHeight * 1.5f, em = height / 0.85f;
        var at = NovaBeamTile.Up(angle, drop);
        return new TownOfHostL.Core.VectorArt(angle)
            .RotatedArc(at.x + 0.05f * em, at.y, height, NovaBeamTile.EdgeColor)
            .RotatedArc(at.x, at.y, height * 0.93f, NovaBeamTile.BandColor)
            .Build();
    }
}
