using System;
using UnityEngine;
using static TownOfHostL.SettingsUI.DemoStage;

namespace TownOfHostL.SettingsUI;

internal static class DemoScenes
{
    private const float Y = -0.12f;

    private static float Loop(float t, float span) => t - span * MathF.Floor(t / span);
    private static float Ease(float t, float from, float to) => Math.Clamp((t - from) / (to - from), 0f, 1f);
    private static float Mix(float a, float b, float k) => a + (b - a) * k;
    private static Color Mix(Color a, Color b, float k) => Color.Lerp(a, b, k);
    private static Color Fade(Color c, float a) => new(c.r, c.g, c.b, a);

    private static float Wait(DemoValue v, float min = 0.35f) => v.Endless ? 3f : v.Number <= 0f ? 0.05f : Math.Clamp(v.Number * 0.08f, min, 5f);

    private static string Left(DemoValue v, float part)
    {
        if (v.Endless) return "∞";
        float n = v.Number * part;
        return n <= 0f ? "" : v.Number < 5f ? n.ToString("0.0") : MathF.Ceiling(n).ToString("0");
    }

    internal static void Draw(DemoStage s, string scene, DemoValue v, float t)
    {
        switch (scene)
        {
            case "KillCool": case "FirstKill": case "AbilityCool": case "ButtonCool": case "VentCool": Cool(s, scene, v, t); break;
            case "Delay": case "Every": case "Limit": Until(s, scene, v, t); break;
            case "Duration": Lasting(s, v, t); break;
            case "Meeting": Meeting(s, v, t); break;
            case "Fire": case "Cold": case "Hunger": case "Crate": Drain(s, scene, v, t); break;
            case "Storm": case "StormWait": Storm(s, scene == "Storm", v, t); break;
            case "Rate": Rate(s, v, t); break;
            case "Chance": Chance(s, v, t); break;
            case "RoleCount": case "People": Many(s, v, t); break;
            case "With": case "Without": Pair(s, scene == "With", v, t); break;
            case "Votes": Votes(s, v, t); break;
            case "Guard": case "GuardB": Guard(s, scene == "Guard", v, t); break;
            case "Vent": Vent(s, v, t); break;
            case "Sabo": Sabo(s, v, t); break;
            case "Vision": case "ImpVision": Vision(s, scene == "Vision" ? v.Number * (v.Number > 5f ? 0.01f : 1f) : v.On ? 1.5f : 0.7f, v, t); break;
            case "Speed": case "SpeedAdd": Speed(s, scene == "SpeedAdd" ? 1f + v.Number : v.Number * (v.Text.Contains('%') ? 0.01f : 1f), v, t); break;
            case "Range": Range(s, v, t); break;
            case "Tasks": case "TaskTrigger": Tasks(s, scene == "TaskTrigger", v, t); break;
            case "Uses": Uses(s, v, t); break;
            case "Revenge": Revenge(s, v, t); break;
            case "Guess": Guess(s, v, t); break;
            case "KillB": Kill(s, v, t); break;
            case "See": See(s, v, t); break;
            case "Arrow": Arrow(s, v, t); break;
            case "Flash": Flash(s, v, t); break;
            case "Spawn": Spawn(s, v, t); break;
            case "Teleport": Teleport(s, v, t); break;
            case "Morph": Morph(s, v, t); break;
            case "Comms": Comms(s, v, t); break;
            case "Give": case "Assign": Give(s, scene == "Give", v, t); break;
            case "Awake": Awake(s, v, t); break;
            case "Win": Win(s, v, t); break;
            case "Confirm": Confirm(s, v, t); break;
            case "Anon": Anon(s, v, t); break;
            case "Visual": Visual(s, v, t); break;
        }
    }

    private static void Button(DemoStage s, Sprite icon, float x, float y, float left, string number)
    {
        bool ready = left <= 0f;
        Color c = ready ? White : new Color(0.32f, 0.32f, 0.34f);
        if (icon) s.Icon(icon, x, y, 0.5f, c);
        else s.Disc(x, y, 0.2f, ready ? Gold : Gray);
        if (!ready) s.Text(number, x, y, 2.6f, White);
    }

    private static Sprite KillIcon => Hud(h => h.KillButton);
    private static Sprite VentIcon => Hud(h => h.ImpostorVentButton);
    private static Sprite SaboIcon => Hud(h => h.SabotageButton);

