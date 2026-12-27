using HarmonyLib;
using InnerNet;

namespace TownOfHostL.Modules;

public static class RoomChange
{
    private static int last;

    public static bool IsNew { get; private set; } = true;

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
    class JoinPatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Postfix(AmongUsClient __instance)
        {
            int id = __instance ? __instance.GameId : 0;
            IsNew = id == 0 || id != last;
            last = id;
        }
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.DisconnectInternal))]
    class LeavePatch
    {
        public static void Postfix() => last = 0;
    }
}
