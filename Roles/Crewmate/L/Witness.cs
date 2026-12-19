using System.Text.RegularExpressions;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

// 立会人: タスクを決めた数だけ終えると目覚める。
// 目覚めた後は、第三陣営の人の名前の横に、その人の勝ちの条件の進み具合 (役職の横の数字) が見える。
// 進み具合が「残り決めた数以下」になった人には、名前の横に「!」が付く (誰が勝ちそうかを見張る)。
// 進み具合を数字で持たない役職は、数字が出ない (「!」も付かない)。
public sealed class Witness : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Witness),
            player => new Witness(player),
            CustomRoles.Witness,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewL + 1400,
            SetupOptionItem,
            "wit",
            "#6fb3c9"
        );

    public Witness(PlayerControl player)
    : base(RoleInfo, player)
    {
    }

    private static OptionItem OptionTasks, OptionShowProgress, OptionShowMark, OptionNearSteps, OptionInMeeting, OptionNotify;
    private enum OptionName { WitnessTasks, WitnessShowProgress, WitnessShowMark, WitnessNearSteps, WitnessInMeeting, WitnessNotify }

    private static void SetupOptionItem()
    {
        OptionTasks = IntegerOptionItem.Create(RoleInfo, OptionName.WitnessTasks, new(1, 20, 1), 4, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionShowProgress = BooleanOptionItem.Create(RoleInfo, OptionName.WitnessShowProgress, true, false);
        OptionShowMark = BooleanOptionItem.Create(RoleInfo, OptionName.WitnessShowMark, true, false);
        OptionNearSteps = IntegerOptionItem.Create(RoleInfo, OptionName.WitnessNearSteps, new(1, 5, 1), 1, false, OptionShowMark)
            .SetValueFormat(OptionFormat.Pieces);
        OptionInMeeting = BooleanOptionItem.Create(RoleInfo, OptionName.WitnessInMeeting, true, false);
        OptionNotify = BooleanOptionItem.Create(RoleInfo, OptionName.WitnessNotify, true, false, OptionShowMark);
    }

    private static readonly Regex Fraction = new(@"(\d+)\s*/\s*(\d+)");
    private static readonly Regex Tag = new(@"<[^>]*>");

    private bool awakeNotified;
    private readonly System.Collections.Generic.HashSet<byte> notifiedNear = new();

    private int Need => OptionTasks.GetInt();
    private bool Awake => MyTaskState.CompletedTasksCount >= Need;

    public override bool OnCompleteTask()
    {
        if (Awake && !awakeNotified)
        {
            awakeNotified = true;
            RPC.PlaySound(Player.PlayerId, Sounds.TaskComplete);
            Utils.NotifyRoles(SpecifySeer: Player);
        }
        return true;
    }
    public override void OnAddedMidGame() => OnCompleteTask();

    /// <summary>その人の進み具合の文字 (色の印を外したもの) と、残りの数 (分からない時は -1)</summary>
    private static (string text, int left) ProgressOf(PlayerControl pc)
    {
        string raw;
        try { raw = pc.GetRoleClass()?.GetProgressText(false) ?? ""; }
        catch { raw = ""; }
        var plain = Tag.Replace(raw, "").Trim();
        if (plain == "") return ("", -1);
        var m = Fraction.Match(plain);
        if (!m.Success) return (plain, -1);
        int done = int.Parse(m.Groups[1].Value), need = int.Parse(m.Groups[2].Value);
        if (need <= 0) return (plain, -1);
        return (plain, Mathf.Max(0, need - done));
    }

    private bool Sees(PlayerControl seen)
        => seen != null && seen.PlayerId != Player.PlayerId && seen.IsAlive() && seen.GetCustomRole().IsNeutral();

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!Is(seer) || !Player.IsAlive() || !Awake || !Sees(seen)) return "";
        if (isForMeeting && !OptionInMeeting.GetBool()) return "";
        var (text, left) = ProgressOf(seen);
        var mark = "";
        if (OptionShowProgress.GetBool() && text != "") mark += Utils.ColorString(Color.gray, text);
        if (OptionShowMark.GetBool() && left >= 0 && left <= OptionNearSteps.GetInt()) mark += Utils.ColorString(Color.red, "!");
        return mark;
    }

    // 「!」が付いた人がいたら、1 人につき 1 度だけ名前の下で知らせる
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !OptionShowMark.GetBool() || !OptionNotify.GetBool()) return;
        if (!Player.IsAlive() || !Awake || !GameStates.IsInTask) return;
        // 毎フレームは見ない (全員の進み具合の文字を組むので)
        if (Time.realtimeSinceStartup < nextCheck) return;
        nextCheck = Time.realtimeSinceStartup + 0.5f;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (!Sees(pc) || notifiedNear.Contains(pc.PlayerId)) continue;
            var (_, left) = ProgressOf(pc);
            if (left < 0 || left > OptionNearSteps.GetInt()) continue;
            notifiedNear.Add(pc.PlayerId);
            nearText = string.Format(GetString("WitnessNear"), pc.GetRealName());
            nearUntil = Time.realtimeSinceStartup + 6f;
            RPC.PlaySound(Player.PlayerId, Sounds.TaskComplete);
            Logger.Info($"{Player.GetNameWithRole()}: {pc.GetNameWithRole()} の勝ちが近い", nameof(Witness));
            Utils.NotifyRoles(SpecifySeer: Player);
            _ = new LateTask(() => Utils.NotifyRoles(SpecifySeer: Player), 6.1f, "Witness Near End");
        }
    }

    private float nextCheck;
    private string nearText = "";
    private float nearUntil;

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen) || Time.realtimeSinceStartup > nearUntil) return "";
        return Utils.ColorString(RoleInfo.RoleColor, nearText);
    }

    public override string GetProgressText(bool comms = false)
        => Awake ? Utils.ColorString(RoleInfo.RoleColor, "[✓]") : Utils.ColorString(Color.gray, $"[{MyTaskState.CompletedTasksCount}/{Need}]");
}
