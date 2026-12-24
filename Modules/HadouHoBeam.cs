using System;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;
using Cno = TownOfHostL.Core.CustomNetObject;

namespace TownOfHostL.Modules;

/// <summary>
/// 波動砲系 (波動砲・シェリフ波動砲・ジャッカル波動砲) のためとビームを、CNO の名前の絵で描く。
/// 一発ごとに 3 体を出す: 撃ち手の前に置く光の玉のゲート (撃っている間は砲台)、ゲートから伸びる線 (発射の 1 秒前から予告、撃つとビーム)、
/// ビームを走る輪 (撃つまでは何も描かない)。見た目は本家 (SuperNewRoles) の波動砲に合わせた: 黒い砲台、砲口に育つ青いふちの白い玉と
/// 吸い込まれる光の粒、先のとがった青いふちのビーム、ビームをくぐって遠ざかる輪。絵の組み方は <see cref="Core.VectorArt"/>。
/// 撃ち終わり・会議・死亡で消す。ための間は撃ち手の足元に医務室のスキャンの輪を出す (本編の SetScanner の電文。素の客の画面にも、「タスクの見た目」が OFF の試合でも出る)。
///
/// 撃つ向きは、ため始めまでにホストへ届いた位置の左右の動きで決め、ための間は変えない。客の体の向き (FlipX) は
/// ホストへ送られず、ホストの手元の向きは動けないため中には変わらないので、FlipX で決めると客の見ている向きと逆へ撃つことがある。
/// CNO は出してよい時 (イントロ明け 13 秒・会議明け 10 秒の後) まで待ってから出るので、呼ぶ側は <see cref="Ready"/> まで撃たない。
/// ただし <see cref="MaxWait"/> を過ぎても出ない時は、ためが終わらないまま固まらないよう撃たせる。
/// 作るのはホストだけ。客の手元では何もしない。
///
/// ゲートは撃ち手の前 1.5・上 0.3。ビームはゲートから <see cref="BeamLength"/> の長さで伸びる。
/// 絵の前後は CNO の高さで決まる (低い方が手前) ので、線・輪の CNO は少し上に置き、絵をその分だけ下げて描く。
/// CNO の体は画面の外にある (Core.CustomNetObject)。
/// </summary>
public sealed class HadouHoBeam
{
    private const float GateForward = 1.5f, GateUp = 0.3f;
    // 絵を替える間隔 (CNO の絵の切り替えは全体で 0.2 秒に 1 回なので、それより長く)
    // 絵を替える間隔。名前の書き換えが多いと公式部屋で落ちるので、0.3 秒から延ばした (2026-12-12)
    private const float PulseGap = 0.6f;
    private const byte BodyColor = 10; // シアン (体は画面の外)
    /// <summary>ふつうのビームの太さ (太さ 2 × 30)。</summary>
    public const int NormalSize = 60;
    /// <summary>超波動砲の太さ (太さ 4 × 30)。</summary>
    public const int SuperSize = 120;
    /// <summary>波動砲 (インポスター) の予告の大きさ。シェリフとジャッカルはビームと同じ大きさ。</summary>
    public const int SmallWarningSize = 16;
    // 撃つ何秒前から予告を出すか
    private const float WarningLead = 1f;
    // 会議明けの 10 秒と、ほかの CNO の順番待ちを見込んだ上限
    private const float MaxWait = 15f;
    // 向きを変える逆向きの動き: 1 フレーム MinStep 以上の逆向きの動きが TurnFrames 回以上 (間に MinStep 以上前へ戻らずに) 続き、
    // 一番進んだ地点から合わせて TurnDistance 以上戻った時。ホストに届く位置の揺れ (2026-11-09 実機で測定):
    // 止まった後に 1 フレーム 0.014 ほど逆へ数フレーム戻る (合わせて 0.04 ほど)・歩き終わりや歩く途中に 1 フレームだけ 0.05〜0.10 逆へ跳ぶ。
    // いちばん短い入力は 1 フレーム 0.03〜0.04 を 3〜4 フレーム続けて動く (合わせて 0.09〜0.15)。
    private const float MinStep = 0.02f, TurnDistance = 0.06f;
    private const int TurnFrames = 2;
    // ボタンを押した時、背中側のこの距離に壁や物があれば、向きを決める段を挟む。その段の長さ
    private const float WallProbe = 0.15f;
    // 壁の向きが背中側からどれだけずれていても数えるか (内積。0.5 = 60 度まで)
    private const float BackDot = 0.5f;
    private const float DirectionCheckTime = 1f;
    // 1 フレームでこれより動いたら、歩きではなく飛び (ベント・テレポート) として向きに数えない
    private const float JumpDistance = 1.5f;
    // ボタンを押してからためを始めるまで、向きを決め続ける秒数。ホストは客の動きを少し遅れて再生するので、振り向いてすぐ押すと、
    // 振り向いた動きがまだ届いていない (または受け取っても再生の待ち行列に残っている) まま向きが決まり、客の見ている向きと逆へ撃っていた
    private const float SettleTime = 0.35f;

