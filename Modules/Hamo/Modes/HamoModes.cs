using System.Linq;
using AmongUs.GameOptions;
using HarmonyLib;
using TownOfHostL.Core.Modes;
using TownOfHostL.Core.Win;
using TownOfHostL.Roles.Core;
using TownOfHostL.Modules;

namespace TownOfHostL;

public static partial class Options
{
    static void SetupHamoModeOptions()
    {
        SetupTaskBattleOptions();
        SetupSuddenDeathOptions();
        SetupSnowMountainOptions();
    }

    public static void MoveRoleOptionsToMode(CustomRoles role, CustomGameMode mode)
    {
        if (!CustomRoleSpawnChances.TryGetValue(role, out var spawn)) return;
        foreach (var opt in OptionItem.AllOptions)
        {
            var root = opt;
            while (root.Parent != null) root = root.Parent;
            if (root == spawn) opt.SetGameMode(mode);
        }
    }
}

public static class HamoModes
{
    public static bool IntroDone;

    [Attributes.GameModuleInitializer]
    public static void Init() => IntroDone = false;

    public static bool IsHamoMode => Options.CurrentGameMode is CustomGameMode.TaskBattle or CustomGameMode.SuddenDeath or CustomGameMode.SnowMountain;

    public static void FinishAssign(GameEndRuleSet rules)
    {
        foreach (var pc in Main.AllPlayerControls)
        {
            HudManager.Instance.SetHudActive(true);
            Main.AllPlayerKillCooldown[pc.PlayerId] = Options.DefaultKillCooldown;
        }
        GameEndChecker.SetPredicateTo(rules);

        GameOptionsSender.AllSenders.Clear();
        foreach (var pc in Main.AllPlayerControls)
            if (!pc.AmOwner) GameOptionsSender.AllSenders.Add(new PlayerGameOptionsSender(pc));
        foreach (var pc in Main.AllPlayerControls)
            if (pc.AmOwner) GameOptionsSender.AllSenders.Add(new PlayerGameOptionsSender(pc));

        Utils.CountAlivePlayers(true);
        Utils.SyncAllSettings();
        SetColorPatch.IsAntiGlitchDisabled = false;
    }

    public static void AfterStandardAssign()
    {
        switch (Options.CurrentGameMode)
        {
            case CustomGameMode.SuddenDeath: SuddenDeath.AfterAssign(); break;
            case CustomGameMode.SnowMountain: SnowMountain.AfterAssign(); break;
        }
    }

    public static void ApplyGameOptions(PlayerControl player, IGameOptions opt)
    {
        switch (Options.CurrentGameMode)
        {
            case CustomGameMode.TaskBattle:
                if (Options.TaskBattleCanVent.GetBool())
                {
                    opt.SetFloat(FloatOptionNames.EngineerCooldown, Options.TaskBattleVentCooldown.GetFloat());
                    opt.SetFloat(FloatOptionNames.EngineerInVentMaxTime, 0f);
                }
                break;
        }
    }

    public static void OnCompleteTask(PlayerControl pc, TaskState taskState)
    {
        switch (Options.CurrentGameMode)
        {
            case CustomGameMode.TaskBattle: TaskBattle.OnCompleteTask(pc, taskState); break;
        }
    }

    [HarmonyPatch]
    [PatchBundle(PatchBundles.Standard)]
    static class IntroEnd
    {
        static System.Reflection.MethodBase TargetMethod() => TownOfHostL.Platform.IntroEndTarget.Method;
        static void Postfix()
        {
            IntroDone = true;
            if (!AmongUsClient.Instance.AmHost) return;
            TaskBattle.OnIntroEnd();
            SuddenDeath.OnIntroEnd();
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
    [PatchBundle(PatchBundles.Standard)]
    static class Tick
    {
        static void Postfix(PlayerControl __instance)
        {
            if (!GameStates.IsInGame || !IsHamoMode || __instance == null) return;
            TaskBattle.OnFixedUpdate(__instance);
            if (!AmongUsClient.Instance.AmHost || __instance.PlayerId != PlayerControl.LocalPlayer.PlayerId) return;
            SuddenDeath.OnFixedUpdate();
            SnowMountain.OnFixedUpdate();
        }
    }

    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    [PatchBundle(PatchBundles.Standard)]
    static class Hud
    {
        [HarmonyPriority(Priority.Last)]
        static void Postfix()
        {
            SnowMountain.UpdateHud();
            if (!GameStates.IsInGame || !IsHamoMode || HudManagerPatch.LowerInfoText == null) return;
            var text = TaskBattle.HudText();
            if (text == null) return;
            HudManagerPatch.LowerInfoText.enabled = true;
            HudManagerPatch.LowerInfoText.text = text;
        }
    }
}