    private static void Cool(DemoStage s, string scene, DemoValue v, float t)
    {
        float wait = v.None ? 0.6f : Wait(v), act = 1.2f, p = Loop(t, wait + act), a = p - wait;
        float left = v.Endless ? 1f : 1f - Ease(p, 0f, wait);
        if (v.Endless) a = -1f;
        const float bx = -1.0f;
        s.Bar(0f, -0.41f, 2.3f, v.None ? 0f : left, Mix(Lime, Gold, left));
        if (scene is "KillCool" or "FirstKill")
        {
            float go = a < 0f ? 0f : a < 0.25f ? Ease(a, 0f, 0.25f) : 1f - Ease(a, 0.7f, act);
            float home = -0.35f, x = Mix(home, 0.5f, go);
            bool dead = a >= 0.25f;
            if (dead) s.Dead(0.75f, Y, Cyan);
            else s.Crew(Mix(1.5f, 0.75f, Ease(p, 0f, 0.35f)), Y, Cyan, left: true);
            s.Crew(x, Y, Red, left: a > 0.7f);
            Button(s, KillIcon, bx, 0.12f, a < 0f ? left : a < 0.25f ? 0f : 1f, a < 0f ? Left(v, left) : "");
            if (scene == "FirstKill" && p < Math.Min(wait, 0.8f)) s.Text("START", 0.3f, 0.32f, 2.4f, Gold);
            return;
        }
        if (scene == "VentCool")
        {
            s.Disc(0.45f, -0.3f, 0.26f, Night, 0.4f);
            float sink = a < 0f ? 0f : a < 0.3f ? Ease(a, 0f, 0.3f) : 1f - Ease(a, 0.8f, act);
            if (sink < 0.95f) s.Crew(Mix(-0.1f, 0.45f, Math.Min(sink * 1.6f, 1f)), Y - sink * 0.12f, v.Color, 0.42f * (1f - 0.6f * sink));
            Button(s, VentIcon, bx, 0.12f, a < 0f ? left : 0f, Left(v, left));
            return;
        }
        if (scene == "ButtonCool")
        {
            s.Disc(0.45f, -0.22f, 0.34f, Gray, 0.45f);
            s.Disc(0.45f, -0.17f, 0.12f, a >= 0f ? Red : Mix(Gray, Night, 0.4f), 0.6f);
            s.Crew(-0.2f, Y, Cyan);
            if (a >= 0f) s.Text("!", 0.45f, 0.18f + MathF.Sin(a * 14f) * 0.03f, 4f, Red);
            else s.Text(Left(v, left), 0.45f, 0.18f, 2.8f, White);
            return;
        }
        if (a >= 0f) Burst(s, 0.35f, Y, a / act, v.Color);
        s.Crew(0.35f, Y, v.Color);
        Button(s, null, bx, 0.12f, a < 0f ? left : 0f, Left(v, left));
        if (a >= 0f || left <= 0f) s.Icon(VanillaArt.Get(VanillaArt.Star), bx, 0.12f, 0.24f, Night);
    }

    private static void Burst(DemoStage s, float x, float y, float k, Color c)
    {
        if (k is < 0f or > 1f) return;
        float e = 1f - (1f - k) * (1f - k);
        s.Ring(x, y, 0.15f + 0.45f * e, Fade(c, 1f - k));
        s.Ring(x, y, 0.1f + 0.3f * e, Fade(c, 1f - k));
    }

    private static void Until(DemoStage s, string scene, DemoValue v, float t)
    {
        float wait = Wait(v), act = 1.1f, p = Loop(t, wait + act), a = p - wait, left = v.Endless ? 1f : 1f - Ease(p, 0f, wait);
        if (scene == "Limit")
        {
            if (a < 0f && MathF.Sin(t * 7f) > 0f) s.Rect(0f, 0f, SettingDemo.StageW, SettingDemo.StageH, Fade(Red, 0.22f));
            for (int i = 0; i < 3; i++)
            {
                float x = -0.6f + i * 0.6f;
                if (a < 0f) s.Walk(x, Y, i == 0 ? Cyan : i == 1 ? Lime : Gold, t + i * 0.1f, 0.38f, MathF.Sin(t * 2f + i) > 0f);
                else s.Dead(x, Y, i == 0 ? Cyan : i == 1 ? Lime : Gold);
            }
        }
        else
        {
            if (a >= 0f) Burst(s, 0f, Y, a / act, v.Color);
            s.Crew(0f, Y, v.Color);
            if (a >= 0f) s.Text("!", 0.4f, 0.12f, 4.4f, Gold);
        }
        if (a < 0f) s.Text(Left(v, left), 0f, 0.31f, 2.8f, White);
        s.Bar(0f, -0.41f, 2.3f, left, scene == "Limit" ? Red : Gold);
    }

