using System.Linq;
using HarmonyLib;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Patches;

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

[HarmonyPatch(typeof(SpawnInMinigame), nameof(SpawnInMinigame.Begin))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
public static class SpawnInMinigameGmAutoPatch
{
    public static void Postfix(SpawnInMinigame __instance)
    {
        var me = PlayerControl.LocalPlayer;
        if (!GameMap.IsAirship || me == null || !me.Is(CustomRoles.GM)) return;
        var mg = __instance;
        _ = new LateTask(() =>
        {
            if (!mg || Minigame.Instance != mg) return;
            var buttons = mg.LocationButtons.Where(b => b && b.gameObject.activeInHierarchy).ToArray();
            if (buttons.Length == 0) return;
            var pick = buttons[IRandom.Instance.Next(buttons.Length)];
            Logger.Info("GM なので湧き位置を自動で選ぶ", "spawn");
            pick.OnClick.Invoke();
        }, 0.4f, "GmAutoSpawn", true);
    }
}
