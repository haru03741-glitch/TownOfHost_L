using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TownOfHostL.Platform;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

internal readonly struct LookSpot
{
    public readonly float X, Y;
    public readonly int Size;
    public LookSpot(float x, float y, int size) { X = Mathf.Clamp(x, -20f, 20f); Y = Mathf.Clamp(y, -20f, 20f); Size = Math.Clamp(size, 20, 400); }
    public bool IsNone => X == 0f && Y == 0f && Size == 100;
    public override string ToString() => FormattableString.Invariant($"{X:0.###},{Y:0.###},{Size}");
    public static LookSpot? Read(string s)
    {
        var p = (s ?? "").Split(',');
        return p.Length == 3 && float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            && float.IsFinite(x) && float.IsFinite(y) && int.TryParse(p[2], out var n) ? new LookSpot(x, y, n) : null;
    }
}

internal sealed class LookSticker
{
    public string Image;
    public bool Menu;
    public LookSpot Spot;
    public override string ToString() => $"{Image}|{(Menu ? "m" : "h")}|{Spot}";
    public static LookSticker Read(string s)
    {
        var p = (s ?? "").Split('|');
        return p.Length == 3 && LookImages.IsName(p[0]) && p[1] is "m" or "h" && LookSpot.Read(p[2]) is { } spot ? new LookSticker { Image = p[0], Menu = p[1] == "m", Spot = spot } : null;
    }
}

internal static class LookLayout
{
    public const string MoveKey = "move.", StickerKey = "sticker.";
    public const int StickerMax = 20;

    internal sealed class Part
    {
        public string Key;
        public bool Menu;
        public Func<IEnumerable<Transform>> Find;
        public readonly List<Transform> Now = new();
        public Rect Area;
    }

    private struct Rest
    {
        public Transform T;
        public Vector3 Pos, Scale, PutPos, PutScale;
    }

    private static GameSettingMenu Menu => GameSettingMenu.Instance;
    private static HudManager Hud => HudManager.InstanceExists ? HudManager.Instance : null;
    public static bool MenuOpen => Menu && Menu.gameObject.activeInHierarchy;

    private static Part InMenu(string key, string path) => new() { Key = key, Menu = true, Find = () => One(Menu ? Menu.transform.Find(path) : null) };
    private static Part InHud(string key, Func<HudManager, Transform> find) => new() { Key = key, Find = () => One(Hud is { } h && h ? find(h) : null) };
    private static IEnumerable<Transform> One(Transform t) { if (t) yield return t; }
    private static Transform Of(Component c) => c ? c.transform : null;

    public static readonly Part[] Parts =
    {
        new() { Key = "window", Menu = true, Find = () => One(Menu ? Menu.transform : null) },
        InMenu("rail", "LeftPanel/Tohl_MenuRail"),
        new() { Key = "cats", Menu = true, Find = () => GameSettingMenuPatch.CatButtons },
        new() { Key = "note", Menu = true, Find = () => One(Menu ? Of(Menu.MenuDescriptionText) : null) },
        InMenu("page", "MainArea"),
        InMenu("search", "LeftPanel/SettingsSearchBox"),
        InMenu("tour", "LeftPanel/Tohl_TourButton"),
        InMenu("style", "Tohl_StyleSwitch"),
        InMenu("hints", "Tohl_MenuHints"),
        InMenu("close", "CloseButton"),
        InHud("use", h => Of(h.UseButton)),
        InHud("kill", h => Of(h.KillButton)),
        InHud("report", h => Of(h.ReportButton)),
        InHud("vent", h => Of(h.ImpostorVentButton)),
        InHud("sabotage", h => Of(h.SabotageButton)),
        InHud("ability", h => Of(h.AbilityButton)),
        InHud("lowright", h => h.transform.Find("Buttons/BottomRight")),
        InHud("topright", h => h.transform.Find("Buttons/TopRight")),
        InHud("chat", h => h.transform.Find("ChatUi/ChatButton")),
        InHud("tasks", h => Of(h.TaskPanel)),
        InHud("panel", h => h.transform.Find("UI Camera/TOHL_HostPanelButton")),
        InHud("friends", h => h.transform.Find("Friends List Button")),
        new() { Key = "room", Find = () => One(GameStartManager.InstanceExists ? GameStartManager.Instance.transform.Find("LobbyInfoPane") : null) },
        new() { Key = "start", Find = () => One(GameStartManager.InstanceExists ? GameStartManager.Instance.transform.Find("StartGameArea") : null) },
    };

