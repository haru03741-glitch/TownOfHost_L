using System;
using System.Collections.Generic;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

internal static class HoldPress
{
    private const float Delay = 0.35f, FastSeconds = 2.2f;

    private static readonly List<Action> Waiting = new();
    private static float _downAt = -10f;
    private static int _downFrame = -1;
    private static bool _fired;

    internal static bool? Fake;

    public static bool Down => Fake ?? Input.GetMouseButton(0);
    public static bool Repeating => _fired && Down;
    public static bool Fast => Repeating && Time.realtimeSinceStartup - _downAt > FastSeconds;

    internal static void Begin()
    {
        _downFrame = Time.frameCount;
        _downAt = Time.realtimeSinceStartup;
        _fired = false;
    }

    private static void Note()
    {
        if (Input.GetMouseButtonDown(0) && _downFrame != Time.frameCount) Begin();
    }

    public static bool Take()
    {
        Note();
        if (!Down)
        {
            bool held = _fired;
            _fired = false;
            return !held;
        }
        if (Time.realtimeSinceStartup - _downAt < Delay) return false;
        _fired = true;
        return true;
    }

    public static void Later(Action act)
    {
        if (!Down) act();
        else if (!Waiting.Contains(act)) Waiting.Add(act);
    }

    public static void Tick()
    {
        Note();
        if (Waiting.Count == 0 || Down || Input.GetMouseButtonUp(0)) return;
        var acts = Waiting.ToArray();
        Waiting.Clear();
        foreach (var act in acts) act();
    }

    public static void Clear() => Waiting.Clear();
}
