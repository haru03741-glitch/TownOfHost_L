using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

internal sealed class GamePreview : Widget
{
    private enum Scene { Speed, Vision, KillCooldown, KillRange, VisualTasks }

    private static readonly Color Panel = new(0.06f, 0.07f, 0.1f, 1f);
    private static readonly Color Lane = new(0.22f, 0.24f, 0.3f, 1f);
    private static readonly Color RefCrew = new(0.5f, 0.52f, 0.58f, 1f);
    private static readonly Color CrewColor = new(0.35f, 0.9f, 1f, 1f);
    private static readonly Color ImpColor = new(1f, 0.25f, 0.25f, 1f);
    private static readonly Color LightColor = new(1f, 0.95f, 0.75f, 1f);
    private static readonly Color DotOff = new(0.25f, 0.26f, 0.32f, 1f);

    private const int Dots = 24;
    private const float CrewH = 0.34f;
    private const float RefCross = 2.2f;
    private const float CooldownScale = 0.1f;
    private const float RangePxPerUnit = 24f;
    private const float RangeIn = 1.4f, RangeOut = 1.0f;
    private const float RangeCrewH = 0.2f;

    private static Scene _scene = Scene.Speed;
    private static string _focusKey;
    private static bool _focusImpostor;

    public readonly float Width, Height;

    private SpriteRenderer _back;
    private readonly List<(SpriteRenderer r, int order, float alpha)> _parts = new();
    private int _appliedBase = int.MinValue;
    private GameObject _speedRoot, _visionRoot, _killRoot;
    private GameObject _speedDrawn, _visionDrawn;
    private SpriteRenderer _speedFoot, _visionFoot;
    private float _speedT;
    private int _speedFrame = -1, _speedClip = -1;
    private const float SpeedHold = 0.45f;
    private float _crewValue = 1f, _impValue = 1.5f;

    private Transform _refCrew, _curCrew;
    private SpriteRenderer _crewGlow, _crewLight, _crewBody, _impGlow, _impLight, _impBody;
    private readonly SpriteRenderer[] _dots = new SpriteRenderer[Dots];
    private SpriteRenderer _victim;
    private GameObject _killDrawn;
    private SpriteRenderer _killFoot, _killBtn;
    private Label _killNum;
    private int _killShown = -2, _killFrame = -1;
    private float _killT;
    private static readonly int PercentId = Shader.PropertyToID("_Percent");
    private static Material _killMat;
    private static readonly int DesatId = Shader.PropertyToID("_Desat");
    private float _killPercent = -1f;

    private GameObject _rangeRoot;
    private SpriteRenderer _rangeFoot, _rangeDisk, _rangeRing, _rangeBtn, _rangeHost, _rangeTarget;
    private static Material _rangeMat;
    private int _rangeIndex = 1, _rangeFrame = -1;
    private float _rangeT;

    private GameObject _vtaskRoot, _vtaskDrawn;
    private SpriteRenderer _vtaskFoot, _vtaskBeam;
    private bool _vtaskOn = true, _vtaskBeamOn = true;
    private int _vtaskFrame = -1;
    private float _vtaskT;

    private float _speed = 1f;
    private float _crewR, _impR, _crewTarget, _impTarget;
    private float _cooldown = 25f;
    private float _last = -1f;
    private float _lightMax = 5f;
    private const float VisionCrewH = 0.2f;

    private float LightRadius(float v) => Math.Min(Height * 0.46f, Width * 0.25f) * MathF.Sqrt(Math.Max(v, 0f) / _lightMax);

    public GamePreview(float width, float height)
    {
        Width = width;
        Height = height;
    }

    private static Scene? SceneOf(MenuOpt opt) => opt is VanillaMenuOpt v ? v.SettingTitle switch
    {
        StringNames.GamePlayerSpeed => Scene.Speed,
        StringNames.GameCrewLight or StringNames.GameImpostorLight => Scene.Vision,
        StringNames.GameKillCooldown => Scene.KillCooldown,
        StringNames.GameKillDistance => Scene.KillRange,
        StringNames.GameVisualTasks => Scene.VisualTasks,
        _ => null,
    } : null;

