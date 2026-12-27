using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Hazel;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Neutral;

namespace TownOfHostL;

[HarmonyPatch(typeof(MushroomMixupSabotageSystem), nameof(MushroomMixupSabotageSystem.UpdateSystem))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
public static class MushroomMixupUpdateSystemPatch
{
    public static bool InSabotage => NameChanged && instance != null && instance.IsActive;
    public static bool HidesNamesForAnyone => InSabotage && ChangedPlayers.Count > 0;
    public static bool NameChanged = false;
    private static MushroomMixupSabotageSystem instance;
    public static List<PlayerControl> TargetPlayers = new();
    public static List<PlayerControl> ChangedPlayers = new();
    public static int Generation;
    public const string HiddenName = "<color=#00000000>.";

    [GameModuleInitializer]
    public static void Init()
    {
        NameChanged = false;
        instance = null;
        TargetPlayers.Clear();
        ChangedPlayers.Clear();
        Generation++;
    }

    public static void Prefix(MushroomMixupSabotageSystem __instance, MessageReader msgReader)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        byte amount;
        {
            var newReader = MessageReader.Get(msgReader);
            amount = newReader.ReadByte();
            newReader.Recycle();
        }
        if ((MushroomMixupSabotageSystem.Operation)amount != MushroomMixupSabotageSystem.Operation.TriggerSabotage) return;
        if (__instance.IsActive && NameChanged) return;

        TargetPlayers.Clear();
        ChangedPlayers.Clear();
        foreach (PlayerControl pc in Main.AllAlivePlayerControls)
        {
            TargetPlayers.Add(pc);
        }

        int token = ++Generation;
        foreach (PlayerControl pc in Main.AllAlivePlayerControls)
        {
            var role = pc.GetRoleClass();
            if (pc.PlayerId != PlayerControl.LocalPlayer.PlayerId &&
                role is IKiller && role is not IImpostor &&
                !role.SeesNamesInMushroomMixup)
            {
                ChangedPlayers.Add(pc);
                foreach (PlayerControl target in TargetPlayers)
                {
                    if (target.PlayerId == PlayerControl.LocalPlayer.PlayerId)
                    {
                        var seer = pc;
                        _ = new LateTask(() =>
                        {
                            if (token != Generation || !InSabotage || GameStates.IsMeeting) return;
                            target.RpcSetNamePrivate(HiddenName, seer: seer, force: true);
                        }, 1f, "MushroomMixupSetName");
                    }
                    else
                    {
                        target.RpcSetNamePrivate(HiddenName, seer: pc, force: true);
                    }
                }
            }
        }
        instance = __instance;
        NameChanged = true;
    }

    public const float EffectSettleDelay = 3f;
}
[HarmonyPatch(typeof(MushroomMixupSabotageSystem), nameof(MushroomMixupSabotageSystem.Deteriorate))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
public static class MushroomMixupDeterioratePatch
{
    public static void Prefix(MushroomMixupSabotageSystem __instance, float deltaTime)
    {
        if (!__instance.IsActive) return;
        if ((double)__instance.currentSecondsUntilHeal - deltaTime > 0.0) return;

        RestorName();
    }
    public static void RestorName()
    {
        if (!MushroomMixupUpdateSystemPatch.NameChanged) return;
        MushroomMixupUpdateSystemPatch.TargetPlayers.Clear();
        MushroomMixupUpdateSystemPatch.ChangedPlayers.Clear();
        MushroomMixupUpdateSystemPatch.NameChanged = false;
        int token = ++MushroomMixupUpdateSystemPatch.Generation;

        if (!AmongUsClient.Instance.AmHost) return;
        Utils.NotifyRolesNow(NoCache: true);
        _ = new LateTask(() =>
        {
            if (token != MushroomMixupUpdateSystemPatch.Generation || !GameStates.IsInTask) return;
            Utils.NotifyRoles(NoCache: true);
        }, MushroomMixupUpdateSystemPatch.EffectSettleDelay, "MushroomMixupRestoreNotifyRoles");
    }
}
