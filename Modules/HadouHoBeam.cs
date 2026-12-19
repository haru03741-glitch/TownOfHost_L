using System;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;
using Cno = TownOfHostL.Core.CustomNetObject;

namespace TownOfHostL.Modules;

/// <summary>
/// 波動砲系 (波動砲・シェリフ波動砲・ジャッカル波動砲) のためとビームを、CNO の名前の絵で描く。
/// 一発ごとに 3 体を出す: 撃ち手の前に置く光の玉のゲート、ゲートの中心から伸びる線 (発射の 1 秒前から ⚠ の予告、撃つとビーム)、
/// ビームのふちを走る稲妻 (撃つまでは何も描かない)。見た目は本家 (SuperNewRoles) の波動砲に寄せた: 砲口に育つ光の玉と、白い芯・水色の帯・青い稲妻のビーム。
/// 撃ち終わり・会議・死亡で消す。ための間は撃ち手の足元に医務室のスキャンの輪を出す (本編の SetScanner の電文。素の客の画面にも、「タスクの見た目」が OFF の試合でも出る)。
///
/// 撃つ向きは、ため始めまでにホストへ届いた位置の左右の動きで決め、ための間は変えない。客の体の向き (FlipX) は
/// ホストへ送られず、ホストの手元の向きは動けないため中には変わらないので、FlipX で決めると客の見ている向きと逆へ撃つことがある。
/// CNO は出してよい時 (イントロ明け 13 秒・会議明け 10 秒の後) まで待ってから出るので、呼ぶ側は <see cref="Ready"/> まで撃たない。
/// ただし <see cref="MaxWait"/> を過ぎても出ない時は、ためが終わらないまま固まらないよう撃たせる。
/// 作るのはホストだけ。客の手元では何もしない。
///
/// 置き場は End K not の波動砲に揃えた: ゲートは撃ち手の前 1.5・上 0.3 (ドット絵の光の玉。<see cref="Core.PixelArt"/>)、
/// 線は ━ 20 文字分の長さの、ふちの無い帯を 3 つ重ねた物 (予告は ⚠) で、
/// 名前の文字は中央寄せなので、透明な列と見える列を同じ長さで並べ、境目 (= 線の CNO の位置) から伸びるようにする。
/// 大きさは % ではなく絶対値で書く (% は 600% 辺りで頭打ちになり、700% を超えると本編の描画が崩れる)。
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
    private const int Chars = 20;
    private static readonly string WarningRow = string.Join("   ", Enumerable.Repeat("⚠", Chars));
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
    // gate: 砲口の光の玉、line: ビームの帯 (外の光・帯・白い芯)、bolt: 帯のふちを走る稲妻
    private Cno gate, line, bolt;
    private Tint tint = Tint.From(DefaultColor);
    private int gateFrame, boltFrame, beamSize;
    private uint hiddenBolt;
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

    // 届いた位置 1 つ分、向きの判定を進める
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
        // CNO は 1 体ずつ、後に作った物から先に出る。稲妻は撃つまで何も描かないので最後に出るよう先に作り、玉を後に作る
        // (出すのに時間がかかるので、稲妻もため始めに作っておく)
        bolt = Cno.Create("", BoltPosition(), BodyColor);
        line = Cno.Create("", LinePosition(), BodyColor);
        gate = Cno.Create(GateArt(0f, 0, tint), GateDrawPosition(), BodyColor);
        SetScanner(true);
    }

    /// <summary>ための間に毎 fixed update で呼ぶ。撃つ 1 秒前に予告を出す。途中で消えた CNO は出し直す。</summary>
    public void Charging(float remaining)
    {
        if (gate == null || owner == null) return;
        if ((gate.IsGone || line == null || line.IsGone) && Time.realtimeSinceStartup >= nextRecreateAt)
        {
            nextRecreateAt = Time.realtimeSinceStartup + RecreateGap;
            if (gate.IsGone) gate = Cno.Create(GateArt(Progress(remaining), gateFrame, tint), GateDrawPosition(), BodyColor);
            if (line == null || line.IsGone) line = Cno.Create(warned ? WarningSprite() : "", LinePosition(), BodyColor);
            if (bolt == null || bolt.IsGone) bolt = Cno.Create("", BoltPosition(), BodyColor);
        }
        if (gate == null || line == null || gate.IsGone || line.IsGone) return;
        if (remaining > chargeTotal) chargeTotal = remaining;
        if (!warned && warningSize > 0 && remaining <= WarningLead)
        {
            warned = true;
            line.ChangeSprite(WarningSprite());
        }
        if (Time.realtimeSinceStartup < nextPulseAt) return;
        nextPulseAt = Time.realtimeSinceStartup + PulseGap;
        gateFrame++;
        // 絵の切り替えは全 CNO で 0.2 秒に 1 回なので、予告の間は玉と予告を交互に替える
        if (warned && (gateFrame & 1) == 0)
        {
            // 予告の ⚠ は黄と赤で点滅させる
            warnAlt = !warnAlt;
            line.ChangeSprite(WarningSprite());
            return;
        }
        // 玉はため具合で大きくなり、まわりの光の粒が吸い込まれていく
        gate.ChangeSprite(GateArt(Progress(remaining), gateFrame, tint));
    }

    private float Progress(float remaining) => chargeTotal <= 0.01f ? 0f : Mathf.Clamp01(1f - remaining / chargeTotal);

    private static string Num(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>波動砲 (本家 SuperNewRoles の波動砲と同じ水色)。</summary>
    public const string DefaultColor = "#55CCFF";

    // ビームの色から作る、絵の色 (3 桁の #RGB。外の光だけ 4 桁で半透明)。本家の波動砲の、白い芯・水色の帯・青い稲妻の並びにそろえる
    private readonly struct Tint
    {
        public readonly string Band, Glow, Bolt, Light, Mid, Edge, Spark;
        private Tint(Color c)
        {
            Color.RGBToHSV(c, out float h, out float s, out float v);
            Band = Hex3(Color.HSVToRGB(h, s * 0.5f, 1f));
            Glow = Hex3(Color.HSVToRGB(h, s, v * 0.9f)) + "8";
            Bolt = Hex3(Color.HSVToRGB(h, Mathf.Min(1f, s + 0.25f), v));
            Light = Hex3(Color.HSVToRGB(h, s * 0.3f, 1f));
            Mid = Hex3(Color.HSVToRGB(h, s * 0.7f, 1f));
            Edge = Hex3(Color.HSVToRGB(h, Mathf.Min(1f, s + 0.25f), v * 0.85f));
            Spark = Hex3(Color.HSVToRGB(h, s * 0.15f, 1f));
        }
        public static Tint From(string hex) => new(TownOfHostL.Platform.HtmlColor.TryParse(hex, out var c) ? c : new Color(0.33f, 0.8f, 1f));
        private static string Hex3(Color c)
        {
            static char D(float x) => "0123456789ABCDEF"[Mathf.Clamp(Mathf.RoundToInt(x * 15f), 0, 15)];
            return $"#{D(c.r)}{D(c.g)}{D(c.b)}";
        }
        public string Paint(char c) => c switch { 'W' => "#FFF", 'L' => Light, 'C' => Mid, 'B' => Edge, _ => Spark };
    }

    // ゲートの絵 (ドット絵の光の玉)。本家の波動砲のためのように、砲口に光の玉が育ち、まわりから光の粒が吸い込まれる。
    // 玉は真ん中からの距離で塗り分ける (W 白・L 明るい水色・C 水色・B 青いふち)。粒 (S) は 8 方向から 3 コマで真ん中へ寄る。
    // 撃っている間は玉がいちばん大きく、外まで明るい。p はため具合 (0〜1)、frame はコマ
    private const int GateRadius = 3;
    private const string GatePixel = "2.6";
    private static readonly (int x, int y)[] GateDirs = { (1, 0), (0, 1), (-1, 0), (0, -1), (1, 1), (-1, 1), (-1, -1), (1, -1) };

    internal static string GateArt(float p, int frame) => GateArt(p, frame, Tint.From(DefaultColor));
    internal static string GateFireArt(int frame) => GateArt(1f, frame, Tint.From(DefaultColor), true);

    private static string GateArt(float p, int frame, Tint tint, bool firing = false)
    {
        const int n = GateRadius;
        float radius = firing ? 3.2f : 0.7f + 1.9f * p;
        var grid = new char[n * 2 + 1, n * 2 + 1];
        for (int y = -n; y <= n; y++)
            for (int x = -n; x <= n; x++)
            {
                float d = Mathf.Sqrt(x * x + y * y);
                float k = d / radius;
                grid[n - y, x + n] = k < 0.4f ? 'W'
                    : k < 0.7f ? (firing && (frame & 1) == 1 ? 'W' : 'L')
                    : k <= 1f ? 'C'
                    : d <= radius + 0.7f ? 'B'
                    : '.';
            }
        if (!firing)
        {
            int r = 3 - frame % 3;
            for (int i = 0; i < GateDirs.Length; i++)
            {
                if (((i + frame) & 1) == 1) continue;
                var (dx, dy) = GateDirs[i];
                int rr = dx == 0 || dy == 0 ? r : Mathf.Max(1, r - 1);
                int x = dx * rr, y = dy * rr;
                if (Mathf.Sqrt(x * x + y * y) > radius + 0.7f) grid[n - y, x + n] = 'S';
            }
        }
        var rows = new string[n * 2 + 1];
        var sb = new StringBuilder();
        for (int r = 0; r < rows.Length; r++)
        {
            sb.Clear();
            for (int c = 0; c < rows.Length; c++) sb.Append(grid[r, c]);
            rows[r] = sb.ToString();
        }
        return Core.PixelArt.Build(rows, tint.Paint, GatePixel);
    }

    // ビームの帯は、ふちの無いフォント (ノヴァのビームと同じ) の「-」を隙間なく並べた行を 3 つ重ねる:
    // 半透明の外の光 (太い)・水色の帯・白い芯 (半分の太さ)。本家の波動砲のように、砲口では芯が先に出て、帯と外の光が少し遅れて太くなる。
    // 名前の文字の ━ だと黒いふちが太く付いて重たく見える。「-」は 1 バイトなので、長くても CNO の上限に収まる。
    // - 行は行の高さ 0 で重ね、行ごとの「<size=数><voffset=数em>」で上下をそろえる (CNO が絵を下げる分も、この組に足される)
    // - 1 文字の幅は mspace で 0.3em (「-」の幅より少し狭い) に決める。━ 20 文字 (各 1em) と同じ長さ (帯の大きさの 20em) にする
    // - 行は中央揃えなので、透明な列 (透明な「-」1 つと space) を同じ長さだけ反対側に置き、境目 (= 線の CNO の位置) から伸びるようにする
    // - 「-」の真ん中は下の線から 0.3em 上にあるので、大きさの違う行は真ん中がそろうよう voffset で上げ下げする (2026-12-12 実機で測定)
    private const string BeamFont = "Barlow-Black SDF";
    private const float BeamStep = 0.3f;
    private const float GlowScale = 1.45f;

    private string BandRow(float baseSize, float size, string color, float start)
    {
        float half = Chars * baseSize / size;
        float st = start * baseSize / size;
        int count = Mathf.RoundToInt((half - st) / BeamStep);
        float voff = 0.3f * baseSize / size - 0.3f;
        string head = $"\n<size={Num(size)}><voffset={Num(voff)}em><mspace={Num(BeamStep)}em>";
        string visible = $"<{color}>" + new string('-', count);
        string pad = $"<space={Num(half + st - BeamStep)}em>";
        return facingLeft ? $"{head}{visible}{pad}<#0000>-" : $"{head}<#0000>-{pad}{visible}";
    }

    private string LineArt(int size)
        => $"<font=\"{BeamFont}\"><line-height=0>"
        + BandRow(size, size * GlowScale, tint.Glow, 0.06f)
        + BandRow(size, size, tint.Band, 0.03f)
        + BandRow(size, size / 2f, "#FFF", 0f);

    // 稲妻: 帯の上下のふちを走るギザギザの線 (細い「/\」を続けて並べる)。砲口から BoltReach (帯の大きさの em) まで、
    // 長さの違う切れ端を少しずつ間をあけて並べる。コマごとに並びを替えて、走っているように見せる。
    // 帯とは別の CNO なので、帯と同じ高さに来るよう置き場を合わせる (<see cref="BoltPosition"/>)
    private const float BoltReach = 2.2f;
    private const float BoltStep = 0.35f;
    private const int BoltBudget = 140;
    // 稲妻の文字の大きさ (帯の大きさに対して) と、帯の真ん中から稲妻の真ん中までの高さ (帯の大きさの em)
    private const float BoltScale = 2.5f / 60f;
    private const float BoltHeight = 0.127f;

    private string BoltRow(int size, float height, int frame, int seed)
    {
        float z = size * BoltScale;
        float half = Chars * size / z;
        float k = size / z;
        // 「/」の真ん中は下の線から 0.35em 上
        float voff = height * k - 0.35f;
        var rnd = new System.Random(seed);
        var body = new StringBuilder();
        float pos = 0f, p = 0.08f;
        // 1 行の文字の数の上限 (2 行と前後のタグで CNO の上限 600 バイトに収める)
        while (p < BoltReach && body.Length < BoltBudget)
        {
            int len = rnd.Next(8, 18);
            float gap = 0.05f + (float)rnd.NextDouble() * 0.2f;
            float st = p * k;
            if (st > pos) body.Append("<space=").Append(Num(st - pos)).Append("em>");
            for (int i = 0; i < len; i++) body.Append(((i + frame) & 1) == 0 ? '/' : '\\');
            pos = st + BoltStep * len;
            p += BoltStep * len / k + gap;
        }
        string head = $"\n<size={Num(z)}><voffset={Num(voff)}em><mspace={Num(BoltStep)}em><#0000>-";
        string near = $"<space={Num(half - pos - BoltStep)}em>";
        string far = $"<space={Num(half - BoltStep)}em>";
        return facingLeft
            ? $"{head}{near}<{tint.Bolt}>{body}{far}<#0000>-"
            : $"{head}{far}<{tint.Bolt}>{body}{near}<#0000>-";
    }

    private string BoltArt(int size, int frame)
        => $"<font=\"{BeamFont}\"><line-height=0>"
        + BoltRow(size, BoltHeight, frame & 1, frame * 2)
        + BoltRow(size, -BoltHeight, (frame + 1) & 1, frame * 2 + 1);

    /// <summary>ゲートからビームを伸ばす。<paramref name="colorHex"/> は "#RRGGBB"、<paramref name="size"/> は太さ。</summary>
    public void Fire(string colorHex, int size)
    {
        SetScanner(false);
        if (gate == null || line == null || owner == null) return;
        tint = Tint.From(colorHex);
        beamSize = size;
        boltFrame = 0;
        nextPulseAt = Time.realtimeSinceStartup + PulseGap;
        beamRaise = BeamRaisePerNormal * size / NormalSize;
        firing = true;
        line.ChangeSprite(LineArt(size));
        gate.ChangeSprite(GateArt(1f, 0, tint, true));
        if (bolt != null && !bolt.IsGone)
        {
            bolt.ChangeSprite(BoltArt(size, boltFrame));
            bolt.MoveTo(BoltPosition());
        }
        shakeOffset = UnityEngine.Random.Range(0f, 100f);
        shakeAmp = ShakePerThickness * size / 30f;
    }

    private void Shake()
    {
        if (!firing || line == null || line.IsGone || owner == null) return;
        float t = Time.time + shakeOffset;
        float wave = Mathf.Sin(t * 47f) * 0.7f + Mathf.Sin(t * 113f + 1.3f) * 0.3f;
        // 絵の前後は高さで決まる (低い方が手前)。★をまたいで揺れると前後が入れ替わってちらつくので、★より上だけで揺らす
        line.MoveTo(LinePosition() + Vector2.up * ((wave + 1f) * shakeAmp + 0.02f));
    }

    public void End()
    {
        pendingStart = null;
        settleStart = null;
        firing = false;
        SetScanner(false);
        gate?.Despawn();
        line?.Despawn();
        bolt?.Despawn();
        gate = line = bolt = null;
        hiddenGate = hiddenLine = hiddenBolt = 0;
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
        if (!drawnByClientEffects || !ClientEffects.BeamOn) return;
        Hide(gate, ref hiddenGate);
        Hide(line, ref hiddenLine);
        Hide(bolt, ref hiddenBolt);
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

    private string WarningSprite() => Padded($"<color={(warnAlt ? "#FF4A2AFF" : "#FFE600FF")}>{WarningRow}</color>", WarningRow, warningSize);

    // 撃っている間、稲妻の並びを替えて走らせ、3 回に 1 回は玉の明るさを替えて脈打たせる
    // (絵の切り替えは全 CNO で 0.2 秒に 1 回なので、1 回に替えるのは 1 体だけ)
    private void Pulse()
    {
        if (!firing || line == null || line.IsGone || gate == null || gate.IsGone) return;
        if (Time.realtimeSinceStartup < nextPulseAt) return;
        nextPulseAt = Time.realtimeSinceStartup + PulseGap;
        boltFrame++;
        if (boltFrame % 3 == 0 || bolt == null || bolt.IsGone) gate.ChangeSprite(GateArt(1f, boltFrame / 3, tint, true));
        else bolt.ChangeSprite(BoltArt(beamSize, boltFrame));
    }

    // 見える列と同じ長さの透明な列を後ろ (左向きなら右) に並べ、境目が CNO の位置に来るようにする
    private string Padded(string visible, string row, int size)
        => facingLeft ? $"<size={size}>{visible}<alpha=#00>{row}</size>" : $"<size={size}><alpha=#00>{row}{visible}</size>";

    private Vector2 Direction => facingLeft ? Vector2.left : Vector2.right;

    private Vector2 GatePosition()
        => (Vector2)owner.transform.position + new Vector2(Direction.x * GateForward, GateUp);

    // 線はゲートの中心から伸ばす (End K not はゲートの前端から)
    // 3 つ重ねた帯のビームは CNO の位置より上に出るので、撃っている間はその分下げる (太さに比例。2026-12-12 実機で測定)
    private const float BeamRaisePerNormal = -1.13f;
    private float beamRaise;
    private Vector2 LinePosition() => GatePosition() + Vector2.up * (firing ? beamRaise : 0f);

    // 稲妻の CNO の置き場。稲妻の絵は上下に釣り合っているので、絵の真ん中が帯の真ん中に来るよう、ゲートからの高さを合わせる
    // (帯の太さに比例。2026-12-12 実機で測定)
    private const float BoltRaisePerNormal = -0.29f;
    private Vector2 BoltPosition() => GatePosition() + Vector2.up * (BoltRaisePerNormal * Mathf.Max(beamSize, NormalSize) / NormalSize);

    // ドット絵の玉は CNO の位置より上に出るので、その分下げてビームの真ん中にそろえる (2026-12-12 実機で測定)
    private const float GateArtDrop = 0.25f;
    private Vector2 GateDrawPosition() => GatePosition() + Vector2.down * GateArtDrop;
}