    private static void Lasting(DemoStage s, DemoValue v, float t)
    {
        float on = Wait(v, 0.5f), off = v.Endless ? 0f : 1f, p = Loop(t, on + off), left = v.Endless ? 1f : 1f - Ease(p, 0f, on);
        bool active = p < on && (v.Number > 0f || v.Endless);
        if (active)
        {
            s.Disc(0f, Y, 0.36f, Fade(v.Color, 0.28f));
            s.Ring(0f, Y, 0.34f + MathF.Sin(t * 8f) * 0.02f, v.Color);
            s.Text(Left(v, left), 0.75f, 0.1f, 2.8f, White);
        }
        s.Crew(0f, Y, active ? v.Color : Gray);
        s.Bar(0f, -0.41f, 2.3f, active ? left : 0f, v.Color);
    }

    private static void Meeting(DemoStage s, DemoValue v, float t)
    {
        float wait = Wait(v), p = Loop(t, wait + 0.9f), left = v.Endless ? 1f : 1f - Ease(p, 0f, wait);
        s.Disc(0f, -0.2f, 0.62f, Gray, 0.35f);
        Color[] who = { Cyan, Lime, Gold, Red };
        for (int i = 0; i < 4; i++)
        {
            float x = -0.96f + i * 0.64f;
            s.Crew(x, -0.08f, who[i], 0.36f, i > 1);
            if (p < wait && (int)(t * 1.6f) % 4 == i) { s.Disc(x, 0.23f, 0.13f, White, 0.7f); s.Text("…", x, 0.25f, 2.2f, Night); }
        }
        s.Text(p < wait ? Left(v, left) : "0", 0f, 0.36f, 2.4f, White);
        s.Bar(0f, -0.41f, 2.3f, left, Mix(Red, Lime, left));
    }

    private static void Drain(DemoStage s, string scene, DemoValue v, float t)
    {
        float wait = Wait(v, 0.6f), p = Loop(t, wait + 1.1f), left = v.Endless ? 1f : 1f - Ease(p, 0f, wait);
        bool over = p >= wait;
        if (scene == "Fire")
        {
            float w = MathF.Sin(t * 13f) * 0.02f;
            s.Rect(0.4f, -0.32f, 0.5f, 0.07f, new Color(0.45f, 0.28f, 0.15f), 12f);
            s.Rect(0.4f, -0.32f, 0.5f, 0.07f, new Color(0.36f, 0.22f, 0.12f), -12f);
            if (!over)
            {
                float r = 0.08f + 0.15f * left;
                s.Disc(0.4f, -0.27f + r, r + w, new Color(1f, 0.42f, 0.12f), 1.35f);
                s.Disc(0.4f, -0.3f + r * 0.8f, r * 0.6f + w, new Color(1f, 0.8f, 0.25f), 1.3f);
            }
            s.Crew(-0.35f, Y, Mix(new Color(0.55f, 0.75f, 1f), Cyan, left));
        }
        else if (scene == "Crate")
        {
            s.Rect(0.4f, -0.2f, 0.36f, 0.3f, new Color(0.55f, 0.36f, 0.2f));
            s.Rect(0.4f, -0.2f, 0.36f, 0.05f, new Color(0.38f, 0.24f, 0.13f));
            s.Crew(-0.05f, Y - (over ? 0f : MathF.Abs(MathF.Sin(t * 9f)) * 0.03f), Cyan);
            if (over) s.Text("+1", 0.4f, 0.1f + (p - wait) * 0.12f, 3f, Lime);
            left = 1f - left;
        }
        else
        {
            var c = scene == "Cold" ? Mix(new Color(0.6f, 0.8f, 1f), Red, left) : Red;
            if (over) s.Dead(0f, Y, c);
            else s.Crew(left < 0.35f ? MathF.Sin(t * 45f) * 0.012f : 0f, Y, c);
            if (scene == "Cold") Snow(s, t, 14);
        }
        if (!over) s.Text(Left(v, scene == "Crate" ? 1f - left : left), 0f, 0.33f, 2.6f, White);
        s.Bar(0f, -0.41f, 2.3f, left, scene is "Cold" or "Fire" ? new Color(1f, 0.55f, 0.2f) : scene == "Crate" ? Lime : Gold);
    }

    private static void Snow(DemoStage s, float t, int n, float speed = 1f)
    {
        for (int i = 0; i < n; i++)
        {
            float k = Loop(t * (0.35f + i % 5 * 0.08f) * speed + i * 0.37f, 1f), x = Loop(i * 0.613f + k * 0.35f * speed, 1f);
            s.Disc((x - 0.5f) * 2.5f, 0.46f - k * 0.92f, 0.018f + i % 3 * 0.006f, Fade(White, 0.85f));
        }
    }