    private readonly PlayerControl owner;
    // MOD を入れている人とホストが自前の演出 (ClientEffects) でビームを描く役職か
    private readonly bool drawnByClientEffects;
    // 選んだ見た目 (ため始めに決める)。元の見た目でない時は、MOD を入れている人にも CNO の絵を見せる
    private ArtStyles.HadouHoStyle look;
    private bool OwnDraw => drawnByClientEffects && look == ArtStyles.HadouHoStyle.Cannon;
    // gate: 砲口の光の玉 (撃っている間は砲台)、line: 予告とビーム、ring: ビームを走る輪
    private Cno gate, line, ring;
    private Tint tint = Tint.From(DefaultColor);
    private int gateFrame, ringFrame, beamSize;
    private uint hiddenRing;
    private bool facingLeft;
    private bool warned;
    // ための長さ (最初に Charging が呼ばれた時の残り)
    private float chargeTotal;
    private bool warnAlt;
    private float nextPulseAt;
    private int warningSize;
    private uint hiddenGate, hiddenLine;
    private float chargeStartedAt;
    // 途中で消えた CNO を出し直すのは、この間隔を空けてから (消える原因が続く時に spawn を繰り返さない)
    private const float RecreateGap = 0.5f;
    private float nextRecreateAt;
    // 今の向きで一番進んだ x と、前のフレームの位置
    private float extremeX;
    private Vector2 lastPos;
    private int reverseFrames;
    // 撃っている間のビームの揺れ (End K not と同じ: 速さの違う 2 本の sin を足して上下に揺らす。送るのは CNO の間引きで 10Hz)
    private const float ShakePerThickness = 0.12f * 0.2f;
    private bool firing;
    private float shakeOffset, shakeAmp;
    private Action pendingStart;
    private float pendingUntil;
    // 壁の無い時の短い待ち (知らせの文は出さない)
    private Action settleStart;
    private float settleUntil;
    // 撃ち手の足元にスキャンの輪を出しているか (出す・止めるの電文を重ねて送らない)
    private bool scanning;

    /// <summary>ゲートと線が客の画面に出ている (ため・発射の知らせの文が要らない)。</summary>
    public bool Shown => gate != null && line != null && gate.IsLive && line.IsLive;
    private bool wasShown;

    /// <summary>向きを決める段の途中 (ボタンは押されたが、まだためていない)。</summary>
    public bool Pending => pendingStart != null;
    /// <summary>ボタンを押してから、まだためを始めていない (短い待ちも含む)。この間の押し直しは受け付けない。</summary>
    public bool Busy => pendingStart != null || settleStart != null;
    private bool tracking;

    /// <summary>撃つ向き。ため始めに固定される。</summary>
    public bool FacingLeft => facingLeft;

