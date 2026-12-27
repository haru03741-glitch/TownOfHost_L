using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using TownOfHostL.Roles.Core;
using TownOfHostL.Platform;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 役職辞典。全部の役職を陣営ごと・五十音順に並べ、選んだ役職の名前・陣営・出どころ (From)・説明・今の設定を出す。
/// タイトル画面のボタン、試合中の右上の本のボタン、F4 キー、チャットの /dic で開く。どこでも見られる (自分の画面だけ。通信はしない)。
/// </summary>
/// <remarks>
/// 見せ方の案は役職の説明画面 (KYMario/TownOfHost-K@c2afccd3 Modules/RoleInfoShower.cs を TownOfHost-hamo rar006/TownOfHost-hamo@f7b00a9e が広げた物) で、IMGUI で一から描く。
/// 白い紙の見た目・タブの並び・各部の大きさは、TownOfHost-hamo の役職ガイドと同じ。OnGUI の扱いは <see cref="HostPanel"/> と同じ (閉じている間は OnGUI ごと止め、中身の組み直しは選び直した時だけ)。
/// 役職の使い方の動く絵は <see cref="RoleAnimView"/> (アニメーションパック)。
/// </remarks>
public class RoleDictionary : MonoBehaviour
{
    public RoleDictionary(IntPtr ptr) : base(ptr) { }

    public static RoleDictionary Instance;
    static bool open;
    public static bool IsOpen => open;

    public static void Toggle() => SetOpen(!open);

    // 「チャットに出す」ボタンで、選んだ役職の説明と今の設定をシステムメッセージで自分にだけ出す (/r 役職名 と同じ形)。
    // 役職を押しただけでは出さない (読んでいるだけなのに、何の役職を見ているかが画面を見た人に分からないように)。
    // 同じ役職を続けて押した時は少し間を空けるまで出さない (連打でチャットが埋まらないように)
    const float PostInterval = 1.5f;
    static CustomRoles lastPosted = CustomRoles.NotAssigned;
    static float lastPostedAt = -100f;
    static void PostRoleInfo(CustomRoles role)
    {
        float now = Time.realtimeSinceStartup;
        if (role == lastPosted && now - lastPostedAt < PostInterval) return;
        lastPosted = role;
        lastPostedAt = now;
        Utils.ShowRoleInfoToMe(role);
    }
    public static void SetOpen(bool value)
    {
        open = value;
        if (!value && typing) SetTyping(false);
        if (Instance != null) Instance.enabled = value;
        if (!value) { RoleAnimView.Close(); return; }
        listDirty = detailDirty = true;
        scroll = scrollShown = 0f;
        busyWith = Busy();
        // 部屋の中では、hamo と同じく今入っている役職だけを並べる (押すと全部に切り替わる)
        onlyEnabled = InRoom && Options.CustomRoleSpawnChances.Keys.Any(SafeEnabled);
        FocusMine();
        RoleDicText.Refresh();
    }

    public void Awake()
    {
        Instance = this;
        useGUILayout = false;
        enabled = false;
    }

    // 会議・チャット・タスクの画面・試合の終わりが始まったら、hamo と同じく閉じる (その間に開いた物はそのまま)
    static int busyWith;
    static int Busy()
    {
        int b = MeetingHud.Instance ? 1 : 0;
        if (HudManager.InstanceExists && HudManager.Instance.Chat && HudManager.Instance.Chat.IsOpenOrOpening) b |= 2;
        if (Minigame.Instance) b |= 4;
        if (AmongUsClient.Instance && AmongUsClient.Instance.GameState == InnerNet.InnerNetClient.GameStates.Ended) b |= 8;
        return b;
    }