    public static bool Allowed(string key, string value)
        => key.StartsWith(MoveKey, StringComparison.Ordinal) ? Parts.Any(p => MoveKey + p.Key == key) && LookSpot.Read(value) != null
        : key.StartsWith(StickerKey, StringComparison.Ordinal) && int.TryParse(key[StickerKey.Length..], out var n) && n >= 0 && n < StickerMax && LookSticker.Read(value) != null;

    private static readonly Dictionary<int, Rest> rests = new();
    private static readonly Dictionary<string, LookSpot> moves = new();
    private static readonly LookSticker[] stickers = new LookSticker[StickerMax];
    private static readonly SpriteRenderer[] pasted = new SpriteRenderer[StickerMax];
    private static readonly List<int> gone = new();
    private static int version = -1;
    private static float nextFind;
    private static bool any, hasSticker;
    private static SpriteRenderer back;

    private static void Read()
    {
        if (version == Looks.Version) return;
        version = Looks.Version;
        nextFind = 0f;
        moves.Clear();
        Array.Clear(stickers, 0, StickerMax);
        hasSticker = false;
        foreach (var (k, v) in Looks.Now(LookKind.Ui).Values)
        {
            if (k.StartsWith(MoveKey, StringComparison.Ordinal) && LookSpot.Read(v) is { } spot && !spot.IsNone) moves[k[MoveKey.Length..]] = spot;
            else if (k.StartsWith(StickerKey, StringComparison.Ordinal) && int.TryParse(k[StickerKey.Length..], out var n) && n >= 0 && n < StickerMax && LookSticker.Read(v) is { } s) { stickers[n] = s; hasSticker = true; }
        }
        any = moves.Count > 0;
    }

    public static void Tick()
    {
        Read();
        Back();
        if (any || rests.Count > 0 || Editing) Move();
        for (int i = 0; i < StickerMax; i++) if (hasSticker || pasted[i]) Paste(i);
    }

    private static void Move()
    {
        bool find = Editing || Time.unscaledTime >= nextFind;
        if (find) nextFind = Time.unscaledTime + 0.5f;
        bool menu = MenuOpen;
        foreach (var p in Parts)
        {
            if (!Editing && !moves.ContainsKey(p.Key)) continue;
            if (p.Menu ? !menu : !find) { if (p.Menu) p.Now.Clear(); }
            else
            {
                p.Now.Clear();
                p.Now.AddRange(p.Find());
            }
        }

        gone.Clear();
        foreach (var (id, r) in rests) if (!r.T) gone.Add(id);
        foreach (var id in gone) rests.Remove(id);

        foreach (var p in Parts)
        {
            bool moved = moves.TryGetValue(p.Key, out var spot);
            var mid = Vector3.zero;
            int count = 0;
            foreach (var t in p.Now)
            {
                if (!t) continue;
                int id = t.GetInstanceID();
                Vector3 pos = t.localPosition, scale = t.localScale;
                if (rests.TryGetValue(id, out var r))
                {
                    if (pos != r.PutPos) r.Pos = pos;
                    if (scale != r.PutScale) r.Scale = scale;
                    r.PutPos = pos;
                    r.PutScale = scale;
                }
                else if (!moved) continue;
                else r = new Rest { T = t, Pos = pos, Scale = scale };
                rests[id] = r;
                mid += r.Pos;
                count++;
            }
            if (count == 0) continue;
            mid /= count;
            float size = moved ? spot.Size / 100f : 1f;
            foreach (var t in p.Now)
            {
                if (!t || !rests.TryGetValue(t.GetInstanceID(), out var r)) continue;
                if (!moved)
                {
                    t.localPosition = r.Pos;
                    t.localScale = r.Scale;
                    rests.Remove(t.GetInstanceID());
                    continue;
                }
                var to = mid + (r.Pos - mid) * size + new Vector3(spot.X, spot.Y);
                to.z = r.Pos.z;
                var big = new Vector3(r.Scale.x * size, r.Scale.y * size, r.Scale.z);
                if (t.localPosition != to) t.localPosition = to;
                if (t.localScale != big) t.localScale = big;
                r.PutPos = t.localPosition;
                r.PutScale = t.localScale;
                rests[t.GetInstanceID()] = r;
            }
            if (!moved) p.Now.Clear();
        }

        if (Editing) return;
        foreach (var (id, r) in rests.ToArray())
        {
            if (!r.T || Parts.Any(p => moves.ContainsKey(p.Key) && p.Now.Any(t => t && t.GetInstanceID() == id))) continue;
            if (r.T.localPosition == r.PutPos) r.T.localPosition = r.Pos;
            if (r.T.localScale == r.PutScale) r.T.localScale = r.Scale;
            rests.Remove(id);
        }
    }