    public HadouHoBeam(PlayerControl owner, bool drawnByClientEffects)
    {
        this.owner = owner;
        this.drawnByClientEffects = drawnByClientEffects;
    }

    /// <summary>撃ってよいか: ゲートと線が客の画面に出た、CNO を使っていない、または待ちの上限を過ぎた。</summary>
    public bool Ready => gate == null
        || (gate.IsLive && (line == null || line.IsLive))
        || Time.realtimeSinceStartup - chargeStartedAt >= MaxWait;

    /// <summary>
    /// ためていない間、ホストの毎 fixed update で呼ぶ。届いた位置の左右の動きから撃つ向きを決める。
    /// 今の向きで一番進んだ地点から、逆へ <see cref="TurnDistance"/> 以上戻ったら向きを変える。
    /// </summary>
    public void TrackDirection()
    {
        if (owner == null) return;
        // ホスト自身の向きは手元の体の向きがそのまま本人の向き
        if (owner.AmOwner)
        {
            if (owner.cosmetics != null) facingLeft = owner.cosmetics.FlipX;
            return;
        }
        var pos = owner.GetTruePosition();
        if (!tracking)
        {
            facingLeft = owner.cosmetics != null && owner.cosmetics.FlipX;
            tracking = true;
            extremeX = pos.x;
            lastPos = pos;
            reverseFrames = 0;
            return;
        }
        Step(ref facingLeft, ref extremeX, ref lastPos, ref reverseFrames, pos);
    }

    private static void Step(ref bool left, ref float extreme, ref Vector2 last, ref int reverse, Vector2 pos)
    {
        if ((pos - last).sqrMagnitude > JumpDistance * JumpDistance)
        {
            extreme = pos.x;
            last = pos;
            reverse = 0;
            return;
        }
        float step = pos.x - last.x;
        last = pos;
        bool forward = left ? step < 0f : step > 0f;
        if (forward)
        {
            if (Mathf.Abs(step) >= MinStep) reverse = 0;
            if (left ? pos.x < extreme : pos.x > extreme) extreme = pos.x;
            return;
        }
        if (Mathf.Abs(step) < MinStep) return;
        reverse++;
        if (reverse < TurnFrames || Mathf.Abs(pos.x - extreme) < TurnDistance) return;
        left = !left;
        extreme = pos.x;
        reverse = 0;
    }

    // 受け取ったがまだ再生していない位置 (本編の incomingPosQueue) まで先に読んで、向きを決める。
    // 再生の途中の状態は書き換えない (書き換えると、続きの再生で古い位置へ戻る動きを逆向きと数える)
    private void CatchUp()
    {
        if (owner == null || owner.AmOwner || !tracking || owner.NetTransform == null) return;
        var queue = owner.NetTransform.incomingPosQueue;
        if (queue == null || queue.Count == 0) return;
        // 待ち行列の位置は体の位置。足元の位置 (GetTruePosition) との差を足して揃える
        var offset = owner.GetTruePosition() - (Vector2)owner.transform.position;
        bool left = facingLeft;
        float extreme = extremeX;
        var last = lastPos;
        int reverse = reverseFrames;
        foreach (var p in queue.ToArray()) Step(ref left, ref extreme, ref last, ref reverse, p + offset);
        facingLeft = left;
    }

