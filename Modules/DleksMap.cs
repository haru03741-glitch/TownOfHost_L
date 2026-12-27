using System;
using AmongUs.GameOptions;
using HarmonyLib;

namespace TownOfHostL;

[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
public static class DleksMap
{
    public const byte MapId = 3;

    static readonly bool[] pending = new bool[2];
    static int ModeIndex => GameOptionsManager.Instance != null && GameOptionsManager.Instance.currentGameMode == GameModes.HideNSeek ? 1 : 0;

    public static bool Pending => pending[ModeIndex] && AmongUsClient.Instance && AmongUsClient.Instance.AmHost
        && AmongUsClient.Instance.NetworkMode != NetworkModes.FreePlay;

    public static void Select(bool on)
    {
        int i = ModeIndex;
        if (pending[i] == on) return;
        pending[i] = on;
        Logger.Info(on ? "反転スケルドを選んだ" : "反転スケルドを外した", nameof(DleksMap));
    }

    static IGameOptions Opts => GameOptionsManager.Instance?.CurrentGameOptions;

    public static void SetLobbyMap(IGameOptions o, byte id)
    {
        if (o == null) return;
        Select(id == MapId);
        o.SetByte(ByteOptionNames.MapId, id == MapId ? (byte)0 : id);
    }

    public static void NormalizeLobby()
    {
        try
        {
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
            var o = Opts;
            if (o == null || o.MapId != MapId) return;
            o.SetByte(ByteOptionNames.MapId, 0);
            pending[ModeIndex] = true;
            GameManager.Instance?.LogicOptions?.SyncOptions();
            Logger.Info("ロビーの MapId 3 を 0 と反転スケルドの印に戻した", nameof(DleksMap));
        }
        catch (Exception ex) { Logger.Warn($"ロビーの MapId の戻しに失敗: {ex.Message}", nameof(DleksMap)); }
    }

    static void NormalizeSaved()
    {
        try
        {
            var gm = GameOptionsManager.Instance;
            if (gm == null) return;
            var normal = gm.currentNormalGameOptions;
            if (normal != null && normal.MapId == MapId)
            {
                normal.MapId = 0;
                pending[0] = true;
                Logger.Info("保存された通常モードの MapId 3 を 0 と反転スケルドの印に戻した", nameof(DleksMap));
            }
            var hns = gm.currentHideNSeekGameOptions;
            if (hns != null && hns.MapId == MapId)
            {
                hns.MapId = 0;
                pending[1] = true;
                Logger.Info("保存されたかくれんぼの MapId 3 を 0 と反転スケルドの印に戻した", nameof(DleksMap));
            }
        }
        catch (Exception ex) { Logger.Warn($"保存された MapId の戻しに失敗: {ex.Message}", nameof(DleksMap)); }
    }

    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.Start))]
    static class MenuPatch
    {
        static void Postfix() => NormalizeSaved();
    }

    [HarmonyPatch(typeof(CreateGameOptions), nameof(CreateGameOptions.Start))]
    static class CreateGamePatch
    {
        [HarmonyPriority(Priority.First)]
        static void Prefix() => NormalizeSaved();
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.StartGame))]
    static class StartGamePatch
    {
        static void Prefix()
        {
            try
            {
                if (!Pending || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
                var o = Opts;
                if (o == null || o.MapId != 0) return;
                o.SetByte(ByteOptionNames.MapId, MapId);
                var logic = GameManager.Instance ? GameManager.Instance.LogicOptions : null;
                IGameOptions logicOpts = null;
                try { logicOpts = logic?.currentGameOptions; } catch { }
                bool separate = logicOpts != null && logicOpts.Pointer != o.Pointer;
                if (separate) logicOpts.SetByte(ByteOptionNames.MapId, MapId);
                logic?.SyncOptions();
                Logger.Info($"反転スケルドで始める (MapId 3 を送った・試合の設定は別の物: {separate})", nameof(DleksMap));
            }
            catch (Exception ex) { Logger.Error($"反転スケルドへの切り替えに失敗: {ex.Message}", nameof(DleksMap)); }
        }
    }

    [HarmonyPatch(typeof(AmongUsClient._CoStartGameHost_d__28), nameof(AmongUsClient._CoStartGameHost_d__28.MoveNext))]
    static class HostStartPatch
    {
        static bool swapped;

        static void Prefix(AmongUsClient._CoStartGameHost_d__28 __instance)
        {
            try
            {
                if (__instance.__1__state != 0) return;
                var o = Opts;
                if (o == null || o.MapId != MapId) return;
                swapped = Swap();
                if (swapped) Logger.Info("ホストの船に反転スケルドを読ませる", nameof(DleksMap));
            }
            catch (Exception ex) { Logger.Error($"ホストの船の差し替えに失敗: {ex.Message}", nameof(DleksMap)); }
        }

        static void Finalizer()
        {
            if (!swapped) return;
            swapped = false;
            try { Swap(); } catch (Exception ex) { Logger.Error($"ShipPrefabs の戻しに失敗: {ex.Message}", nameof(DleksMap)); }
        }

        static bool Swap()
        {
            var list = AmongUsClient.Instance ? AmongUsClient.Instance.ShipPrefabs : null;
            if (list == null || list.Count <= MapId) return false;
            var skeld = list[0];
            list[0] = list[MapId];
            list[MapId] = skeld;
            return true;
        }
    }

    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.Start))]
    static class CheckMirrorPatch
    {
        static void Postfix(ShipStatus __instance)
        {
            try
            {
                var o = Opts;
                if (__instance && o != null && o.MapId == MapId && __instance.transform.lossyScale.x > 0f)
                    Logger.Error("MapId 3 なのに船が反転していない", nameof(DleksMap));
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.Start))]
    static class StartPatch
    {
        [HarmonyPriority(Priority.First)]
        static void Prefix() => NormalizeLobby();
    }

    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.ResetStartState))]
    static class ResetPatch
    {
        static void Prefix(GameStartManager __instance, bool __runOriginal)
        {
            if (!__runOriginal) return;
            if (__instance && __instance.startState == GameStartManager.StartingStates.Starting) return;
            NormalizeLobby();
        }
    }
}