    public static bool Has(MenuOpt opt) => SceneOf(opt) != null;

    public static bool Shows(MenuOpt opt) => _focusKey != null ? opt.Key == _focusKey : SceneOf(opt) == _scene;

    private static VanillaMenuOpt Find(StringNames title)
    {
        foreach (var sec in VanillaGame.All)
            foreach (var o in sec.Opts)
                if (o.SettingTitle == title) return o;
        return null;
    }

    private static float Value(VanillaMenuOpt o, float fallback) => o?.ValueAt(o.Index) is double d ? (float)d : fallback;
    private static float Max(VanillaMenuOpt o, float fallback) => o != null && o.Count > 0 && o.ValueAt(o.Count - 1) is double d ? (float)d : fallback;

    public void Focus(MenuOpt opt)
    {
        var s = SceneOf(opt);
        if (s == null) return;
        bool changed = s != _scene;
        _scene = s.Value;
        _focusKey = opt.Key;
        if (opt is VanillaMenuOpt v) _focusImpostor = v.SettingTitle == StringNames.GameImpostorLight;
        Refresh();
        if (changed) ShowScene();
    }

    public void Refresh()
    {
        float speed = Math.Max(Value(Find(StringNames.GamePlayerSpeed), 1f), 0.05f);
        if (speed != _speed) { _speedClip = -1; _speedT = 0f; }
        _speed = speed;
        var crew = Find(StringNames.GameCrewLight);
        var imp = Find(StringNames.GameImpostorLight);
        _lightMax = Math.Max(Math.Max(Max(crew, 5f), Max(imp, 5f)), 0.01f);
        _crewValue = Value(crew, 1f);
        _impValue = Value(imp, 1.5f);
        _crewTarget = LightRadius(_crewValue);
        _impTarget = LightRadius(_impValue);
        _cooldown = Value(Find(StringNames.GameKillCooldown), 25f);
        var dist = Find(StringNames.GameKillDistance);
        _rangeIndex = dist != null ? Math.Clamp(dist.Index, 0, NormalGameOptionsV12.KillDistances.Length - 1) : 1;
        _rangeFrame = -1;
        bool vtask = Find(StringNames.GameVisualTasks) is not { } vt || vt.Index != 0;
        if (vtask != _vtaskOn) { _vtaskOn = vtask; _vtaskFrame = -1; _vtaskT = 0f; }
        LayoutRange();
        ApplyFocusAlpha();
        ShowVisionStill();
    }

    private SpriteRenderer FootagePart(Transform parent)
    {
        var sr = Part(parent, "Footage", null, Color.white, 1);
        float w = Width - 0.08f;
        sr.transform.localScale = new Vector3(w, w, 1f);
        sr.gameObject.SetActive(false);
        return sr;
    }