    private static void Storm(DemoStage s, bool length, DemoValue v, float t)
    {
        float span = Wait(v, 0.6f), storm = length ? span : 1.3f, calm = length ? 1.1f : span, p = Loop(t, storm + calm);
        bool on = length ? p < storm : p >= calm;
        float left = length ? 1f - Ease(p, 0f, storm) : 1f - Ease(p, 0f, calm);
        s.Walk(MathF.Sin(t * 0.8f) * 0.5f, Y, Cyan, t);
        if (on) s.Rect(0f, 0f, SettingDemo.StageW, SettingDemo.StageH, new Color(0.75f, 0.85f, 1f, 0.3f));
        Snow(s, t, on ? 40 : 8, on ? 3f : 1f);
        if (on == length) s.Text(Left(v, left), 0f, 0.33f, 2.6f, White);
        s.Bar(0f, -0.41f, 2.3f, on == length ? left : 0f, Cyan);
    }

    private static void Rate(DemoStage s, DemoValue v, float t)
    {
        float k = v.Text.Contains('%') ? v.Number / 100f : v.Number, p = Loop(t, 3f) / 2.4f;
        s.Text("×1", -1.0f, 0.18f, 2f, White);
        s.Bar(0.27f, 0.18f, 1.8f, p, Gray);
        s.Text("×" + k.ToString("0.##"), -1.0f, -0.12f, 2f, Gold);
        s.Bar(0.27f, -0.12f, 1.8f, p * k, Gold);
    }

    private static void Chance(DemoStage s, DemoValue v, float t)
    {
        int hits = Math.Clamp((int)MathF.Round(v.Number / 10f), 0, 10), round = (int)(t / 2.6f);
        if (v.Number > 0f && hits == 0) hits = round % 3 == 0 ? 1 : 0;
        float p = Loop(t, 2.6f);
        for (int i = 0; i < 10; i++)
        {
            int place = (i * 7 + round * 3) % 10;
            bool hit = place < hits && p > 0.12f * i;
            float x = -1.12f + i * 0.249f, up = hit ? MathF.Abs(MathF.Sin((p - 0.12f * i) * 5f)) * 0.08f * MathF.Max(0f, 1f - (p - 0.12f * i)) : 0f;
            s.Crew(x, -0.08f + up, hit ? v.Color : Mix(Gray, Night, 0.55f), 0.34f, alpha: hit ? 1f : 0.55f);
        }
        s.Text(hits + " / 10", 0f, 0.33f, 2.4f, White);
    }

    private static void Many(DemoStage s, DemoValue v, float t)
    {
        int n = Math.Clamp((int)v.Number, 0, 15);
        for (int i = 0; i < 15; i++)
        {
            bool on = i < n && t > i * 0.05f;
            int row = i < 8 ? 0 : 1, col = i < 8 ? i : i - 8;
            s.Crew(-1.05f + col * 0.3f + row * 0.15f, 0.2f - row * 0.36f, on ? v.Color : Mix(Gray, Night, 0.55f), 0.32f, alpha: on ? 1f : 0.5f);
        }
    }

    private static void Pair(DemoStage s, bool with, DemoValue v, float t)
    {
        float p = Loop(t, 2.4f);
        bool a, b;
        if (!v.On) { a = true; b = false; }
        else if (with) a = b = p > 0.3f;
        else { a = p < 1.1f; b = p >= 1.2f && p < 2.3f; }
        Spot(s, -0.45f, a, v.Color);
        if (v.On) Spot(s, 0.45f, b, Gold);
        if (v.On) s.Text(with ? "+" : "/", 0f, 0f, 4f, White);
    }

    private static void Spot(DemoStage s, float x, bool on, Color c)
    {
        s.Disc(x, -0.31f, 0.24f, Night, 0.35f);
        if (on) s.Crew(x, Y, c, 0.46f);
        else s.Text("?", x, 0f, 3.4f, Gray);
    }

    private static void Votes(DemoStage s, DemoValue v, float t)
    {
        int n = Math.Clamp((int)v.Number, 0, 9) + 1;
        float p = Loop(t, n * 0.22f + 1.4f);
        s.Crew(-0.95f, Y, v.Color, 0.46f);
        int shown = Math.Clamp((int)(p / 0.22f) + 1, 1, n);
        for (int i = 0; i < shown; i++) s.Crew(-0.45f + i * 0.18f, -0.02f, i == 0 ? White : Gold, 0.26f);
        s.Text(v.Endless ? "∞" : shown < n ? shown.ToString() : ((int)v.Number + 1).ToString(), 0f, 0.32f, 2.8f, White);
    }

