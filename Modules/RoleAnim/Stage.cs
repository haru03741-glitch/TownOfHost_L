using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules.RoleAnim;

/// <summary>
/// 役職の使い方を見せる舞台。台本 (scripts.txt) を 1 場面ずつ進めて、終わったら最初へ戻る。
/// 舞台の横は 100、縦は 100 / <see cref="RoleAnimView.Aspect"/>。どの動きも自分の画面の絵だけで、試合には何も起こさない。
/// 字は 1 つも出さない。どこの国の人でも見るだけで分かるように、絵・色・矢印・目盛りだけで見せる
/// </summary>
internal sealed class Stage : RoleAnimView
{
    private const float Ground = 31f, PicScale = .14f, F = 1.12f, StageH = 100f / Aspect;

    private sealed class Actor
    {
        public string Id, Mark, Bubble, Tag, Icon;
        public bool Keep;          // Icon を場面が変わっても残す
        public char Kind = 'c';
        public Color Body = Color.white;
        public Color Look;         // 今の見た目の色
        public float X, Y, Face = 1, Alpha = 1, Scale = 1;
        public string Pose = "idle";
        public float PoseAt;       // 姿の始まりの時刻
        public bool Dead, Ghost, Hidden, Shield, Rainbow, Blood;
        public float Bar = -1; public string BarPic;
        public string Pacing;      // pace・dance
        public float Home;
        public int Lane;
    }

    private sealed class Prop { public string Pic; public float X, Y, S = 1; public bool Keep = true; }
    private sealed class Fx { public string Kind, Pic; public Actor A, B; public float X, Y, T0, Len, R; public Color C = Color.white; public bool Step; }
    private sealed class Tween { public float T0, Len; public Action<float> Tick; public Action End; }

    private CustomRoles role = CustomRoles.NotAssigned;
    private Script script;
    private int step, group;
    private float clock, stepAt, stepLen, lastReal = -1;
    private readonly List<Actor> actors = new();
    private readonly List<Prop> props = new();
    private readonly List<Fx> fx = new();
    private readonly List<Tween> tweens = new();
    private bool meeting, sabo, dark; private Actor lamp; private float lampR = 16;
    private string message, button; private float buttonAt; private bool waiting; private float numFrom, numTo, numAt;
    private Actor ejected; private float ejectAt; private float resultAt = -1; private bool resultWin;
    private readonly List<(Actor from, Actor to)> votes = new();
    private Color teamColor = Color.white;

    public override CustomRoles Role => role;
    public override bool Paused { get; set; }
    public override void Release() { Art.Release(); role = CustomRoles.NotAssigned; }

    public override void Show(CustomRoles r)
    {
        role = r;
        script = Script.Of(r);
        Paused = false;
        teamColor = Utils.GetRoleColor(r);
        Begin();
    }

    public override void Skip(int delta)
    {
        if (script == null) return;
        int to = (step + delta + script.Steps.Count) % script.Steps.Count;
        // 途中の場面から始めても、それまでの動きの結果にそろえる
        Begin();
        for (int i = 0; i < to; i++) { while (group < script.Steps[step].Groups.Length) { NextGroup(); Settle(); } NextStep(); }
    }

    private void Settle()
    {
        foreach (var t in tweens.ToArray()) { t.Tick?.Invoke(1); t.End?.Invoke(); }
        tweens.Clear();
    }

    // ---- 出る人 ----

    private static readonly Color Me = new(.22f, .85f, .85f), ImpRed = new(.80f, .10f, .10f);
    private static readonly Color[] Others =
    {
        new(.10f, .55f, .20f), new(.95f, .93f, .35f), new(.93f, .35f, .73f), new(.94f, .49f, .06f), new(.84f, .88f, .94f), new(.42f, .28f, .74f), new(.31f, .94f, .22f),
    };

    private void Begin()
    {
        clock = 0; lastReal = -1; step = 0; group = 0;
        actors.Clear(); props.Clear(); fx.Clear(); tweens.Clear(); votes.Clear();
        meeting = sabo = dark = false; lamp = null; message = button = null; resultAt = -1; ejected = null;
        int n = 0;
        foreach (var word in script.Cast)
        {
            // 名前 + 位置 + 種類(+ :名札)。v は通気口
            int i = 0; while (i < word.Length && char.IsLetter(word[i])) i++;
            int j = i; while (j < word.Length && (char.IsDigit(word[j]) || word[j] == '.')) j++;
            var id = word[..i]; float x = Num(word[i..j], 50);
            var rest = word[j..]; string mark = null;
            if (rest.IndexOf(':') is var c and >= 0) { mark = rest[(c + 1)..]; rest = rest[..c]; }
            if (id == "v") { props.Add(new Prop { Pic = "vent", X = x, Y = Ground + .4f }); continue; }
            var a = new Actor { Id = id, X = x, Home = x, Face = x > 50 ? -1 : 1 };
            if (id == "me")
            {
                a.Kind = Team();
                a.Body = a.Kind == 'i' ? ImpRed : a.Kind == 'm' ? new Color(.75f, .32f, .10f) : a.Kind == 'n' ? new Color(.45f, .28f, .78f) : Me;
            }
            else
            {
                a.Kind = 'c'; a.Body = Others[n++ % Others.Length];
            }
            foreach (var k in rest)
                switch (k)
                {
                    case 'h': a.Hidden = true; break;
                    case 'd': a.Dead = true; a.Pose = "dead"; a.Blood = true; break;
                    case 'g': a.Ghost = true; break;
                    case 's': a.Shield = true; break;
                    default: a.Kind = k; break;
                }
            if (id != "me")
            {
                if (a.Kind == 'i') a.Body = actors.Any(o => o.Kind == 'i') ? new Color(.50f, .08f, .16f) : ImpRed;
                a.Mark = a.Kind switch { 'i' => "knife", 'm' => "devil", 'n' => "star", _ => null };
            }
            if (mark != null) a.Mark = mark;
            a.Look = a.Body;
            a.Lane = actors.Count;
            a.Y = actors.Count % 3 == 1 ? -1.1f : actors.Count % 3 == 2 ? .9f : 0;
            actors.Add(a);
        }
        StartStep();
    }