    private void UseFootage()
    {
        Footage.KeepOnly(_scene switch { Scene.Speed => "speed", Scene.Vision => "vision", Scene.KillRange => "range", Scene.VisualTasks => "vtask", _ => "kill" });
        _speedFrame = _killFrame = _rangeFrame = _vtaskFrame = -1;
        var range = _scene == Scene.KillRange ? Footage.Get("range") : null;
        bool hasRange = range != null && _rangeFoot;
        if (_rangeFoot) _rangeFoot.gameObject.SetActive(hasRange);
        if (_rangeHost) _rangeHost.gameObject.SetActive(!hasRange);
        if (_rangeTarget) _rangeTarget.gameObject.SetActive(!hasRange);
        var speed = _scene == Scene.Speed ? Footage.Get("speed") : null;
        bool hasSpeed = speed != null && _speedFoot;
        if (_speedFoot) _speedFoot.gameObject.SetActive(hasSpeed);
        if (_speedDrawn) _speedDrawn.SetActive(!hasSpeed);
        if (hasSpeed && _speedFrame < 0) { _speedClip = -1; _speedT = 0f; }

        var vtask = _scene == Scene.VisualTasks ? Footage.Get("vtask") : null;
        bool hasVtask = vtask != null && _vtaskFoot;
        if (_vtaskFoot) _vtaskFoot.gameObject.SetActive(hasVtask);
        if (_vtaskDrawn) _vtaskDrawn.SetActive(!hasVtask);
        if (hasVtask && _vtaskFrame < 0) { _vtaskT = 0f; _vtaskFrame = vtask.ClipOf(vtask.Nearest(_vtaskOn ? 1f : 0f)).start; _vtaskFoot.sprite = vtask.Frame(_vtaskFrame); }

        var kill = _scene == Scene.KillCooldown ? Footage.Get("kill") : null;
        bool hasKill = kill != null && _killFoot && _killBtn;
        if (_killFoot) _killFoot.gameObject.SetActive(hasKill);
        if (_killBtn) _killBtn.gameObject.SetActive(hasKill);
        if (_killNum?.Built) _killNum.Built.gameObject.SetActive(hasKill);
        if (_killDrawn) _killDrawn.SetActive(!hasKill);
        if (hasKill && _killFrame < 0) { _killFrame = 0; _killFoot.sprite = kill.Frame(0); }

        var vision = _scene == Scene.Vision ? Footage.Get("vision") : null;
        bool hasVision = vision != null && _visionFoot;
        if (_visionFoot) _visionFoot.gameObject.SetActive(hasVision);
        if (_visionDrawn) _visionDrawn.SetActive(!hasVision);
        ShowVisionStill();
    }

    private void ShowVisionStill()
    {
        if (_scene != Scene.Vision || !_visionFoot) return;
        var vision = Footage.Get("vision");
        if (vision == null) return;
        _visionFoot.sprite = vision.Frame(vision.Nearest(_focusImpostor ? _impValue : _crewValue));
    }

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        var go = Node("GamePreview", parent, ctx.Layer);
        size = new Vector2(Width, Height);
        _parts.Clear();
        _appliedBase = int.MinValue;

        _back = Node(UiScreen.BackName, go.transform, ctx.Layer).AddComponent<SpriteRenderer>();
        _back.sprite = MenuArt.Round(0.1f);
        _back.drawMode = SpriteDrawMode.Sliced;
        _back.size = size;
        _back.color = Panel;

        var crew = CrewMeter.CrewSprite();
        var circle = UiAssets.Circle;
        int layer = ctx.Layer;

        _speedRoot = Node("Speed", go.transform, layer);
        _speedFoot = FootagePart(_speedRoot.transform);
        _speedDrawn = Node("Drawn", _speedRoot.transform, layer);
        float laneY = Height * 0.22f;
        foreach (float y in new[] { laneY, -laneY })
        {
            var line = Part(_speedDrawn.transform, "Lane", MenuArt.Round(0.015f), Lane, 1);
            line.drawMode = SpriteDrawMode.Sliced;
            line.size = new Vector2(Width - 0.2f, 0.03f);
            line.transform.localPosition = new Vector3(0f, y - CrewH / 2f, 0f);
        }
        _refCrew = Figure(_speedDrawn.transform, crew, RefCrew, laneY, 3).transform;
        _curCrew = Figure(_speedDrawn.transform, crew, CrewColor, -laneY, 3).transform;

        _visionRoot = Node("Vision", go.transform, layer);
        _visionFoot = FootagePart(_visionRoot.transform);
        _visionDrawn = Node("Drawn", _visionRoot.transform, layer);
        float side = Width * 0.25f;
        (_crewGlow, _crewLight, _crewBody) = Lit(_visionDrawn.transform, crew, circle, CrewColor, -side);
        (_impGlow, _impLight, _impBody) = Lit(_visionDrawn.transform, crew, circle, ImpColor, side);

