using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using HarmonyLib.Public.Patching;

namespace TownOfHostL.Core.Modes;

public static class PatchCoalescer
{
    static bool installed;
    static int depth;
    static readonly List<MethodBase> order = new();
    static readonly HashSet<MethodBase> pending = new();
    static MethodInfo addReplacementOriginal;
    public static int Saved { get; private set; }
    public static int Built { get; private set; }

    public static void Install(Harmony harmony)
    {
        try
        {
            var target = AccessTools.Method("HarmonyLib.PatchFunctions:UpdateWrapper", new[] { typeof(MethodBase), typeof(PatchInfo) });
            addReplacementOriginal = AccessTools.Method("HarmonyLib.Public.Patching.PatchManager:AddReplacementOriginal");
            if (target == null || addReplacementOriginal == null) throw new MissingMethodException("PatchFunctions.UpdateWrapper / PatchManager.AddReplacementOriginal");
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(PatchCoalescer), nameof(Prefix)) { priority = Priority.First });
            installed = true;
        }
        catch (Exception ex)
        {
            Logger.Error($"パッチをまとめて当てる仕組みを入れられなかった (1 つずつ当てる): {ex.Message}", nameof(PatchCoalescer));
        }
    }

    public static void Begin()
    {
        if (installed) depth++;
    }

    public static void End()
    {
        if (!installed || depth == 0 || --depth > 0) return;
        if (order.Count == 0) return;
        var list = order.ToArray();
        order.Clear();
        pending.Clear();
        foreach (var original in list)
        {
            try
            {
                var info = original.GetPatchInfo();
                if (info == null) continue;
                var replacement = (MethodInfo)typeof(PatchCoalescer).GetMethod(nameof(Build), BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { original, info });
                if (replacement != null) addReplacementOriginal.Invoke(null, new object[] { original, replacement });
                Built++;
            }
            catch (Exception ex)
            {
                Logger.Error($"{original.DeclaringType?.Name}.{original.Name} にまとめて当てられなかった: {ex.InnerException?.Message ?? ex.Message}", nameof(PatchCoalescer));
            }
        }
    }

    static MethodInfo updateWrapper;
    static MethodInfo Build(MethodBase original, PatchInfo info)
    {
        updateWrapper ??= AccessTools.Method("HarmonyLib.PatchFunctions:UpdateWrapper", new[] { typeof(MethodBase), typeof(PatchInfo) });
        return (MethodInfo)updateWrapper.Invoke(null, new object[] { original, info });
    }

    static bool Prefix(MethodBase original, ref MethodInfo __result)
    {
        if (depth == 0) return true;
        if (pending.Add(original)) order.Add(original);
        else Saved++;
        __result = null;
        return false;
    }
}
