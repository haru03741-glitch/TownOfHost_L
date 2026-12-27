using System;
using TMPro;
using UnityEngine;
using static TownOfHostL.Translator;
using Object = UnityEngine.Object;

namespace TownOfHostL.Modules;

internal static class NewYearCountdown
{
#if DEBUG
    internal static TimeSpan DebugShift = TimeSpan.Zero;
    static DateTime Now => DateTime.Now + DebugShift;
#else
    static DateTime Now => DateTime.Now;
#endif
    const int BigSeconds = 10;
    const float GreetSeconds = 15f;

    static DateTime NextNewYear(DateTime now) => now.Month == 1 && now.Day == 1 ? new DateTime(now.Year, 1, 1) : new DateTime(now.Year + 1, 1, 1);

    static bool InCountdown(DateTime now) => now.Month == 12 && now.Day >= 26;
    static bool OnNewYearsDay(DateTime now) => now.Month == 1 && now.Day == 1;

    public static string Line()
    {
        var now = Now;
        if (InCountdown(now))
        {
            var target = NextNewYear(now);
            var left = target - now;
            var time = $"{left.Hours:00}:{left.Minutes:00}:{left.Seconds:00}";
            var rest = left.Days > 0 ? string.Format(GetString("NewYear.DaysTime"), left.Days, time) : time;
            return $"<color=#ffd34d>{string.Format(GetString("NewYear.Countdown"), target.Year, rest)}</color>";
        }
        if (OnNewYearsDay(now)) return $"<color=#ff8a3d>{string.Format(GetString("NewYear.Greeting"), now.Year)}</color>";
        return null;
    }

    static TextMeshPro big;

    public static void Tick(PingTracker ping)
    {
        try
        {
            var now = Now;
            string text = null;
            float scale = 1f;
            if (InCountdown(now))
            {
                var left = (NextNewYear(now) - now).TotalSeconds;
                if (left <= BigSeconds && left > 0)
                {
                    int n = (int)Math.Ceiling(left);
                    float frac = (float)(n - left);
                    scale = 1.6f - 0.6f * Mathf.Clamp01(frac * 2f);
                    text = $"<color=#ffd34d>{n}</color>";
                }
            }
            else if (OnNewYearsDay(now))
            {
                var since = (float)(now - new DateTime(now.Year, 1, 1)).TotalSeconds;
                if (since < GreetSeconds)
                {
                    scale = since < 0.6f ? 0.6f + since / 0.6f * 0.5f : 1.1f + 0.05f * Mathf.Sin(since * 4f);
                    var hue = Mathf.Repeat(since * 0.08f, 1f);
                    var c = Color.HSVToRGB(Mathf.Lerp(0.0f, 0.14f, Mathf.PingPong(hue * 2f, 1f)), 0.75f, 1f);
                    text = $"<size=60%><color=#ffffff>HAPPY NEW YEAR</color></size>\n<color=#{TownOfHostL.Platform.HtmlColor.ToRgb(c)}>{now.Year}</color>\n<size=45%><color=#ffffff>{GetString("NewYear.Big")}</color></size>";
                }
            }
            if (text == null)
            {
                if (big && big.gameObject.activeSelf) big.gameObject.SetActive(false);
                return;
            }
            if (!big) big = Create(ping);
            if (!big) return;
            var cam = Camera.main;
            if (cam)
            {
                var p = cam.transform.position;
                big.transform.position = new Vector3(p.x, p.y + 0.4f, ping.transform.position.z - 1f);
            }
            big.transform.localScale = Vector3.one * scale;
            if (!big.gameObject.activeSelf) big.gameObject.SetActive(true);
            if (big.text != text) big.text = text;
        }
        catch (Exception e)
        {
            if (!warned) { warned = true; Logger.Warn($"年越しの字を出せない: {e.Message}", "NewYear"); }
        }
    }
    static bool warned;

    static TextMeshPro Create(PingTracker ping)
    {
        var src = ping.text;
        var go = new GameObject("TOHL_NewYear");
        go.layer = ping.gameObject.layer;
        go.transform.SetParent(ping.transform.parent, false);
        var t = go.AddComponent<TextMeshPro>();
        t.font = src.font;
        t.fontSharedMaterial = src.fontSharedMaterial;
        t.fontSize = 9f;
        t.alignment = TextAlignmentOptions.Center;
        t.enableWordWrapping = false;
        t.outlineWidth = 0.2f;
        t.outlineColor = new Color32(0, 0, 0, 255);
        t.rectTransform.sizeDelta = new Vector2(12f, 4f);
        var mr = go.GetComponent<MeshRenderer>();
        var srcMr = src.GetComponent<MeshRenderer>();
        if (mr && srcMr) { mr.sortingLayerID = srcMr.sortingLayerID; mr.sortingOrder = srcMr.sortingOrder + 50; }
        return t;
    }
}
