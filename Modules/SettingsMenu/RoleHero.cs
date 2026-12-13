using System;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

// 右の欄の役職の見出し。役職の色の地に、その色のクルー (本編の体の絵) が右から滑り込んで立つ。左に役職の絵・下に名前。
// tools = 左上に置く操作のボタン (前後の役職・閉じる)。渡した時は役職の絵を置かない
internal sealed class RoleHero : Widget
{
    public const float H = 1.2f;
    private const float CrewH = 1.04f, SlideSeconds = 0.2f, SlideFrom = 0.4f;
    private static readonly Color SubText = new(0.78f, 0.81f, 0.87f, 1f);

    private readonly float _w;
    private readonly Color _color;
    private readonly string _title, _sub, _icon;
    private readonly bool _crew, _slide;
    private readonly Widget _tools;

    public RoleHero(float width, Color color, string title, string sub, string icon, bool crew, Widget tools, bool slide)
    {
        _w = width;
        _color = color;
        _title = title;
        _sub = sub;
        _icon = icon;
        _crew = crew;
        _tools = tools;
        _slide = slide;
    }

    public override GameObject Build(Transform parent, BuildCtx ctx, float maxWidth, out Vector2 size)
    {
        size = new Vector2(_w, H);
        var go = Node("RoleHero", parent, ctx.Layer);
        var t = go.transform;
        var edge = Node(UiScreen.BackName, t, ctx.Layer).AddComponent<SpriteRenderer>();
        edge.sprite = MenuArt.Round(0.1f);
        edge.drawMode = SpriteDrawMode.Sliced;
        edge.size = size;
        edge.color = Color.Lerp(_color, Color.black, 0.45f);
        var fill = Node(UiScreen.FillName, edge.transform, ctx.Layer).AddComponent<SpriteRenderer>();
        fill.sprite = MenuArt.Round(0.085f);
        fill.drawMode = SpriteDrawMode.Sliced;
        fill.size = new Vector2(_w - 0.05f, H - 0.05f);
        fill.color = Color.Lerp(new Color(0.05f, 0.055f, 0.07f, 1f), _color, 0.16f);

        float crewW = 0f;
        var body = _crew ? CrewBody() : null;
        if (body)
        {
            var sr = Node("Crew", t, ctx.Layer).AddComponent<SpriteRenderer>();
            sr.sprite = body;
            sr.sharedMaterial = Paint(_color);
            var b = body.bounds.size;
            float s = CrewH / Math.Max(b.y, 0.0001f);
            // 左 (名前の方) を向かせる
            sr.flipX = true;
            sr.transform.localScale = new Vector3(s, s, 1f);
            crewW = b.x * s;
            var home = new Vector3(_w / 2f - crewW / 2f - 0.08f - body.bounds.center.x * -s, -body.bounds.center.y * s - 0.02f, -0.02f);
            sr.transform.localPosition = home;
            if (_slide)
                UiFx.Play(sr, UiFx.ChannelMove, SlideSeconds, p =>
                {
                    float q = UiFx.EaseOut(p);
                    sr.transform.localPosition = new Vector3(home.x + SlideFrom * (1f - q), home.y, home.z);
                    sr.color = new Color(1f, 1f, 1f, q);
                });
        }

        if (_tools != null)
        {
            var tg = _tools.Build(t, ctx, _w, out var ts);
            tg.transform.localPosition = new Vector3(-_w / 2f + 0.1f + ts.x / 2f, H / 2f - 0.09f - ts.y / 2f, -0.05f);
        }
        else
        {
            var icon = VanillaArt.Icon(_icon, 0.42f, Color.Lerp(_color, Color.white, 0.3f));
            if (icon != null) icon.Build(t, ctx, 0.42f, out _).transform.localPosition = new Vector3(-_w / 2f + 0.34f, H / 2f - 0.32f, -0.02f);
        }

        float textW = _w - 0.26f - (body ? crewW * 0.8f : 0f);
        var text = new Stack(false,
            new Label(_title, 2.1f) { Bold = true, Color = Color.Lerp(MenuOpt.Readable(_color), Color.white, 0.1f), Width = textW, MinFontSize = 1.15f, Align = Align.Start },
            new Label(_sub, 1.15f) { Color = SubText, Width = textW, MinFontSize = 0.8f, Align = Align.Start }) { Gap = 0.01f, Width = textW };
        var xg = text.Build(t, ctx, textW, out var xs);
        xg.transform.localPosition = new Vector3(-_w / 2f + 0.13f + xs.x / 2f, -H / 2f + 0.09f + xs.y / 2f, -0.04f);
        return go;
    }

    // ---- 本編のクルーの体 ----

    private static Sprite _body;
    private static Material _paint;
    private static readonly int BodyId = Shader.PropertyToID("_BodyColor"), BackId = Shader.PropertyToID("_BackColor"), VisorId = Shader.PropertyToID("_VisorColor");

    private static SpriteRenderer Source()
    {
        var me = PlayerControl.LocalPlayer;
        var cos = me ? me.cosmetics : null;
        var layer = cos ? cos.currentBodySprite : null;
        return layer != null && layer.BodySprite ? layer.BodySprite : null;
    }

    // ロビーに立っている自分の体の絵 (立っている形)。借りられなければ null (絵なしで組む)
    private static Sprite CrewBody()
    {
        if (_body) return _body;
        var src = Source();
        if (!src || !src.sprite) return null;
        return _body = src.sprite;
    }

    // 体の材質を 1 つだけ写して、役職の色に塗って使い回す (同時に出る見出しは 1 つ)
    private static Material Paint(Color c)
    {
        if (!_paint)
        {
            var src = Source();
            if (!src || !src.sharedMaterial) return null;
            _paint = new Material(src.sharedMaterial) { name = "TohlMenuCrewPaint" };
            _paint.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        }
        _paint.SetColor(BodyId, c);
        _paint.SetColor(BackId, Color.Lerp(c, new Color(0.05f, 0.02f, 0.18f), 0.5f));
        _paint.SetColor(VisorId, new Color(0.584f, 0.792f, 0.863f, 1f));
        return _paint;
    }
}