    private char Team() => role.GetCustomRoleTypes() switch { CustomRoleTypes.Impostor => 'i', CustomRoleTypes.Madmate => 'm', CustomRoleTypes.Neutral => role.IsAddOn() || role.IsOtherAddOn() ? 'c' : 'n', _ => 'c' };
    private static float Num(string s, float or = 0) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : or;
    private Actor Who(string id) => actors.Find(a => a.Id == id);

    // ---- 進める ----

    private void StartStep()
    {
        group = 0; stepAt = clock;
        stepLen = 1.7f;
        foreach (var a in actors) { a.Bubble = null; if (!a.Keep) a.Icon = null; a.Pacing = null; a.Bar = -1; }
        fx.RemoveAll(f => f.Step);
        props.RemoveAll(p => !p.Keep);
        message = null; button = null; waiting = false; ejected = null; resultAt = -1;
        foreach (var a in actors) if (a.Pose == "walk") a.Pose = "idle";
    }

    private void NextStep()
    {
        step++;
        if (step >= script.Steps.Count) Begin();
        else StartStep();
    }

    private void Advance(float dt)
    {
        clock += dt;
        for (int i = 0; i < tweens.Count; i++)
        {
            var t = tweens[i];
            if (clock < t.T0) continue;
            float k = t.Len <= 0 ? 1 : Mathf.Clamp01((clock - t.T0) / t.Len);
            t.Tick?.Invoke(k);
            if (k >= 1) { tweens.RemoveAt(i--); t.End?.Invoke(); }
        }
        fx.RemoveAll(f => !f.Step && clock > f.T0 + f.Len);
        foreach (var a in actors)
        {
            if (a.Pacing == null || a.Dead) continue;
            float t = clock - stepAt;
            if (a.Pacing == "dance") { a.X = a.Home + Mathf.Sin(t * 9) * 1.6f; a.Face = Mathf.Sin(t * 9) > 0 ? 1 : -1; a.Pose = "walk"; }
            else { float w = Mathf.Sin(t * 1.5f); a.X = a.Home + w * 8; a.Face = Mathf.Cos(t * 1.5f) > 0 ? 1 : -1; a.Pose = "walk"; }
        }
        if (tweens.Count > 0) return;
        if (group < script.Steps[step].Groups.Length)
        {
            NextGroup();
            // 全部やり終えてから、結果を見る間を置く
            if (group >= script.Steps[step].Groups.Length) Run(.75f, null);
        }
        else if (clock - stepAt >= stepLen) NextStep();
    }

    private void NextGroup()
    {
        foreach (var verb in script.Steps[step].Groups[group])
            try { Do(verb); }
            catch (Exception e) { Logger.Warn($"{role}: {string.Join(" ", verb)}: {e.Message}", "RoleAnim"); }
        group++;
    }

    private void Run(float len, Action<float> tick, Action end = null, float delay = 0) => tweens.Add(new Tween { T0 = clock + delay, Len = len, Tick = tick, End = end });
    private void Add(Fx f) { f.T0 = clock; fx.Add(f); }
    private void Puff(float x) => Add(new Fx { Kind = "pic", Pic = "cloud", X = x, Y = Ground - 5, Len = .45f, R = 1.3f });

    private float Target(Actor a, string to)
    {
        if (Who(to) is not { } b) return Num(to, a.X);
        return b.X + (a.X <= b.X ? -8.5f : 8.5f);
    }

    private void Walk(Actor a, float to, float speed = 34, Action end = null)
    {
        float from = a.X;
        if (Mathf.Abs(to - from) > .5f) a.Face = to > from ? 1 : -1;
        a.Pose = "walk"; a.PoseAt = clock;
        Run(Mathf.Abs(to - from) / speed, k => a.X = Mathf.Lerp(from, to, k), () => { if (a.Pose == "walk") a.Pose = "idle"; a.Home = a.X; end?.Invoke(); });
    }

    private void Die(Actor b, bool body = true)
    {
        if (b.Dead) return;
        b.Dead = true; b.Shield = false; b.Pacing = null; b.PoseAt = clock; b.Hidden = !body; b.Pose = "fall"; b.Blood = body;
        if (body) Add(new Fx { Kind = "pic", Pic = "blood", X = b.X, Y = Ground - 6, Len = .35f, R = 1.1f });
        Run(.18f, _ => { }, () => b.Pose = "dead");
    }

    // 守られていれば、死なずに守りがはじける
    private bool Hit(Actor b, bool body = true)
    {
        if (!b.Shield) { Die(b, body); return true; }
        Add(new Fx { Kind = "pic", Pic = "crack", A = b, Y = -6, Len = .5f, R = 1f });
        return false;
    }

