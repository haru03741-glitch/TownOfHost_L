using System;
using System.Collections.Generic;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns;

/// <summary>
/// 属性の細かい値 (増える票の数・ガードの回数・道連れにする相手など)。
/// 同じ項目を、属性の設定の下 (全体の値) と、役職に付ける属性のスイッチの下 (その役職の値) に作る。
/// 役職のスイッチで付いた人はその役職の値、それ以外は全体の値を使う。
/// </summary>
/// <remarks>項目の元: TownOfHost-K の RoleAddAddons と、その属性の設定 (TownOfHost-hamo 経由)</remarks>
public static class AddOnValues
{
    public const string ActiveComms = "CanUseActiveComms", ExtraVotes = "MayorAdditionalVote", Guards = "AddGuardCount",
        Percent = "PercentGage", Rough = "RoughPercentage", MeetingOnly = "CanseeMeeting", ReportMode = "ConverMode", Vision = "SunglassesVisionmagnification", Speed = "AddSpeed",
        OwnTargets = "RevengerOwnTargets", ToImpostor = "NekoKabochaImpostorsGetRevenged", ToCrewmate = "RevengeToCrewmate", ToMadmate = "NekoKabochaMadmatesGetRevenged", ToNeutral = "RevengeToNeutral",
        GuessTimes = "CanGuessTime", GuessTimesInMeeting = "OwnCanGuessTime", AddShots = "AddShotLimit",
        GuessVanilla = "CanGuessVanilla", GuessNakama = "CanGuessNakama", GuessSnitch = "CanGuessTaskDoneSnitch", GuessWhite = "CanWhiteCrew";

    /// <summary>使えない招集 (ConverMode の選択肢の順)</summary>
    public enum NoReport { Button, Report, All }
    private static readonly string[] ReportModes = { "NotButton", "NotReport", "NonReportModeAll" };

    private static readonly Dictionary<(CustomRoles addon, string name), OptionItem> Shared = new();
    private static readonly Dictionary<(CustomRoles role, CustomRoles addon), (OptionItem give, Dictionary<string, OptionItem> values)> OfRole = new();
    // 無作為に配られた上に、役職のスイッチでも付いた人 (回数を足し合わせる設定で使う)
    private static readonly HashSet<(byte id, CustomRoles addon)> Stacked = new();

    private static readonly CustomRoles[] Givers = { CustomRoles.LastImpostor, CustomRoles.CompleteCrew };

    [Attributes.GameModuleInitializer]
    public static void Init() => Stacked.Clear();

    /// <summary>属性の設定の下に、全体の値を作る</summary>
    public static void SetupShared(CustomRoles addon)
    {
        // ゲッサーの全体の値は、陣営ごとに分けて Guesser が持つ
        if (addon is CustomRoles.Guesser || !CustomRoleSpawnChances.TryGetValue(addon, out var spawn)) return;
        foreach (var (name, option) in Create(addon, TabGroup.Addons, spawn)) Shared[(addon, name)] = option;
    }

    /// <summary>役職に付ける属性のスイッチの下に、その役職の値を作る</summary>
    public static void SetupForRole(CustomRoles role, CustomRoles addon, TabGroup tab, OptionItem give)
    {
        var values = Create(addon, tab, give);
        if (values.Count > 0) OfRole[(role, addon)] = (give, values);
    }

