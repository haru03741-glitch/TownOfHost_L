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

    private static bool ending;

    public static bool CanEnd
    {
        get
        {
            var client = AmongUsClient.Instance;
            return client && client.AmHost && client.IsGameStarted && ShipStatus.Instance && (GameManager.Instance || VanillaHnsMeeting.Active) && !ending;
        }
    }

    public static void Abort()
    {
        if (!CanEnd) return;
        Aborted = true;
        End(GameOverReason.ImpostorDisconnect);
    }

    public static void End(GameOverReason reason)
    {
        if (!CanEnd) return;
        if (VanillaHnsMeeting.Active)
        {
            VanillaHnsMeeting.EndLater(reason);
            return;
        }
        ending = true;
        Logger.Info($"ホストの操作で試合を終える: {reason}", "VanillaHnsGameEnd");
        GameManager.Instance.RpcEndGame(reason, false);
    }

    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void Reset() => Aborted = ending = false;
}