    private static void Guard(DemoStage s, bool count, DemoValue v, float t)
    {
        int n = count ? v.Endless ? 99 : Math.Max((int)v.Number, 0) : v.On ? 1 : 0, show = Math.Min(n, 4);
        const float each = 1.1f;
        float p = v.Endless ? t : Loop(t, each * (show + 1) + 0.9f);
        int hit = (int)(p / each);
        float a = p - hit * each;
        bool dead = !v.Endless && (hit > show || hit == show && a > 0.45f);
        float dash = dead ? 0f : a < 0.45f ? Ease(a, 0.2f, 0.45f) : 1f - Ease(a, 0.5f, 0.9f);
        s.Crew(Mix(-0.85f, 0.1f, dash), Y, Red);
        if (dead) s.Dead(0.55f, Y, Cyan);
        else
        {
            s.Crew(0.55f, Y, Cyan, left: true);
            if (hit < show || v.Endless)
            {
                bool flash = a is > 0.4f and < 0.7f;
                s.Ring(0.55f, Y, 0.3f, Fade(Lime, flash ? 1f : 0.45f));
                if (flash) s.Disc(0.55f, Y, 0.3f, Fade(Lime, 0.35f));
            }
        }
        int left = Math.Max(n - hit - (a > 0.45f ? 1 : 0), 0);
        if (count) s.Text(v.Endless ? "∞" : n > 4 && hit < 4 ? (n - hit).ToString() : Math.Min(left, n).ToString(), 1.0f, 0.3f, 2.8f, Lime);
    }

    private static void Vent(DemoStage s, DemoValue v, float t)
    {
        float p = Loop(t, 3f);
        s.Disc(-0.1f, -0.3f, 0.26f, Night, 0.4f);
        s.Disc(0.95f, -0.3f, 0.26f, Night, 0.4f);
        if (!v.On)
        {
            s.Walk(Mix(-1f, -0.45f, Ease(p, 0f, 0.8f)), Y, v.Color, p < 0.8f ? t : 0f);
            if (p > 0.8f) s.Cross(-0.1f, -0.1f, 0.14f);
            return;
        }
        float down = Ease(p, 0.8f, 1.1f), up = Ease(p, 1.7f, 2f);
        if (down < 1f) s.Crew(Mix(-1f, -0.1f, Ease(p, 0f, 0.8f)), Y - down * 0.12f, v.Color, 0.42f * (1f - 0.7f * down));
        else if (up > 0f) s.Crew(0.95f, Y - (1f - up) * 0.12f, v.Color, 0.42f * (0.3f + 0.7f * up));
    }

    private static void Sabo(DemoStage s, DemoValue v, float t)
    {
        float p = Loop(t, 2.8f);
        if (v.On && p > 0.8f && MathF.Sin(t * 8f) > 0f) s.Rect(0f, 0f, SettingDemo.StageW, SettingDemo.StageH, Fade(Red, 0.3f));
        s.Icon(SaboIcon, -0.85f, 0f, 0.55f, v.On ? White : Gray);
        if (!v.On) s.Cross(-0.85f, 0f, 0.16f);
        s.Crew(0f, Y, v.Color);
        bool panic = v.On && p > 0.8f;
        s.Walk(panic ? 0.75f + MathF.Sin(t * 5f) * 0.25f : 0.75f, Y, Cyan, panic ? t : 0f, 0.42f, panic && MathF.Cos(t * 5f) < 0f);
    }

    private static void Vision(DemoStage s, float sight, DemoValue v, float t)
    {
        float r = Math.Clamp(sight * 0.32f, 0.03f, 1.6f) * Ease(t, -0.1f, 0.35f);
        s.Rect(0f, 0f, SettingDemo.StageW, SettingDemo.StageH, Night);
        for (float at = -1.08f; at < 1.2f; at += 0.36f)
        {
            float d = MathF.Abs(at);
            if (d < 0.1f || d > r + 0.05f) continue;
            s.Crew(at, 0f, Cyan, 0.28f, at > 0f);
        }
        float shown = Math.Min(r, SettingDemo.StageH / 2f);
        s.Disc(0f, 0f, shown, new Color(1f, 0.95f, 0.75f, 0.32f));
        if (r > shown) s.Rect(0f, 0f, Math.Min(r * 2f, SettingDemo.StageW), SettingDemo.StageH, new Color(1f, 0.95f, 0.75f, 0.2f));
        s.Crew(0f, 0f, v.Color, 0.34f);
    }

    private static void Speed(DemoStage s, float speed, DemoValue v, float t)
    {
        for (int i = 0; i < 2; i++)
        {
            float k = i == 0 ? 1f : speed, y = i == 0 ? 0.24f : -0.2f, x = -1.0f + Loop(t * k * 0.55f, 1f) * 2.1f;
            s.Rect(0f, y - 0.19f, 2.5f, 0.02f, Gray);
            s.Walk(x, y, i == 0 ? Gray : v.Color, k > 0f ? t * Math.Min(k, 3f) : 0f, 0.36f);
            s.Text("×" + k.ToString("0.##"), -1.08f, y + 0.12f, 1.5f, i == 0 ? White : Gold);
        }
    }

