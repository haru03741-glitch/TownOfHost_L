using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace TownOfHostL.Core.Modes;

[Flags]
public enum PatchBundles
{
    None = 0,
    Standard = 1 << 0,
    Core = 1 << 1,
    VanillaHideAndSeek = 1 << 2,
    Settings = 1 << 3,
    Host = 1 << 4,

    /// 通常モードの束とかくれんぼの束の両方 (同時には当たらない)。役職に関係ない試合中の機能はこれを名乗り、モードで分けない。
    EveryMode = Standard | VanillaHideAndSeek,

    All = Standard | Core | VanillaHideAndSeek | Settings | Host,
}

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class PatchBundleAttribute(PatchBundles bundle) : Attribute
{
    public PatchBundles Bundle { get; } = bundle;
}

public static class PatchBundleSet
{
    private static readonly PatchBundles[] Order = [PatchBundles.Core, PatchBundles.Settings, PatchBundles.Host, PatchBundles.VanillaHideAndSeek, PatchBundles.Standard];

    private static readonly Dictionary<PatchBundles, Harmony> harmonies = new();
    private static readonly Dictionary<PatchBundles, List<Type>> types = new();

    public static PatchBundles Live { get; private set; }

    public static bool StandardLive => (Live & PatchBundles.Standard) != 0;

    public static void Init(Harmony standard)
    {
        foreach (var bundle in Order)
        {
            harmonies[bundle] = bundle == PatchBundles.Standard ? standard : new Harmony($"{Main.PluginGuid}.{bundle}");
            types[bundle] = new();
        }
        Sort(TownOfHostL.Modules.Packs.AllTypes);
    }

    private static List<(PatchBundles bundle, Type type)> Sort(IEnumerable<Type> from)
    {
        var sorted = new List<(PatchBundles, Type)>();
        var undeclared = new List<string>();
        foreach (var type in from)
        {
            // パッチではないクラス (数千個) は Harmony に渡さない。渡すだけで起動が遅くなる (TownOfHost-hamo の DeferredPatcher を元にした)。
            if (!IsPatchClass(type)) continue;
            var bundle = BundleOf(type);
            if (bundle == null)
            {
                undeclared.Add(type.FullName);
                bundle = PatchBundles.Standard;
            }
            if (bundle == PatchBundles.EveryMode)
            {
                types[PatchBundles.Standard].Add(type);
                types[PatchBundles.VanillaHideAndSeek].Add(type);
                sorted.Add((PatchBundles.Standard, type));
                sorted.Add((PatchBundles.VanillaHideAndSeek, type));
                continue;
            }
            if (!types.TryGetValue(bundle.Value, out var list) && TownOfHostL.Modules.Packs.ExtraOf(type) is { } pack)
            {
                TownOfHostL.Modules.Packs.MarkBroken(pack, $"{type.FullName} の束 {bundle} は 1 つの束ではありません");
                continue;
            }
            if (list == null)
                throw new InvalidOperationException($"{type.FullName} の束 {bundle} は 1 つの束ではありません");
            list.Add(type);
            sorted.Add((bundle.Value, type));
        }
        if (undeclared.Count > 0)
            Logger.Error($"束を名乗っていないパッチが {undeclared.Count} 個あります ([PatchBundle] を付ける): {string.Join(", ", undeclared)}", "PatchBundles");
        return sorted;
    }

    public static void Add(IEnumerable<Type> from)
    {
        foreach (var (bundle, type) in Sort(from))
            if (Live.HasFlag(bundle)) PatchType(harmonies[bundle], type);
    }

    // 別作者のパックのパッチが当たらない時は、本体の起動を止めずにそのパックだけ使わない
    private static void PatchType(Harmony harmony, Type type)
    {
        try { harmony.CreateClassProcessor(type).Patch(); }
        catch (Exception e) when (TownOfHostL.Modules.Packs.ExtraOf(type) is { } pack)
        {
            Logger.Exception(e, "PatchBundles");
            TownOfHostL.Modules.Packs.MarkBroken(pack, $"{type.FullName}: {(e.InnerException ?? e).Message}");
        }
    }