        _rangeRoot = Node("Range", go.transform, layer);
        _rangeFoot = FootagePart(_rangeRoot.transform);
        _rangeDisk = Part(_rangeRoot.transform, "Reach", circle, new Color(ImpColor.r, ImpColor.g, ImpColor.b, 0.16f), 2);
        _rangeRing = Part(_rangeRoot.transform, "ReachEdge", Ring, new Color(ImpColor.r, ImpColor.g, ImpColor.b, 0.85f), 2);
        _rangeHost = Figure(_rangeRoot.transform, crew, ImpColor, 0f, 3, RangeCrewH);
        _rangeTarget = Figure(_rangeRoot.transform, crew, CrewColor, 0f, 3, RangeCrewH);
        _rangeTarget.flipX = true;
        _rangeBtn = BorrowKillButton(_rangeRoot.transform, ref _rangeMat, "TohlPreviewRangeButton", left: true);

        _vtaskRoot = Node("VisualTasks", go.transform, layer);
        _vtaskFoot = FootagePart(_vtaskRoot.transform);
        _vtaskDrawn = Node("Drawn", _vtaskRoot.transform, layer);
        var pad = Part(_vtaskDrawn.transform, "Pad", circle, Lane, 1);
        pad.transform.localScale = new Vector3(CrewH * 1.6f, CrewH * 0.5f, 1f);
        pad.transform.localPosition = new Vector3(0f, -CrewH * 0.45f, 0f);
        Figure(_vtaskDrawn.transform, crew, CrewColor, 0f, 3);
        _vtaskBeam = Part(_vtaskDrawn.transform, "Beam", Ring, new Color(0.3f, 1f, 0.4f, 0.9f), 4);
        _vtaskBeam.transform.localScale = new Vector3(CrewH * 1.3f, CrewH * 0.4f, 1f);

        _killRoot = Node("Kill", go.transform, layer);
        _killFoot = FootagePart(_killRoot.transform);
        BuildKillButton(ctx);
        _killDrawn = Node("Drawn", _killRoot.transform, layer);
        float cx = -Width * 0.18f, ring = Math.Min(Height * 0.4f, Width * 0.24f);
        for (int i = 0; i < Dots; i++)
        {
            float a = MathF.PI / 2f - i * MathF.PI * 2f / Dots;
            var d = Part(_killDrawn.transform, "Dot", circle, DotOff, 1);
            d.transform.localScale = new Vector3(0.07f, 0.07f, 1f);
            d.transform.localPosition = new Vector3(cx + MathF.Cos(a) * ring, MathF.Sin(a) * ring, 0f);
            _dots[i] = d;
        }
        Figure(_killDrawn.transform, crew, ImpColor, 0f, 3).transform.localPosition = new Vector3(cx, 0f, 0f);
        _victim = Figure(_killDrawn.transform, crew, CrewColor, 0f, 3);
        _victim.transform.localPosition = new Vector3(Width * 0.3f, 0f, 0f);
        _victim.flipX = true;

