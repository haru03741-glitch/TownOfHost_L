//参考：TOH-K
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;

namespace TownOfHostL;



[HarmonyPatch(typeof(NetworkedPlayerInfo), nameof(NetworkedPlayerInfo.Serialize))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
class GameDataSerializePatch
{
   
    public static int SerializeMessageCount;
    
    public static bool DontTouch
    {
        get => held || Modules.Net.StartWindow.Holding;
        set => held = value;
    }
    private static bool held;

    public static bool Prefix(NetworkedPlayerInfo __instance, ref bool __result, [HarmonyArgument(1)] bool initialState)
    {
        if (SerializeMessageCount > 0 && !initialState) Modules.Net.ChatShield.NoteRealDataSent(__instance);
        if (Modules.Net.StartWindow.Holding && !initialState && SerializeMessageCount == 0)
        {
            if (!__instance.Disconnected)
                Logger.Info($"試合の開始の待ちの間の PlayerInfo の配りを止めた: id={__instance.PlayerId} dirty={__instance.DirtyBits}", "GameDataSerialize");
            __instance.ClearDirtyBits();
            __result = false;
            return false;
        }
        if (AmongUsClient.Instance == null
            || (!GameStates.IsInGame && AmongUsClient.Instance.GameState is not (InnerNet.InnerNetClient.GameStates.Started or InnerNet.InnerNetClient.GameStates.Ended)))
        {
            __result = true;
            return true;
        }
        if (Core.CustomNetObject.SerializingSprite) return true;
        if (DontTouch)
        {
            __instance.ClearDirtyBits();
            __result = false;
            return false;
        }
        if (SerializeMessageCount == 0 && Modules.Net.VitalsMask.TrySplitBroadcast(__instance))
        {
            __instance.ClearDirtyBits();
            __result = false;
            return false;
        }
        if (SerializeMessageCount > 0)
        {
            SendRealName(__instance);
            __result = true;
            return true;
        }

        if (!Core.Modes.ModeCatalog.Current.UsesStandardRoles
            || !GameStates.IsMeeting
            || ExileController.Instance != null
            || AntiBlackout.IsCached)
        {
            SendRealName(__instance);
            return true;
        }
        __instance.ClearDirtyBits();
        __result = false;
        return false;
    }
    public static void Postfix(NetworkedPlayerInfo __instance)
    {
        if (swappedInfo != null)
        {
            if (swappedInfo == __instance) __instance.DefaultOutfit.PlayerName = swappedName;
            swappedInfo = null;
            swappedName = null;
        }
        Modules.Net.SoloExile.OnSerialized(__instance);
    }

    private static NetworkedPlayerInfo swappedInfo;
    private static string swappedName;

    public static readonly Dictionary<byte, string> SharedNameOverride = new();
    [Attributes.GameModuleInitializer]
    public static void Init() => SharedNameOverride.Clear();

    private static void SendRealName(NetworkedPlayerInfo info)
    {
        var outfit = info.DefaultOutfit;
        if (outfit == null || !Main.AllPlayerNames.TryGetValue(info.PlayerId, out var realName)) return;
        if (SharedNameOverride.TryGetValue(info.PlayerId, out var sharedName)) realName = sharedName;
        if (outfit.PlayerName == realName) return;
        swappedInfo = info;
        swappedName = outfit.PlayerName;
        outfit.PlayerName = realName;
    }
}

[HarmonyPatch(typeof(NetworkedPlayerInfo), nameof(NetworkedPlayerInfo.MarkDirty))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
class NetworkedPlayerInfoMarkDirtyPatch
{
    public static bool Prefix() => GameDataSerializePatch.DontTouch is false;
}
