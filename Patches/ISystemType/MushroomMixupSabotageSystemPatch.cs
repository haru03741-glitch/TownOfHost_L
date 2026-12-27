using HarmonyLib;
using Hazel;

namespace TownOfHostL.Patches.ISystemType;

[HarmonyPatch(typeof(MushroomMixupSabotageSystem), nameof(MushroomMixupSabotageSystem.UpdateSystem))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
public static class MushroomMixupSabotageSystemUpdateSystemPatch
{
    public static void Prefix([HarmonyArgument(1)] MessageReader msgReader, ref byte __state )
    {
        byte amount;
        {
            var newReader = MessageReader.Get(msgReader);
            amount = newReader.ReadByte();
            newReader.Recycle();
        }
        __state = amount;
    }
    public static void Postfix(MushroomMixupSabotageSystem __instance, byte __state )
    {
        var operation = (MushroomMixupSabotageSystem.Operation)__state;
        if (operation == MushroomMixupSabotageSystem.Operation.TriggerSabotage && AmongUsClient.Instance.AmHost)
            Modules.AbilityCooldownClock.OnMushroomMixup();
        if (operation == MushroomMixupSabotageSystem.Operation.TriggerSabotage && Options.SabotageTimeControl_Fungle.GetBool())
        {
            __instance.currentSecondsUntilHeal = Options.FungleMushroomMixupDuration.GetFloat();
        }
    }
}