    private static Camera Cam => Camera.main;

    private static bool HudFree => Hud is { } h && h && h.gameObject.activeInHierarchy && !MeetingHud.Instance && !Minigame.Instance && !ExileController.Instance && !(h.Chat && h.Chat.IsOpenOrOpening);

    private static void Paste(int i)
    {
        var s = stickers[i];
        var r = pasted[i];
        var parent = s == null ? null : s.Menu ? MenuOpen ? Menu.transform : null : HudFree && !MenuOpen ? Hud.transform : null;
        if (!parent || !Cam || LookImages.Whole(s.Image) is not { } sprite)
        {
            if (r) { if (s == null) UnityEngine.Object.Destroy(r.gameObject); else if (r.gameObject.activeSelf) r.gameObject.SetActive(false); }
            return;
        }
        if (!r)
        {
            var go = new GameObject("Tohl_LookSticker") { layer = 5 };
            go.transform.SetParent(parent, false);
            pasted[i] = r = go.AddComponent<SpriteRenderer>();
        }
        else if (r.transform.parent != parent) r.transform.SetParent(parent, false);
        if (!r.gameObject.activeSelf) r.gameObject.SetActive(true);
        if (r.sprite != sprite) r.sprite = sprite;
        r.sortingOrder = s.Menu ? 900 + i : 0;
        var cam = Cam;
        var at = cam.ViewportToWorldPoint(new Vector3(0.5f + s.Spot.X, 0.5f + s.Spot.Y, 10f));
        at.z = parent.position.z - (s.Menu ? 8f : 1f) - i * 0.001f;
        r.transform.position = at;
        float height = cam.orthographicSize * 2f * 0.2f * s.Spot.Size / 100f, big = height / Mathf.Max(0.01f, sprite.bounds.size.y);
        var p = parent.lossyScale;
        r.transform.localScale = new Vector3(big / Mathf.Max(0.001f, p.x), big / Mathf.Max(0.001f, p.y), 1f);
    }

    private static void Back()
    {
        if (!MenuOpen) return;
        var d = Looks.Now(LookKind.Ui);
        var name = d.Text("winimg");
        var color = d.Color("base");
        if (name.Length == 0 && color == null) { if (back) back.gameObject.SetActive(false); return; }
        var panel = Menu.transform.Find("PanelSprite");
        var ps = panel ? panel.GetComponent<SpriteRenderer>() : null;
        if (!ps || !ps.sprite) return;
        var size = ps.drawMode == SpriteDrawMode.Simple ? (Vector2)ps.sprite.bounds.size : ps.size;
        size -= new Vector2(0.32f / Mathf.Max(0.01f, panel.localScale.x), 0.3f / Mathf.Max(0.01f, panel.localScale.y));
        var sprite = name.Length > 0 ? LookImages.Cut(name, size.x * panel.localScale.x / (size.y * panel.localScale.y)) : null;
        if (!sprite && color == null) { if (back) back.gameObject.SetActive(false); return; }
        if (!back)
        {
            var go = new GameObject("Tohl_LookBack") { layer = panel.gameObject.layer };
            go.transform.SetParent(panel, false);
            back = go.AddComponent<SpriteRenderer>();
        }
        if (!back.gameObject.activeSelf) back.gameObject.SetActive(true);
        back.sortingOrder = ps.sortingOrder;
        var use = sprite ? sprite : SettingsUI.MenuArt.Round(0.08f);
        if (back.sprite != use) back.sprite = use;
        var tint = sprite ? new Color(1f, 1f, 1f, d.Number("imgalpha") / 100f) : Looks.Base(color.Value);
        if (back.color != tint) back.color = tint;
        if (sprite)
        {
            back.drawMode = SpriteDrawMode.Simple;
            var b = sprite.bounds.size;
            back.transform.localScale = new Vector3(size.x / b.x, size.y / b.y, 1f);
        }
        else
        {
            back.drawMode = SpriteDrawMode.Sliced;
            back.size = size;
            back.transform.localScale = Vector3.one;
        }
        back.transform.localPosition = new Vector3(0f, 0f, -0.1f / Mathf.Max(0.01f, panel.lossyScale.z));
    }