    private static void Range(DemoStage s, DemoValue v, float t)
    {
        float r = Math.Clamp((v.Text.Contains('%') ? v.Number / 100f : v.Number) * 0.2f, 0.04f, 1.05f);
        float x = -0.75f, p = Loop(t, 3.2f), k = p < 1.6f ? p / 1.6f : 2f - p / 1.6f, at = Mix(1.1f, x + 0.3f, k);
        float shown = Math.Min(r, 0.49f);
        s.Disc(x, 0f, shown, Fade(v.Color, 0.25f));
        s.Rect(x + r / 2f, 0f, r, 0.03f, v.Color);
        s.Rect(x + r, 0f, 0.03f, 0.16f, v.Color);
        s.Crew(x, 0f, v.Color, 0.36f);
        bool inside = at - x <= r;
        s.Crew(at, 0f, inside ? Red : Gray, 0.36f, p < 1.6f);
        if (inside) s.Text("!", at, 0.31f, 3f, Gold);
    }

    private static void Tasks(DemoStage s, bool trigger, DemoValue v, float t)
    {
        int n = Math.Max((int)v.Number, 0), show = Math.Min(n, 10);
        float each = show > 0 ? Math.Min(0.35f, 2.4f / show) : 0.1f, p = Loop(t, each * show + 1.4f);
        int done = Math.Min((int)(p / each), show);
        for (int i = 0; i < show; i++)
        {
            float x = (i - (show - 1) / 2f) * 0.24f;
            s.Rect(x, 0.22f, 0.19f, 0.19f, Night);
            s.Rect(x, 0.22f, 0.15f, 0.15f, i < done ? Lime : Gray);
        }
        bool full = done >= show;
        if (trigger && full) Burst(s, 0f, -0.16f, Loop(p - each * show, 0.8f) / 0.8f, v.Color);
        s.Crew(0f, -0.18f, trigger && !full ? Gray : v.Color, 0.38f);
        s.Text((show > 0 ? done * n / show : 0) + " / " + n, 0.8f, -0.14f, 2.2f, White);
    }

    private static void Uses(DemoStage s, DemoValue v, float t)
    {
        int n = v.Endless ? 5 : Math.Max((int)v.Number, 0), show = Math.Min(n, 8);
        const float each = 0.75f;
        float p = v.Endless ? t : Loop(t, each * show + 1.3f);
        int used = v.Endless ? 0 : Math.Min((int)(p / each + 0.6f), show);
        for (int i = 0; i < show; i++) s.Disc((i - (show - 1) / 2f) * 0.22f, 0.26f, 0.08f, i < show - used ? Gold : Mix(Gray, Night, 0.5f));
        bool empty = !v.Endless && p >= each * show;
        if (!empty) Burst(s, 0f, -0.16f, Ease(Loop(p + each * 0.6f, each), 0f, 0.6f), v.Color);
        s.Crew(0f, -0.16f, empty ? Gray : v.Color, 0.38f);
        if (empty) s.Cross(0.45f, -0.14f, 0.1f);
        s.Text(v.Endless ? "∞" : (n - (used >= show ? n : used)).ToString(), -0.8f, -0.14f, 2.6f, White);
    }

    private static void Revenge(DemoStage s, DemoValue v, float t)
    {
        float p = Loop(t, 3f);
        if (p < 0.6f) s.Crew(-0.5f, Y, v.Color); else s.Dead(-0.5f, Y, v.Color);
        if (v.On && p is > 0.8f and < 1.3f) s.Disc(Mix(-0.4f, 0.5f, Ease(p, 0.8f, 1.3f)), 0f, 0.05f, v.Color);
        if (v.On && p > 1.3f) s.Dead(0.55f, Y, Cyan); else s.Crew(0.55f, Y, Cyan, left: true);
    }

    private static void Guess(DemoStage s, DemoValue v, float t)
    {
        float p = Loop(t, 3f);
        s.Crew(-0.65f, Y, v.Color);
        if (p is > 0.3f and < 1.2f) s.Text("?", -0.3f, 0.26f, 3.4f, Gold);
        if (v.On && p > 1.3f) s.Dead(0.55f, Y, Cyan); else s.Crew(0.55f, Y, Cyan, left: true);
        if (!v.On && p > 1.2f) s.Cross(-0.3f, 0.24f, 0.11f);
        else if (p is > 1.2f and < 1.4f) s.Rect(0f, Y + 0.05f, 0.9f, 0.03f, Red);
    }