    private void Do(string[] v)
    {
        var a = v.Length > 1 ? Who(v[1]) : null;
        var b = v.Length > 2 ? Who(v[2]) : null;
        switch (v[0])
        {
            case "w": Run(Num(v[1], 1), null); break;
            case "go": Walk(a, Target(a, v[2]), v.Length > 3 ? v[3] == "fast" ? 75 : v[3] == "slow" ? 14 : 34 : 34); break;
            case "tp":
                Puff(a.X); a.X = b != null ? b.X + (v.Length > 3 ? Num(v[3]) : 8) : Num(v[2], a.X); a.Home = a.X; Puff(a.X); if (b != null) a.Face = b.X > a.X ? 1 : -1; Run(.45f, null);
                break;
            case "swap": { float t = a.X; Puff(a.X); Puff(b.X); a.X = b.X; b.X = t; a.Home = a.X; b.Home = b.X; Run(.5f, null); break; }
            case "look": a.Face = (b != null ? b.X : Num(v[2])) > a.X ? 1 : -1; break;
            case "kill":
            case "eat": // eat は死体が残らない
                {
                    float from = a.X; a.Face = b.X > a.X ? 1 : -1;
                    Run(.12f, k => a.X = Mathf.Lerp(from, b.X - a.Face * 3, k), () =>
                    {
                        Add(new Fx { Kind = "slash", X = b.X, Y = Ground - 6, Len = .22f });
                        bool done = Hit(b, v[0] == "kill");
                        Run(.25f, k => a.X = Mathf.Lerp(b.X - a.Face * 3, done ? b.X : from, k), () => a.Home = a.X);
                    });
                    break;
                }
            case "die": Die(a, v.Length < 3 || v[2] != "gone"); Run(.35f, null); break;
            case "gone": { var c = a; Run(.5f, k => c.Alpha = 1 - k, () => { c.Hidden = true; c.Alpha = 1; }); break; }
            case "rev": a.Dead = false; a.Blood = false; a.Hidden = false; a.Ghost = false; a.Pose = "idle"; Add(new Fx { Kind = "pic", Pic = "spark", X = a.X, Y = Ground - 8, Len = .5f, R = 1.4f }); Run(.4f, null); break;
            case "ghost": a.Dead = false; a.Ghost = true; a.Pose = "idle"; a.Hidden = false; { var c = a; Run(.6f, k => c.Y = -6 * k); } break;
            case "boom":
                {
                    float x = a != null ? a.X : Num(v[1], 50);
                    Add(new Fx { Kind = "pic", Pic = "boom", X = x, Y = Ground - 6, Len = .55f, R = 3.2f });
                    Run(.12f, null, () => { foreach (var id in v.Skip(2)) if (Who(id) is { } c) Hit(c); });
                    Run(.5f, null);
                    break;
                }
            case "shoot": // shoot 撃つ人 当たる人 [絵]
                a.Face = b.X > a.X ? 1 : -1;
                Fly(a, b, v.Length > 3 ? v[3] : "shot", () => Hit(b));
                break;
            case "throw": a.Face = b.X > a.X ? 1 : -1; Fly(a, b, v[3], null); break;
            case "beam": // beam 撃つ人 左右(1/-1) 当たる人…
                {
                    a.Face = Num(v[2], 1);
                    Add(new Fx { Kind = "beam", A = a, Len = 1.1f, C = teamColor });
                    foreach (var id in v.Skip(3)) if (Who(id) is { } c) Run(.15f, null, () => Hit(c, true));
                    Run(1.1f, null);
                    break;
                }
            case "btn": button = v[1]; buttonAt = clock; waiting = false; Run(.75f, null); break;
            case "cd": // cd 絵 はじめ おわり : ボタンの待ち時間が変わる
                button = v[1]; buttonAt = -9; numFrom = Num(v[2]); numTo = Num(v[3]); numAt = clock; waiting = true;
                Run(1.6f, null);
                break;
            case "say": a.Bubble = v[2]; Run(.8f, null); break;
            case "ic": case "ic+": a.Icon = v[2]; a.Keep = v[0] == "ic+"; Run(.35f, null); break;
            case "ic-": a.Icon = null; a.Keep = false; break;
            case "tag": a.Tag = v.Length > 2 ? v[2] : null; Run(.45f, null); break;
            case "name": a.Mark = v[2]; Add(new Fx { Kind = "pic", Pic = "spark", X = a.X, Y = Ground - 8, Len = .5f, R = 1.5f }); Run(.45f, null); break; // 役目が変わる
            case "in":
                a.Pose = "vent"; a.PoseAt = clock; { var c = a; Run(.34f, null, () => { c.Hidden = true; c.Pose = "idle"; }); }
                break;
            case "out":
                if (v.Length > 2) { a.X = b != null ? b.X : Num(v[2]); a.Home = a.X; }
                a.Hidden = false; a.Pose = "ventout"; a.PoseAt = clock; { var c = a; Run(.34f, null, () => c.Pose = "idle"); }
                break;
            case "vent": props.Add(new Prop { Pic = "vent", X = Num(v[1]), Y = Ground + .4f }); break;
            case "fade": { var c = a; float to = v.Length > 2 ? Num(v[2]) : a.Id == "me" ? .35f : 0f, from = a.Alpha; Run(.4f, k => c.Alpha = Mathf.Lerp(from, to, k)); break; }
            case "show": { var c = a; float from = a.Hidden ? 0 : a.Alpha; a.Hidden = false; Run(.4f, k => c.Alpha = Mathf.Lerp(from, 1, k)); break; }
            case "as": // 姿を変える
                { var c = a; var to = b != null ? b.Look : Hex(v[2]); c.Pose = "egg"; c.PoseAt = clock; Run(.55f, null, () => { c.Look = to; c.Pose = "idle"; }); break; }
            case "un": { var c = a; c.Pose = "egg"; c.PoseAt = clock; Run(.55f, null, () => { c.Look = c.Body; c.Pose = "idle"; }); break; }
            case "col": if (v[2] == "rainbow") a.Rainbow = true; else a.Look = v[2] == "own" ? a.Body : Hex(v[2]); Run(.2f, null); break;
            case "sh": a.Shield = true; Run(.3f, null); break;
            case "sh-": a.Shield = false; break;
            case "big": { var c = a; float from = a.Scale, to = Num(v[2], 1); Run(.4f, k => c.Scale = Mathf.Lerp(from, to, k)); break; }
            case "prop": props.Add(new Prop { Pic = v[1], X = a?.X ?? (Who(v[2])?.X ?? Num(v[2], 50)), Y = Ground - (v.Length > 3 ? Num(v[3]) : 1.5f), S = v.Length > 4 ? Num(v[4], 1) : 1 }); Run(.25f, null); break;
            case "prop-": props.RemoveAll(p => p.Pic == v[1]); break;
            case "task": // task 人 いくつから いくつまで 全部
                {
                    var c = a; float from = Num(v[2]), to = Num(v[3]), all = Num(v[4], 1); c.BarPic = "wrench";
                    Run(.45f + (to - from) * .3f, k => { c.Bar = Mathf.Lerp(from, to, k) / all; }, () => { if (to >= all) Add(new Fx { Kind = "pic", Pic = "ok", X = c.X, Y = Ground - 9, Len = .6f, R = 1.3f }); });
                    break;
                }
            case "bar": // bar 人 はじめ% おわり% 字
                { var c = a; float from = Num(v[2]), to = Num(v[3]); c.BarPic = v.Length > 4 ? v[4] : "clock"; Run(1.2f, k => c.Bar = Mathf.Lerp(from, to, k) / 100); break; }
            case "pace": a.Pacing = "pace"; a.Home = a.X; Run(v.Length > 2 ? Num(v[2]) : .1f, null); break;
            case "dance": a.Pacing = "dance"; a.Home = a.X; Run(v.Length > 2 ? Num(v[2]) : .1f, null); break;
            case "carry": // carry 人 相手 行き先
                { var c = b; Walk(a, Num(v[3]), 24); Run(.01f, null); var me = a; Add(new Fx { Kind = "carry", A = a, B = c, Step = true }); break; }
            case "arrow": Add(new Fx { Kind = "arrow", A = a, B = b, X = b?.X ?? Num(v[2]), Step = true, C = v.Length > 3 ? Hex(v[3]) : new Color(1f, .85f, .25f) }); Run(.5f, null); break;
            case "link": Add(new Fx { Kind = "link", A = a, B = b, Pic = v.Length > 3 ? v[3] : "chain", Step = v.Length <= 4 }); fx[^1].Len = 9999; Run(.4f, null); break;
            case "unlink": fx.RemoveAll(f => f.Kind == "link"); break;
            case "zone": Add(new Fx { Kind = "zone", A = a, X = a?.X ?? Num(v[1]), R = Num(v[2], 14), C = v.Length > 3 ? Hex(v[3]) : new Color(1f, .3f, .3f), Step = true }); Run(.35f, null); break;
            case "dark": dark = true; lamp = a; if (v.Length > 2) lampR = Num(v[2], 16); Run(.35f, null); break;
            case "light": dark = false; Run(.25f, null); break;
            case "sabo": sabo = true; Run(.7f, null); break;
            case "fix": sabo = false; dark = false; Run(.3f, null); break;
            case "flash": Add(new Fx { Kind = "flash", Len = .5f, C = v.Length > 1 ? Hex(v[1]) : new Color(1f, .1f, .1f) }); Run(.5f, null); break;
            case "meet": meeting = true; votes.Clear(); resultAt = -1; dark = sabo = false; Run(.4f, null); break;
            case "meet-": meeting = false; votes.Clear(); Run(.3f, null); break;
            case "v": votes.Add((a, b)); Run(.35f, null); break;
            case "v-": votes.RemoveAll(x => a == null || x.from == a); Run(.2f, null); break;
            case "exile": { var c = a; ejected = c; ejectAt = clock; Run(1.9f, null, () => { c.Dead = true; c.Pose = "dead"; c.Hidden = true; meeting = false; votes.Clear(); }); break; }
            case "aim": Add(new Fx { Kind = "aim", A = a, Len = .9f }); Run(.9f, null); break;
            case "out!": a.Dead = true; a.Pose = "dead"; a.Blood = true; Add(new Fx { Kind = "card", A = a, Pic = "boom", Len = .5f }); Run(.5f, null); break;
            case "msg": message = v[1]; Run(1.2f, null); break;
            case "win": case "lose": resultWin = v[0] == "win"; resultAt = clock; meeting = false; Run(1.7f, null); break;
            default: Logger.Warn($"{role}: 知らない動き {v[0]}", "RoleAnim"); break;
        }
    }

