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
// ビームは、細かいマス目で描いた絵をダミーに貼って並べるので、どの角度でもなめらかに見え、MOD を入れていない人にも見える。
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
    private static float BeamStart => showCannon ? CannonForward + NovaCannon.Length * 0.5f - 0.15f : 0.5f;
    // チャージ中はほんの少しだけ歩けるようにして、歩こうとした向きを読む
    private const float AimSpeed = 0.15f;
    private const float AimDeadZone = 0.01f;
    // 体がずれると★の円もずれて見えるので、少しずれたらすぐ戻す
    private const float AimLeash = 0.25f;
    // 照準が回る速さ(度/秒)。ちょっとだけ歩こうとすると、ちょっとだけ回るので、細かく合わせられる
    private const float AimTurnSpeed = 90f;
    // 大砲を出す時は、照準を砲口より先に置く (MOD を入れた人の照準も 2.3 先)
    private static float GuideDistance => showCannon ? 2.3f : 1.3f;
    // 大砲の真ん中を、体からどれだけ前に置くか (筒の後ろが体に少し重なる)
    private static float CannonForward => NovaCannon.Length * 0.5f - 0.2f;
    // 大砲の真ん中 (体の前・胸の高さ。2026-12-14 実機で、そのままだと腰の高さに見えたので少し上げる)
    private Vector2 CannonCenter => (Vector2)Player.transform.position + Dir * CannonForward + Vector2.up * 0.15f;
    private const float GuideInterval = 0.1f;
    // 照準を動かし直すのは、向きがこれ以上変わった時だけ
    private const float GuideAngleStep = 1.5f;
    // チャージが終わってから、この秒数ボタンを押さなかったら自動で撃つ(ずっと止まったままにならないように)
    private const float MaxHoldTime = 10f;
    // ビームの棒のダミーの数の上限。長い棒 (「—」) で少なく描く (2026-12-12。ノヴァのダミーは全員分で 14 体まで: NovaDummies)
    private const int MaxTiles = 5;
    // 壁を貫通する時はビームが長いので、1 体だけ多く出す
    private const int MaxTilesPierce = 6;
    // 棒どうしの重なり (次の棒までの間隔 = 棒の長さ × この値)。重ねるほどつなぎ目が目立たないが、数が要る
    private const float BarStep = 0.8f;
    private static int TileLimit => pierceWalls ? MaxTilesPierce : MaxTiles;

    private bool charging;
    // 向きを決めてから、ビームが出るまでの待ち
    private bool waiting;
    private float fireAt;
    // 発射を待つ間は、サボタージュの警報を何度も鳴らす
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

    // 0 番は照準、残りはビームの絵を貼るダミー
    private readonly List<NovaBeamTile> tiles = new();
    private bool tilesSpawned;
    // 大砲 (CNO 最大 3 体)。撃ち終わった後は少しの間、冷えた色で残す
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
        ClientEffects.Charge(Player, chargeTime + fireDelay, new Color(0.5f, 0.94f, 1f), TownOfHostL.Core.ChargeAura.Style.Star, Player.cosmetics.FlipX);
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

    // 発射モードに合わせて、向きをそろえる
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
        // 当たった人は、ビームが消えた後も順に倒す
        hits.Tick(KillHit);
        // ビーム用のダミーは、出すのに時間がかかるので、最初に作って見えない所へ置いておく
        // (出すのは CNO の側で 1 体ずつ、イントロ明けと会議明けの待ちの後)
        if (!tilesSpawned && GameStates.IsInTask)
        {
            tilesSpawned = true;
            NovaBeamTile.SetupPixel(beamSize);
            for (var i = 0; i < TileCount(); i++) tiles.Add(new NovaBeamTile());
            // 大砲はビームの後に作る (ノヴァのダミーは全員分で NovaDummies.Max 体まで。足りない時は大砲が欠ける)
            if (showCannon) cannon = new NovaCannon();
        }
        // チャージ中・発射待ちに梯子などへ乗ったら、取り消す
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
            ApplyBeamHit();
            if (Time.time >= beamUntil) Stop();
        }
    }

    // ビームを描くのに必要なダミーの数(マス目の絵 1 枚が受け持つ広さから決める)
    private static int TileCount()
    {
        if (NovaBeamTile.Smooth)
        {
            var bar = NovaBeamTile.BarLength;
            var span = BeamLength - BeamStart;
            var bars = span <= bar ? 1 : Mathf.CeilToInt((span - bar) / (bar * BarStep)) + 1;
            return Mathf.Clamp(bars, 1, TileLimit) + 1;
        }
        var tile = NovaBeamTile.TileWorldSize;
        var need = Mathf.CeilToInt((BeamLength + beamSize) / tile * 1.42f) + 3;
        return Mathf.Clamp(need, 4, TileLimit) + 1;
    }

    private Vector2 Dir => new(Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad));
    private int ShownAngle() => ((Mathf.RoundToInt(angle) % 360) + 360) % 360;

    // 照準(★)を、今の向きに置く
    private void ShowGuide(NovaBeamTile.Style style)
    {
        guideAngle = angle;
        ClientEffects.NovaGuide(Player, Player.transform.position, angle, style == NovaBeamTile.Style.Locked);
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
        if (NovaBeamTile.Smooth && tiles.Count > 1)
        {
            // 向きはもう変わらないので、棒を出す場所に合わせた見た目を待つ間に送っておく
            var points = SmoothBeamPoints(BeamReach());
            for (var i = 0; i < points.Count; i++) tiles[i + 1].PrepareBar(points[i]);
            NovaBeamTile.ShowBeamAll(tiles.Skip(1), NovaBeamTile.BarName(angle), true);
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
        // 照準のダミーは、砲口の光 (星の形) にして撃っている間だけ出す
        if (tiles.Count > 0)
        {
            if (showCannon) tiles[0].ShowFlash(Player.transform.position + (Vector3)(Dir * (CannonForward + NovaCannon.Length * 0.5f)));
            else tiles[0].Park();
        }
        ShowCannon(NovaCannon.Glow.Fire);
        if (nearMissOn) MarkNearMiss();
        ClientEffects.ChargeStop(Player);
        ClientEffects.NovaClear(Player);
        ClientEffects.Beam(Player, anchor + Dir * BeamStart, angle, reach - BeamStart, beamSize + 0.9f, BeamTime);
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

    // ビームの帯を、マス目(1 マスはビームの太さの 1/4 くらい)で塗り、マス目の絵を何枚かのダミーに分けて貼る。
    // 絵どうしは同じマス目の上に並ぶので、つなぎ目がずれず、角度があっても段差がマス目 1 つぶんだけになる。
    private void DrawBeam()
    {
        if (NovaBeamTile.Smooth) { DrawSmoothBeam(); return; }
        var dir = Dir;
        var perp = new Vector2(-dir.y, dir.x);
        var tile = NovaBeamTile.TileWorldSize;
        var half = beamSize * 0.5f;
        var used = new List<Vector2Int>();
        for (var t = 0f; t <= reach + tile; t += tile * 0.25f)
        {
            for (var k = -1; k <= 1; k++)
            {
                var p = dir * Mathf.Min(t, reach) + perp * (half * k);
                var cell = new Vector2Int(Mathf.FloorToInt(p.x / tile), Mathf.FloorToInt(p.y / tile));
                if (!used.Contains(cell)) used.Add(cell);
            }
        }
        var index = 1;
        foreach (var cell in used.OrderBy(c => Vector2.Dot(((Vector2)c + Vector2.one * 0.5f) * tile, dir)))
        {
            if (index >= tiles.Count) break;
            var art = NovaBeamTile.BuildTile(cell, tile, dir, perp, half, BeamStart, reach);
            if (art == null) continue;
            tiles[index].ShowBeam(art);
            tiles[index].MoveTo(anchor + ((Vector2)cell + Vector2.one * 0.5f) * tile);
            index++;
        }
        for (; index < tiles.Count; index++) tiles[index].Park();
    }

    // なめらかなビーム: ふちの無いフォントの「-」をビームの向きに回し、少しずつ重ねて並べる
    private void DrawSmoothBeam()
    {
        var points = SmoothBeamPoints(reach);
        var count = points.Count;
        NovaBeamTile.ShowBeamAll(tiles.Skip(1).Take(count), NovaBeamTile.BarName(angle), true);
        for (var i = 0; i < count; i++) tiles[i + 1].MoveTo(points[i]);
        for (var i = count + 1; i < tiles.Count; i++) tiles[i].Park();
    }

    private List<Vector2> SmoothBeamPoints(float reach)
    {
        var dir = Dir;
        var bar = NovaBeamTile.BarLength;
        var span = reach - BeamStart;
        var count = span <= bar ? 1 : Mathf.CeilToInt((span - bar) / (bar * BarStep)) + 1;
        count = Mathf.Min(count, tiles.Count - 1);
        var first = BeamStart + bar * 0.5f;
        // いつも当たる所の端まで描く。棒の数が足りない時 (壁を抜ける長いビームなど) は間隔を広げて並べる
        // (前は隙間を作らないよう届くところまでにしていたが、MOD の無い人にはビームが途中で切れて見え、当たる所と違って見えた。2026-12-16)
        var last = Mathf.Max(first, reach - bar * 0.5f);
        var points = new List<Vector2>();
        for (var i = 0; i < count; i++)
        {
            var t = count == 1 ? first : Mathf.Lerp(first, last, i / (float)(count - 1));
            points.Add(anchor + dir * t);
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

// ノヴァのビームの絵を貼るダミー(0 番は照準の★)。使わない時は、マップの外へ置いておく。
// 文字そのものは透明にして、後ろの塗り(mark)だけでマス目を塗る(文字だと黒いふちが付いて、つなぎ目が見えてしまうため)。
// CNO (Core.CustomNetObject) の名前の絵で描く。なめらかなビームの棒はどれも同じ絵なので、まとめて 1 つの包みで送る。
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

public sealed class NovaBeamTile
{
    public enum Style { Hidden, Guide, Locked, Beam, Flash }

    // 絵 1 枚のマス目の数(縦横)。名前の長さの上限に収まる大きさにしている
    public const int Grid = 10;
    private const string BeamColor = "#7FEFFFFF";
    private const string Cell = "■";
    private const string TilePrefix = "<line-height=1em><mspace=1em><alpha=#00>";
    // 塗りの濃さは、mark を始めた時の文字の濃さまでしか出ないので、mark の前だけ文字を不透明に戻す
    private const string MarkOpen = "<alpha=#FF><mark=" + BeamColor + "><alpha=#00>";
    // 体の色 (ビームの水色に近いシアン)。体は画面の外にある
    private const byte BodyColor = 10;

    private static readonly Vector2 ParkPos = new(50f, 50f);

    // 1 マスの大きさ(ワールドの長さ)と、それを出す文字の大きさ
    private static float pixel = 0.3f;
    private static int sizePercent = 125;
    // 文字 1 文字(1em)が、100% の時にワールドでどれくらいの長さか。ホストの画面で測って決める(測れない時の目安)
    private static float emAt100 = 0.25f;
    // 絵の真ん中が CNO の位置からどれだけずれているか。ホストの手元では文字の形を測れない (名前の欄に置いても範囲が変わらない) ので、
    // 本編の客の画面に CNO を 1 体置いて測った値 (2026-11-10 実機)。照準の 500% の★は CNO の位置が真ん中、
    // ビームの太さ 1.25 の棒は真ん中が 0.86 下 (棒の文字のずれはフォントの数値から足すので、ここはそれを引いた分)
    private static Vector2 tileOffset = new(0f, 0.07f);
    private static Vector2 guideOffset = Vector2.zero;
    private static bool measured;

    public static float TileWorldSize => pixel * Grid;

    private readonly TownOfHostL.Core.CustomNetObject cno;
    private Style style = Style.Hidden;
    private bool beamSmooth;

    // ===== なめらかなビーム用 =====
    // ゲームに入っている、ふち(黒い外枠)の無いフォントを探して、その「-」を回して使う。見つからない時はマス目で描く
    // 横長の文字のうち、太さに対していちばん長い物を使う。長いほど少ないダミーでビームが届く。
    // Barlow-Black (文字が決まったフォント) には「—」が無く、「_」が「-」の 1.7 倍ほど長い (2026-12-12 実機)
    private static readonly char[] BarChars = { '\u2014', '_', '\u2013', '-' };
    // 棒の文字の真ん中の、文字の並びの基準線からの高さ (em)。大きさの違う文字 (芯) の高さを揃えるのに使う
    private static float barCenterEm = 0.3f;
    private static string barText = "-";
    private static readonly string[] SmoothFonts = { "Barlow-Black SDF", "Barlow-ExtraBold SDF", "Barlow-Bold SDF", "Barlow-Regular SDF" };
    private static string smoothFont;
    private static int barSize = 100;
    // 名前の文字の大きさと、「-」の幅 (em)。棒の絵を絶対値の大きさで書くのに使う
    private static float nameFontSize = 2.25f;
    private static float barWidthEm = 0.45f;
    private static Vector2 barShift;
    // 重ねた棒は、向きに関係なく右へずれて見えた (左向き・右向きで撃って実測、2026-12-12。「-」で 0.9・「_」で 1.15)。行の並びは回らないので、横にだけ戻す
    private const float BarFixX = 1.15f;
    private static float setupBeamSize = 1.25f;
    // 実際の画面で測った補正。棒は計算より 1.14 倍くらい長く見え、0.15 くらい下に出ていた (長さは 2026-11-10 実機で 3.23)
    private const float BarLengthFix = 1.14f;
    private const float BarRaise = 0.15f;
    public static bool Smooth => smoothFont != null;
    public static float BarLength { get; private set; } = 1f;

    // 棒の絵: 本家 (SuperNewRoles) の波動砲のビームのように、青いふち・水色の帯・白い芯を重ねる。どれも同じフォントの「-」を回した物。
    // - 1 行に並べ、space と voffset で 1 文字ずつ置き場をずらす。文字は自分の真ん中で回るので、真ん中を向きに合わせてずらせば回しても重なる
    // - ふちは帯と同じ大きさの「-」2 つを、向きに直角に少しずらして帯の後ろに置く (長さは帯と同じで、帯より少し太く見える)
    // - 芯は半分の大きさの「-」2 つを向きに沿って並べる (長さは帯と同じで、太さが半分)
    // - 文字の升は mspace で 1em に決め、文字は升の真ん中に来る。mspace と space の em はその時の大きさで数えるので、大きさを変えた後に書く
    // - 大きさは絶対値で書く。CNO が絵を下げる分は「<size=数><voffset=数em>」の組に足される
    // 細いフォント (Barlow-Regular) を重ねると撃った後にゲームが 10 秒ほど止まって切断された (2026-12-12) ので、太いフォントだけを使う
    private const float FringeShift = 0.035f;
    private const string FringeColor = "#39F9";
    private const string BandColor = "#8EF";
    public static string BarName(float angle)
    {
        var rot = Mathf.RoundToInt(Mathf.DeltaAngle(0f, angle));
        var rad = rot * Mathf.Deg2Rad;
        float dx = Mathf.Cos(rad), dy = Mathf.Sin(rad);
        float px = -dy * FringeShift, py = dx * FringeShift;
        var size = Num(barSize / 100f * nameFontSize);
        var half = Num(barSize / 200f * nameFontSize);
        var sb = new StringBuilder($"<font=\"{smoothFont}\"><rotate={rot}>");
        sb.Append($"<size={size}><voffset={Num(py)}em><mspace=1em><space={Num(px)}em><{FringeColor}>{barText}<space={Num(-1f - px)}em>");
        sb.Append($"<size={size}><voffset={Num(-py)}em><space={Num(-px)}em>{barText}<space={Num(-1f + px)}em>");
        sb.Append($"<size={size}><voffset=0em><{BandColor}>{barText}");
        // 芯 2 つの升の左端 (帯の em。帯の升は 0〜1 で、真ん中は 0.5)。今のペンは 1
        float pen = 1f;
        for (var i = 0; i < 2; i++)
        {
            float sgn = i == 0 ? -1f : 1f;
            // 芯 2 つは少し重ねて、真ん中に切れ目を作らない
            float qx = sgn * dx * barWidthEm * 0.22f, qy = sgn * dy * barWidthEm * 0.22f;
            float left = 0.5f + qx - 0.25f;
            sb.Append($"<size={half}><voffset={Num(barCenterEm + 2f * qy)}em>");
            if (i == 0) sb.Append("<mspace=1em><#FFF>");
            sb.Append($"<space={Num((left - pen) * 2f)}em>{barText}");
            pen = left + 0.5f;
        }
        sb.Append($"<space={Num((1f - pen) * 2f)}em>");
        return sb.ToString();
    }

    private static string Num(float v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    private static void FindSmoothFont()
    {
        var basePath = "Fonts & Materials/";
        try
        {
            var path = TMPro.TMP_Settings.defaultFontAssetPath;
            if (!string.IsNullOrEmpty(path)) basePath = path;
        }
        catch { }
        foreach (var name in SmoothFonts)
        {
            try
            {
                var font = Resources.Load(basePath + name, Il2CppInterop.Runtime.Il2CppType.Of<TMPro.TMP_FontAsset>())?.TryCast<TMPro.TMP_FontAsset>();
                if (font == null) continue;
                var mat = font.material;
                var outline = mat != null && mat.HasProperty("_OutlineWidth") ? mat.GetFloat("_OutlineWidth") : 0f;
                if (outline > 0.01f) continue;
                TMPro.TMP_Character ch = null;
                var best = 0f;
                foreach (var c in BarChars)
                {
                    // 後から文字を足すフォントでは、使われるまで表に無いことがあるので、無ければ足してみる
                    if (!font.characterLookupTable.ContainsKey(c)) font.HasCharacter(c, false, true);
                    if (!font.characterLookupTable.TryGetValue(c, out var found) || found?.glyph == null) continue;
                    var gm = found.glyph.metrics;
                    if (gm.width <= 0f || gm.height <= 0f || gm.width / gm.height <= best) continue;
                    best = gm.width / gm.height;
                    ch = found;
                    barText = c.ToString();
                }
                if (ch == null) continue;
                var m = ch.glyph.metrics;
                var face = font.faceInfo;
                // フォントの数値を、1em あたりの長さに直す
                var unit = face.scale / face.pointSize;
                var width = m.width * unit;
                var height = m.height * unit;
                if (width <= 0f || height <= 0f) continue;
                barWidthEm = width;
                barCenterEm = (m.horizontalBearingY - m.height * 0.5f) * unit;
                // 「-」の高さがビームの太さになる大きさ
                barSize = Mathf.Clamp(Mathf.RoundToInt(setupBeamSize / height / emAt100 * 100f), 50, 20000);
                var em = emAt100 * barSize / 100f;
                BarLength = width * em * BarLengthFix;
                // 文字の真ん中が、名前の行の真ん中からどれだけずれるか(文字は自分の真ん中で回るので、回しても同じ)
                var centerX = (m.horizontalBearingX + m.width * 0.5f - m.horizontalAdvance * 0.5f) * unit;
                var centerY = (m.horizontalBearingY - m.height * 0.5f) * unit - (face.ascentLine + face.descentLine) * 0.5f * unit;
                barShift = new Vector2(centerX, centerY) * em - new Vector2(0f, BarRaise) + new Vector2(BarFixX, 0f);
                smoothFont = name;
                Logger.Info($"なめらかなビーム: {name} 棒={barText} 高さ={barCenterEm:F2} 文字={barSize}% 長さ={BarLength:F2} 文字のずれ={barShift}", "Nova");
                return;
            }
            catch (System.Exception e) { Logger.Warn($"{name} を使えませんでした: {e.Message}", "Nova"); }
        }
        Logger.Info("ふちの無いフォントが見つからないので、ビームはマス目で描きます", "Nova");
    }

    public NovaBeamTile()
    {
        cno = NovaDummies.Create("", ParkPos, BodyColor);
        // MOD を入れている人とホストは自前の演出でビームを描くので、CNO は隠す
        if (cno != null) cno.Spawned = c => { if (ClientEffects.BeamOn) ClientEffects.HideDummy(c.NetId); };
    }

    // ビームの太さに合わせて、1 マスの大きさを決め、ホストの画面で文字の大きさを測る
    public static void SetupPixel(float beamSize)
    {
        setupBeamSize = beamSize;
        pixel = Mathf.Max(0.12f, beamSize / 4f);
        sizePercent = Mathf.Clamp(Mathf.RoundToInt(pixel / emAt100 * 100f), 20, 2000);
        if (!measured) Measure();
    }

    public string GuideColor = "#FFFFFF";
    // 照準はドット絵の丸い照準 (c 輪・w 真ん中の十字)。向きを決める前は自分の色、決めた後は赤くなって脈打つ。
    // 前の★と同じ高さになるよう、絵全体を下げる (2026-12-12 実機で合わせた)
    private static readonly string[] GuideGrid =
    {
        "..ccc..",
        ".c...c.",
        "c..w..c",
        "c.www.c",
        "c..w..c",
        ".c...c.",
        "..ccc..",
    };
    private const string GuidePixel = "2.4";
    private const float GuideLift = -2.6f;
    internal static string GuideName(bool locked, string color, bool alt = false)
        => TownOfHostL.Core.PixelArt.Build(GuideGrid, c => c == 'w'
            ? (locked && !alt ? "#F68" : "#FFF")
            : (locked ? (alt ? "#F6A" : "#F24") : color), GuidePixel, GuideLift);

    // 文字の大きさは、ホストの名前の文字で測る (並べた時の幅は、文字の形を作らなくても出る)
    private static void Measure()
    {
        try
        {
            var source = PlayerControl.LocalPlayer?.cosmetics?.nameText;
            if (source == null) return;
            var scale = Mathf.Abs(source.transform.lossyScale.x);
            if (source.fontSize > 0.01f) nameFontSize = source.fontSize;
            var row = string.Concat(Enumerable.Repeat(Cell, Grid));
            var width = source.GetPreferredValues($"{TilePrefix}{row}").x * scale;
            if (width > 0.01f) emAt100 = width / Grid;
            sizePercent = Mathf.Clamp(Mathf.RoundToInt(pixel / emAt100 * 100f), 20, 2000);
            pixel = emAt100 * sizePercent / 100f;
            measured = true;
            FindSmoothFont();
            Logger.Info($"ビームのマス目: 1em={emAt100:F3} 1マス={pixel:F3} 文字={sizePercent}%", "Nova");
        }
        catch (System.Exception e) { Logger.Warn($"ビームの大きさを測れませんでした: {e.Message}", "Nova"); }
    }

    // マス目の絵を作る。マスの真ん中がビームの帯の中にあれば塗る。何も塗らない絵は null
    public static string BuildTile(Vector2Int cell, float tile, Vector2 dir, Vector2 perp, float half, float start, float length)
    {
        var sb = new StringBuilder($"<size={sizePercent}%>{TilePrefix}");
        var any = false;
        for (var r = 0; r < Grid; r++)
        {
            int first = -1, last = -1;
            for (var c = 0; c < Grid; c++)
            {
                var p = new Vector2(cell.x * tile + (c + 0.5f) * pixel, cell.y * tile + tile - (r + 0.5f) * pixel);
                var along = Vector2.Dot(p, dir);
                if (along < start || along > length) continue;
                if (Mathf.Abs(Vector2.Dot(p, perp)) > half) continue;
                if (first < 0) first = c;
                last = c;
            }
            if (first < 0) sb.Append(string.Concat(Enumerable.Repeat(Cell, Grid)));
            else
            {
                any = true;
                sb.Append(string.Concat(Enumerable.Repeat(Cell, first)));
                sb.Append(MarkOpen).Append(string.Concat(Enumerable.Repeat(Cell, last - first + 1))).Append("</mark>");
                sb.Append(string.Concat(Enumerable.Repeat(Cell, Grid - 1 - last)));
            }
            if (r < Grid - 1) sb.Append('\n');
        }
        return any ? sb.Append("</size>").ToString() : null;
    }

    // 砲口の光: 白い芯と水色の光の筋の星
    private static readonly string[] FlashGrid =
    {
        "...c...",
        "c..c..c",
        ".cwwwc.",
        "ccwwwcc",
        ".cwwwc.",
        "c..c..c",
        "...c...",
    };
    private static string flashName;
    private static string FlashName => flashName ??= TownOfHostL.Core.PixelArt.Build(FlashGrid, c => c == 'w' ? "#FFF" : "#7EF", GuidePixel, GuideLift);

    // 砲口の光を point に出す
    public void ShowFlash(Vector2 point)
    {
        style = Style.Flash;
        cno?.ChangeSprite(FlashName);
        MoveTo(point);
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

    // マス目のビーム (1 枚ずつ違う絵)
    public void ShowBeam(string art, bool smooth = false)
    {
        beamSmooth = smooth;
        style = Style.Beam;
        cno?.ChangeSprite(art ?? "");
    }

    // なめらかなビームの棒 (どれも同じ絵) をまとめて変える
    public static void ShowBeamAll(IEnumerable<NovaBeamTile> tiles, string art, bool smooth)
    {
        var list = tiles.ToList();
        foreach (var t in list) { t.beamSmooth = smooth; t.style = Style.Beam; }
        TownOfHostL.Core.CustomNetObject.ChangeSpriteAll(list.Where(t => t.cno != null).Select(t => t.cno), art ?? "");
    }

    // 絵の真ん中が、point に来るように置く
    public void MoveTo(Vector2 point)
    {
        if (cno == null) return;
        var offset = style != Style.Beam ? guideOffset : beamSmooth ? tileOffset + barShift : tileOffset;
        var wanted = point - offset;
        if (Vector2.Distance(cno.Position, wanted) < 0.01f) return;
        cno.MoveTo(wanted);
    }

    // 次に棒の真ん中を point へ出す用意をする
    public void PrepareBar(Vector2 point) => cno?.PrepareAt(point - tileOffset - barShift);

    // マップの外へ置く (絵はそのまま。次に使う時に変える)
    public void Park()
    {
        style = Style.Hidden;
        if (cno == null || Vector2.Distance(cno.Position, ParkPos) < 0.02f) return;
        cno.MoveTo(ParkPos);
    }

    public void Remove() => cno?.Despawn();
}

// ノヴァの大砲 (本家 SuperNewRoles の星砲の見た目: 白い筒に黒い帯・水色のふち・砲口に十字の羽)。
// CNO の名前のドット絵で描き、撃つ向きに合わせて絵ごと回す (回した絵をマス目に取り直す)。MOD を入れていない人にも見える。
// 名前の絵は 600 バイトまでなので、回した絵を上から何行かずつに分けて最大 3 体の CNO に貼る。
// 3 体は同じ場所に置き、行の高さだけ lift でずらして 1 枚の絵に見せる。
// CNO の絵の包みは全体で 0.2 秒に 1 回しか送れないので、向きは 15 度ごとにまとめ、変わった時だけ描き直す。
public sealed class NovaCannon
{
    public enum Glow { Dim, Charge, Ready, Locked, Fire, Cool }

    // 右向き (撃つ向き = 右)。W 白い筒・K 黒い帯と羽・C 水色のふち・M 砲口の光
    private static readonly string[] Shape =
    {
        "............K...",
        "CCCCCCCCCCC.KK..",
        "WWKWWWWWKWWWKK.K",
        "WWKWWWWWKWWWWMKK",
        "WWKWWWWWKWWWKK.K",
        "CCCCCCCCCCC.KK..",
        "............K...",
    };
    // 下げ方は照準で実機に合わせた値 (em なので、大きさを変えても同じ割合で下がる)
    private const string Size = "1.6";
    private const float Lift = -2.6f;
    /// <summary>ドット 1 つのワールドでの長さ (大きさ 1 につき約 0.052。2026-12-14 実機で、大きさ 2.4 の 1 点が 0.125 だった)</summary>
    public const float PixelWorld = 1.6f * 0.052f;
    /// <summary>筒の長さ (ワールド)</summary>
    public static float Length => Shape[0].Length * PixelWorld;
    private const int MaxParts = 3;
    // CNO が送る時に行ごとの下げる量を書き足すので、600 より少し小さくしておく
    private const int PartBytes = 550;
    private const int AngleStep = 15;
    private const byte BodyColor = 7;
    private static readonly Vector2 ParkPos = new(50f, 46f);

    private readonly List<TownOfHostL.Core.CustomNetObject> parts = new();
    private static readonly Dictionary<(int, Glow), string[]> cache = new();
    private int shownAngle = int.MinValue;
    private Glow shownGlow;
    private Vector2 shownAt;
    private bool parked = true;

    public NovaCannon()
    {
        for (var i = 0; i < MaxParts; i++)
        {
            var c = NovaDummies.Create("", ParkPos, BodyColor);
            if (c != null) parts.Add(c);
        }
    }

    public static int Quantize(float angle) => ((Mathf.RoundToInt(angle / AngleStep) * AngleStep) % 360 + 360) % 360;

    /// <summary>筒の真ん中を center に置き、angle (度・0 が右) へ向ける</summary>
    public void Show(Vector2 center, float angle, Glow glow)
    {
        if (parts.Count == 0) return;
        var q = Quantize(angle);
        if (parked || q != shownAngle || glow != shownGlow)
        {
            var arts = Art(q, glow);
            for (var i = 0; i < parts.Count; i++)
                if (i < arts.Length) parts[i].ChangeSprite(arts[i]);
            shownAngle = q;
            shownGlow = glow;
            if (parked || Vector2.Distance(shownAt, center) > 0.01f)
                for (var i = 0; i < parts.Count; i++) parts[i].MoveTo(i < arts.Length ? center : ParkPos);
            else
                for (var i = arts.Length; i < parts.Count; i++) parts[i].MoveTo(ParkPos);
            shownAt = center;
            parked = false;
            return;
        }
        if (Vector2.Distance(shownAt, center) < 0.01f) return;
        var used = Art(q, glow).Length;
        for (var i = 0; i < used && i < parts.Count; i++) parts[i].MoveTo(center);
        shownAt = center;
    }

    public void Park()
    {
        if (parked) return;
        parked = true;
        foreach (var p in parts) p.MoveTo(ParkPos);
    }

    public void Remove()
    {
        foreach (var p in parts) p.Despawn();
        parts.Clear();
    }

    private static string Paint(char c, Glow glow) => c switch
    {
        'W' => glow == Glow.Cool ? "#BBB" : "#FFF",
        'K' => "#234",
        'C' => glow switch
        {
            Glow.Locked => "#F46",
            Glow.Fire => "#FFF",
            Glow.Cool => "#689",
            _ => "#5EF",
        },
        _ => glow switch // 砲口の光
        {
            Glow.Dim => "#345",
            Glow.Charge => "#5EF",
            Glow.Ready => "#FFF",
            Glow.Locked => "#F24",
            Glow.Fire => "#FFF",
            _ => "#555",
        },
    };

    // 回した絵を、上から 550 バイトに収まる行ずつに分けて組む
    private static string[] Art(int angle, Glow glow)
    {
        if (cache.TryGetValue((angle, glow), out var hit)) return hit;
        var rows = Raster(angle);
        var list = new List<string>();
        var mid = (rows.Count - 1) / 2f;
        var a = 0;
        while (a < rows.Count && list.Count < MaxParts)
        {
            string best = null;
            var bestEnd = a;
            for (var b = a; b < rows.Count; b++)
            {
                var lift = Lift + (mid - (a + b) / 2f) * TownOfHostL.Core.PixelArt.Pixel;
                var s = TownOfHostL.Core.PixelArt.Build(rows.GetRange(a, b - a + 1).ToArray(), c => Paint(c, glow), Size, lift);
                if (Encoding.UTF8.GetByteCount(s) > PartBytes) break;
                best = s;
                bestEnd = b;
            }
            if (best == null) break;
            list.Add(best);
            a = bestEnd + 1;
        }
        var arts = list.ToArray();
        cache[(angle, glow)] = arts;
        return arts;
    }

    // 右向きの絵を angle 度回して、マス目に取り直す (マスの真ん中が元の絵のどの点に当たるかを見る)
    private static List<string> Raster(int angle)
    {
        int w = Shape[0].Length, h = Shape.Length;
        float cx = (w - 1) / 2f, cy = (h - 1) / 2f;
        float ox = w % 2 == 0 ? 0.5f : 0f, oy = h % 2 == 0 ? 0.5f : 0f;
        float rad = angle * Mathf.Deg2Rad, ca = Mathf.Cos(rad), sa = Mathf.Sin(rad);
        var r = Mathf.CeilToInt(Mathf.Sqrt(w * w + h * h) / 2f) + 1;
        var rows = new List<string>();
        var sb = new StringBuilder();
        for (var y = r; y >= -r; y--)
        {
            sb.Clear();
            for (var x = -r; x <= r; x++)
            {
                float px = x + ox, py = y - oy;
                float u = px * ca + py * sa, v = -px * sa + py * ca;
                int i = Mathf.FloorToInt(cx + u + 0.5f), j = Mathf.FloorToInt(cy - v + 0.5f);
                sb.Append(i >= 0 && i < w && j >= 0 && j < h ? Shape[j][i] : '.');
            }
            rows.Add(sb.ToString());
        }
        // 上下の空の行は、上と下で同じ数だけ落とす (真ん中の行を変えない)
        while (rows.Count > 2 && rows[0].Trim('.').Length == 0 && rows[^1].Trim('.').Length == 0)
        {
            rows.RemoveAt(rows.Count - 1);
            rows.RemoveAt(0);
        }
        return rows;
    }
}