    private static void Kill(DemoStage s, DemoValue v, float t)
    {
        float p = Loop(t, 2.8f), go = p < 0.9f ? Ease(p, 0.6f, 0.9f) : 1f - Ease(p, 1.4f, 2f);
        Button(s, KillIcon, -1.0f, 0.12f, v.On ? 0f : 1f, "");
        s.Crew(Mix(-0.4f, 0.35f, go), Y, v.Color, left: p > 1.4f);
        if (v.On && p > 0.9f) s.Dead(0.7f, Y, Cyan); else s.Crew(0.7f, Y, Cyan, left: true);
        if (!v.On && p is > 0.9f and < 2.2f) s.Cross(0.7f, 0.25f, 0.12f);
    }

    private static void See(DemoStage s, DemoValue v, float t)
    {
        s.Crew(-0.65f, Y, v.Color);
        s.Crew(0.6f, Y, v.On ? Red : Gray, left: true);
        float k = Loop(t, 1.4f) / 1.4f;
        for (int i = 0; i < 3; i++) s.Disc(-0.35f + i * 0.22f, 0.02f, 0.03f, Fade(White, v.On && k > i * 0.25f ? 0.9f : 0.15f));
        if (v.On) s.Icon(VanillaArt.Get(VanillaArt.Star), 0.6f, 0.28f + MathF.Sin(t * 4f) * 0.015f, 0.22f, Gold);
        else s.Text("?", 0.6f, 0.28f, 3.2f, White);
    }

    private static void Arrow(DemoStage s, DemoValue v, float t)
    {
        float a = t * 0.7f, x = MathF.Cos(a) * 1.05f, y = MathF.Sin(a) * 0.3f;
        s.Crew(x, y, Red, 0.26f);
        s.Crew(0f, -0.02f, v.Color, 0.38f);
        if (!v.On) return;
        float at = MathF.Atan2(y, x);
        s.Text("▲", MathF.Cos(at) * 0.38f, -0.02f + MathF.Sin(at) * 0.33f, 2f, Gold, at * 57.29578f - 90f);
    }

    private static void Flash(DemoStage s, DemoValue v, float t)
    {
        float p = Loop(t, 2.6f);
        s.Crew(-0.75f, Y, v.Color);
        s.Rect(0f, 0f, 0.05f, SettingDemo.StageH, Night);
        if (p < 0.8f) s.Crew(0.85f, Y, Cyan, left: true); else s.Dead(0.85f, Y, Cyan);
        s.Crew(Mix(0.3f, 0.6f, Ease(p, 0.6f, 0.8f)), Y, Red);
        if (v.On && p > 0.8f) s.Rect(-0.66f, 0f, 1.28f, SettingDemo.StageH, Fade(Red, 0.65f * (1f - Ease(p, 0.9f, 1.6f))));
    }

    private static readonly Vector2[] Spots = { new(-1.05f, 0.24f), new(1.02f, 0.25f), new(-0.5f, -0.22f), new(0.55f, 0.02f), new(1.0f, -0.25f), new(-0.05f, 0.25f) };

    private static void Spawn(DemoStage s, DemoValue v, float t)
    {
        Color[] who = { Red, Cyan, Lime, Gold, v.Color, White };
        int round = (int)(t / 2f);
        float pop = Ease(Loop(t, 2f), 0f, 0.25f);
        if (!v.On) s.Disc(0f, -0.05f, 0.3f, Gray, 0.5f);
        for (int i = 0; i < 6; i++)
        {
            float a = i * 1.0472f;
            var at = v.On ? Spots[(i + round) % 6] : new Vector2(MathF.Cos(a) * 0.52f, -0.03f + MathF.Sin(a) * 0.24f);
            s.Crew(at.x, at.y, who[i], 0.3f * pop + 0.001f, at.x > 0f);
        }
    }

    private static void Teleport(DemoStage s, DemoValue v, float t)
    {
        float p = Loop(t, 2.8f);
        if (p > 0.7f) s.Dead(0.75f, Y, Cyan); else s.Crew(0.75f, Y, Cyan, left: true);
        bool jumped = v.On && p > 0.8f;
        float from = Mix(-0.2f, 0.5f, Ease(p, 0.4f, 0.7f));
        if (jumped) { Burst(s, from, Y, Ease(p, 0.8f, 1.4f), v.Color); s.Crew(-1f, Y, v.Color); }
        else s.Crew(from, Y, v.Color);
    }

