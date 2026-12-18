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
        // 役職に関係なく、全員の名前に ID を付ける (ロビー・試合・会議。Modules/PlayerIdTag)
        ShowPlayerIds = BooleanOptionItem.Create("ShowPlayerIds", false, TabGroup.ModMainSettings, false)
            .SetHeader(true)
            .SetGameMode(CustomGameMode.All);
        // /cmd 無しでコマンドを打った時、チャット欄を白紙で押し出して控えの会話を出し直す (Modules/ChatPushOut)。
        // 試験的設定の外に出し、これだけで ON/OFF を決める (コマンド隠しが ON でも、OFF なら押し出さない)
        ExCommandPushOut = BooleanOptionItem.Create("ExCommandPushOut", false, TabGroup.ModMainSettings, false)
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        // 会議の /cmd 無しのコマンドを他の人に見せない (Modules/Net/ChatShield)。試験的設定の外に出し、これだけで ON/OFF を決める
        HideMeetingCommands = BooleanOptionItem.Create("HideMeetingCommands", true, TabGroup.ModMainSettings, false)
            .SetGameMode(CustomGameMode.All)
            .SetTopic(OptionTopic.Meeting);
        ExperimentalMode = BooleanOptionItem.Create("ExperimentalMode", false, TabGroup.ModMainSettings, false)
            .SetHeader(true)
            .SetColor(Palette.CrewmateSettingChangeText)
            // 子のうちロビーのコマンド隠しは本編のかくれんぼでも動くので、親もかくれんぼの画面に出す
            .SetAnyMode(withChildren: false);
        ExAftermeetingflash = BooleanOptionItem.Create("ExAftermeetingflash", false, TabGroup.ModMainSettings, false).SetParent(ExperimentalMode).SetTopic(OptionTopic.Meeting);
        ExChatMonochrome = BooleanOptionItem.Create("ExChatMonochrome", false, TabGroup.ModMainSettings, false).SetParent(ExperimentalMode);
        // ロビーの /cmd 無しのコマンドを他の人に見せない (Modules/Net/ChatShield)。試験的設定が ON の時だけ効く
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
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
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