    public static bool Editing { get; private set; }
    private static LookDesign design;
    private static object picked;
    private static bool dragging, listing;
    private static Vector2 from, fileScroll;
    private static LookSpot start;
    private static string[] files = Array.Empty<string>();
    private static float nextArea;

    public static void Open()
    {
        if (Editing) return;
        design = Looks.Editable();
        if (design == null) return;
        Editing = true;
        picked = null;
        dragging = listing = false;
        nextArea = 0f;
        HostPanel.IsOpen = false;
    }

    public static void Close()
    {
        if (!Editing) return;
        Editing = false;
        Looks.Edited(design);
        design = null;
        picked = null;
        SettingsUI.LookPage.Show();
    }

    public static void Command(ChatCommandContext _)
    {
        if (!HudManager.InstanceExists) return;
        HudManager.Instance.Chat.ForceClosed();
        Open();
    }

    private static LookSpot SpotOf(object o) => o is Part p ? LookSpot.Read(design.Text(MoveKey + p.Key)) ?? new LookSpot(0f, 0f, 100) : o is int i && LookSticker.Read(design.Text(StickerKey + i)) is { } s ? s.Spot : default;

    private static void Put(object o, LookSpot spot)
    {
        if (o is Part p) design.Put(MoveKey + p.Key, spot.IsNone ? null : spot.ToString());
        else if (o is int i && LookSticker.Read(design.Text(StickerKey + i)) is { } s)
        {
            s.Spot = spot;
            design.Put(StickerKey + i, s.ToString());
        }
        Looks.Touch();
    }

    private static void Reset(object o)
    {
        if (o is int i) { design.Put(StickerKey + i, null); picked = null; }
        else if (o is Part p) design.Put(MoveKey + p.Key, null);
        Looks.Touch();
    }

    private static void Resize(int by)
    {
        if (picked == null) return;
        var s = SpotOf(picked);
        Put(picked, new LookSpot(s.X, s.Y, s.Size + by));
    }

    private static Rect Around(IEnumerable<Transform> ts)
    {
        var cam = Cam;
        bool has = false;
        Bounds all = default;
        foreach (var t in ts)
        {
            if (!t || !t.gameObject.activeInHierarchy) continue;
            foreach (var r in t.GetComponentsInChildren<Renderer>())
            {
                if (!r || !r.enabled || r.TryCast<SpriteMask>() != null || r.name == "Tohl_LookSticker") continue;
                var b = r.bounds;
                if (b.size.x < 0.01f || b.size.y < 0.01f || b.size.x > 40f) continue;
                if (has) all.Encapsulate(b);
                else { all = b; has = true; }
            }
        }
        if (!has || !cam) return default;
        Vector3 a = cam.WorldToScreenPoint(all.min), z = cam.WorldToScreenPoint(all.max);
        return Rect.MinMaxRect(a.x, Screen.height - z.y, z.x, Screen.height - a.y);
    }

