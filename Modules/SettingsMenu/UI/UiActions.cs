// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/UI/UiActions.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace TownOfHostL.SettingsUI;

internal static class UiActions
{
    private static readonly List<Action> Handlers = new();
    private static readonly List<UnityAction> Actions = new();
    private static readonly Stack<int> Free = new();
    private static readonly List<int> Returned = new();
    private static int _returnedFrame = -1;

    public static UnityAction Take(Action handler, List<int> owner)
    {
        int i;
        if (Returned.Count > 0 && Time.frameCount > _returnedFrame)
        {
            foreach (int r in Returned) Free.Push(r);
            Returned.Clear();
        }
        if (Free.Count > 0) i = Free.Pop();
        else
        {
            i = Handlers.Count;
            Handlers.Add(null);
            int k = i;
            Actions.Add((UnityAction)(() => Run(k)));
        }
        Handlers[i] = handler;
        owner.Add(i);
        return Actions[i];
    }

    public static void Release(List<int> owner)
    {
        foreach (int i in owner)
        {
            if (Handlers[i] == null)
            {
                Logger.Warn($"ui action: slot {i} released twice", "UiActions");
                continue;
            }
            Handlers[i] = null;
            Returned.Add(i);
        }
        owner.Clear();
        _returnedFrame = Time.frameCount;
    }

    private static void Run(int i)
    {
        var h = i < Handlers.Count ? Handlers[i] : null;
        if (h == null) return;
        try { h(); }
        catch (Exception e) { Logger.Error($"ui action: {e}", "UiActions"); }
    }
}