    /// <summary>
    /// ボタンを押した時に呼ぶ。背中側に壁や物が接していれば、その場でそちらへ向き直ってもホストへ届かない
    /// (位置が動かない) ので、<see cref="DirectionCheckTime"/> 秒は動けるまま向きを決めさせ、その後で <paramref name="startCharge"/> を呼ぶ。
    /// 壁が無くても、遅れて届く動きを待つため <see cref="SettleTime"/> 秒おいてから <paramref name="startCharge"/> を呼ぶ (ホスト自身はすぐ呼ぶ)。
    /// 「動いて向きを決めて」の知らせが要る (壁がある) 時は true。呼ぶ側はためを始めない (ここで呼ぶ)。
    /// </summary>
    public bool WaitForDirection(Action startCharge)
    {
        // ホスト自身は手元の向きが本人の向きなので待たせない
        if (owner == null || owner.AmOwner) { startCharge(); return false; }
        if (BackToWall())
        {
            pendingStart = startCharge;
            pendingUntil = Time.realtimeSinceStartup + DirectionCheckTime;
            return true;
        }
        settleStart = startCharge;
        settleUntil = Time.realtimeSinceStartup + SettleTime;
        return false;
    }

    // 背中側に、プレイヤーを止める物 (プレイヤーの層がぶつかる層の、すり抜けない当たり判定) が接しているか。
    // 足元の円の少し外までにある物のうち、一番近い点が背中側にある物だけを数える (床の縁に沿って滑っている時の上下の壁は数えない)。
    // 線 1 本では斜めの壁や足元から外れた物を拾えず、円を滑らせる調べ方 (CircleCast) はもう接している壁を数えない
    private bool BackToWall()
    {
        var self = owner.Collider;
        if (self == null) return false;
        float radius = self is CircleCollider2D circle ? circle.radius * Mathf.Abs(self.transform.lossyScale.x) : 0.2f;
        var back = facingLeft ? Vector2.right : Vector2.left;
        var center = owner.GetTruePosition();
        int mask = Platform.Physics2DCompat.LayerCollisionMask(self.gameObject.layer);
        foreach (var hit in Physics2D.OverlapCircleAll(center, radius + WallProbe, mask))
        {
            if (hit == null || hit.isTrigger || hit == self || hit.GetComponentInParent<PlayerControl>()) continue;
            var toWall = Platform.Physics2DCompat.ClosestPoint(hit, center) - center;
            if (toWall.sqrMagnitude < 1e-6f) continue;
            if (Vector2.Dot(toWall.normalized, back) >= BackDot) return true;
        }
        return false;
    }

    /// <summary>
    /// ためを始める (<paramref name="warningSize"/> が 0 なら撃つ前の予告を出さない)。<see cref="FacingLeft"/> の側にゲートを出し、撃ち終わるまで向きを変えない。
    /// <paramref name="colorHex"/> はためる光の色 ("#RRGGBB"。撃つビームの色にそろえる)。
    /// </summary>
    public void BeginCharge(int warningSize, string colorHex = DefaultColor)
    {
        End();
        look = ArtStyles.HadouHo;
        // ため中は動けないが、撃ち終わった後の最初の動きを古い位置から測らないよう測り直す
        tracking = false;
        if (owner == null) return;
        this.warningSize = warningSize;
        warned = false;
        chargeStartedAt = Time.realtimeSinceStartup;
        chargeTotal = 0f;
        gateFrame = 0;
        warnAlt = false;
        tint = Tint.From(colorHex);
        nextPulseAt = Time.realtimeSinceStartup + PulseGap;
        // CNO は 1 体ずつ、後に作った物から先に出る。輪は撃つまで何も描かないので最後に出るよう先に作り、玉を後に作る
        // (出すのに時間がかかるので、輪もため始めに作っておく)
        // hamo の★は、★と線の 2 体だけ
        ring = IsStar ? null : Cno.Create("", RingPosition(), BodyColor);
        line = Cno.Create("", LinePosition(), BodyColor);
        gate = Cno.Create(GateArtNow(0f, 0), GatePosition(), BodyColor);
        // 自前の演出で描く役職は、ClientEffects.Charge が砲台も出す
        if (!OwnDraw && !IsStar) Core.ChargeAura.Start(owner, 1f, Core.ChargeAura.Style.Cannon, facingLeft, hideFromModded: false);
        SetScanner(true);
    }

