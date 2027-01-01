using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Roles.Core;

namespace TownOfHostL;

/// <remarks>共通タスクの再配布・投票結果を見る・結果画面の勝因・キルクールの一括設定は TownOfHost-K が元 (TownOfHost-hamo 経由)。</remarks>
public static partial class Options
{
    public static OptionItem CommnTaskResetAssing;
    public static OptionItem CanseeVoteresult;
    public static OptionItem OutroCrewWinreasonchenge;
    public static OptionItem OptionBatchSetting;
    public static OptionItem OptionAllImpostorKillCool;
    public static OptionItem OptionAllNeutralKillCool;
    public static OptionItem OptionBatchCrewKill;
    public static OptionItem OptionAllCrewKillCool;

    public static readonly Dictionary<CustomRoleTypes, (OptionItem On, OptionItem Seconds)> BatchAbilityCool = new();

    static void SetupHamoConvenientOptions()
    {
        CommnTaskResetAssing = BooleanOptionItem.Create("CommnTaskResetAssing", false, TabGroup.ModMainSettings, false).SetGameMode(CustomGameMode.Standard).SetAnyMode();
        CanseeVoteresult = BooleanOptionItem.Create("CanseeVoteresult", false, TabGroup.ModMainSettings, false).SetGameMode(CustomGameMode.Standard).SetTopic(OptionTopic.Meeting);
        OutroCrewWinreasonchenge = BooleanOptionItem.Create("OutroCrewWinreasonchenge", false, TabGroup.ModMainSettings, false).SetGameMode(CustomGameMode.Standard);

        OptionBatchSetting = BooleanOptionItem.Create("OptionBatchSetting", false, TabGroup.ModMainSettings, false)
            .SetHeader(true)
            .SetColorcode("#6c831a")
            .RegisterUpdateValueEvent((_, _) =>
            {
                HamoConvenient.ApplyBatch(true);
                HamoConvenient.ApplyBatch(false);
                HamoConvenient.ApplyCrewKillBatch();
                foreach (var team in BatchAbilityCool.Keys) HamoConvenient.ApplyAbilityBatch(team);
            });
        OptionAllImpostorKillCool = FloatOptionItem.Create("OptionAllImpostorKillCool", new(0f, 180f, 0.5f), 29.5f, TabGroup.ModMainSettings, false)
            .SetValueFormat(OptionFormat.Seconds)
            .SetParent(OptionBatchSetting)
            .RegisterUpdateValueEvent((_, _) => HamoConvenient.ApplyBatch(true));
        OptionAllNeutralKillCool = FloatOptionItem.Create("OptionAllNeutralKillCool", new(0f, 180f, 0.5f), 29.5f, TabGroup.ModMainSettings, false)
            .SetValueFormat(OptionFormat.Seconds)
            .SetParent(OptionBatchSetting)
            .RegisterUpdateValueEvent((_, _) => HamoConvenient.ApplyBatch(false));
        OptionBatchCrewKill = BooleanOptionItem.Create("OptionBatchCrewKill", false, TabGroup.ModMainSettings, false)
            .SetParent(OptionBatchSetting)
            .RegisterUpdateValueEvent((_, _) => HamoConvenient.ApplyCrewKillBatch());
        OptionAllCrewKillCool = FloatOptionItem.Create("OptionAllCrewKillCool", new(0f, 180f, 0.5f), 30f, TabGroup.ModMainSettings, false)
            .SetValueFormat(OptionFormat.Seconds)
            .SetParent(OptionBatchCrewKill)
            .RegisterUpdateValueEvent((_, _) => HamoConvenient.ApplyCrewKillBatch());
        BatchAbilityCool.Clear();
        foreach (var team in new[] { CustomRoleTypes.Crewmate, CustomRoleTypes.Impostor, CustomRoleTypes.Madmate, CustomRoleTypes.Neutral })
        {
            var on = BooleanOptionItem.Create($"BatchAbility{team}", false, TabGroup.ModMainSettings, false)
                .SetParent(OptionBatchSetting)
                .RegisterUpdateValueEvent((_, _) => HamoConvenient.ApplyAbilityBatch(team));
            var seconds = FloatOptionItem.Create($"BatchAbility{team}Cool", new(0f, 180f, 0.5f), 30f, TabGroup.ModMainSettings, false)
                .SetValueFormat(OptionFormat.Seconds)
                .SetParent(on)
                .RegisterUpdateValueEvent((_, _) => HamoConvenient.ApplyAbilityBatch(team));
            BatchAbilityCool[team] = (on, seconds);
        }
    }
}