    private void Fly(Actor a, Actor b, string pic, Action hit)
    {
        float from = a.X, to = b.X, len = .15f + Mathf.Abs(to - from) / 130f;
        var f = new Fx { Kind = "fly", Pic = pic, X = from, Y = Ground - 6, Len = len + .05f, R = to > from ? 1 : -1 };
        Add(f);
        Run(len, k => f.X = Mathf.Lerp(from, to, k), hit);
        Run(len + .4f, null);
    }

    private static Color Hex(string s) => s switch
    {
        "red" => new(.9f, .15f, .15f), "blue" => new(.25f, .55f, 1f), "green" => new(.3f, .85f, .4f), "yellow" => new(1f, .85f, .25f), "gray" => new(.45f, .48f, .52f), "black" => new(.13f, .13f, .16f),
        "white" => new(.95f, .95f, .97f), "pink" => new(1f, .55f, .8f), "purple" => new(.65f, .4f, .95f), "orange" => new(1f, .6f, .2f), "cyan" => new(.4f, .85f, 1f),
        _ => TownOfHostL.Platform.HtmlColor.TryParse(s.StartsWith('#') ? s : "#" + s, out var c) ? c : Color.white,
    };

    // ---- 描く ----

    private float u;

    public override void Draw(Rect rect)
    {
        if (script == null) return;
        u = rect.width / 100f;
        float now = Time.realtimeSinceStartup;
        if (lastReal >= 0 && !Paused) Advance(Mathf.Min(.1f, now - lastReal));
        lastReal = now;

        var old = GUI.color;
        GUI.BeginGroup(rect);
        if (meeting) DrawMeeting(); else DrawFloor();
        if (ejected != null) DrawEject();
        else if (resultAt >= 0) DrawResult();
        if (message != null) DrawMessage();
        if (button != null && ejected == null && resultAt < 0) DrawButton();
        foreach (var f in fx) if (f.Kind == "flash") Fill(0, 0, 100, StageH, f.C, .45f * (1 - (clock - f.T0) / f.Len));
        DrawSteps();
        GUI.EndGroup();
        GUI.color = old;
    }

    private void Fill(float x, float y, float w, float h, Color c, float a = 1) { GUI.color = new Color(c.r, c.g, c.b, a); ImguiTex.Draw(new Rect(x * u, y * u, w * u, h * u), Art.Shape("fill")); }

