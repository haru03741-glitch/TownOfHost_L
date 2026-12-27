using HarmonyLib;
using UnityEngine;

namespace TownOfHostL.Core.Modes;

/// 終了判定の止め方は SuperNewRoles のかくれんぼの CheckEndCriteria の前置きを参考にした。
[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsGameEnd
{
    public static bool Aborted { get; private set; }

    [HarmonyPatch(typeof(LogicGameFlowHnS), nameof(LogicGameFlowHnS.CheckEndCriteria))]
    private static class CheckEndPatch
    {
        public static bool Prefix() => !(AmongUsClient.Instance.AmHost && Options.NoGameEnd.GetBool());
    }

    [HarmonyPatch(typeof(ControllerManager), nameof(ControllerManager.Update))]
    private static class AbortKeyPatch
    {
        public static void Postfix()
        {
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !AmongUsClient.Instance.IsGameStarted || !ShipStatus.Instance) return;
            if (HudManager.InstanceExists && HudManager.Instance.Chat && HudManager.Instance.Chat.IsOpenOrOpening) return;
            if (!TownOfHostL.Modules.ModHotkeys.Abandon.Down()) return;
            Abort("ホストのキー操作");
        }
    }

    public static bool Abort(string by)
    {
        var client = AmongUsClient.Instance;
        if (!client || !client.AmHost || !client.IsGameStarted || !ShipStatus.Instance || !GameManager.Instance || Aborted) return false;
        Aborted = true;
        Logger.Info($"廃村にした ({by})", "VanillaHnsGameEnd");
        GameManager.Instance.RpcEndGame(GameOverReason.ImpostorDisconnect, false);
        return true;
    }

    public static void Reset() => Aborted = false;
}