    private static Rect Cross(Rect a, Rect b)
    {
        var r = Rect.MinMaxRect(Mathf.Max(a.xMin, b.xMin), Mathf.Max(a.yMin, b.yMin), Mathf.Min(a.xMax, b.xMax), Mathf.Min(a.yMax, b.yMax));
        return r.width > 4f && r.height > 4f ? r : default;
    }

    private static void Areas()
    {
        if (!dragging && Time.unscaledTime < nextArea) return;
        nextArea = Time.unscaledTime + 0.25f;
        var screen = new Rect(0f, 0f, Screen.width, Screen.height);
        bool menu = MenuOpen;
        var panel = menu && Menu.transform.Find("PanelSprite") is { } ps && ps ? Around(One(ps)) : default;
        foreach (var p in Parts)
        {
            if (p.Menu != menu) { p.Area = default; continue; }
            if (p.Key == "window") { p.Area = Cross(panel, screen); continue; }
            if (dragging && picked != p) continue;
            var r = Around(p.Find());
            p.Area = Cross(p.Key == "page" ? Cross(r, panel) : r, screen);
        }
    }

    private static Rect StickerArea(int i) => stickers[i] is { } s && s.Menu == MenuOpen && pasted[i] && pasted[i].gameObject.activeInHierarchy ? Around(One(pasted[i].transform)) : default;

    private static float K => Mathf.Max(0.5f, Screen.width / 1920f);
    private static Rect Bar => new(Screen.width / 2f - 620f * K, Screen.height - 176f * K, 1240f * K, 160f * K);
    private static Rect Shelf => new(Screen.width / 2f - 420f * K, Screen.height * 0.1f, 840f * K, Screen.height * 0.6f);

    public static void EditTick()
    {
        if (!Editing) return;
        if (!HudManager.InstanceExists || MeetingHud.Instance) { Close(); return; }
        if (Input.GetKeyDown(KeyCode.Escape)) { if (listing) listing = false; else Close(); return; }
        Areas();
        var mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
        bool ui = Bar.Contains(mouse) || listing;
        float wheel = Input.mouseScrollDelta.y;
        if (!ui && Mathf.Abs(wheel) > 0.01f) Resize(wheel > 0f ? 5 : -5);
        if (Input.GetMouseButtonDown(0) && !ui)
        {
            picked = Under(mouse);
            dragging = picked != null;
            from = mouse;
            if (dragging) start = SpotOf(picked);
        }
        if (dragging && Input.GetMouseButton(0))
        {
            var d = mouse - from;
            if (d.sqrMagnitude > 9f) Put(picked, Shifted(d));
        }
        if (Input.GetMouseButtonUp(0)) dragging = false;
        if (Input.GetMouseButtonDown(1) && !ui && Under(mouse) is { } hit) Reset(hit);
        if (picked != null && !dragging)
        {
            var key = Vector2.zero;
            if (Input.GetKeyDown(KeyCode.LeftArrow)) key.x = -2f;
            if (Input.GetKeyDown(KeyCode.RightArrow)) key.x = 2f;
            if (Input.GetKeyDown(KeyCode.UpArrow)) key.y = -2f;
            if (Input.GetKeyDown(KeyCode.DownArrow)) key.y = 2f;
            if (key != Vector2.zero) { start = SpotOf(picked); Put(picked, Shifted(key)); }
        }
    }

    private static LookSpot Shifted(Vector2 d)
    {
        if (picked is int) return new LookSpot(start.X + d.x / Screen.width, start.Y - d.y / Screen.height, start.Size);
        var part = (Part)picked;
        var parent = part.Now.FirstOrDefault(t => t)?.parent;
        float unit = Cam ? Cam.orthographicSize * 2f / Screen.height : 0.01f;
        var s = parent ? parent.lossyScale : Vector3.one;
        return new LookSpot(start.X + d.x * unit / Mathf.Max(0.01f, s.x), start.Y - d.y * unit / Mathf.Max(0.01f, s.y), start.Size);
    }

    private static object Under(Vector2 at)
    {
        for (int i = StickerMax - 1; i >= 0; i--) if (StickerArea(i).Contains(at)) return i;
        return Parts.Where(p => p.Area.width > 0f && p.Area.Contains(at)).OrderBy(p => p.Area.width * p.Area.height).FirstOrDefault();
    }