        Refresh();
        _crewR = _crewTarget;
        _impR = _impTarget;
        ShowScene();
        return go;
    }

    private void BuildKillButton(BuildCtx ctx)
    {
        _killBtn = BorrowKillButton(_killRoot.transform, ref _killMat, "TohlPreviewKillButton");
        if (!_killBtn) return;
        float size = Height * 0.42f;
        _killNum = new Label("", 3.2f) { Bold = true, Width = size, TextAlign = TMPro.TextAlignmentOptions.Center };
        var t = _killNum.Build(_killRoot.transform, ctx, size, out _);
        t.transform.localPosition = _killBtn.transform.localPosition + new Vector3(0f, 0f, -0.02f);
        t.SetActive(false);
    }

    private SpriteRenderer BorrowKillButton(Transform parent, ref Material mat, string matName, bool left = false)
    {
        var src = HudManager.InstanceExists ? HudManager.Instance.KillButton : null;
        var g = src ? src.graphic : null;
        if (!g || !g.sprite) return null;
        var btn = Part(parent, "KillButton", g.sprite, Color.white, 3);
        if (!mat && g.sharedMaterial)
        {
            mat = new Material(g.sharedMaterial) { name = matName };
            mat.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            mat.SetFloat(DesatId, 0f);
            mat.SetFloat(PercentId, 0f);
        }
        if (mat) btn.sharedMaterial = mat;
        var b = g.sprite.bounds.size;
        float size = Height * 0.42f;
        float sc = size / Math.Max(Math.Max(b.x, b.y), 0.0001f);
        btn.transform.localScale = new Vector3(sc, sc, 1f);
        float x = Width / 2f - size / 2f - 0.08f;
        btn.transform.localPosition = new Vector3(left ? -x : x, -Height / 2f + size / 2f + 0.06f, 0f);
        btn.gameObject.SetActive(false);
        return btn;
    }

    private static Sprite _ring;
    private static Sprite Ring => _ring ? _ring : _ring = BakeRing();

    private static Sprite BakeRing()
    {
        const int n = 256;
        const float w = 2.5f;
        var px = new byte[n * n * 4];
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float fx = x + 0.5f - n / 2f, fy = y + 0.5f - n / 2f;
            float d = MathF.Abs(MathF.Sqrt(fx * fx + fy * fy) - (n / 2f - w));
            float a = Math.Clamp(w / 2f + 0.5f - d, 0f, 1f);
            int i = (y * n + x) * 4;
            px[i] = px[i + 1] = px[i + 2] = 255;
            px[i + 3] = (byte)(a * 255f + 0.5f);
        }
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "TohlPreviewRing", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        tex.LoadRawTextureData(px);
        tex.Apply(false, true);
        tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
        var sp = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), n);
        sp.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return sp;
    }

    private SpriteRenderer Part(Transform parent, string name, Sprite sprite, Color c, int order)
    {
        var sr = Node(name, parent, parent.gameObject.layer).AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.color = c;
        _parts.Add((sr, order, c.a));
        return sr;
    }

    private SpriteRenderer Figure(Transform parent, Sprite crew, Color c, float y, int order, float height = CrewH)
    {
        var sr = Part(parent, "Crew", crew, c, order);
        var b = crew ? crew.bounds.size : Vector3.one;
        float sc = height / Math.Max(b.y, 0.0001f);
        sr.transform.localScale = new Vector3(sc, sc, 1f);
        sr.transform.localPosition = new Vector3(0f, y, 0f);
        return sr;
    }

    private (SpriteRenderer glow, SpriteRenderer light, SpriteRenderer body) Lit(Transform parent, Sprite crew, Sprite circle, Color c, float x)
    {
        var glow = Part(parent, "Glow", circle, new Color(LightColor.r, LightColor.g, LightColor.b, 0.16f), 1);
        glow.transform.localPosition = new Vector3(x, 0f, 0f);
        var light = Part(parent, "Light", circle, new Color(LightColor.r, LightColor.g, LightColor.b, 0.42f), 2);
        light.transform.localPosition = new Vector3(x, 0f, 0f);
        var body = Figure(parent, crew, c, 0f, 3, VisionCrewH);
        body.transform.localPosition = new Vector3(x, 0f, 0f);
        return (glow, light, body);
    }

    private void ShowScene()
    {
        if (_speedRoot) _speedRoot.SetActive(_scene == Scene.Speed);
        if (_visionRoot) _visionRoot.SetActive(_scene == Scene.Vision);
        if (_killRoot) _killRoot.SetActive(_scene == Scene.KillCooldown);
        if (_rangeRoot) _rangeRoot.SetActive(_scene == Scene.KillRange);
        if (_vtaskRoot) _vtaskRoot.SetActive(_scene == Scene.VisualTasks);
        UseFootage();
    }

    private void ApplyFocusAlpha()
    {
        if (!_crewBody) return;
        SetDim(_crewGlow, _crewLight, _crewBody, _focusImpostor);
        SetDim(_impGlow, _impLight, _impBody, !_focusImpostor);
    }

    private void SetDim(SpriteRenderer glow, SpriteRenderer light, SpriteRenderer body, bool dim)
    {
        float k = dim ? 0.35f : 1f;
        foreach (var (r, _, a) in _parts)
            if (r == glow || r == light || r == body)
            {
                var c = r.color;
                c.a = a * k;
                r.color = c;
            }
    }

    private float RangeUnit => (Width - 0.08f) / 256f * RangePxPerUnit;

    private void LayoutRange()
    {
        if (!_rangeDisk) return;
        float r = NormalGameOptionsV12.KillDistances[_rangeIndex] * RangeUnit;
        _rangeDisk.transform.localScale = new Vector3(r * 2f, r * 2f, 1f);
        _rangeRing.transform.localScale = new Vector3(r * 2f, r * 2f, 1f);
    }

    private void TickRange(float dt)
    {
        _rangeT += dt;
        if (_rangeT >= RangeIn + RangeOut) _rangeT -= (RangeIn + RangeOut) * MathF.Floor(_rangeT / (RangeIn + RangeOut));
        bool inside = _rangeT < RangeIn;
        int frame = _rangeIndex * 2 + (inside ? 0 : 1);
        if (frame == _rangeFrame) return;
        _rangeFrame = frame;
        if (_rangeFoot && _rangeFoot.gameObject.activeSelf)
        {
            var f = Footage.Get("range");
            if (f != null) _rangeFoot.sprite = f.Frame(frame);
            else { UseFootage(); _rangeFrame = -1; }
        }
        else if (_rangeTarget)
        {
            float d = NormalGameOptionsV12.KillDistances[_rangeIndex] + (inside ? -0.06f : 0.45f);
            _rangeTarget.transform.localPosition = new Vector3(d * RangeUnit, 0f, 0f);
        }
        if (_rangeBtn)
        {
            _rangeBtn.gameObject.SetActive(true);
            if (_rangeMat) _rangeMat.SetFloat(DesatId, inside ? 0f : 1f);
            var c = _rangeBtn.color;
            c.a = inside ? 1f : 0.3f;
            _rangeBtn.color = c;
        }
    }

    public void Tick()
    {
        if (!_back) return;
        int baseOrder = _back.sortingOrder;
        if (baseOrder != _appliedBase)
        {
            _appliedBase = baseOrder;
            foreach (var (r, order, _) in _parts)
                if (r) r.sortingOrder = baseOrder + order;
            if (_killNum?.Built) _killNum.Built.sortingOrder = baseOrder + 4;
        }
        float now = Time.unscaledTime;
        float dt = _last < 0f ? 0f : Math.Min(now - _last, 0.1f);
        _last = now;
        switch (_scene)
        {
            case Scene.Speed: TickSpeed(now, dt); break;
            case Scene.Vision: TickVision(dt); break;
            case Scene.KillCooldown: TickKill(now, dt); break;
            case Scene.KillRange: TickRange(dt); break;
            case Scene.VisualTasks: TickVisualTasks(dt); break;
        }
    }

    private void TickVisualTasks(float dt)
    {
        _vtaskT += dt;
        if (_vtaskFoot && _vtaskFoot.gameObject.activeSelf)
        {
            var f = Footage.Get("vtask");
            if (f == null) { UseFootage(); return; }
            var (start, count) = f.ClipOf(f.Nearest(_vtaskOn ? 1f : 0f));
            float play = count / Math.Max(f.Fps, 1f);
            if (_vtaskT >= play) _vtaskT -= play * MathF.Floor(_vtaskT / play);
            int i = start + Math.Min((int)(_vtaskT * f.Fps), count - 1);
            if (i != _vtaskFrame) { _vtaskFrame = i; _vtaskFoot.sprite = f.Frame(i); }
            return;
        }
        if (!_vtaskBeam) return;
        if (_vtaskBeamOn != _vtaskOn) { _vtaskBeamOn = _vtaskOn; _vtaskBeam.enabled = _vtaskOn; }
        float y = MathF.Sin(_vtaskT * 4f) * CrewH * 0.45f;
        _vtaskBeam.transform.localPosition = new Vector3(0f, y, 0f);
    }

    private void TickSpeed(float now, float dt)
    {
        if (_speedFoot && _speedFoot.gameObject.activeSelf)
        {
            var f = Footage.Get("speed");
            if (f == null) { UseFootage(); return; }
            int clip = f.Nearest(_speed);
            if (clip != _speedClip) { _speedClip = clip; _speedT = 0f; }
            var (start, count) = f.ClipOf(clip);
            float play = count / Math.Max(f.Fps, 1f);
            _speedT += dt;
            if (_speedT >= play + SpeedHold) _speedT = 0f;
            int i = start + Math.Min((int)(_speedT * f.Fps), count - 1);
            if (i != _speedFrame) { _speedFrame = i; _speedFoot.sprite = f.Frame(i); }
            return;
        }
        float margin = 0.2f, span = Width - margin * 2f;
        Run(_refCrew, now, 1f, margin, span, Height * 0.22f);
        Run(_curCrew, now, _speed, margin, span, -Height * 0.22f);
    }

    private void Run(Transform t, float now, float speed, float margin, float span, float y)
    {
        if (!t) return;
        float p = now * speed / RefCross;
        p -= MathF.Floor(p);
        float bob = MathF.Abs(MathF.Sin(now * speed * 9f)) * 0.03f;
        t.localPosition = new Vector3(-Width / 2f + margin + p * span, y + bob, 0f);
    }

    private void TickVision(float dt)
    {
        float k = 1f - MathF.Exp(-dt * 12f);
        _crewR += (_crewTarget - _crewR) * k;
        _impR += (_impTarget - _impR) * k;
        SetLight(_crewGlow, _crewLight, _crewR);
        SetLight(_impGlow, _impLight, _impR);
    }

    private static void SetLight(SpriteRenderer glow, SpriteRenderer light, float r)
    {
        if (light) light.transform.localScale = new Vector3(r * 2f, r * 2f, 1f);
        if (glow) glow.transform.localScale = new Vector3(r * 2.5f, r * 2.5f, 1f);
    }

    private void TickKill(float now, float dt)
    {
        if (_killFoot && _killFoot.gameObject.activeSelf)
        {
            var f = Footage.Get("kill");
            if (f == null) { UseFootage(); return; }
            float wait = Math.Max(_cooldown * CooldownScale, 0.3f);
            float play = f.Count / Math.Max(f.Fps, 1f);
            _killT += dt;
            if (_killT >= wait + play) _killT -= (wait + play) * MathF.Floor(_killT / (wait + play));
            bool waiting = _killT < wait;
            int frame = waiting ? 0 : Math.Min((int)((_killT - wait) * f.Fps), f.Count - 1);
            if (frame != _killFrame) { _killFrame = frame; _killFoot.sprite = f.Frame(frame); }
            float left = waiting ? (1f - _killT / wait) : 0f;
            if (_killMat && left != _killPercent) { _killPercent = left; _killMat.SetFloat(PercentId, left); }
            int secs = waiting ? (int)MathF.Ceiling(left * _cooldown) : -1;
            if (secs != _killShown && _killNum != null)
            {
                _killShown = secs;
                _killNum.SetText(secs > 0 ? secs.ToString() : "");
            }
            return;
        }
        float period = Math.Max(_cooldown * CooldownScale, 0.3f);
        float p = now / period;
        p -= MathF.Floor(p);
        int lit = (int)(p * Dots) + 1;
        for (int i = 0; i < Dots; i++)
            if (_dots[i]) _dots[i].color = i < lit ? ImpColor : DotOff;
        if (_victim)
        {
            var c = _victim.color;
            c.a = p > 0.92f ? 0.15f : 1f;
            _victim.color = c;
        }
    }
}
