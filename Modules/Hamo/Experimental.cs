using HarmonyLib;

namespace TownOfHostL;

/// <remarks>実験モード (会議明けの暗転・チャットの白黒) は TownOfHost-K が元 (TownOfHost-hamo 経由)。</remarks>
public static partial class Options
{
    public static OptionItem ExperimentalMode;
    public static OptionItem ExAftermeetingflash;
    public static OptionItem ExChatMonochrome;
    public static OptionItem ExCommandPushOut;
    public static OptionItem ShowPlayerIds;

    static void SetupExperimentalOptions()
    {
        ShowPlayerIds = BooleanOptionItem.Create("ShowPlayerIds", false, TabGroup.ModMainSettings, false)
            .SetHeader(true)
            .SetGameMode(CustomGameMode.All).SetNeedsRoles();
        ExCommandPushOut = BooleanOptionItem.Create("ExCommandPushOut", false, TabGroup.ModMainSettings, false)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        HideMeetingCommands = BooleanOptionItem.Create("HideMeetingCommands", true, TabGroup.ModMainSettings, false)
            .SetGameMode(CustomGameMode.All)
            .SetTopic(OptionTopic.Meeting);
        ExperimentalMode = BooleanOptionItem.Create("ExperimentalMode", false, TabGroup.ModMainSettings, false)
            .SetHeader(true)
            .SetColor(Palette.CrewmateSettingChangeText)
            .SetAnyMode(withChildren: false);
        ExAftermeetingflash = BooleanOptionItem.Create("ExAftermeetingflash", false, TabGroup.ModMainSettings, false).SetParent(ExperimentalMode).SetTopic(OptionTopic.Meeting);
        ExChatMonochrome = BooleanOptionItem.Create("ExChatMonochrome", false, TabGroup.ModMainSettings, false).SetParent(ExperimentalMode);
        HideLobbyCommands = BooleanOptionItem.Create("HideLobbyCommands", false, TabGroup.ModMainSettings, false).SetParent(ExperimentalMode)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
    }
}

public static class HamoExperimental
{
    public static bool CommandPushOut => Options.ExCommandPushOut?.GetBool() == true;
    static bool On(OptionItem opt) => Options.ExperimentalMode != null && Options.ExperimentalMode.GetBool() && opt.GetBool();

    public static void AfterExile()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!On(Options.ExAftermeetingflash)) return;
        if (CustomWinnerHolder.WinnerTeam != CustomWinner.Default || FirstTurnMeeting.InFirst) return;
        if (GameMap.IsAirship)
            _ = new LateTask(() => Utils.AllPlayerKillFlash(), 3f, "AftermeetingFlash");
        else
            Utils.AllPlayerKillFlash();
    }

    static int monoDepth;
    public static bool Monochrome => monoDepth > 0 && On(Options.ExChatMonochrome);

    [HarmonyPatch(typeof(Utils))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.EveryMode)]
    static class MonochromePatch
    {
        [HarmonyTargetMethods]
        static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> Targets()
        {
            foreach (var name in new[] { nameof(Utils.ShowLastResult), nameof(Utils.ShowKillLog), nameof(Utils.ShowActiveSettings), nameof(Utils.ShowActiveRoles) })
                yield return AccessTools.Method(typeof(Utils), name);
        }
        static void Prefix() => monoDepth++;
        static void Finalizer() { if (monoDepth > 0) monoDepth--; }
    }
}
