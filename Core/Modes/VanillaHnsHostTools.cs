using System;
using HarmonyLib;
using TownOfHostL.Modules;

namespace TownOfHostL.Core.Modes;

[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsHostTools
{
    private const string Tag = nameof(VanillaHnsHostTools);

    private static bool AmHost => AmongUsClient.Instance && AmongUsClient.Instance.AmHost;

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.CoStartGame))]
    private static class StartPatch
    {
        public static void Prefix()
        {
            if (!AmHost) return;
            try { DevTag.RemoveAll(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            try { JoinGuard.OnGameStart(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            try { LobbyPoll.OnGameStart(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            try { Modules.Streaming.Audience.Init(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            try { Revive.ClearRevived(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            try { ChatPushOut.Reset(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
    private static class EndPatch
    {
        public static void Postfix()
        {
            if (!AmHost) return;
            try { JoinGuard.OnGameEnd(VanillaHnsGameEnd.Aborted); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }
}