    private static GUIStyle sFrame, sPicked, sName, sBack, sText, sButton;
    private static float styled = -1f;

    private static void Styles()
    {
        if (Mathf.Approximately(styled, K)) return;
        styled = K;
        int r = Mathf.Max(4, Mathf.RoundToInt(8f * K));
        GUIStyle Plain(Color c) => new GUIStyle { normal = { background = HostPanel.RoundTex(c, r) } }.Border(r);
        sFrame = Plain(new Color(1f, 1f, 1f, 0.12f));
        sPicked = Plain(new Color(0.78f, 0.62f, 1f, 0.38f));
        sBack = Plain(new Color(0.06f, 0.07f, 0.12f, 0.96f));
        sName = new GUIStyle { fontSize = Mathf.Max(10, Mathf.RoundToInt(20f * K)), fontStyle = FontStyle.Bold, alignment = TextAnchor.UpperLeft, normal = { textColor = new Color(1f, 0.85f, 0.35f) } };
        sText = new GUIStyle { fontSize = Mathf.Max(11, Mathf.RoundToInt(22f * K)), alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };
        sButton = new GUIStyle
        {
            fontSize = Mathf.Max(11, Mathf.RoundToInt(22f * K)), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter,
            normal = { background = HostPanel.RoundTex(new Color(0.2f, 0.25f, 0.42f), r), textColor = Color.white },
            hover = { background = HostPanel.RoundTex(new Color(0.3f, 0.37f, 0.6f), r), textColor = Color.white },
        }.Border(r);
    }

    public static void Draw()
    {
        if (!Editing) return;
        Styles();
        if (Event.current.type == EventType.Repaint)
        {
            foreach (var p in Parts)
            {
                if (p.Area.width <= 0f || p.Key == "window" && picked != p) continue;
                GUI.Box(p.Area, GUIContent.none, picked == p ? sPicked : sFrame);
                GUI.Label(new Rect(p.Area.x + 4f, p.Area.y + 2f, 400f * K, 26f * K), GetString("Look.Place." + p.Key), sName);
            }
            for (int i = 0; i < StickerMax; i++) if (StickerArea(i) is { width: > 0f } a) GUI.Box(a, GUIContent.none, picked is int n && n == i ? sPicked : sFrame);
        }
        var bar = Bar;
        GUI.Box(bar, GUIContent.none, sBack);
        var what = picked is Part q ? GetString("Look.Place." + q.Key) : picked is int k ? LookSticker.Read(design.Text(StickerKey + k))?.Image ?? "" : null;
        GUI.Label(new Rect(bar.x, bar.y + 8f * K, bar.width, 34f * K), what == null ? GetString("Look.PlaceHint") : $"{what}  {SpotOf(picked).Size}%", sText);
        bool touch = Platform.PlatformInfo.Touch;
        if (!touch) GUI.Label(new Rect(bar.x, bar.y + 42f * K, bar.width, 30f * K), GetString("Look.PlaceKeys"), sText);
        int buttons = touch ? 5 : 6;
        float w = (bar.width - 10f * K * (buttons + 1)) / buttons, y = bar.y + 86f * K, x = bar.x + 10f * K;
        bool Btn(string text)
        {
            var hit = GUI.Button(new Rect(x, y, w, 58f * K), text, sButton);
            x += w + 10f * K;
            return hit;
        }
        if (!touch && Btn(GetString("Look.PlaceImage"))) { files = LookImages.Files(); listing = !listing; page = 0; }
        if (Btn("－")) Resize(-5);
        if (Btn("＋")) Resize(5);
        if (Btn(GetString(picked is int ? "Look.PlaceRemove" : "Look.PlaceReset")) && picked != null) Reset(picked);
        if (MenuOpen)
        {
            if (Btn(GetString("Look.PlaceLobby"))) ToLobby();
        }
        else if (Btn(GetString("Look.PlaceResetAll"))) { foreach (var p in Parts) if (!p.Menu) design.Put(MoveKey + p.Key, null); Looks.Touch(); }
        if (Btn(GetString("Look.PlaceDone"))) { Close(); return; }
        if (listing) DrawShelf();
    }