    private static bool IsPatchClass(Type type)
    {
        if (type.IsDefined(typeof(HarmonyAttribute), false)) return true;
        try
        {
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                if (m.IsDefined(typeof(HarmonyAttribute), false)) return true;
        }
        catch { return true; }
        return false;
    }

    private static PatchBundles? BundleOf(Type type)
    {
        for (var t = type; t != null; t = t.DeclaringType)
            if (t.GetCustomAttribute<PatchBundleAttribute>(false) is { } attr) return attr.Bundle;
        return null;
    }

    public static void Apply(PatchBundles target)
    {
        target &= PatchBundles.All;
        if (target == Live) return;
        DeferredPatches.FinishNow();
        var sw = Stopwatch.StartNew();
        if ((target & ~Live) != 0)
        {
            foreach (var bundle in Order) if (Live.HasFlag(bundle)) harmonies[bundle].UnpatchSelf();
            Live = PatchBundles.None;
            PatchCoalescer.Begin();
            try
            {
                foreach (var bundle in Order)
                {
                    if (!target.HasFlag(bundle)) continue;
                    var harmony = harmonies[bundle];
                    foreach (var type in types[bundle])
                    {
                        if (DeferredPatches.TryDefer(harmony, type)) continue;
                        PatchType(harmony, type);
                    }
                }
            }
            finally { PatchCoalescer.End(); }
        }
        else
        {
            foreach (var bundle in Order) if (Live.HasFlag(bundle) && !target.HasFlag(bundle)) harmonies[bundle].UnpatchSelf();
        }
        Live = target;
        int methods = harmonies.Values.Sum(h => h.GetPatchedMethods().Count());
        Logger.Info($"パッチの束を {target} にしました ({methods} メソッド・{sw.ElapsedMilliseconds}ms)", "PatchBundles");
    }
}

/// <remarks>TownOfHost-hamo (rar006/TownOfHost-hamo@f7b00a9e Modules/DeferredPatcher.cs) を元に、L の束 (<see cref="PatchBundleSet"/>) に合わせた。</remarks>
public static class DeferredPatches
{
    public static bool Enabled;

    static readonly HashSet<string> DeferredTargets = new()
    {
        "PlayerControl", "MeetingHud", "LobbyBehaviour", "HudManager", "ChatController", "ShipStatus",
        "PlayerPhysics", "IntroCutscene", "EndGameManager", "ExileController", "Vent", "NetworkedPlayerInfo",
        "SpawnInMinigame", "SabotageButton", "MovingPlatformBehaviour", "LogicGameFlowNormal", "ElectricTask",
        "GameManager", "TaskAddButton",
        "GameStartManager", "GameSettingMenu", "GameOptionsMenu", "StringOption", "NumberOption", "ToggleOption",
        "MapBehaviour", "VentilationSystem", "HeliSabotageSystem", "MushroomMixupSabotageSystem",
        "SwitchSystem", "SecurityCameraSystemType", "VitalsMinigame", "SurveillanceMinigame", "SecurityLogGame",
        "ShapeshifterMinigame", "ShapeshifterPanel", "TaskAdderGame", "TaskPanelBehaviour", "ViewSettingsInfoPanel",
        "BanMenu", "DetectiveRole",
        "RoleManager", "SabotageSystemType", "RolesSettingsMenu", "TutorialManager",
    };

    static readonly HashSet<string> RoomOnlyClientMethods = new()
    {
        "OnGameEnd", "OnPlayerJoined", "OnPlayerLeft", "StartGame", "CoStartGame", "KickPlayer", "CreatePlayer",
        "CanBan", "StartRpcImmediately", "FinishRpcImmediately", "SendAllStreamedObjects",
    };

