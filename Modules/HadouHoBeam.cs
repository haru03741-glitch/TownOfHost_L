using System;
using System.Globalization;
using System.Linq;
using System.Text;
using TownOfHostL.Roles.Core;
using UnityEngine;
using Cno = TownOfHostL.Core.CustomNetObject;

namespace TownOfHostL.Modules;

/// ビームを走る輪 (撃つまでは何も描かない)。見た目は本家 (SuperNewRoles) の波動砲に合わせた: 黒い砲台、砲口に育つ青いふちの白い玉と
public sealed class HadouHoBeam
{
    private const float GateForward = 1.5f, GateUp = 0.3f;
    // 絵を替える間隔 (CNO の絵の切り替えは全体で 0.2 秒に 1 回なので、それより長く)
    // 絵を替える間隔。名前の書き換えが多いと公式部屋で落ちるので、0.3 秒から延ばした (2026-12-12)
    private const float PulseGap = 0.6f;
    private const byte BodyColor = 10;
    public const int NormalSize = 60;
    public const int SuperSize = 120;
    public const int SmallWarningSize = 16;
    private const float WarningLead = 1f;
    private const float MaxWait = 15f;
    private const float MinStep = 0.02f, TurnDistance = 0.06f;
    private const int TurnFrames = 2;
    private const float WallProbe = 0.15f;
    private const float BackDot = 0.5f;
    private const float DirectionCheckTime = 1f;
    private const float JumpDistance = 1.5f;
    private const float SettleTime = 0.35f;

    private readonly PlayerControl owner;
    private readonly bool drawnByClientEffects;
    private ArtStyles.HadouHoStyle look;
    private readonly CustomRoles role;
    private bool OwnDraw => drawnByClientEffects && look == ArtStyles.HadouHoStyle.Cannon;
    private Cno gate, line, ring;
    private Tint tint = Tint.From(DefaultColor);
    private int gateFrame, ringFrame, beamSize;
    private uint hiddenRing;
    private bool facingLeft;
    private bool warned;
    private float chargeTotal;
    private bool warnAlt;
    private float nextPulseAt;
    private int warningSize;
    private uint hiddenGate, hiddenLine;
    private float chargeStartedAt;
    private const float RecreateGap = 0.5f;
    private float nextRecreateAt;
    private float extremeX;
    private Vector2 lastPos;
    private int reverseFrames;
    // 撃っている間のビームの揺れ (End K not と同じ: 速さの違う 2 本の sin を足して上下に揺らす。送るのは CNO の間引きで 10Hz)
    private const float ShakePerThickness = 0.12f * 0.2f;
    private bool firing;
    private float shakeOffset, shakeAmp;
    private Action pendingStart;
    private float pendingUntil;
    private Action settleStart;
    private float settleUntil;
    private bool scanning;

    public bool Shown => gate != null && line != null && gate.IsLive && line.IsLive;
    private bool wasShown;

    public bool Pending => pendingStart != null;
    public bool Busy => pendingStart != null || settleStart != null;
    private bool tracking;

    public bool FacingLeft => facingLeft;

    public HadouHoBeam(PlayerControl owner, bool drawnByClientEffects, CustomRoles role = CustomRoles.HadouHo)
    {
        this.role = role;
        this.owner = owner;
        this.drawnByClientEffects = drawnByClientEffects;
    }

    public bool Ready => gate == null
        || (gate.IsLive && (line == null || line.IsLive))
        || Time.realtimeSinceStartup - chargeStartedAt >= MaxWait;

    public void TrackDirection()
    {
        if (owner == null) return;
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

    private void CatchUp()
    {
        if (owner == null || owner.AmOwner || !tracking || owner.NetTransform == null) return;
        var queue = owner.NetTransform.incomingPosQueue;
        if (queue == null || queue.Count == 0) return;
        var offset = owner.GetTruePosition() - (Vector2)owner.transform.position;
        bool left = facingLeft;
        float extreme = extremeX;
        var last = lastPos;
        int reverse = reverseFrames;
        foreach (var p in queue.ToArray()) Step(ref left, ref extreme, ref last, ref reverse, p + offset);
        facingLeft = left;
    }

    public bool WaitForDirection(Action startCharge)
    {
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

    public void BeginCharge(int warningSize, string colorHex = DefaultColor)
    {
        End();
        look = ArtStyles.HadouHoOf(role);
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
        ring = IsStar ? null : Cno.Create("", RingPosition(), BodyColor);
        line = Cno.Create("", LinePosition(), BodyColor);
        gate = Cno.Create(GateArtNow(0f, 0), GatePosition(), BodyColor);
        if (!OwnDraw && !IsStar) Core.ChargeAura.Start(owner, 1f, Core.ChargeAura.Style.Cannon, facingLeft, hideFromModded: false);
        SetScanner(true);
    }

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
        if (IsStar || Time.realtimeSinceStartup < nextPulseAt) return;
        nextPulseAt = Time.realtimeSinceStartup + PulseGap;
        gateFrame++;
        if (warned && (gateFrame & 1) == 0)
        {
            warnAlt = !warnAlt;
            line.ChangeSprite(WarningArt());
            return;
        }
        gate.ChangeSprite(GateArtNow(Progress(remaining), gateFrame));
    }

    private float Progress(float remaining) => chargeTotal <= 0.01f ? 0f : Mathf.Clamp01(1f - remaining / chargeTotal);

    private static string Num(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>波動砲 (本家 SuperNewRoles の波動砲と同じ水色)。</summary>
    public const string DefaultColor = "#55CCFF";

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

    private string GateFireNow() => IsStar ? StarArt() : Core.ChargeAura.CannonArt(facingLeft, -Core.ChargeAura.CannonMuzzle);


    private const float StarSize = 18.4f;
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

    private const float BeamLength = 80f, WarningLength = 40f;
    private static float BeamHeight(int size) => 1.06f * size / NormalSize;
    private static float NoseLength(int size) => 1f + 0.9f * size / NormalSize;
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