    private static void Morph(DemoStage s, DemoValue v, float t)
    {
        float p = Loop(t, 3f);
        bool turned = v.On && p is > 1f and < 2.4f;
        if (v.On) Burst(s, -0.45f, Y, Ease(p, 1f, 1.5f), White);
        s.Crew(-0.45f, Y, turned ? Cyan : v.Color, 0.46f);
        s.Crew(0.6f, Y, Cyan, 0.46f, true);
        if (!v.On && p > 1f) s.Cross(-0.45f, 0.26f, 0.12f);
    }

    private static void Comms(DemoStage s, DemoValue v, float t)
    {
        for (int i = 0; i < 26; i++)
        {
            float n = Loop(MathF.Sin(i * 12.9f + MathF.Floor(t * 12f) * 7.3f) * 43.7f, 1f);
            s.Rect(-1.2f + i * 0.096f, 0.38f, 0.07f, 0.02f + 0.13f * n, Fade(Gray, 0.9f));
        }
        if (v.On) Burst(s, 0f, Y, Loop(t, 1.2f) / 1.2f, v.Color);
        s.Crew(0f, Y, v.On ? v.Color : Gray);
        if (!v.On) s.Cross(0.42f, -0.02f, 0.12f);
    }

    private static void Give(DemoStage s, bool badge, DemoValue v, float t)
    {
        float p = Loop(t, 2.6f), k = Ease(p, 0.2f, 0.9f);
        s.Crew(0f, Y - 0.04f, badge || !v.On || k < 1f ? badge ? v.Color : Gray : v.Color, 0.46f);
        if (!v.On) { s.Cross(0f, 0.28f, 0.1f); return; }
        if (k >= 1f) Burst(s, 0f, Y, Ease(p, 0.9f, 1.5f), Gold);
        s.Icon(VanillaArt.Get(VanillaArt.Star), Mix(-1f, badge ? 0.26f : 0f, k), Mix(0.3f, badge ? 0.14f : 0.28f, k), 0.24f, Gold);
    }

    private static void Awake(DemoStage s, DemoValue v, float t)
    {
        float p = Loop(t, 3.4f), k = v.On ? Ease(p, 0.2f, 1.8f) : 1f;
        bool woke = k >= 1f;
        if (v.On && woke) Burst(s, 0f, Y, Ease(p, 1.8f, 2.5f), v.Color);
        s.Crew(0f, Y, woke ? v.Color : Gray, 0.46f);
        if (woke) s.Icon(VanillaArt.Get(VanillaArt.Star), 0f, 0.29f, 0.2f, Gold); else s.Text("?", 0f, 0.29f, 3f, White);
        if (v.On) s.Bar(0f, -0.41f, 2.3f, k, Lime);
    }

    private static void Win(DemoStage s, DemoValue v, float t)
    {
        float up = MathF.Abs(MathF.Sin(t * 5f)) * 0.07f;
        s.Crew(-0.42f, Y + up, Cyan, 0.46f);
        s.Crew(0.42f, v.On ? Y + MathF.Abs(MathF.Sin(t * 5f + 1f)) * 0.07f : Y, v.On ? v.Color : Gray, 0.46f, true);
        s.Text("WIN", -0.42f, 0.33f, 2.2f, Gold);
        if (v.On) s.Text("WIN", 0.42f, 0.33f, 2.2f, Gold); else s.Cross(0.42f, 0.31f, 0.09f);
    }

    private static void Confirm(DemoStage s, DemoValue v, float t)
    {
        float p = Loop(t, 3.4f);
        s.Rect(0f, 0f, SettingDemo.StageW, SettingDemo.StageH, Night);
        for (int i = 0; i < 9; i++) s.Disc(-1.2f + i * 0.3f, MathF.Sin(i * 2.4f) * 0.38f, 0.012f, White);
        s.Crew(Mix(-1.1f, 1.1f, p / 3.4f), 0.12f, Red, 0.36f, turn: -p * 90f);
        if (p > 1.2f) s.Text(v.On ? "Impostor!" : "...", 0f, -0.28f, 2.2f, v.On ? Red : White);
    }

    private static void Anon(DemoStage s, DemoValue v, float t)
    {
        Color[] who = { Red, Lime, Gold };
        float p = Loop(t, 3f);
        s.Crew(-0.8f, Y, Cyan, 0.46f);
        for (int i = 0; i < 3; i++)
            if (p > 0.3f + i * 0.35f) s.Crew(-0.25f + i * 0.4f, Y, v.On ? Gray : who[i], 0.32f);
    }

    private static void Visual(DemoStage s, DemoValue v, float t)
    {
        s.Disc(0f, -0.3f, 0.36f, Night, 0.35f);
        s.Crew(0f, Y, Cyan);
        if (v.On) s.Ring(0f, Y + MathF.Sin(t * 4f) * 0.2f, 0.3f, Lime, 0.35f);
    }
}