    private static Dictionary<string, OptionItem> Create(CustomRoles addon, TabGroup tab, OptionItem parent)
    {
        var made = new Dictionary<string, OptionItem>();
        OptionItem Bool(string name, bool value, OptionItem under = null) => made[name] = BooleanOptionItem.Create(name, value, tab, false).SetParent(under ?? parent);
        OptionItem Int(string name, int max, int value, OptionFormat format) => made[name] = IntegerOptionItem.Create(name, new(1, max, 1), value, tab, false).SetParent(parent).SetValueFormat(format);
        switch (addon)
        {
            case CustomRoles.Autopsy:
            case CustomRoles.AddSeer:
                Bool(ActiveComms, true);
                break;
            case CustomRoles.PlusVote:
                Int(ExtraVotes, 99, 1, OptionFormat.Votes);
                break;
            case CustomRoles.Guarding:
                Int(Guards, 10, 1, OptionFormat.Times);
                break;
            case CustomRoles.Management:
                Bool(Rough, false, Bool(Percent, false));
                Bool(ActiveComms, false);
                Bool(MeetingOnly, false);
                break;
            case CustomRoles.Revenger:
                var own = Bool(OwnTargets, false);
                foreach (var to in new[] { ToImpostor, ToCrewmate, ToMadmate, ToNeutral }) Bool(to, true, own);
                break;
            case CustomRoles.NonReport:
                made[ReportMode] = StringOptionItem.Create(ReportMode, ReportModes, (int)NoReport.Report, tab, false).SetParent(parent);
                break;
            case CustomRoles.Sunglasses:
                made[Vision] = FloatOptionItem.Create(Vision, new(0f, 100f, 1f), 0f, tab, false).SetParent(parent).SetZeroNotation(OptionZeroNotation.Off).SetValueFormat(OptionFormat.Percent);
                break;
            case CustomRoles.Speeding:
                made[Speed] = FloatOptionItem.Create(Speed, new(0.25f, 10f, 0.25f), 0.5f, tab, false).SetParent(parent).SetValueFormat(OptionFormat.Multiplier);
                break;
            case CustomRoles.Guesser:
                Int(GuessTimes, 15, 3, OptionFormat.Players);
                Bool(AddShots, false);
                Int(GuessTimesInMeeting, 15, 1, OptionFormat.Players);
                Bool(GuessVanilla, true);
                Bool(GuessNakama, true);
                Bool(GuessSnitch, false);
                Bool(GuessWhite, false);
                break;
        }
        return made;
    }

    /// <summary>もう付いている属性を、役職のスイッチでも付ける時に覚える</summary>
    public static void NoteGranted(byte playerId, CustomRoles addon, bool alreadyHad)
    {
        if (alreadyHad) Stacked.Add((playerId, addon));
    }
    public static bool IsStacked(byte playerId, CustomRoles addon) => Stacked.Contains((playerId, addon));

    /// <summary>その人の役職のスイッチで付いた属性の値 (スイッチで付いていなければ null)</summary>
    public static OptionItem ForRole(PlayerControl pc, CustomRoles addon, string name)
    {
        if (pc == null) return null;
        // 途中で付く属性 (ラストインポスターなど) が配る物は、その属性の下の値
        foreach (var giver in Givers)
            if (pc.Is(giver) && Pick(giver) is { } later) return later;
        return Pick(pc.GetCustomRole());

        OptionItem Pick(CustomRoles role) => OfRole.TryGetValue((role, addon), out var own) && own.give.GetBool() && (own.give.Parent?.GetBool() ?? true) ? own.values.GetValueOrDefault(name) : null;
    }

    /// <summary>その人に効く値。役職の値が無ければ全体の値</summary>
    public static OptionItem Of(PlayerControl pc, CustomRoles addon, string name) => ForRole(pc, addon, name) ?? Global(addon, name);
    public static OptionItem Global(CustomRoles addon, string name) => Shared.GetValueOrDefault((addon, name));

    public static bool Bool(PlayerControl pc, CustomRoles addon, string name) => Of(pc, addon, name)?.GetBool() ?? false;
    public static int Int(PlayerControl pc, CustomRoles addon, string name, int fallback) => Of(pc, addon, name)?.GetInt() ?? fallback;

    /// <summary>回数の値。無作為の分と役職の分の両方で付いた人は足し合わせる</summary>
    public static int Total(PlayerControl pc, CustomRoles addon, string name)
    {
        int n = Int(pc, addon, name, 1);
        return ForRole(pc, addon, name) != null && IsStacked(pc.PlayerId, addon) ? n + (Global(addon, name)?.GetInt() ?? 0) : n;
    }

    public static NoReport NoReportMode(PlayerControl pc) => (NoReport)Int(pc, CustomRoles.NonReport, ReportMode, (int)NoReport.Report);
}