    public void Update()
    {
        int busy = Busy();
        if ((busy & ~busyWith) != 0) { SetOpen(false); return; }
        busyWith = busy;
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (typing) SetTyping(false);
            else SetOpen(false);
            return;
        }
        if (!typing)
        {
            // 矢印キー: ↑↓ で役職を選び、←→ で左のタブを替える。/ で検索欄へ。スペースで絵を止める
            if (Input.GetKeyDown(KeyCode.DownArrow)) MoveSelection(1);
            else if (Input.GetKeyDown(KeyCode.UpArrow)) MoveSelection(-1);
            else if (Input.GetKeyDown(KeyCode.RightArrow)) MoveTab(1);
            else if (Input.GetKeyDown(KeyCode.LeftArrow)) MoveTab(-1);
            else if (Input.GetKeyDown(KeyCode.Space) && RoleAnimView.Now is { } view) view.Paused = !view.Paused;
            else if (Input.GetKeyDown(KeyCode.Slash) || Input.GetKeyDown(KeyCode.KeypadDivide)) SetTyping(true);
            return;
        }
        if (Input.GetKeyDown(KeyCode.DownArrow)) MoveSelection(1);
        else if (Input.GetKeyDown(KeyCode.UpArrow)) MoveSelection(-1);
        var changed = false;
        var sb = new StringBuilder(search ?? "");
        foreach (var c in TextInput.Frame)
        {
            if (c == '\b') { if (sb.Length > 0) { sb.Length--; changed = true; } }
            else if (c == '\n' || c == '\r') SetTyping(false);
            else if (!char.IsControl(c) && sb.Length < 30) { sb.Append(c); changed = true; }
        }
        var ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        if (ctrl && Input.GetKeyDown(KeyCode.V)) { sb.Append((GUIUtility.systemCopyBuffer ?? "").Replace("\n", " ")); if (sb.Length > 30) sb.Length = 30; changed = true; }
        if (changed) { search = sb.ToString(); listDirty = true; cmdText = null; }
    }

    static bool typing;
    public static bool Typing => open && typing;
    static void SetTyping(bool value)
    {
        if (value && !typing) TextInput.Begin(search ?? "");
        else if (!value && typing) TextInput.End();
        typing = value;
        Input.imeCompositionMode = value ? IMECompositionMode.On : IMECompositionMode.Auto;
    }

    [HarmonyLib.HarmonyPatch(typeof(PassiveButtonManager), nameof(PassiveButtonManager.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class BlockButtonsPatch
    {
        public static bool Prefix(PassiveButtonManager __instance)
        {
            if (!open) return true;
            __instance.HandleMouseOut();
            return false;
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(KeyboardJoystick), nameof(KeyboardJoystick.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class MovePatch
    {
        // 検索欄に字を打っている間は、キーで自分のキャラを動かさない。
        // 開いている間は矢印キーで辞典を動かすので、矢印キーを押している間だけ止める (WASD での移動や使用・通報のキーは通す)
        public static bool Prefix() => !Typing && !(open && ArrowHeld());

        static bool ArrowHeld() => Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.DownArrow)
            || Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.RightArrow);
    }

    static void MoveSelection(int delta)
    {
        if (listDirty) BuildList();
        if (tab == Tab.Command) { StepCommand(delta); return; }
        if (tab == Tab.Mine && !mineAddons || shown.Count == 0) return;
        int at = shown.FindIndex(x => x.Role == selected);
        at = at < 0 ? 0 : Mathf.Clamp(at + delta, 0, shown.Count - 1);
        selected = shown[at].Role;
        detailDirty = true;
        scrollToSelected = true;
    }

    static void MoveTab(int delta)
    {
        int at = Mathf.Max(0, Array.FindIndex(Heads, h => h.tab == tab));
        Go(Heads[(at + delta + Heads.Length) % Heads.Length].tab);
    }

    public static void CheckHotkey()
    {
        if (!Input.GetKeyDown(KeyCode.F4)) return;
        try
        {
            if (HudManager.InstanceExists && HudManager.Instance.Chat != null && HudManager.Instance.Chat.IsOpenOrOpening) return;
        }
        catch { }
        Toggle();
    }


    // 並びは hamo の役職ガイドと同じ
    enum Tab { Mine, All, Impostor, Madmate, Crewmate, Neutral, Unit, Ghost, AddOn, Command }
    static readonly List<CustomRoles> mine = new();
    static Texture2D bar;
    static Tab tab = Tab.All;
    /// <summary>自分の役職の欄で、属性の方を見ているか</summary>
    static bool mineAddons;
    static bool onlyEnabled;
    static string search = "";
    static CustomRoles selected = CustomRoles.NotAssigned;
    static bool InRoom => HudManager.InstanceExists && PlayerControl.LocalPlayer != null;

    sealed class Entry
    {
        public CustomRoles Role;
        public string Name;
        /// <summary>ひとことの説明 (無ければ空)。検索でも使う</summary>
        public string Summary;
        public Tab Team;
        public Color Color;
    }

    static List<Entry> all;
    // コマンドの欄 (ホスト用のコマンドもここで見る。/h ではホスト用をチャットに出さない)
    static List<ChatCommandTable.DictionaryCommand> cmds;
    static readonly Dictionary<CustomRoles, Entry> extra = new();
    static readonly List<Entry> shown = new();
    // 一覧に並べる行。Entry が null の行は陣営の見出し
    static readonly List<(Entry entry, Tab team, int count)> rows = new();
    // 陣営の見出しと、一覧の中での高さ (I・M・C などのボタンで飛ぶ)
    static readonly List<(Tab team, float y)> heads = new();
    static bool scrollToSelected;
    static bool listDirty = true, detailDirty = true;
    static (SupportedLangs, int) builtLang;
    static int builtPacks;
    /// <summary>役職パックが変わった時に、次に描く時に一覧を作り直させる</summary>
    public static void Forget() => builtPacks = -1;
    static int PackState => (int)RoleSet.On;
    // 表を作った時の言語と、翻訳ファイルの読み直しの回数
    static (SupportedLangs, int) CurrentLang()
        => (TranslationController.InstanceExists && TranslationController.Instance.currentLanguage != null ? TranslationController.Instance.currentLanguage.languageID : (SupportedLangs)(-1), Translator.Revision);

    static Entry MakeEntry(CustomRoles role)
    {
        var name = Plain(Utils.GetRoleName(role));
        if (name.Length == 0) return null;
        var color = Utils.GetRoleColor(role);
        var summary = Plain(RoleDicText.Summary(role) ?? (Translator.HasString(role + "Info") ? GetString(role + "Info") : ""));
        if (summary.Length > 34) summary = summary[..33] + "…";
        return new Entry
        {
            Role = role,
            Name = name,
            Summary = summary,
            Team = TeamOf(role),
            Color = Bright(color),
        };
    }

    static Entry EntryOf(CustomRoles role)
    {
        foreach (var e in all) if (e.Role == role) return e;
        if (!extra.TryGetValue(role, out var x))
        {
            try { x = MakeEntry(role); } catch { x = null; }
            extra[role] = x;
        }
        return x;
    }

    static List<CustomRoles> MyRoles()
    {
        mine.Clear();
        try
        {
            var pc = PlayerControl.LocalPlayer;
            if (pc == null || GameStates.IsLobbyRoom || !GameStates.InMatch) return mine;
            var main = pc.GetCustomRole();
            if (main != CustomRoles.NotAssigned) mine.Add(main);
            var subs = pc.GetCustomSubRoles();
            if (subs != null) foreach (var s in subs) if (s != CustomRoles.NotAssigned && !mine.Contains(s)) mine.Add(s);
        }
        catch { }
        return mine;
    }

    static void FocusMine()
    {
        var roles = MyRoles();
        if (roles.Count == 0)
        {
            if (tab == Tab.Mine) tab = Tab.All;
            return;
        }
        tab = Tab.Mine;
        mineAddons = false;
        selected = roles[0];
    }

    static void BuildAll()
    {
        all = new();
        extra.Clear();
        CompareInfo ja = null;
        try { ja = CultureInfo.GetCultureInfo("ja-JP").CompareInfo; } catch { }
        foreach (var role in Options.CustomRoleSpawnChances.Keys)
        {
            try
            {
                if (!RoleSet.Has(role)) continue;
                if (role.IsDontShowOptionRole() && !role.IsVanilla()) continue;
                if (role.AliasOf() != CustomRoles.NotAssigned) continue;
                if (!Translator.HasString(role.ToString())) continue;
                var entry = MakeEntry(role);
                if (entry != null) all.Add(entry);
            }
            catch (Exception ex) { Logger.Warn($"役職辞典に {role} を入れられませんでした: {ex.Message}", nameof(RoleDictionary)); }
        }
        Comparison<Entry> cmp = ja != null
            ? (a, b) => ja.Compare(a.Name, b.Name, CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth | CompareOptions.IgnoreCase)
            : (a, b) => string.CompareOrdinal(a.Name, b.Name);
        all.Sort((a, b) => a.Team != b.Team ? ((int)a.Team).CompareTo((int)b.Team) : cmp(a, b));
        cmds = null;
        try { cmds = ChatCommandTable.ForDictionary(); }
        catch (Exception ex) { Logger.Warn($"役職辞典にコマンドを入れられませんでした: {ex.Message}", nameof(RoleDictionary)); cmds = new(); }
        builtLang = CurrentLang();
        builtPacks = PackState;
    }

    static Tab TeamOf(CustomRoles role)
    {
        if (Roles.Ghost.GhostRoles.IsGhostRole(role)) return Tab.Ghost;
        if (role.IsAddOn() || role.IsOtherAddOn() || role == CustomRoles.Lovers) return Tab.AddOn;
        return role.GetCustomRoleTypes() switch
        {
            CustomRoleTypes.Impostor => Tab.Impostor,
            CustomRoleTypes.Madmate => Tab.Madmate,
            CustomRoleTypes.Neutral => Tab.Neutral,
            CustomRoleTypes.Unit => Tab.Unit,
            _ => Tab.Crewmate,
        };
    }

    static void BuildList()
    {
        listDirty = false;
        if (all == null) BuildAll();
        shown.Clear();
        rows.Clear();
        heads.Clear();
        if (tab == Tab.Command) return;
        var q = (search ?? "").Trim();
        if (tab == Tab.Mine)
        {
            foreach (var r in MyRoles().Skip(1))
                if (EntryOf(r) is { } me) { shown.Add(me); rows.Add((me, me.Team, 0)); }
            return;
        }
        // 名前で当たる物を先に、説明の文で当たる物 (「キル」「タスク」など) を後に並べる
        var bySummary = new List<Entry>();
        foreach (var e in all)
        {
            if (onlyEnabled && !SafeEnabled(e.Role)) continue;
            if (q.Length > 0 && e.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && e.Role.ToString().IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
            {
                if (e.Summary.Length > 0 && e.Summary.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) bySummary.Add(e);
                continue;
            }
            shown.Add(e);
        }
        float y = 0f;
        for (int i = 0; i < shown.Count; i++)
        {
            var e = shown[i];
            if (i == 0 || shown[i - 1].Team != e.Team)
            {
                int n = 0;
                for (int j = i; j < shown.Count && shown[j].Team == e.Team; j++) n += onlyEnabled ? Mathf.Max(1, CountOf(shown[j].Role)) : 1;
                rows.Add((null, e.Team, n));
                heads.Add((e.Team, y));
                y += CategoryH;
            }
            rows.Add((e, e.Team, 0));
            y += ItemH;
        }
        if (bySummary.Count > 0)
        {
            rows.Add((null, Tab.All, -bySummary.Count)); // 「説明で当たった役職」の見出し
            foreach (var e in bySummary) rows.Add((e, e.Team, 0));
            shown.AddRange(bySummary);
        }
    }

    static float RowHeight(int i) => rows[i].entry == null ? CategoryH : ItemH;
    static float ListHeight()
    {
        float h = 0f;
        for (int i = 0; i < rows.Count; i++) h += RowHeight(i);
        return h;
    }

    static bool SafeEnabled(CustomRoles role)
    {
        try { return role.IsEnable(); } catch { return false; }
    }

    static Color TeamColor(Tab t) => t switch
    {
        Tab.Impostor => new Color(0.87f, 0.16f, 0.16f),
        Tab.Madmate => new Color(0.74f, 0.33f, 0.16f),
        Tab.Crewmate => new Color(0.03f, 0.49f, 0.55f),
        Tab.Neutral => new Color(0.18f, 0.18f, 0.18f),
        Tab.Unit => new Color(0.10f, 0.42f, 0.70f),
        Tab.Ghost => new Color(0.38f, 0.31f, 0.64f),
        Tab.AddOn => new Color(0.01f, 0.45f, 0.31f),
        _ => new Color(0.05f, 0.45f, 0.72f),
    };
    static string TeamMark(Tab t) => t switch { Tab.Impostor => "I", Tab.Madmate => "M", Tab.Crewmate => "C", Tab.Neutral => "N", Tab.Unit => "U", Tab.Ghost => "G", _ => "A" };

    static readonly Regex HexTag = new(@"<#([0-9a-fA-F]{6,8})>", RegexOptions.Compiled);
    static readonly Regex ColorEq = new(@"<color=#([0-9a-fA-F]{6,8})>", RegexOptions.Compiled);
    static readonly Regex Unsupported = new(@"</?(size|line-height|line-indent|voffset|font|mark|sprite|align|alpha|cspace|indent|margin|mspace|nobr|noparse|pos|rotate|s|u|sub|sup|width|link|uppercase|lowercase|smallcaps|style|gradient)(=[^>]*)?>", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex AnyTag = new("<[^>]+>", RegexOptions.Compiled);

    static string Rich(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Replace("\\n", "\n");
        s = Unsupported.Replace(s, "");
        s = HexTag.Replace(s, m => $"<color=#{Lighten(m.Groups[1].Value)}>");
        s = ColorEq.Replace(s, m => $"<color=#{Lighten(m.Groups[1].Value)}>");
        return s;
    }

    static string Plain(string s) => AnyTag.Replace(s ?? "", "").Replace("\\n", " ").Trim();

    static string Lighten(string hex)
    {
        if (!TownOfHostL.Platform.HtmlColor.TryParse("#" + hex.Substring(0, 6), out var c)) return hex;
        return TownOfHostL.Platform.HtmlColor.ToRgb(Readable(c));
    }

    // 白い紙の上で読めるように、明るい色は暗くする
    static Color Readable(Color c)
    {
        var l = c.r * 0.3f + c.g * 0.59f + c.b * 0.11f;
        if (l <= 0.40f) return c;
        var k = 0.40f / l;
        return new Color(c.r * k, c.g * k, c.b * k);
    }

    // 黒いふちの中で見えるように、暗い色は明るくする
    static Color Bright(Color c)
    {
        var l = c.r * 0.3f + c.g * 0.59f + c.b * 0.11f;
        return l >= 0.22f ? c : Color.Lerp(c, Color.white, 0.32f - l);
    }

    static Texture2D Bar
    {
        get
        {
            if (bar != null) return bar;
            bar = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            bar.SetPixel(0, 0, Color.white);
            bar.Apply(false, true);
            return bar;
        }
    }

    // ---- 画面。大きさ・位置・色は TownOfHost-hamo の役職ガイド (rar006/TownOfHost-hamo) と同じ数字で置く ----
    // 1 単位 = 画面の高さの 1/6 (本編の画面の座標と同じ)。真ん中が (0, 0) で、上がプラス

    const float PanelW = 8.6f, PanelH = 5.6f;
    const float ListLeft = -4.08f, ListW = 1.65f, RoleListTop = -0.97f, RoleListH = 1.55f, ItemH = 0.33f, CategoryH = 0.22f;
    const float DetailX = -1.86f, DetailW = 5.72f;

    static readonly Color Ink = new(0.10f, 0.12f, 0.14f), Rule = new(0.15f, 0.17f, 0.18f, 0.8f), Line = new(0.13f, 0.15f, 0.16f), Row = new(0.84f, 0.86f, 0.87f), Dark = new(0.035f, 0.045f, 0.055f);

    static float sw, sh, scale = -1f, U, cx, cy;
    static float Unit => Mathf.Min(Screen.height / 6f, Screen.width / 8.9f);
    static Vector2 offset;
    static bool dragging;
    static Vector2 dragFrom;
    static Event ev;
    static EventType type;

    /// <summary>真ん中の位置と大きさから</summary>
    static Rect C(float x, float y, float w, float h) => new(cx + (x - w / 2f) * U, cy - (y + h / 2f) * U, w * U, h * U);
    /// <summary>左上の位置と大きさから</summary>
    static Rect L(float x, float y, float w, float h) => new(cx + x * U, cy - y * U, w * U, h * U);

    static void Fill(Rect r, Color c)
    {
        if (type != EventType.Repaint) return;
        var old = GUI.color; GUI.color = c; ImguiTex.Draw(r, Bar); GUI.color = old;
    }

    static readonly Dictionary<(int size, int look), GUIStyle> fonts = new();
    // look: 1 太字 / 2 折り返す / 上下左右は 4 の倍数で (0 左上 / 1 まん中 / 2 右上 / 3 左のまん中)
    static GUIStyle Font(float size, bool bold = true, bool wrap = false, int at = 0)
    {
        int px = Mathf.Max(7, Mathf.RoundToInt(size * 0.1f * U));
        var key = (px, (bold ? 1 : 0) | (wrap ? 2 : 0) | at << 2);
        if (fonts.TryGetValue(key, out var s) && s != null) return s;
        s = new GUIStyle { fontSize = px, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal, alignment = at switch { 1 => TextAnchor.MiddleCenter, 2 => TextAnchor.UpperRight, 3 => TextAnchor.MiddleLeft, _ => TextAnchor.UpperLeft } };
        s.normal.textColor = Color.white;
        s.wordWrap = wrap;
        return fonts[key] = s.Rich();
    }

    static void Text(Rect r, string text, GUIStyle style, Color c)
    {
        if (type != EventType.Repaint || string.IsNullOrEmpty(text)) return;
        var old = GUI.color; GUI.color = c; GUI.Label(r, text, style); GUI.color = old;
    }

    static readonly (float, float)[] Around = { (-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (-1, 1), (1, -1), (1, 1) };
    /// <summary>黒いふちの付いた役職の名前。入らない時は字を小さくする</summary>
    static void Outlined(Rect r, string text, float size, Color color, float offsetUnits)
    {
        if (type != EventType.Repaint) return;
        var style = Font(size);
        float need = ImguiCompat.CalcSize(style, new GUIContent(text)).x;
        if (need > r.width) style = Font(size * r.width / need);
        float o = Mathf.Max(1f, offsetUnits * U);
        foreach (var (dx, dy) in Around) Text(new Rect(r.x + dx * o, r.y + dy * o, r.width + 20f, r.height), text, style, Color.black);
        Text(new Rect(r.x, r.y, r.width + 20f, r.height), text, style, color);
    }

    static bool Over(Rect r) => !dragging && !barDrag && r.Contains(ev.mousePosition);
    static bool Hit(Rect r)
    {
        if (type != EventType.MouseDown || ev.button != 0 || !r.Contains(ev.mousePosition)) return false;
        ev.Use();
        return true;
    }

    /// <summary>hamo の形のボタン (黒いふち・白い面・下に色の線)</summary>
    static bool PaperButton(Rect r, string text, float size, Color accent, bool on, float under = 0.035f)
    {
        float b = 0.027f * U;
        Fill(r, Line);
        var face = new Rect(r.x + b, r.y + b, r.width - b * 2f, r.height - b * 2f);
        Fill(face, on ? Color.white : Over(r) ? new Color(0.88f, 0.88f, 0.82f) : new Color(0.92f, 0.92f, 0.92f));
        float lw = face.width * 0.92f, lh = under * U;
        Fill(new Rect(face.x + (face.width - lw) / 2f, face.yMax - lh * 1.5f, lw, lh), accent);
        var style = Font(size, at: 1);
        float need = type == EventType.Repaint ? ImguiCompat.CalcSize(style, new GUIContent(text)).x : 0f;
        if (need > face.width * 0.96f) style = Font(size * face.width * 0.96f / need, at: 1);
        Text(new Rect(face.x, face.y - lh * 0.6f, face.width, face.height), text, style, on ? new Color(0.12f, 0.14f, 0.16f) : new Color(0.28f, 0.29f, 0.28f));
        return Hit(r);
    }

    static Texture2D fold;
    const int FoldN = 160;
    // 右下の折れた角 (0.66 四方)。左上は紙、対角線から右下は折り返した紙
    static Texture2D Fold
    {
        get
        {
            if (fold != null) return fold;
            fold = new Texture2D(FoldN, FoldN, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[FoldN * FoldN];
            Color crease = new(0.68f, 0.68f, 0.63f), tip = new(0.86f, 0.85f, 0.78f), line = new(0.10f, 0.12f, 0.13f), light = new(0.96f, 0.94f, 0.85f);
            for (int iy = 0; iy < FoldN; iy++)
                for (int ix = 0; ix < FoldN; ix++)
                {
                    float x = (ix + 0.5f) / FoldN * 0.66f, y = (iy + 0.5f) / FoldN * 0.66f, d = (y - x - 0.06f) * 0.7071f;
                    Color c = d > 0f ? Color.white : Dark;
                    if (d <= 0f && x < 0.59f && y > 0.07f) c = Color.Lerp(crease, tip, Mathf.Clamp01((x - y + 0.06f) / 0.58f));
                    if (Mathf.Abs(d + 0.0283f) < 0.009f) c = Color.Lerp(c, light, 0.72f);
                    if (Mathf.Abs(d) < 0.02f) c = line;
                    if (d > 0f && y < 0.07f) c = Dark;
                    px[iy * FoldN + ix] = c;
                }
            fold.SetPixels32(px);
            fold.Apply(false, true);
            return fold;
        }
    }

    static float shownAt = -9f;
    static readonly Color Blue = new(0.31f, 0.77f, 0.97f), Red = new(1f, 0.4f, 0.4f), Green = new(0.55f, 0.85f, 0.45f);

    public void OnGUI()
    {
        sw = Screen.width; sh = Screen.height;
        if (!open) { enabled = false; return; }
        U = Unit;
        if (!Mathf.Approximately(scale, U)) { scale = U; fonts.Clear(); detailDirty = true; cmdText = null; }
        ev = Event.current;
        type = ev.type;
        cx = sw / 2f + offset.x; cy = sh / 2f + offset.y;

        // 紙と外枠
        if (type == EventType.Repaint)
        {
            Fill(C(0f, 0.33f, PanelW + 0.14f, PanelH + 0.14f - 0.66f), Dark);
            Fill(L(-PanelW / 2f - 0.07f, -PanelH / 2f + 0.59f, PanelW + 0.14f - 0.66f, 0.66f), Dark);
            Fill(C(0f, 0.295f, PanelW, PanelH - 0.59f), Color.white);
            Fill(L(-PanelW / 2f, -PanelH / 2f + 0.59f, PanelW + 0.07f - 0.66f, 0.59f), Color.white);
            var old = GUI.color; GUI.color = Color.white;
            ImguiTex.Draw(L(PanelW / 2f + 0.07f - 0.66f, -PanelH / 2f + 0.59f, 0.66f, 0.66f), Fold);
            GUI.color = old;
        }
        Fill(C(0f, 2.45f, PanelW, 0.65f), new Color(0.16f, 0.20f, 0.24f));
        Text(L(-3.95f, 2.70f, 6.8f, 0.5f), GetString("RoleDictionary.Guide"), Font(2.25f), Color.white);
        var close = C(3.95f, 2.45f, 0.48f, 0.48f);
        Fill(close, Over(close) ? new Color(0.78f, 0.15f, 0.18f) : new Color(0.38f, 0.09f, 0.12f, 0.98f));
        Text(close, "×", Font(2.8f, at: 1), Color.white);
        if (Hit(close)) { SetOpen(false); return; }

        // 題の帯をつかむと動かせる
        if (type == EventType.MouseDown && ev.button == 0 && C(0f, 2.45f, PanelW, 0.65f).Contains(ev.mousePosition)) { dragging = true; dragFrom = ev.mousePosition - offset; ev.Use(); }
        else if (type == EventType.MouseDrag && dragging) { offset = ev.mousePosition - dragFrom; ev.Use(); }
        else if (type == EventType.MouseUp) dragging = false;
        offset.x = Mathf.Clamp(offset.x, -sw * 0.45f, sw * 0.45f); offset.y = Mathf.Clamp(offset.y, -sh * 0.45f, sh * 0.45f);

        // 左のタブ
        Fill(C(-2.21f, -0.15f, 0.035f, 4.85f), Line);
        float tabY = 1.72f;
        foreach (var (key, t, color) in Heads)
        {
            if (PaperButton(C(-3.25f, tabY, 1.76f, 0.66f), GetString(key), 1.55f, color, t == tab, 0.055f) && t != tab) Go(t);
            tabY -= 0.78f;
        }

        if (RoleDicText.TakeChanged() || all == null || builtLang != CurrentLang() || builtPacks != PackState) { all = null; listDirty = true; detailDirty = true; cmdText = null; }
        if (all == null) BuildAll();
        if (listDirty) BuildList();

        if (tab == Tab.Command) { DrawSearch(); DrawCommands(); }
        else
        {
            if (tab == Tab.Mine) { if (typing) SetTyping(false); DrawMineButtons(); }
            else { DrawSearch(); DrawJump(); }
            if (tab == Tab.Mine && !mineAddons) { }
            else DrawList();
            if (!open) return;
            DrawDetail();
        }
        // 紙の上は、後ろの画面へ通さない
        if (type == EventType.MouseDown && C(0f, 0f, PanelW, PanelH).Contains(ev.mousePosition)) ev.Use();
    }

    static readonly (string key, Tab tab, Color color)[] Heads = { ("RoleDictionary.TabMine", Tab.Mine, Blue), ("RoleDictionary.TabRoles", Tab.All, Red), ("RoleDictionary.TabCommand", Tab.Command, Green) };
    static void Go(Tab t)
    {
        tab = t; listDirty = true; detailDirty = true; scroll = scrollShown = 0f;
        if (t == Tab.Mine) { mineAddons = false; var r = MyRoles(); selected = r.Count > 0 ? r[0] : CustomRoles.NotAssigned; }
    }

    // 自分の役職の「役職」「属性」
    static void DrawMineButtons()
    {
        void Pick(bool addons)
        {
            mineAddons = addons; listDirty = true; detailDirty = true; scroll = scrollShown = 0f;
            var r = MyRoles();
            selected = addons ? r.Count > 1 ? r[1] : CustomRoles.NotAssigned : r.Count > 0 ? r[0] : CustomRoles.NotAssigned;
        }
        if (PaperButton(C(DetailX + 0.40f, 1.96f, 0.80f, 0.35f), GetString("RoleDictionary.ViewRole"), 1.08f, Blue, !mineAddons) && mineAddons) Pick(false);
        if (PaperButton(C(DetailX + 1.26f, 1.96f, 0.80f, 0.35f), GetString("RoleDictionary.AddOn"), 1.08f, new Color(0.45f, 0.82f, 0.50f), mineAddons) && !mineAddons) Pick(true);
    }

    static void DrawSearch()
    {
        float all = tab == Tab.Command ? 0f : 0.46f, w = ListW - 0.12f - all;
        var box = C(ListLeft + w / 2f, -0.42f, w, 0.34f);
        float b = 0.02f * U;
        Fill(new Rect(box.x - b, box.y - b, box.width + b * 2f, box.height + b * 2f), Line);
        Fill(box, Over(box) ? new Color(0.90f, 0.95f, 1f) : Color.white);
        if (type == EventType.MouseDown && ev.button == 0)
        {
            var hit = box.Contains(ev.mousePosition);
            if (hit != typing) SetTyping(hit);
            if (hit) ev.Use();
        }
        var comp = typing ? Input.compositionString ?? "" : "";
        var caret = typing && Time.unscaledTime % 1f < 0.5f ? "<color=#007f9e>|</color>" : "";
        var text = (search ?? "") + comp + caret;
        var inner = new Rect(box.x + 0.07f * U, box.y, box.width - 0.1f * U, box.height);
        GUI.BeginGroup(inner);
        Text(new Rect(0f, 0f, 4000f, inner.height), text.Length == 0 && !typing ? $"<color=#666666>{GetString("RoleDictionary.SearchHint")}</color>" : text, Font(1.15f, false, at: 3), Ink);
        GUI.EndGroup();
        // 全部の役職と、今入っている役職だけの切り替え
        if (all > 0f && PaperButton(C(ListLeft + w + 0.02f + all / 2f, -0.42f, all - 0.02f, 0.38f), GetString(onlyEnabled ? "RoleDictionary.InUse" : "RoleDictionary.All"), 0.95f, onlyEnabled ? new Color(0.45f, 0.82f, 0.50f) : Red, true)) { onlyEnabled = !onlyEnabled; listDirty = true; scroll = scrollShown = 0f; }
    }

    static void DrawJump()
    {
        if (heads.Count == 0) return;
        const float gap = 0.025f;
        float w = (ListW - 0.08f - gap * (heads.Count - 1)) / heads.Count;
        for (int i = 0; i < heads.Count; i++)
        {
            var (team, y) = heads[i];
            var r = C(ListLeft + 0.04f + w / 2f + i * (w + gap), -0.79f, w, 0.27f);
            Fill(r, Over(r) ? new Color(0.72f, 0.78f, 0.84f) : new Color(0.88f, 0.89f, 0.90f));
            var c = TeamColor(team);
            Fill(new Rect(r.x + r.width * 0.09f, r.yMax - 0.0375f * U, r.width * 0.82f, 0.035f * U), c);
            Text(new Rect(r.x, r.y - 0.02f * U, r.width, r.height), TeamMark(team), Font(0.9f, at: 1), c);
            if (Hit(r)) scroll = scrollShown = Mathf.Clamp(y, 0f, maxScroll);
        }
    }

    // ---- 一覧の送り方 (1 行ずつ止まる・つかんで動かせる) ----

    static float scroll, scrollShown, maxScroll, scrolledAt;
    static bool barDrag, listDrag, listMoved;
    static float dragY, dragScroll;

    static void Smooth()
    {
        scroll = Mathf.Clamp(scroll, 0f, maxScroll);
        if (type != EventType.Repaint) return;
        float now = Time.realtimeSinceStartup, dt = Mathf.Min(0.1f, now - scrolledAt);
        scrolledAt = now;
        scrollShown = Mathf.Abs(scrollShown - scroll) < 0.002f ? scroll : Mathf.Lerp(scrollShown, scroll, Mathf.Clamp01(dt * 12f));
    }

    static void ScrollBar(float x, float top, float h, float content, Action<int> step)
    {
        Fill(C(x, top - h / 2f, 0.10f, h), new Color(0.1f, 0.1f, 0.2f, 0.9f));
        float th = maxScroll > 0f ? Mathf.Max(0.3f, h * h / Mathf.Max(content, h + maxScroll)) : h, track = h - th;
        var thumb = C(x, top - th / 2f - (maxScroll > 0f ? scrollShown / maxScroll : 0f) * track, 0.07f, th);
        var grab = new Rect(thumb.x - 0.05f * U, thumb.y, thumb.width + 0.1f * U, thumb.height);
        Fill(thumb, barDrag || Over(grab) ? new Color(0.7f, 0.8f, 1f) : new Color(0.5f, 0.6f, 0.9f, 0.95f));
        foreach (int dir in Dirs)
        {
            var r = C(x, dir < 0 ? top + 0.125f : top - h - 0.125f, 0.26f, 0.25f);
            Fill(r, Over(r) ? new Color(0.4f, 0.4f, 0.7f) : new Color(0.2f, 0.2f, 0.4f, 0.9f));
            Text(r, dir < 0 ? "▲" : "▼", Font(0.85f, at: 1), Color.white);
            if (Hit(r)) step(dir);
        }
        if (maxScroll > 0f && Hit(grab)) { barDrag = true; dragY = ev.mousePosition.y; dragScroll = scroll; }
        if (barDrag && type == EventType.MouseDrag && track > 0.001f) { scroll = scrollShown = Mathf.Clamp(dragScroll + (ev.mousePosition.y - dragY) / U / track * maxScroll, 0f, maxScroll); ev.Use(); }
        if (type == EventType.MouseUp) barDrag = false;
    }
    static readonly int[] Dirs = { -1, 1 };

    // 1 行ぶん送る。dir は下が 1
    static void StepRow(int dir)
    {
        float y = 0f, next = dir > 0 ? maxScroll : 0f;
        for (int i = 0; i < rows.Count; i++)
        {
            if (dir > 0 && y > scroll + 0.001f) { next = y; break; }
            if (dir < 0 && y < scroll - 0.001f) next = y;
            if (dir < 0 && y >= scroll - 0.001f) break;
            y += RowHeight(i);
        }
        scroll = Mathf.Clamp(next, 0f, maxScroll);
    }

    static void DrawList()
    {
        const float top = RoleListTop, h = RoleListH;
        float content = ListHeight();
        // 最後の陣営の見出しも、いちばん上まで送れるように
        maxScroll = Mathf.Max(Mathf.Max(0f, content - h), heads.Count > 1 ? heads[^1].y : 0f);
        if (scrollToSelected)
        {
            scrollToSelected = false;
            float y0 = 0f;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].entry != null && rows[i].entry.Role == selected)
                {
                    float want = i > 0 && rows[i - 1].entry == null ? y0 - CategoryH : y0;
                    if (want < scroll) scroll = want;
                    else if (y0 + ItemH > scroll + h) scroll = y0 + ItemH - h;
                    break;
                }
                y0 += RowHeight(i);
            }
        }
        var area = L(ListLeft, top, ListW, h);
        if (type == EventType.ScrollWheel && L(ListLeft, 0f, ListW + 0.25f, 2.7f).Contains(ev.mousePosition)) { StepRow(ev.delta.y > 0f ? 1 : -1); ev.Use(); }
        Smooth();

        bool click = false;
        if (type == EventType.MouseDown && ev.button == 0 && area.Contains(ev.mousePosition)) { listDrag = true; listMoved = false; dragY = ev.mousePosition.y; dragScroll = scroll; ev.Use(); }
        else if (listDrag && type == EventType.MouseDrag)
        {
            float d = (dragY - ev.mousePosition.y) / U;
            if (Mathf.Abs(d) >= 0.05f) listMoved = true;
            if (listMoved) scroll = scrollShown = Mathf.Clamp(dragScroll + d, 0f, maxScroll);
            ev.Use();
        }
        else if (listDrag && type == EventType.MouseUp) { listDrag = false; click = !listMoved; }

        if (rows.Count == 0) Text(L(ListLeft + 0.1f, top, ListW - 0.2f, 1f), GetString(tab == Tab.Mine ? "RoleDictionary.NoAddOns" : "RoleDictionary.None"), Font(1f, wrap: true), Ink);
        GUI.BeginGroup(area);
        var mouse = ev.mousePosition;
        float y = -scrollShown, iw = ListW - 0.12f;
        for (int i = 0; i < rows.Count; i++)
        {
            float rh = RowHeight(i);
            if (y + rh > 0f && y < h)
            {
                var (en, team, count) = rows[i];
                if (en == null)
                {
                    var name = count < 0 ? GetString("RoleDictionary.SummaryHits") : "☆" + GetString("RoleDictionary.Head." + team);
                    Text(new Rect(0f, y * U, ListW * U, rh * U), $"{name} <size={Font(0.79f).fontSize}><color=#111111>({Math.Abs(count)})</color></size>", Font(1.05f), TeamColor(team));
                }
                else
                {
                    bool on = en.Role == selected;
                    var r = new Rect(0f, (y - 0.03f + ItemH * 0.06f) * U + 0.03f * U, iw * U, ItemH * 0.88f * U);
                    bool over = !listMoved && r.Contains(mouse) && mouse.y >= 0f && mouse.y <= h * U;
                    Fill(r, on ? over ? new Color(0.55f, 0.72f, 0.92f) : new Color(0.62f, 0.76f, 0.92f) : over ? new Color(0.74f, 0.82f, 0.90f) : Row);
                    int n = CountOf(en.Role);
                    Outlined(new Rect(0.1f * U, r.y + r.height / 2f - 0.075f * U, (ListW - (n > 0 ? 0.47f : 0.27f)) * U, ItemH * U), en.Name, 1.12f, en.Color, 0.012f);
                    if (n > 0) Text(new Rect(0f, r.y + r.height / 2f - 0.065f * U, (ListW - 0.16f) * U, ItemH * U), "x" + n, Font(0.95f, at: 2), new Color(0.07f, 0.07f, 0.07f));
                    if (click && over) { selected = en.Role; detailDirty = true; }
                }
            }
            y += rh;
        }
        GUI.EndGroup();
        ScrollBar(-2.36f, top, h, content, StepRow);
    }

    static int CountOf(CustomRoles role)
    {
        try { return tab != Tab.Mine && role.IsEnable() ? role.GetCount() : 0; } catch { return 0; }
    }

    // ---- 右側 ----

    static string roleName = "", roleBlurb = "", roleMeta = "", roleBody = "", leftSet = "", rightSet = "", spawn = "";
    static Color roleColor;
    static int setLines, setChars;
    static float bodyScroll, setScroll;

    static void BuildDetail()
    {
        detailDirty = false;
        bodyScroll = setScroll = 0f;
        var role = selected;
        if (role == CustomRoles.NotAssigned) return;
        bool addon = TeamOf(role) is Tab.AddOn or Tab.Ghost;
        roleName = Plain(Utils.GetRoleName(role));
        roleColor = Utils.GetRoleColor(role);
        // サイトの役職辞典で直した文があれば、そちらを出す
        roleBlurb = Plain(RoleDicText.Summary(role) ?? (Translator.HasString(role + "Info") ? GetString(role + "Info") : ""));
        roleMeta = addon
            ? string.Format(GetString("RoleDictionary.MetaAddOn"), GetString(TeamOf(role) == Tab.Ghost ? "RoleDictionary.Head.Ghost" : "RoleDictionary.AddOn"),
                GetString(role.IsDebuffAddon() ? "RoleDictionary.Debuff" : role.IsBuffAddon() ? "RoleDictionary.Buff" : "RoleDictionary.Common"),
                tab == Tab.Mine ? GetString("RoleDictionary.Given") : "-")
            : string.Format(GetString("RoleDictionary.Meta"), Plain(Utils.RoleTeamText(role)), Plain(Utils.RoleCountText(role)), Plain(Utils.RoleBaseText(role)));

        // 本編の役職を元にした役職 (ジャッジなど) の説明は、本編の役職名で入っている
        var infoKey = (Translator.HasString(role + "InfoLong") ? role : role.VanillaRoleConversion()) + "InfoLong";
        var sb = new StringBuilder(Rich(RoleDicText.Detail(role, infoKey) ?? (Translator.HasString(infoKey) ? GetString(infoKey) : GetString("RoleDictionary.NoText"))).Trim());
        if (RoleDicText.Tips(role) is { } tips) sb.Append("\n<color=#0d5f93><b>").Append(GetString("RoleDictionary.Tips")).Append("</b></color> ").Append(Rich(tips).Trim());
        try { if (PlayerStats.RoleWinLine(role) is { } win) sb.Append("\n<color=#0d5f93><b>").Append(GetString("RoleDictionary.WinRate")).Append("</b></color> ").Append(Rich(win)); } catch { }
        var from = RoleFrom.GetText(role);
        if (from.Length > 0) sb.Append('\n').Append(Rich(from));
        if (RoleSet.PackLine(role) is { Length: > 0 } packs) sb.Append('\n').Append(Rich(packs));
        roleBody = sb.ToString();

        spawn = leftSet = rightSet = "";
        setLines = setChars = 0;
        try
        {
            if (!Options.CustomRoleSpawnChances.TryGetValue(role, out var opt)) return;
            int chance = role.GetChance(), count = role.GetCount();
            spawn = count > 0 && chance > 0 ? $"<color=#0f7a35>{string.Format(GetString("RoleDictionary.On"), chance, count)}</color>" : $"<color=#6b727c>{GetString("RoleDictionary.Off")}</color>";
            var set = new StringBuilder();
            Utils.ShowChildrenSettings(opt, ref set);
            var lines = AnyTag.Replace(set.ToString(), "").Split('\n').Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
            int half = lines.Count <= 1 ? lines.Count : (lines.Count + 1) / 2;
            leftSet = string.Join("\n", lines.Take(half));
            rightSet = string.Join("\n", lines.Skip(half));
            setLines = half;
            setChars = lines.Count == 0 ? 0 : lines.Max(l => l.Length);
        }
        catch (Exception e) { Logger.Warn($"{role} の設定を出せませんでした: {e.Message}", nameof(RoleDictionary)); }
        finally { if (leftSet.Length == 0) { leftSet = GetString("RoleDictionary.NoSettings"); setLines = 1; } }
    }

    static void DrawDetail()
    {
        if (tab == Tab.Mine && MyRoles().Count == 0) { Text(L(DetailX, 0.8f, DetailW, 0.6f), GetString("RoleDictionary.NoInfo"), Font(1.9f, at: 1), Ink); return; }
        if (selected == CustomRoles.NotAssigned)
        {
            Text(L(DetailX, 0.8f, DetailW, 0.6f), GetString(tab == Tab.Mine ? "RoleDictionary.NoAddOns" : "RoleDictionary.Pick"), Font(1.5f, at: 1), new Color(0.33f, 0.33f, 0.33f));
            return;
        }
        if (detailDirty) BuildDetail();
        bool addon = TeamOf(selected) is Tab.AddOn;
        float d = tab == Tab.Mine ? -0.28f : 0f; // 上に「役職・属性」のボタンがある分だけ下げる
        Outlined(L(DetailX, 1.86f + d, 4.05f, 0.45f), roleName, 2.4f, Bright(roleColor), 0.015f);
        var blurb = Font(1.25f);
        float need = type == EventType.Repaint ? ImguiCompat.CalcSize(blurb, new GUIContent(roleBlurb)).x : 0f;
        if (need > 4.05f * U) blurb = Font(Mathf.Max(0.8f, 1.25f * 4.05f * U / need));
        Text(L(DetailX, 1.45f + d, 4.1f, 0.35f), roleBlurb, blurb, Ink);
        Fill(C(2.35f, 1.62f + d, 0.24f, 0.62f), roleColor);
        Text(L(2.55f, 1.90f + d, 1.6f, 0.9f), roleMeta, Font(1.05f, false), Ink);
        float rule = 1.12f + d;
        Fill(C(0.98f, rule, DetailW, 0.025f), Rule);

        // 使い方の動く絵。ON の時は、説明の上に舞台が入る
        var view = RoleAnimView.Now;
        float head = rule - 0.14f, setRule = -0.91f;
        if (view != null)
        {
            if (view.Role != selected) view.Show(selected);
            float h = rule - 0.08f + 0.68f, w = Mathf.Min(h * RoleAnimView.Aspect, DetailW - 0.68f);
            h = w / RoleAnimView.Aspect;
            var r = L(DetailX, rule - 0.08f, w, h);
            float b = 0.02f * U;
            Fill(new Rect(r.x - b, r.y - b, r.width + b * 2f, r.height + b * 2f), Line);
            if (type == EventType.Repaint) view.Draw(r);
            if (Hit(r)) view.Paused = !view.Paused;
            float bx = DetailX + w + 0.08f, bw = DetailX + DetailW - bx, bh = (h - 0.12f) / 3f, by = rule - 0.08f;
            if (PaperButton(L(bx, by, bw, bh), "|◀", 1.3f, Blue, true)) view.Skip(-1);
            if (PaperButton(L(bx, by - bh - 0.06f, bw, bh), view.Paused ? "▶" : "II", 1.3f, Green, true)) view.Paused = !view.Paused;
            if (PaperButton(L(bx, by - (bh + 0.06f) * 2f, bw, bh), "▶|", 1.3f, Blue, true)) view.Skip(1);
            head = rule - 0.08f - h - 0.10f;
            setRule = -1.72f;
        }

        // 説明
        Text(L(DetailX, head, 2f, 0.3f), GetString(addon ? "RoleDictionary.AddOnDetail" : "RoleDictionary.RoleDetail"), Font(1.45f), Ink);
        DrawActions(head);
        if (!open) return;
        Pane(L(DetailX, head - 0.29f, DetailW, head - 0.29f - setRule - 0.03f), ref bodyScroll, (w, h) =>
        {
            // 入らない時は、読める大きさまで字を小さくする。それでも入らなければ送って読む
            var c = new GUIContent(roleBody);
            for (float s = 1.22f; ; s -= 0.06f)
            {
                var f = Font(s, false, true);
                float th = f.CalcHeight(c, w);
                if (th <= h || s <= 1.0f) return (f, th);
            }
        }, roleBody);

        // 設定
        Fill(C(0.98f, setRule, DetailW, 0.025f), Rule);
        Text(L(DetailX, setRule - 0.07f, 2f, 0.3f), GetString("RoleDictionary.Settings"), Font(1.45f), Ink);
        Text(L(DetailX + 1f, setRule - 0.10f, DetailW - 1f, 0.3f), spawn, Font(1.1f), Color.white);
        float size = Mathf.Clamp(1.08f * Mathf.Min(1f, Mathf.Min(7f / Mathf.Max(setLines, 7), 26f / Mathf.Max(setChars, 26))), 0.85f, 1.08f);
        bool two = rightSet.Length > 0;
        float top = setRule - 0.35f, sh2 = top + PanelH / 2f - 0.10f, cw = two ? (DetailW - 0.22f) / 2f : DetailW;
        var style = Font(size, false);
        float need2 = 0f;
        if (type is EventType.Repaint or EventType.ScrollWheel) need2 = style.CalcHeight(new GUIContent(leftSet), 9999f);
        var area = L(DetailX, top, DetailW - (setRule < -1f ? 0.5f : 0f), sh2);
        Wheel(area, need2, ref setScroll);
        GUI.BeginGroup(area);
        Text(new Rect(0f, -setScroll, cw * U, need2 + 4f), leftSet, style, Ink);
        if (two) { Fill(new Rect(cw * U + 0.1f * U, 0f, Mathf.Max(1f, 0.012f * U), area.height), new Color(0.55f, 0.55f, 0.55f, 0.55f)); Text(new Rect((cw + 0.22f) * U, -setScroll, cw * U, need2 + 4f), rightSet, style, Ink); }
        GUI.EndGroup();
        More(area, need2, setScroll);
    }

    static void Wheel(Rect r, float content, ref float at)
    {
        float max = Mathf.Max(0f, content - r.height);
        if (type == EventType.ScrollWheel && r.Contains(ev.mousePosition)) { at = Mathf.Clamp(at + Mathf.Sign(ev.delta.y) * 0.28f * U, 0f, max); ev.Use(); }
    }

    // 続きがある時だけ、右端に細い棒を出す
    static void More(Rect r, float content, float at)
    {
        if (type != EventType.Repaint || content <= r.height + 1f) return;
        float w = 0.035f * U, h = r.height * r.height / content;
        Fill(new Rect(r.xMax - w, r.y, w, r.height), new Color(0.84f, 0.86f, 0.87f));
        Fill(new Rect(r.xMax - w, r.y + at / (content - r.height) * (r.height - h), w, h), new Color(0.5f, 0.6f, 0.9f));
    }

    static void Pane(Rect r, ref float at, Func<float, float, (GUIStyle, float)> measure, string text)
    {
        if (type is not (EventType.Repaint or EventType.ScrollWheel)) return;
        var (style, h) = measure(r.width - 0.06f * U, r.height);
        Wheel(r, h, ref at);
        GUI.BeginGroup(r);
        Text(new Rect(0f, -at, r.width - 0.06f * U, h + 4f), text, style, Ink);
        GUI.EndGroup();
        More(r, h, at);
    }

    // 説明の見出しの右に並べるボタン
    static void DrawActions(float head)
    {
        float x = DetailX + DetailW;
        bool Act(string text, Color accent, bool on = true)
        {
            const float w = 1.06f;
            x -= w;
            return PaperButton(L(x + 0.03f, head + 0.03f, w - 0.03f, 0.29f), text, 0.95f, accent, on);
        }
        if (!RoleAnimView.On) { if (Act(GetString("RoleAnim.OffLabel"), new Color(0.6f, 0.6f, 0.6f), false)) RoleAnimView.On = true; }
        else if (RoleAnimView.Installed) { if (Act(GetString("RoleAnim.OnLabel"), Green)) { RoleAnimView.On = false; RoleAnimView.Close(); } }
        else if (PackShop.Busy) Act(PackShop.Status, Blue, false);
        else if (!GameStates.IsInGame && Act(GetString("RoleAnim.Get"), Blue)) PackShop.Install(Packs.Anim);
        // 全員へ送れるのはホストだけ (/h r 役職名 と同じ。ロビーでも試合中でも)
        if (RoleShare.CanAll)
        {
            bool sent = Time.realtimeSinceStartup - shownAt < 2.5f;
            if (Act(GetString(sent ? "RoleDictionary.Shown" : "RoleDictionary.ShowAll"), sent ? Green : Red) && RoleShare.ToAll(selected)) shownAt = Time.realtimeSinceStartup;
        }
        // 選んだ役職の説明を、自分のチャットにだけ出す
        if (InRoom && Act(GetString("RoleDictionary.PostToMe"), Blue)) PostRoleInfo(selected);
        if (FreePlayRole.Available && Act(GetString("RoleDictionary.PlayAs"), new Color(0.45f, 0.82f, 0.50f)))
        {
            var role = selected;
            SetOpen(false);
            FreePlayRole.Become(role);
        }
    }

    // ---- コマンド説明 ----

    static List<(string text, float h)> cmdText;
    const float CmdTop = 1.33f, CmdH = ContentH - 0.22f, ContentH = 4.2f, CmdSize = 1.35f;

    static void DrawCommands()
    {
        Text(L(DetailX, 1.86f, DetailW, 0.45f), GetString("RoleDictionary.TabCommand"), Font(2.0f), Ink);
        Fill(C(DetailX + DetailW * 0.5f, 1.55f, DetailW, 0.025f), Rule);
        var style = Font(CmdSize, false, true);
        const float w = DetailW - 0.35f;
        if (cmdText == null)
        {
            if (type != EventType.Repaint) return;
            cmdText = new();
            var q = (search ?? "").Trim();
            int audience = -1;
            void Line(string s) => cmdText.Add((s, style.CalcHeight(new GUIContent(s), w * U) / U + 0.03f));
            foreach (var c in cmds ??= ChatCommandTable.ForDictionary())
            {
                if (q.Length > 0 && c.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && !c.Aliases.Any(a => a.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                    && Plain(c.Help).IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (c.Audience != audience)
                {
                    audience = c.Audience;
                    Line($"<b><color=#{Lighten(c.AudienceColor)}>☆ {Plain(c.AudienceName)}</color></b>");
                }
                var usage = c.Usage.Length > 0 ? " " + Plain(c.Usage) : "";
                var alias = c.Aliases.Length > 0 ? $"  <color=#6b727c>{string.Join(" ", c.Aliases)}</color>" : "";
                Line($"<b><color=#0d5f93>{c.Name}</color>{usage}</b>{alias}" + (c.Help.Length > 0 ? "\n" + Rich(c.Help).Trim() : ""));
            }
            if (cmdText.Count == 0) Line(GetString("RoleDictionary.None"));
        }
        float content = 0f;
        foreach (var (_, h) in cmdText) content += h;
        maxScroll = Mathf.Max(0f, content - CmdH);
        var area = L(DetailX + 0.05f, CmdTop, w, CmdH);
        if (type == EventType.ScrollWheel && area.Contains(ev.mousePosition)) { StepCommand(ev.delta.y > 0f ? 1 : -1); ev.Use(); }
        Smooth();
        GUI.BeginGroup(area);
        float y = -scrollShown;
        foreach (var (text, h) in cmdText)
        {
            if (y + h > 0f && y < CmdH) Text(new Rect(0f, y * U, w * U, h * U + 4f), text, style, Ink);
            y += h;
        }
        GUI.EndGroup();
        ScrollBar(DetailX + DetailW - 0.15f, CmdTop - 0.1f, CmdH - 0.35f, content, StepCommand);
    }

    static void StepCommand(int dir)
    {
        if (cmdText == null) return;
        float y = 0f, next = dir > 0 ? maxScroll : 0f;
        foreach (var (_, h) in cmdText)
        {
            if (dir > 0 && y > scroll + 0.001f) { next = y; break; }
            if (dir < 0 && y < scroll - 0.001f) next = y;
            if (dir < 0 && y >= scroll - 0.001f) break;
            y += h;
        }
        scroll = Mathf.Clamp(next, 0f, maxScroll);
    }
}
