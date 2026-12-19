using System.Linq;
using HarmonyLib;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Patches;

// reference :: TOH-H Patches/SpawnInMinigamePatch.cs
[HarmonyPatch(typeof(SpawnInMinigame), nameof(SpawnInMinigame.SpawnAt))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
public static class SpawnInMinigameSpawnAtPatch
{
    public static void Postfix()
    {
        if (AmongUsClient.Instance.AmHost)
        {
            PlayerControl.LocalPlayer.RpcResetAbilityCooldown();
            RoleHooks.OnAirshipSpawn(PlayerControl.LocalPlayer);
            if (MeetingStates.FirstMeeting) Modules.InitialKillCooldown.Start(PlayerControl.LocalPlayer);

            if (Options.RandomSpawn_Airship.GetBool())
            {
                new RandomSpawn.AirshipSpawnMap().RandomTeleport(PlayerControl.LocalPlayer);
            }
        }
    }
}