    /// <summary>ための間に毎 fixed update で呼ぶ。撃つ 1 秒前に予告を出す。途中で消えた CNO は出し直す。</summary>
    public void Charging(float remaining)
    {
        if (gate == null || owner == null) return;
        if ((gate.IsGone || line == null || line.IsGone) && Time.realtimeSinceStartup >= nextRecreateAt)
        {
            nextRecreateAt = Time.realtimeSinceStartup + RecreateGap;
            if (gate.IsGone) gate = Cno.Create(GateArtNow(Progress(remaining), gateFrame), GatePosition(), BodyColor);
            if (line == null || line.IsGone) line = Cno.Create(warned ? WarningArt() : "", LinePosition(), BodyColor);
            if (!IsStar && (ring == null || ring.IsGone)) ring = Cno.Create("", RingPosition(), BodyColor);
        }
        if (gate == null || line == null || gate.IsGone || line.IsGone) return;
        if (remaining > chargeTotal) chargeTotal = remaining;
        if (!warned && warningSize > 0 && remaining <= WarningLead)
        {
            warned = true;
            line.ChangeSprite(WarningArt());
        }
        // ★はためている間、変わらない
        if (IsStar || Time.realtimeSinceStartup < nextPulseAt) return;
        nextPulseAt = Time.realtimeSinceStartup + PulseGap;
        gateFrame++;
        // 絵の切り替えは全 CNO で 0.2 秒に 1 回なので、予告の間は玉と予告を交互に替える
        if (warned && (gateFrame & 1) == 0)
        {
            warnAlt = !warnAlt;
            line.ChangeSprite(WarningArt());
            return;
        }
        // 玉はため具合で大きくなり、まわりの光の粒が吸い込まれていく
        gate.ChangeSprite(GateArtNow(Progress(remaining), gateFrame));
    }

    private float Progress(float remaining) => chargeTotal <= 0.01f ? 0f : Mathf.Clamp01(1f - remaining / chargeTotal);