    private static int page;

    private static void DrawShelf()
    {
        var r = Shelf;
        GUI.Box(r, GUIContent.none, sBack);
        float pad = 14f * K, h = 56f * K;
        const int cols = 4, rows = 2;
        GUI.Label(new Rect(r.x, r.y + pad, r.width, h), files.Length == 0 ? GetString("Look.NoImages") : GetString("Look.PickImage"), sText);
        float cw = (r.width - pad * (cols + 1)) / cols, ch = (r.height - h * 2f - pad * (rows + 3)) / rows;
        for (int i = 0; i < cols * rows; i++)
        {
            int n = page * cols * rows + i;
            if (n >= files.Length) break;
            var cell = new Rect(r.x + pad + (i % cols) * (cw + pad), r.y + h + pad * 2f + i / cols * (ch + pad), cw, ch);
            bool hit = GUI.Button(cell, GUIContent.none, sButton);
            if (LookImages.Texture(files[n]) is { } t)
            {
                float s = Mathf.Min((cell.width - pad) / t.width, (cell.height - pad) / t.height);
                var box = new GUIStyle { normal = { background = t } };
                GUI.Box(new Rect(cell.center.x - t.width * s / 2f, cell.center.y - t.height * s / 2f, t.width * s, t.height * s), GUIContent.none, box);
            }
            else GUI.Label(cell, GetString("Look.BadImage"), sText);
            if (hit) { Stick(files[n]); return; }
        }
        float bw = (r.width - pad * 5f) / 4f, y = r.yMax - h - pad;
        if (GUI.Button(new Rect(r.x + pad, y, bw, h), GetString("Look.OpenFolder"), sButton)) LookImages.OpenFolder();
        if (GUI.Button(new Rect(r.x + pad * 2f + bw, y, bw, h), GetString("Look.ReloadImages"), sButton)) { LookImages.Reload(); files = LookImages.Files(); page = 0; Looks.Touch(); }
        if (GUI.Button(new Rect(r.x + pad * 3f + bw * 2f, y, bw, h), GetString("Look.NextImages"), sButton)) page = (page + 1) * cols * rows < files.Length ? page + 1 : 0;
        if (GUI.Button(new Rect(r.x + pad * 4f + bw * 3f, y, bw, h), GetString("Look.CloseColor"), sButton)) listing = false;
    }

    internal static void Stick(string file)
    {
        for (int i = 0; i < StickerMax; i++)
        {
            if (design.Text(StickerKey + i).Length > 0) continue;
            design.Put(StickerKey + i, new LookSticker { Image = file, Menu = MenuOpen, Spot = new LookSpot(0f, 0f, 100) }.ToString());
            picked = i;
            listing = false;
            Looks.Touch();
            return;
        }
    }

    private static void ToLobby()
    {
        Close();
        SettingsUI.LookPage.SaveNow();
        if (Menu) Menu.Close();
        _ = new LateTask(Open, 0.4f, "LookLayout");
    }

    [HarmonyLib.HarmonyPatch(typeof(PassiveButtonManager), nameof(PassiveButtonManager.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    private static class BlockButtonsPatch
    {
        public static bool Prefix(PassiveButtonManager __instance)
        {
            if (!Editing) return true;
            __instance.HandleMouseOut();
            return false;
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(KeyboardJoystick), nameof(KeyboardJoystick.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    private static class MovePatch
    {
        public static bool Prefix() => !Editing;
    }
}

public class LookLayoutHost : MonoBehaviour
{
    public LookLayoutHost(IntPtr ptr) : base(ptr) { }
    public void Awake() => useGUILayout = false;
    public void Update()
    {
        try { LookLayout.EditTick(); }
        catch (Exception e) { Logger.Exception(e, "LookLayout"); }
    }
    public void LateUpdate()
    {
        try { LookLayout.Tick(); }
        catch (Exception e) { Logger.Exception(e, "LookLayout"); }
    }
    public void OnGUI()
    {
        if (LookLayout.Editing) LookLayout.Draw();
    }
}