    static readonly List<(Harmony harmony, Type type, string key)> pending = new();
    static int next;
    static bool begun;
    static int total;
    static readonly Stopwatch totalWatch = new();

    public static int PendingCount => pending.Count - next;

    public static bool TryDefer(Harmony harmony, Type type)
    {
        if (!Enabled || !IsDeferred(type, out var key)) return false;
        int at = pending.Count;
        for (int i = pending.Count - 1; i >= next; i--)
            if (pending[i].key == key) { at = i + 1; break; }
        pending.Insert(at, (harmony, type, key));
        total++;
        return true;
    }

    static bool IsDeferred(Type type, out string key)
    {
        key = null;
        try
        {
            var attrs = HarmonyMethodExtensions.GetFromType(type);
            if (attrs == null || attrs.Count == 0) return false;
            var merged = HarmonyMethod.Merge(attrs);
            var target = merged?.declaringType;
            if (target == null) return false;
            key = target.FullName + "." + merged.methodName;
            if (DeferredTargets.Contains(target.Name)) return true;
            return target.Name is "AmongUsClient" or "InnerNetClient" && merged.methodName != null && RoomOnlyClientMethods.Contains(merged.methodName);
        }
        catch { return false; }
    }

    public static void Tick()
    {
        if (PendingCount == 0) return;
        if (!begun) { begun = true; totalWatch.Start(); }
        var frame = Stopwatch.StartNew();
        while (PendingCount > 0 && frame.ElapsedMilliseconds < 12) PatchGroup();
        if (PendingCount == 0)
        {
            pending.Clear();
            next = 0;
            Logger.Info($"後回しのパッチを当て終えました ({total} クラス・{totalWatch.ElapsedMilliseconds}ms・当て先の作り直し {PatchCoalescer.Built} 回・省いた {PatchCoalescer.Saved} 回)", "DeferredPatches");
        }
    }

    public static void FinishNow()
    {
        if (PendingCount == 0) return;
        var sw = Stopwatch.StartNew();
        var count = PendingCount;
        PatchCoalescer.Begin();
        try { while (next < pending.Count) PatchOne(pending[next++]); }
        finally { PatchCoalescer.End(); }
        pending.Clear();
        next = 0;
        Logger.Info($"後回しのパッチを今すぐ当てました ({count} クラス・{sw.ElapsedMilliseconds}ms)", "DeferredPatches");
    }

    static void PatchGroup()
    {
        var key = pending[next].key;
        PatchCoalescer.Begin();
        try { while (next < pending.Count && pending[next].key == key) PatchOne(pending[next++]); }
        finally { PatchCoalescer.End(); }
    }

    static void PatchOne((Harmony harmony, Type type, string key) item)
    {
        try { item.harmony.CreateClassProcessor(item.type).Patch(); }
        catch (Exception e)
        {
            Logger.Error($"後回しのパッチを当てられませんでした: {item.type.FullName}\n{e}", "DeferredPatches");
            if (TownOfHostL.Modules.Packs.ExtraOf(item.type) is { } pack) TownOfHostL.Modules.Packs.MarkBroken(pack, $"{item.type.FullName}: {(e.InnerException ?? e).Message}");
        }
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.LateUpdate))]
    static class MainMenuTickPatch
    {
        public static void Postfix() => Tick();
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(MainMenuManager))]
    static class MainMenuFinishPatch
    {
        [HarmonyPatch(nameof(MainMenuManager.OpenGameModeMenu)), HarmonyPatch(nameof(MainMenuManager.OpenOnlineMenu)),
         HarmonyPatch(nameof(MainMenuManager.OpenCreateGame)), HarmonyPatch(nameof(MainMenuManager.OpenEnterCodeMenu))]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        public static void Prefix() => FinishNow();
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
    static class GameJoinedPatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Prefix() => FinishNow();
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(SceneChanger), nameof(SceneChanger.ChangeScene), typeof(string))]
    static class ChangeScenePatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Prefix() => FinishNow();
    }
}