    private void Pic(string name, float x, float y, float s, Color tint, float alpha = 1, bool flip = false, bool center = false)
    {
        var p = Art.Get(name);
        if (p == null) return;
        float k = PicScale * s, w = p.W * k, h = p.H * k;
        float px = (flip ? p.W - p.Px : p.Px) * k, py = p.Py * k;
        if (center) { px = w / 2; py = h / 2; }
        GUI.color = new Color(tint.r, tint.g, tint.b, alpha);
        ImguiTex.Draw(new Rect((x - px) * u, (y - py) * u, w * u, h * u), Art.Tex(p, flip));
    }

    private void Shape(string name, float x, float y, float w, float h, Color c, float a = 1)
    {
        GUI.color = new Color(c.r, c.g, c.b, a);
        ImguiTex.Draw(new Rect((x - w / 2) * u, (y - h / 2) * u, w * u, h * u), Art.Shape(name));
    }

    // しるしの並び。「+」でつなぐ。@a はその人の顔、#1/3 は丸の数
    private static readonly Dictionary<string, string[]> lists = new();
    private static string[] Parts(string s) => lists.TryGetValue(s, out var p) ? p : lists[s] = s.Split('+', ',');

    private static float WideOf(string part) => part[0] == '#' ? (part[(part.IndexOf('/') + 1)..] is var n ? Num(n, 1) : 1) * 2.1f + .4f : part[0] == '@' ? 5f : 5.2f;
    private static float WideOf(string[] parts) { float w = 0; foreach (var p in parts) w += WideOf(p); return w; }

    /// <summary>しるしを横に並べて描く。x はまん中</summary>
    private void Marks(string text, float x, float y, float s, float a = 1)
    {
        var parts = Parts(text);
        x -= WideOf(parts) * s / 2;
        foreach (var p in parts)
        {
            float w = WideOf(p) * s;
            if (p[0] == '#')
            {
                int at = p.IndexOf('/'), on = (int)Num(p[1..at]), all = (int)Num(p[(at + 1)..], 1);
                for (int i = 0; i < all; i++)
                {
                    float px = x + (.2f + 1.05f + i * 2.1f) * s;
                    Shape("disc", px, y, 2f * s, 2f * s, new Color(.08f, .09f, .12f), a);
                    Shape("disc", px, y, 1.45f * s, 1.45f * s, i < on ? new Color(1f, .82f, .2f) : new Color(.72f, .75f, .80f), a);
                }
            }
            else if (p[0] == '@') { if (Who(p[1..]) is { } who) Crew("idle", x + w / 2, y + .3f * s, .36f * s, who.Rainbow ? Rain[(int)(clock * 3) % Rain.Length] : who.Id == "me" ? who.Body : who.Look, a, false); }
            else Pic(p, x + w / 2, y, .9f * s, Color.white, a, false, true);
            x += w;
        }
    }

    private void DrawFloor()
    {
        // 船の通路。壁・床・板の継ぎ目だけの、塗りつぶしの絵
        Fill(0, 0, 100, 22, new Color(.36f, .42f, .47f));
        Fill(0, 0, 100, 2.2f, new Color(.22f, .26f, .31f));
        for (int i = 0; i < 5; i++) Fill(10 + i * 20, 2.2f, .5f, 18.3f, new Color(.29f, .34f, .39f));
        Fill(0, 20.4f, 100, 1.7f, new Color(.20f, .24f, .28f));
        Fill(0, 22, 100, StageH - 22, new Color(.53f, .57f, .60f));
        for (int i = 0; i < 6; i++) Fill(2 + i * 19.5f, 22, .35f, StageH - 22, new Color(.46f, .50f, .53f));
        Fill(0, 26.8f, 100, .35f, new Color(.46f, .50f, .53f));

        foreach (var f in fx) if (f.Kind == "zone")
        {
            float x = f.A?.X ?? f.X, k = Mathf.Clamp01((clock - f.T0) / .3f);
            Shape("disc", x, Ground, f.R * 2 * k, f.R * .62f * k, f.C, .28f);
            Shape("ring", x, Ground, f.R * 2 * k, f.R * .62f * k, f.C, .9f);
        }
        foreach (var p in props) if (p.Pic == "vent") Pic("vent", p.X, p.Y, 1.35f, Color.white);
        foreach (var p in props) if (p.Pic != "vent") Pic(p.Pic, p.X, p.Y, p.S, Color.white, 1, false, true);
        foreach (var f in fx)
        {
            if (f.Kind == "carry" && f.A != null && f.B != null) { f.B.X = f.A.X - f.A.Face * 5; f.B.Home = f.B.X; }
            if (f.Kind == "link" && f.A != null && f.B != null) DrawLink(f);
            if (f.Kind == "beam") DrawBeam(f);
        }
        foreach (var a in actors.OrderBy(a => a.Dead ? -9 : a.Y)) DrawActor(a);
        foreach (var f in fx)
        {
            float k = f.Len > 0 ? Mathf.Clamp01((clock - f.T0) / f.Len) : 0;
            switch (f.Kind)
            {
                case "pic": Pic(f.Pic, f.A?.X ?? f.X, f.A != null ? Ground + f.Y : f.Y, f.R * (.75f + .35f * k), Color.white, k < .7f ? 1 : (1 - k) / .3f, false, true); break;
                case "slash": Pic("blood", f.X, f.Y, 1.1f, Color.white, 1, false, true); break;
                case "fly":
                    if (f.Pic == "shot") { Fill(f.X - 1.6f, f.Y - .45f, 3.2f, .9f, new Color(.08f, .08f, .1f)); Fill(f.X - 1.3f, f.Y - .2f, 2.6f, .4f, new Color(1f, .85f, .3f)); }
                    else Pic(f.Pic, f.X, f.Y - Mathf.Sin(k * Mathf.PI) * 3, 1, Color.white, 1, f.R < 0, true);
                    break;
                case "arrow": DrawArrow(f); break;
            }
        }
        if (dark) DrawDark();
        if (sabo) Fill(0, 0, 100, StageH, new Color(1f, .05f, .05f), .13f + .13f * Mathf.Sin(clock * 6));
    }

