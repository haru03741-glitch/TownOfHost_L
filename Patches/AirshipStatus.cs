using HarmonyLib;

using TownOfHostL.Roles.Core;
using TownOfHostL.Patches;

namespace TownOfHostL
{
    //参考元:https://github.com/yukieiji/ExtremeRoles/blob/master/ExtremeRoles/Patches/AirShipStatusPatch.cs
    [HarmonyPatch(typeof(AirshipStatus), nameof(AirshipStatus.PrespawnStep))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    public static class AirshipStatusPrespawnStepPatch
    {
        public static bool Prefix()
        {
            if (PlayerControl.LocalPlayer.GetCustomRole().IsSpectator() &&
                !RandomSpawn.CustomNetworkTransformPatch.FirstTP[PlayerControl.LocalPlayer.PlayerId])
                return false;

            return true;
        }
    }
}