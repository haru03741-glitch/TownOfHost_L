using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace TownOfHostL.Core.Modes;

/// TOHL のパッチの束。モードは <see cref="GameMode.LiveBundles"/> で、どの束を当てておくかを宣言する。
/// パッチのクラスは必ず <see cref="PatchBundleAttribute"/> でどれか 1 つの束を名乗る (既定の束は無い)。
/// 名乗っていないクラスは起動時にエラーを出し、tools/check-patch-bundles.ps1 でも止める。
[Flags]
public enum PatchBundles
{
    None = 0,
    /// <summary>通常モードの役職と試合の仕組み (割り当て・キル・会議・勝敗・名前の通知・サボタージュなど)。本編のかくれんぼと客の間は外す。</summary>
    Standard = 1 << 0,
    /// <summary>
    /// いつも当てる物。客の間も当たる。自分の画面だけの物・状態の見張り (試合中/会議中の印・一覧)・中でホストかを確かめてから送る物。
    /// ホストでない時に送る物と、通常モードの役職の状態に頼る物は入れない。
    /// </summary>
    Core = 1 << 1,
    /// <summary>本編のかくれんぼで TOHL が休んでいる間だけ当てる物 (かくれんぼ用の役職と決まり)。</summary>
    VanillaHideAndSeek = 1 << 2,
    /// <summary>ロビーの設定の画面 (TOHL のタブ)。どの設定を出すかはモードの <see cref="GameMode.ShowsOption"/> で決まる。</summary>
    Settings = 1 << 3,
    /// <summary>
    /// モードに関係ない、自分が部屋のホストの間の運営 (入退室の検査・BAN・チャットのコマンドと送信待ち・ロビーの自動化・名前の整え)。
    /// 通常モードでも本編のかくれんぼでも当て、客の間は外す。
    /// </summary>
    Host = 1 << 4,

    All = Standard | Core | VanillaHideAndSeek | Settings | Host,
}

/// <summary>パッチのクラス (入れ子なら外側のどれか) に付けて、束を決める。</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class PatchBundleAttribute(PatchBundles bundle) : Attribute
{
    public PatchBundles Bundle { get; } = bundle;
}

/// <summary>束ごとに Harmony を分けて、当てる・外すを束の単位で行う。</summary>
public static class PatchBundleSet
{
    // 当てる順。同じメソッドに当てる束どうしの順番がいつも同じになるよう、足す時もこの順で全部を当て直す
    private static readonly PatchBundles[] Order = [PatchBundles.Core, PatchBundles.Settings, PatchBundles.Host, PatchBundles.VanillaHideAndSeek, PatchBundles.Standard];

    private static readonly Dictionary<PatchBundles, Harmony> harmonies = new();
    private static readonly Dictionary<PatchBundles, List<Type>> types = new();

    public static PatchBundles Live { get; private set; }

    /// <summary>
    /// 通常モードの役職と試合の仕組み (<see cref="PatchBundles.Standard"/>) が動いているか。
    /// どのモードでも当たるパッチ (Core・Host) の中で、役職の状態に触る所はこれで分ける。
    /// </summary>
    public static bool StandardLive => (Live & PatchBundles.Standard) != 0;

    /// <summary>束の分け方を読む。<see cref="Standard"/> は TOHL の元の Harmony (ID を変えない) を使う。</summary>
    public static void Init(Harmony standard)
    {
        foreach (var bundle in Order)
        {
            harmonies[bundle] = bundle == PatchBundles.Standard ? standard : new Harmony($"{Main.PluginGuid}.{bundle}");
            types[bundle] = new();
        }
        Sort(TownOfHostL.Modules.Packs.AllTypes);
    }

    // パッチのクラスを束ごとに分けて覚え、分けた物を返す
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
                // 束を名乗っていない物は、モードの切り替えで黙って外れないよう気づけるようにする。動きは通常モードの束に入れて今までと揃える
                undeclared.Add(type.FullName);
                bundle = PatchBundles.Standard;
            }
            if (!types.TryGetValue(bundle.Value, out var list))
                throw new InvalidOperationException($"{type.FullName} の束 {bundle} は 1 つの束ではありません");
            list.Add(type);
            sorted.Add((bundle.Value, type));
        }
        if (undeclared.Count > 0)
            Logger.Error($"束を名乗っていないパッチが {undeclared.Count} 個あります ([PatchBundle] を付ける): {string.Join(", ", undeclared)}", "PatchBundles");
        return sorted;
    }

    /// <summary>後から読んだ役職パックのパッチを足す。今当てている束の分は、その場で当てる</summary>
    public static void Add(IEnumerable<Type> from)
    {
        foreach (var (bundle, type) in Sort(from))
            if (Live.HasFlag(bundle)) harmonies[bundle].CreateClassProcessor(type).Patch();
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

    /// <summary>当てる束を <paramref name="target"/> に合わせる。</summary>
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
            // 同じ当て先への当て直しは終わりに 1 回だけ作る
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
                        harmony.CreateClassProcessor(type).Patch();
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

    // 当て先の型ごとにまとめて並べ、1 回の Tick で同じ当て先のパッチをまとめて当てる (作り直しを 1 回にする)
    static readonly List<(Harmony harmony, Type type, string key)> pending = new();
    static int next;
    static bool begun;
    static int total;
    static readonly Stopwatch totalWatch = new();

    public static int PendingCount => pending.Count - next;

    public static bool TryDefer(Harmony harmony, Type type)
    {
        if (!Enabled || !IsDeferred(type, out var key)) return false;
        // 同じ当て先の物を隣に置く (同じ当て先どうしの順は当てた順のまま)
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

    // 同じ当て先の続きを全部当ててから、当て先を 1 回だけ作る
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
        catch (Exception e) { Logger.Error($"後回しのパッチを当てられませんでした: {item.type.FullName}\n{e}", "DeferredPatches"); }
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