    private void DrawBeam(Fx f)
    {
        float k = (clock - f.T0) / f.Len, h = 6.5f * Mathf.Clamp01(k * 8) * Mathf.Clamp01((1 - k) * 6), y = Ground - 6;
        float x = f.A.X + f.A.Face * 4, w = f.A.Face > 0 ? 100 - x : x, left = f.A.Face > 0 ? x : 0;
        Fill(left, y - h / 2 - .5f, w, h + 1, new Color(.06f, .06f, .1f)); Fill(left, y - h / 2, w, h, f.C); Fill(left, y - h / 5, w, h / 2.5f, Color.white);
    }

    private void DrawLink(Fx f)
    {
        float y = Ground - 6, x0 = Mathf.Min(f.A.X, f.B.X), x1 = Mathf.Max(f.A.X, f.B.X); int n = Mathf.Max(1, Mathf.RoundToInt((x1 - x0) / 5));
        if (f.Pic is "heart" or "hy" or "hb" or "hg" or "hw" or "hp" or "hk" or "shake" or "spark") { Fill(x0, y - .3f, x1 - x0, .6f, new Color(.95f, .35f, .45f)); Pic(f.Pic, (x0 + x1) / 2, y, 1, Color.white, 1, false, true); return; }
        for (int i = 1; i < n; i++) Pic(f.Pic, Mathf.Lerp(x0, x1, i / (float)n), y, .75f, Color.white, 1, false, true);
    }

    private void DrawArrow(Fx f)
    {
        float to = f.B?.X ?? f.X, dir = to > f.A.X ? 1 : -1, x = f.A.X + dir * (6.5f + Mathf.Sin(clock * 6) * .7f), y = Ground - 6 + f.A.Y;
        // 左向きは絵を裏返す代わりに、幅を負にせず左用の絵を使う
        var tex = Art.Shape("arrow");
        GUI.color = f.C;
        if (dir > 0) ImguiTex.Draw(new Rect((x - 2.4f) * u, (y - 2.4f) * u, 4.8f * u, 4.8f * u), tex);
        else ImguiTex.Draw(new Rect((x - 2.4f) * u, (y - 2.4f) * u, 4.8f * u, 4.8f * u), Art.Shape("arrowl"));
    }

    private void DrawDark()
    {
        var c = new Color(.02f, .02f, .04f); const float al = .8f;
        if (lamp == null) { Fill(0, 0, 100, StageH, c, .62f); return; }
        float r = lampR, x = lamp.X, y = Ground - 5, l = x - r, t = y - r;
        Fill(0, 0, 100, Mathf.Max(0, t), c, al); Fill(0, t + 2 * r, 100, 40, c, al);
        Fill(0, t, Mathf.Max(0, l), 2 * r, c, al); Fill(l + 2 * r, t, 200, 2 * r, c, al);
        Shape("hole", x, y, 2 * r, 2 * r, c, al);
    }

    private static readonly Color[] Rain = { new(.95f, .2f, .2f), new(1f, .6f, .15f), new(1f, .95f, .3f), new(.3f, .9f, .35f), new(.3f, .85f, 1f), new(.35f, .45f, 1f), new(.75f, .4f, .95f) };

    private void Crew(string pic, float x, float y, float s, Color body, float alpha, bool flip)
    {
        Pic(pic, x, y, s, body, alpha, flip);
        Pic(pic + "'", x, y, s, Color.white, alpha, flip);
    }

    private void DrawActor(Actor a)
    {
        if (a.Hidden || a.Alpha <= 0) return;
        float t = clock - a.PoseAt, y = Ground + a.Y;
        var body = a.Rainbow ? Rain[(int)(clock * 3) % Rain.Length] : a.Look;
        bool flip = a.Face < 0;
        string pic = a.Ghost ? $"ghost{(int)(clock * 5) % 6}" : a.Pose switch
        {
            "walk" => $"walk{(int)(clock * 22) % 11}",
            "vent" => $"in{Mathf.Clamp((int)(t / .07f), 0, 4)}",
            "ventout" => $"in{Mathf.Clamp(4 - (int)(t / .07f), 0, 4)}",
            "egg" => $"egg{Mathf.Clamp((int)(t / .14f), 0, 3)}",
            "fall" => "fall",
            "dead" => "dead",
            _ => "idle",
        };
        if (a.Dead)
        {
            Shape("disc", a.X, y + .2f, 14, 3.4f, new Color(.62f, .05f, .07f), a.Blood ? .85f : 0);
            Crew(pic, a.X, y - .6f, a.Scale, body, a.Alpha, flip);
            Over(a, y - 8f);
            return;
        }
        // 体の軸は胴の真ん中にあるので、足が床に着くように上げる
        float lift = 5.9f * F * a.Scale;
        if (!a.Ghost) 
        {
            Shape("disc", a.X, y + .1f, 9.5f * a.Scale, 2.1f * a.Scale, new Color(.1f, .12f, .15f), .35f * a.Alpha);
            // 自分の足元だけ、黄色い輪
            if (a.Id == "me") { Shape("disc", a.X, y + .1f, 12f * a.Scale, 2.9f * a.Scale, MeMark, .55f * a.Alpha); Shape("ring", a.X, y + .1f, 12f * a.Scale, 2.9f * a.Scale, MeMark, a.Alpha); }
        }
        Crew(pic, a.X, y - lift + (a.Pose == "egg" ? -.5f : 0), a.Scale, body, a.Ghost ? a.Alpha * .65f : a.Alpha, flip);
        if (a.Shield) Pic("barrier", a.X, y - lift, a.Scale, Color.white, .8f, false, true);
        float top = y - lift - 7.6f * F * a.Scale;
        if (a.Id == "me") { Shape("arrowd", a.X, top - .2f + Mathf.Sin(clock * 5) * .35f, 3.4f, 3.4f, MeMark, a.Alpha < .5f ? .8f : 1); top -= 3.6f; }
        if (a.Bar >= 0)
        {
            top -= .8f;
            Fill(a.X - 6.8f, top - 1.2f, 15.1f, 2.4f, new Color(.08f, .09f, .12f)); Fill(a.X - 6.4f, top - .8f, 14.3f, 1.6f, new Color(.35f, .38f, .42f));
            float full = Mathf.Clamp01(a.Bar);
            Fill(a.X - 6.4f, top - .8f, 14.3f * full, 1.6f, full < .3f ? new Color(.95f, .3f, .25f) : new Color(.35f, .85f, .4f));
            Pic(a.BarPic ?? "clock", a.X - 8.6f, top, .8f, Color.white, 1, false, true);
            top -= 2.8f;
        }
        Over(a, top);
    }

