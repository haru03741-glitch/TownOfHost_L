using HarmonyLib;
using Hazel;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Patches.ISystemType;

[HarmonyPatch(typeof(HeliSabotageSystem), nameof(HeliSabotageSystem.UpdateSystem))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
public static class HeliSabotageSystemUpdateSystemPatch
{
    public static bool Prefix(HeliSabotageSystem __instance, [HarmonyArgument(0)] PlayerControl player, [HarmonyArgument(1)] MessageReader msgReader)
    {
        byte amount;
        {
            var newReader = MessageReader.Get(msgReader);
            amount = newReader.ReadByte();
            newReader.Recycle();
        }

        if ((HeliSabotageSystem.Tags)(amount & HeliSabotageSystem.TagMask) != HeliSabotageSystem.Tags.DamageBit && !TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.CanFix(player, SystemTypes.HeliSabotage)) return false;
        if (player.GetRoleClass() is ISystemTypeUpdateHook systemTypeUpdateHook && !systemTypeUpdateHook.UpdateHeliSabotageSystem(__instance, amount))
        {
            return false;
        }
        return true;
    }
}

// 墜落サボタージュの残り時間を、設定した制限時間より長くしない。
// HeliSabotageSystem はエアシップにしか無いので、マップは確かめない。
[HarmonyPatch(typeof(HeliSabotageSystem), nameof(HeliSabotageSystem.Deteriorate))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
public static class HeliSabotageSystemPatch
{
    public static void Prefix(HeliSabotageSystem __instance)
    {
        if (!__instance.IsActive || !Options.SabotageTimeControl_Airship.GetBool()) return;

        float limit = Options.AirshipReactorTimeLimit.GetFloat();
        if (__instance.Countdown > limit) __instance.Countdown = limit;
    }
}
