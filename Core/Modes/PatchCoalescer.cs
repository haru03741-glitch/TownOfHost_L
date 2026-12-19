using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using HarmonyLib.Public.Patching;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 同じ本編の関数に当てるパッチを、まとめて 1 回で当てる。
/// </summary>
/// <remarks>
/// HarmonyX はパッチのクラス 1 つを当てるたびに、当て先の関数の差し替え (PatchFunctions.UpdateWrapper) を最初から作り直す。
/// il2cpp の関数では作り直しのたびに、元の関数の写しの組み立て・中継の組み立て・ネイティブのフックの付け直しまで走る。
/// TOHL は 1 つの関数に十数個のパッチを当てる所があり (HudManager.Update など)、起動時の作り直しの半分近くが途中の分だった。
/// <see cref="Begin"/> から <see cref="End"/> の間は作り直しを保留し、終わりに当て先ごとに 1 回だけ、全部のパッチを入れて作る。
/// パッチの並び (優先度・当てた順) は HarmonyX の PatchInfo にそのまま積まれるので、まとめても変わらない。
/// 外す (Unpatch) の時は保留しない。
/// </remarks>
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
            // 置き換えの引数の型は版で違う (MethodInfo / MethodBase) ので、名前だけで引く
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

    /// <summary>ここから <see cref="End"/> までの当て先の作り直しを保留する (入れ子にしてよい)</summary>
    public static void Begin()
    {
        if (installed) depth++;
    }

    /// <summary>保留した当て先を、全部のパッチを入れて 1 回ずつ作る</summary>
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
                // 保留していないので、本来の作り直しが走る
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

    // 引数名は HarmonyX の UpdateWrapper と一致させること
    static bool Prefix(MethodBase original, ref MethodInfo __result)
    {
        if (depth == 0) return true;
        if (pending.Add(original)) order.Add(original);
        else Saved++;
        // 差し替えは終わりに作る。それまでの戻り値は使われない (HarmonyX は null を記録しない)
        __result = null;
        return false;
    }
}