    private static readonly Color MeMark = new(1f, .82f, .15f);

    private void Over(Actor a, float top)
    {
        if (a.Alpha < .1f) return;
        // 役目のしるし。白い札に入れて、その時だけの絵と見分ける
        var card = a.Tag ?? a.Mark;
        if (card != null && !a.Ghost)
        {
            float w = WideOf(Parts(card)) * .78f + 1f;
            Fill(a.X - w / 2 - .3f, top - 4.9f, w + .6f, 5f, new Color(.08f, .09f, .12f)); Fill(a.X - w / 2, top - 4.6f, w, 4.4f, a.Mark == "knife" && a.Tag == null ? new Color(1f, .80f, .78f) : new Color(.95f, .96f, .98f));
            Marks(card, a.X, top - 2.4f, .78f);
            top -= 5.4f;
        }
        if (a.Icon != null) { Pic(a.Icon, a.X, top - 3f + Mathf.Sin(clock * 4) * .3f, 1.15f, Color.white, 1, false, true); top -= 6f; }
        if (a.Bubble != null) Bubble(a.Bubble, a.X, Mathf.Max(3.6f, top - 3f));
    }

    private void Bubble(string text, float x, float y)
    {
        float w = WideOf(Parts(text)) + 1.6f, tail = x; x = Mathf.Clamp(x, w / 2 + 1, 99 - w / 2);
        Shape("arrowd", tail, y + 3.1f, 4f, 4f, Color.white);
        Fill(x - w / 2 - .4f, y - 3.2f, w + .8f, 6.4f, new Color(.08f, .09f, .12f)); Fill(x - w / 2, y - 2.8f, w, 5.6f, Color.white);
        Marks(text, x, y, 1);
    }

    private void DrawMeeting()
    {
        Fill(0, 0, 100, StageH, new Color(.16f, .19f, .23f));
        Fill(2, 1, 96, StageH - 3, new Color(.09f, .10f, .13f)); Fill(2.6f, 1.6f, 94.8f, StageH - 4.2f, new Color(.60f, .72f, .80f));
        Pic("talk", 50, 4.6f, .95f, Color.white, 1, false, true);
        int n = actors.Count, cols = n <= 4 ? 2 : 3; float w = cols == 2 ? 44 : 30, h = 10.4f;
        for (int i = 0; i < n; i++)
        {
            var a = actors[i]; int c = i % cols, r = i / cols;
            float x = 50 + (c - (cols - 1) / 2f) * (w + 1.4f), y = 13.2f + r * (h + 1.2f);
            Card(a, x, y, w, h);
        }
        foreach (var f in fx) if (f.Kind == "aim" && f.A != null)
        {
            var (x, y) = Spot(f.A, n, cols, w, h); float k = Mathf.Clamp01((clock - f.T0) / f.Len), s = Mathf.Lerp(16, 7, k);
            Shape("ring", x, y, s, s, new Color(.95f, .1f, .12f)); Fill(x - s / 2 - 1, y - .3f, s + 2, .6f, new Color(.95f, .1f, .12f)); Fill(x - .3f, y - s / 2 - 1, .6f, s + 2, new Color(.95f, .1f, .12f));
        }
        foreach (var f in fx) if (f.Kind == "card" && f.A != null) { var (x, y) = Spot(f.A, n, cols, w, h); Pic(f.Pic, x, y, 1.8f, Color.white, 1, false, true); }
    }

    private (float x, float y) Spot(Actor a, int n, int cols, float w, float h)
    {
        int i = actors.IndexOf(a);
        return (50 + (i % cols - (cols - 1) / 2f) * (w + 1.4f) - w / 2 + 5, 13.2f + i / cols * (h + 1.2f));
    }

    private void Card(Actor a, float x, float y, float w, float h)
    {
        bool gone = a.Dead || a.Hidden || a.Ghost;
        Fill(x - w / 2 - .3f, y - h / 2 - .3f, w + .6f, h + .6f, new Color(.09f, .10f, .13f)); Fill(x - w / 2, y - h / 2, w, h, gone ? new Color(.45f, .47f, .50f) : new Color(.93f, .95f, .97f));
        Crew("idle", x - w / 2 + 5.5f, y + .7f, .68f, a.Rainbow ? Rain[(int)(clock * 3) % Rain.Length] : a.Look, gone ? .5f : 1, false);
        if (a.Id == "me") Shape("arrowd", x - w / 2 + 11.2f, y - 2.8f, 3f, 3f, MeMark);
        if (gone) Pic("x", x - w / 2 + 5.5f, y, 1.1f, Color.white, 1, false, true);
        else if (a.Tag != null || a.Mark != null) Marks(a.Tag ?? a.Mark, x + w / 2 - 1 - WideOf(Parts(a.Tag ?? a.Mark)) * .39f, y + 2.4f, .78f);
        if (a.Icon != null) Pic(a.Icon, x + w / 2 - 4, y - 2.2f, .95f, Color.white, 1, false, true);
        // 入った票。入れた人の顔が並ぶ
        int k = 0;
        foreach (var (from, to) in votes) if (to == a) { Crew("idle", x - w / 2 + 11.5f + k * 3.6f, y + 2.9f, .30f, from.Look, 1, false); k++; }
        if (a.Bubble != null) Bubble(a.Bubble, Mathf.Min(x + 5, 98), y - h / 2 + 1);
    }