    private static string Num(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>波動砲 (本家 SuperNewRoles の波動砲と同じ水色)。</summary>
    public const string DefaultColor = "#55CCFF";

    // ビームの色から作る、絵の色 (3 桁の #RGB)。本家の波動砲の、白い芯・薄い帯・濃いふちの並びにそろえる
    private readonly struct Tint
    {
        public readonly string Edge, Band, Rim, Spark;
        private Tint(Color c)
        {
            Color.RGBToHSV(c, out float h, out float s, out float v);
            Edge = Core.VectorArt.Hex3(Color.HSVToRGB(h, Mathf.Min(1f, s + 0.35f), v));
            Rim = Core.VectorArt.Hex3(Color.HSVToRGB(h, Mathf.Min(1f, s + 0.35f), v * 0.85f));
            Band = Core.VectorArt.Hex3(Color.HSVToRGB(h, s * 0.38f, 1f));
            Spark = Core.VectorArt.Hex3(Color.HSVToRGB(h, s * 0.6f, 1f));
        }
        public static Tint From(string hex) => new(TownOfHostL.Platform.HtmlColor.TryParse(hex, out var c) ? c : new Color(0.33f, 0.8f, 1f));
    }

    private float Dir => facingLeft ? -1f : 1f;

    // ゲートの絵: 青いふちの白い玉がためるほど大きくなり、前から光の粒が 3 コマで吸い込まれる。
    // 同じ高さの粒は短く書けるので、粒は 5 段に並べる (段の高さ・最初の粒の x・粒の大きさ・そこからの x)
    private static readonly (float y, float x, float size, float[] steps)[] Sparks =
    {
        (0.62f, 0.1f, 0.075f, new[] { 0f, 0.34f, 0.62f }),
        (0.34f, 0.52f, 0.055f, new[] { 0f, 0.3f }),
        (-0.04f, 0.66f, 0.07f, new[] { 0f, 0.26f }),
        (-0.36f, 0.4f, 0.055f, new[] { 0f, 0.36f }),
        (-0.6f, 0.05f, 0.075f, new[] { 0f, 0.28f, 0.6f }),
    };
    private static readonly float[] SparkReach = { 1f, 0.74f, 0.52f };

    internal static string GateArt(float p, int frame) => GateArt(p, frame, 1f, Tint.From(DefaultColor));
    internal static string GateFireArt(int frame) => Core.ChargeAura.CannonArt(false, -Core.ChargeAura.CannonMuzzle);

    private string GateArtNow(float p, int frame) => IsStar ? StarArt() : GateArt(p, frame, Dir, tint);

    // 撃っている間のゲート
    private string GateFireNow() => IsStar ? StarArt() : Core.ChargeAura.CannonArt(facingLeft, -Core.ChargeAura.CannonMuzzle);

    // ---- hamo の★ ----
    // hamo の波動砲の名前の文字と同じ物: 撃ち手の色の★ (黒いふちつき) を体に重ね、撃つと水色の ━ を伸ばす。
    // ふちは名前の文字のフォントで付くので、VectorArt (ふちの無いフォント) では描かない

    // hamo の 800% (名前の文字の大きさ 2.3 の 8 倍)
    private const float StarSize = 18.4f;
    // ★と線の置き場 (撃ち手から前へ・上へ)。hamo の文字を実機で出して測った
    private const float StarForward = 0.27f, StarFireForward = 0.59f, StarUp = 0.15f, StarLineForward = 0.88f;
    private const int StarChars = 20;
    private static readonly string StarRow = new('━', StarChars);
    private static readonly string StarWarningRow = string.Join("   ", Enumerable.Repeat("⚠", 12));
    private const string StarBeamColor = "#00CFFF";
    private string fireColor = StarBeamColor;

    private bool IsStar => look == ArtStyles.HadouHoStyle.Star;

    private string StarArt()
    {
        var outfit = owner != null && owner.Data != null ? owner.Data.DefaultOutfit : null;
        var color = outfit != null ? ColorUtility.ToHtmlStringRGB(Palette.PlayerColors[outfit.ColorId]) : "FF7A00";
        return $"<size={Num(StarSize)}><color=#{color}>★</color></size>";
    }

    // 見える列と同じ長さの透明な列を後ろに並べ、境目が CNO の位置に来るようにする
    private string StarPadded(string color, string row, int size)
        => facingLeft ? $"<size={size}><color={color}>{row}</color><alpha=#00>{row}</size>" : $"<size={size}><alpha=#00>{row}<alpha=#FF><color={color}>{row}</color></size>";

    private static string GateArt(float p, int frame, float dir, Tint tint)
    {
        float size = 0.3f + 0.32f * p, reach = SparkReach[frame % 3];
        var art = new Core.VectorArt().Dot(0f, 0f, size + 0.09f, tint.Rim).Dot(0f, 0f, size, "#FFF");
        foreach (var (y, x, spark, steps) in Sparks)
            for (int i = 0; i < steps.Length; i++)
                art.Dot(dir * (x + steps[i]) * reach, y * reach, spark * (0.55f + 0.45f * reach), i % 2 == 0 ? tint.Spark : "#FFF");
        return art.Build();
    }

    // ビームは、とがった先 (横に長い楕円の左半分) とまっすぐな帯を、濃いふち・薄い帯・白い芯の 3 段に重ねる
    private const float BeamLength = 80f, WarningLength = 40f;
    private static float BeamHeight(int size) => 1.06f * size / NormalSize;
    private static float NoseLength(int size) => 1f + 0.9f * size / NormalSize;
    // 絵の前後のために、線・輪の CNO を上げる高さ (絵はその分下げて描く)。線は揺れる分 (太いビームで 0.2 ほど) も輪より上に保つ
    private const float LineLift = 0.4f, RingLift = 0.15f;

    private string LineArt(int size)
    {
        if (IsStar) return StarPadded(fireColor, StarRow, size);
        float height = BeamHeight(size), nose = NoseLength(size);
        var art = new Core.VectorArt();
        void Layer(float start, float h, string color)
            => art.Dot(Dir * nose, -LineLift, h, color, 2f * (nose - start) / h).LongBar(nose, -LineLift, BeamLength, h, color, Dir);
        Layer(0f, height, tint.Edge);
        Layer(0.1f, height * 0.86f, tint.Band);
        Layer(0.12f, height * 0.13f, "#FFF");
        return art.Build();
    }

    // 輪: 手前の半分 (弓形) はビームの前を通り、奥の半分はビームに隠れる。
    // 奥の半分をビームと同じ色の帯で覆って隠すので、ビームが細くなっている先の方では手前の半分だけを描く
    private static readonly (float x, float scale)[] RingSteps = { (1.1f, 1.3f), (2.9f, 1.7f), (5f, 1.85f), (7.4f, 1.95f) };
    private string RingArt(int size, int frame)
    {
        var (x, scale) = RingSteps[frame % RingSteps.Length];
        float beam = BeamHeight(size), nose = NoseLength(size), height = beam * scale, w = 0.13f * height;
        x = x < 2f ? nose * 0.6f : x - 1.9f + nose;
        char far = facingLeft ? ')' : '(', near = facingLeft ? '(' : ')';
        var art = new Core.VectorArt();
        if (x > nose + 0.8f)
        {
            float at = Dir * (x - w * 0.45f);
            art.Glyph(far, at, -RingLift, w, height, tint.Band)
                .Bar(at, -RingLift, w * 1.2f, beam, tint.Edge)
                .Bar(at, -RingLift, w * 1.2f, beam * 0.86f, tint.Band)
                .Bar(at, -RingLift, w * 1.2f, beam * 0.13f, "#FFF");
        }
        return art.Glyph(near, Dir * (x + w * 0.62f), -RingLift, w * 1.15f, height, tint.Edge)
            .Glyph(near, Dir * (x + w * 0.45f), -RingLift, w, height, tint.Band)
            .Build();
    }

    // 予告: ビームが通る所を半透明の帯とふちの線で見せ、向きの矢印を並べる (黄色と赤を交互に)
    private string WarningArt()
    {
        if (IsStar) return StarPadded("#FFFF00", StarWarningRow, warningSize);
        float height = BeamHeight(warningSize);
        var color = warnAlt ? "#F42" : "#FD0";
        var art = new Core.VectorArt()
            .LongBar(0f, -LineLift, WarningLength, height, color + "4", Dir)
            .LongBar(0f, -LineLift + height / 2f, WarningLength, 0.05f, color, Dir)
            .LongBar(0f, -LineLift - height / 2f, WarningLength, 0.05f, color, Dir);
        for (int i = 0; i < 5; i++)
            art.Glyph(facingLeft ? '<' : '>', Dir * (0.9f + 1.6f * i), -LineLift, height * 0.36f, height * 0.42f, color);
        return art.Build();
    }

    /// <summary>ゲートからビームを伸ばす。<paramref name="colorHex"/> は "#RRGGBB"、<paramref name="size"/> は太さ。</summary>
    public void Fire(string colorHex, int size)
    {
        SetScanner(false);
        if (gate == null || line == null || owner == null) return;
        tint = Tint.From(colorHex);
        fireColor = colorHex == DefaultColor ? StarBeamColor : colorHex;
        beamSize = size;
        ringFrame = 0;
        nextPulseAt = Time.realtimeSinceStartup + PulseGap;
        firing = true;
        line.ChangeSprite(LineArt(size));
        if (IsStar) gate.MoveTo(GatePosition());
        else gate.ChangeSprite(GateFireNow());
        // 砲台はゲートの絵に替えたので、ための砲台はしまう
        Core.ChargeAura.Stop(owner);
        if (ring != null && !ring.IsGone) ring.ChangeSprite(RingArt(size, ringFrame));
        shakeOffset = UnityEngine.Random.Range(0f, 100f);
        shakeAmp = ShakePerThickness * size / 30f;
    }

    private void Shake()
    {
        if (!firing || line == null || line.IsGone || owner == null) return;
        float t = Time.time + shakeOffset;
        float wave = Mathf.Sin(t * 47f) * 0.7f + Mathf.Sin(t * 113f + 1.3f) * 0.3f;
        // 絵の前後は高さで決まる (低い方が手前)。輪や砲台をまたいで揺れると前後が入れ替わってちらつくので、上だけで揺らす
        line.MoveTo(LinePosition() + Vector2.up * ((wave + 1f) * shakeAmp + 0.02f));
    }

    public void End()
    {
        pendingStart = null;
        settleStart = null;
        firing = false;
        if (!OwnDraw) Core.ChargeAura.Stop(owner);
        SetScanner(false);
        gate?.Despawn();
        line?.Despawn();
        ring?.Despawn();
        gate = line = ring = null;
        hiddenGate = hiddenLine = hiddenRing = 0;
    }

    /// <summary>
    /// ホストの毎 fixed update で呼ぶ。向きを決める段が終わったらためを始め、
    /// 自前の演出で描く人 (ホストを含む) の画面からは CNO を隠す。
    /// </summary>
    public void Tick()
    {
        if (pendingStart != null && Time.realtimeSinceStartup >= pendingUntil)
        {
            var start = pendingStart;
            pendingStart = null;
            CatchUp();
            start();
        }
        if (settleStart != null && Time.realtimeSinceStartup >= settleUntil)
        {
            var start = settleStart;
            settleStart = null;
            CatchUp();
            start();
        }
        Shake();
        Pulse();
        // 知らせの文は CNO が出ている間は出さないので、出た時と消えた時に名前を組み直す
        if (Shown != wasShown)
        {
            wasShown = !wasShown;
            Utils.NotifyRoles(ForceLoop: true);
        }
        if (!OwnDraw || !ClientEffects.BeamOn) return;
        Hide(gate, ref hiddenGate);
        Hide(line, ref hiddenLine);
        Hide(ring, ref hiddenRing);
    }

    private static void Hide(Cno cno, ref uint hidden)
    {
        if (cno == null) return;
        uint netId = cno.NetId;
        if (netId == 0 || netId == hidden) return;
        if (ClientEffects.HideDummy(netId)) hidden = netId;
    }

    private void SetScanner(bool on)
    {
        if (scanning == on) return;
        scanning = on;
        if (owner == null || owner.Data == null || owner.Data.Disconnected) return;
        owner.RpcSetScannerForAll(on);
    }

    // 撃っている間、輪を遠くへ走らせる (絵の切り替えは全 CNO で 0.2 秒に 1 回)
    private void Pulse()
    {
        if (!firing || ring == null || ring.IsGone) return;
        if (Time.realtimeSinceStartup < nextPulseAt) return;
        nextPulseAt = Time.realtimeSinceStartup + PulseGap;
        ring.ChangeSprite(RingArt(beamSize, ++ringFrame));
    }

    private Vector2 Direction => facingLeft ? Vector2.left : Vector2.right;

    private Vector2 GatePosition()
        => (Vector2)owner.transform.position + (IsStar
            ? new Vector2(Dir * (firing ? StarFireForward : StarForward), StarUp)
            : new Vector2(Direction.x * GateForward, GateUp));

    private Vector2 LinePosition() => IsStar
        ? (Vector2)owner.transform.position + new Vector2(Dir * StarLineForward, StarUp + 0.02f)
        : GatePosition() + Vector2.up * LineLift;
    private Vector2 RingPosition() => GatePosition() + Vector2.up * RingLift;
}
