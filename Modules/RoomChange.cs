using HarmonyLib;
using InnerNet;

namespace TownOfHostL.Modules;

/// <summary>
/// 今の OnGameJoined が別の部屋へ入った物か。試合の後にロビーへ戻る時も同じ部屋のまま OnGameJoined が来るので、
/// 「部屋に入り直すまで覚える」物 (注意の回数・ミュート・同意・変えた名前など) は <see cref="IsNew"/> の時だけ消す。
/// 部屋を出たら忘れる (LAN の部屋は番号が同じことがある)
/// </summary>
public static class RoomChange
{
    private static int last;

    /// <summary>直前の OnGameJoined が、前と違う部屋だったか (ほかの OnGameJoined の後置より先に決まる)</summary>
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