    private void DrawEject()
    {
        float k = Mathf.Clamp01((clock - ejectAt) / 1.9f);
        Fill(0, 0, 100, StageH, new Color(.02f, .02f, .05f));
        for (int i = 0; i < 26; i++) { float s = i % 3 == 0 ? .5f : .3f; Fill((i * 37 + 11) % 100, (i * 23 + 5) % 28, s, s, Color.white, .8f); }
        // 回す代わりに、向きを替えながら流す
        Crew("idle", Mathf.Lerp(-8, 108, k), 17 + Mathf.Sin(k * 5) * 2, .9f, ejected.Look, 1, (int)(k * 9) % 2 == 1);
    }

    private void DrawResult()
    {
        float t = clock - resultAt;
        var me = Who("me");
        if (me == null) return;
        if (!resultWin)
        {
            Fill(0, 0, 100, StageH, new Color(.05f, .05f, .07f), .92f);
            Crew("dead", 50, 24, 1.2f, me.Body, 1, false);
            Pic("cup", 50, 9, 1.5f, Color.white, .35f, false, true); Pic("x", 50, 9, 1.7f, Color.white, 1, false, true);
            return;
        }
        // 勝ち: 自分の色の帯の前に、一緒に勝った仲間と並ぶ
        Fill(0, 0, 100, StageH, new Color(.05f, .05f, .07f)); Fill(0, 5, 100, StageH - 10, Bright(teamColor), .55f);
        var team = actors.Where(a => a != me && !a.Hidden && (me.Kind switch { 'i' or 'm' => a.Kind is 'i' or 'm', 'c' => a.Kind is 'c' or 'g', _ => a.Kind == 'n' && fx.Any(f => f.Kind == "link") })).Take(4).ToArray();
        for (int i = 0; i < team.Length; i++)
        {
            float x = 50 + (i % 2 == 0 ? -1 : 1) * (13 + i / 2 * 11);
            Crew("idle", x, 20.5f - Mathf.Abs(Mathf.Sin(clock * 5 + i + 1)) * 1.2f, .95f, team[i].Body, 1, x > 50);
        }
        Crew("idle", 50, 20 - Mathf.Abs(Mathf.Sin(clock * 5)) * 1.8f, 1.25f, me.Body, 1, false);
        float s = Mathf.Min(1, t * 4);
        Pic("cup", 50, 6.5f, 1.35f * s, Color.white, 1, false, true);
        Pic("spark", 38, 8, 1.1f * s, Color.white, 1, false, true); Pic("spark", 62, 8, 1.1f * s, Color.white, 1, true, true);
    }

    private static Color Bright(Color c) { float l = c.r * .3f + c.g * .59f + c.b * .11f; return l >= .45f ? c : Color.Lerp(c, Color.white, .45f - l + .2f); }

    // 全員に見えるお知らせ。上に札を出す (「_」で分けた組は、間を空ける)
    private void DrawMessage()
    {
        var groups = message.Split('_');
        float w = 1.5f; foreach (var g in groups) w += WideOf(Parts(g)) + 2.5f;
        Fill(50 - w / 2 - .5f, 1.2f, w + 1, 8, new Color(.08f, .09f, .12f)); Fill(50 - w / 2, 1.7f, w, 7, new Color(1f, .97f, .85f));
        float x = 50 - w / 2 + 2;
        foreach (var g in groups) { float gw = WideOf(Parts(g)); Marks(g, x + gw / 2, 5.2f, 1); x += gw + 2.5f; }
    }

    private void DrawButton()
    {
        float t = clock - buttonAt, press = t < .55f && t > .15f ? .84f : 1;
        const float x = 91, y = 25.5f;
        // 待ち時間: 時計の横の帯が、短くなるか (緑) 長くなるか (赤) で見せる
        if (waiting)
        {
            float k = Mathf.Clamp01((clock - numAt - .3f) / .8f), len = Mathf.Lerp(numFrom, numTo, k) / 60f * 30, wy = 2.6f;
            Fill(52, .8f, 46.6f, 6.4f, new Color(.08f, .09f, .12f)); Fill(52.4f, 1.2f, 45.8f, 5.6f, new Color(.95f, .96f, .98f));
            Pic("clock", 56, 4, .72f, Color.white, 1, false, true);
            Fill(60, wy, numFrom / 60f * 30, 2.6f, new Color(.75f, .78f, .82f));
            Fill(60, wy, Mathf.Max(.6f, len), 2.6f, numTo <= numFrom ? new Color(.25f, .75f, .35f) : new Color(.92f, .28f, .25f));
            Pic("b_" + button, 94.5f, 4, .5f, Color.white, 1, false, true);
            return;
        }
        Pic("b_" + button, x, y, 1.15f * press, Color.white, 1, false, true);
        if (t is > .15f and < .6f) { float k = (t - .15f) / .45f; Shape("ring", x, y, 10 + 7 * k, 10 + 7 * k, new Color(1f, .95f, .4f), 1 - k); }
        if (t < .8f) Pic("hand", x + 2.8f, y + 4.4f, .85f, Color.white, 1, false, true);
    }

    // 今どの場面か (字は出さない)
    private void DrawSteps()
    {
        int n = script.Steps.Count;
        for (int i = 0; i < n; i++) Fill(i * (100f / n) + .2f, StageH - .8f, 100f / n - .4f, .8f, i == step ? new Color(1f, .85f, .3f) : new Color(.12f, .14f, .18f));
        if (Paused) { Fill(95.4f, 1.4f, 1.1f, 3.6f, Color.white); Fill(97.4f, 1.4f, 1.1f, 3.6f, Color.white); }
    }
}