public static class HamoConvenient
{
    public static bool CommonReset => (Options.CommnTaskResetAssing?.GetBool() ?? false) && TownOfHostL.Core.Modes.ModeCatalog.IsPlain;
    public static bool OutroCrew => (Options.OutroCrewWinreasonchenge?.GetBool() ?? false) && Options.CurrentGameMode == CustomGameMode.Standard;

    static Dictionary<OptionItem, CustomRoles> roleByRoot;
    internal static void ForgetRoles() => roleByRoot = null;

    static CustomRoles? RoleOf(OptionItem opt)
    {
        roleByRoot ??= Options.CustomRoleSpawnChances.ToDictionary(kv => (OptionItem)kv.Value, kv => kv.Key);
        for (var o = opt; o != null; o = o.Parent)
            if (roleByRoot.TryGetValue(o, out var role)) return role;
        return null;
    }

    public static void ApplyBatch(bool impostor)
    {
        if (!Options.IsLoaded || Options.OptionBatchSetting == null || !Options.OptionBatchSetting.GetBool()) return;
        var value = (impostor ? Options.OptionAllImpostorKillCool : Options.OptionAllNeutralKillCool).GetFloat();
        WriteAll(value, (opt, role) => opt.Name == "KillCooldown" && (impostor ? role.IsImpostor() : role.IsNeutral()));
    }

    public static void ApplyCrewKillBatch()
    {
        if (!Options.IsLoaded || Options.OptionBatchSetting == null || !Options.OptionBatchSetting.GetBool() || !Options.OptionBatchCrewKill.GetBool()) return;
        WriteAll(Options.OptionAllCrewKillCool.GetFloat(), (opt, role) => role.IsCrewmate() && opt.Name is "KillCooldown" or "AntithesisKillCooldown");
    }

    public static void ApplyAbilityBatch(CustomRoleTypes team)
    {
        if (!Options.IsLoaded || Options.OptionBatchSetting == null || !Options.OptionBatchSetting.GetBool()) return;
        if (!Options.BatchAbilityCool.TryGetValue(team, out var set) || !set.On.GetBool()) return;
        WriteAll(set.Seconds.GetFloat(), (opt, role) => role.GetCustomRoleTypes() == team && IsAbilityCooldown(opt));
    }

    static readonly HashSet<string> NotAbility = new()
    {
        "EngineerInVentCooldown", "BatGirlSuicideCooldown", "SleeperCoolTime", "BeginnerImpostorCooldownReduction", "ChefTurnStartCooldown", "MadBananaMinCooldown", "ThiefMinCooldown",
        "MadWareRemoveSabotageCooldown", "PredatorGensyoCool", "PredatorZoukaCool", "PuppeteerPuppetCool", "SpectreFriesReplenishmentCooldown", "SpectreImmoralistRespawnCooldown",
        "ShiftApproveMaxCooldown", "ShiftApproveStartCooldown", "ShiftApproveTurnStartCooldown",
    };

    public static bool IsAbilityCooldown(OptionItem opt)
        => opt is FloatOptionItem or IntegerOptionItem && opt.ValueFormat == OptionFormat.Seconds
           && opt.Name.Contains("Cool", System.StringComparison.OrdinalIgnoreCase)
           && !opt.Name.Contains("Kill", System.StringComparison.OrdinalIgnoreCase)
           && !NotAbility.Contains(opt.Name);

    static void WriteAll(float value, System.Func<OptionItem, CustomRoles, bool> wanted)
        => SettingsUI.SettingsPages.Batch(() => Write(value, wanted));

    static void Write(float value, System.Func<OptionItem, CustomRoles, bool> wanted)
    {
        foreach (var opt in OptionItem.AllOptions)
        {
            if (opt is not (FloatOptionItem or IntegerOptionItem) || RoleOf(opt) is not { } role || !wanted(opt, role)) continue;
            var index = opt is FloatOptionItem f ? f.Rule.GetNearestIndex(value) : ((IntegerOptionItem)opt).Rule.GetNearestIndex((int)System.Math.Round(value));
            if (opt.CurrentValue != index) opt.SetValue(index);
        }
    }
}
