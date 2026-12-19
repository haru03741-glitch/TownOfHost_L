using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Madmate;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

/// <summary>
/// 盲信者。本当はクルーメイトだが、設定の役職 (マッドメイトなど) だと思い込んでいる。
/// 試合の始めに 3 人を選び (陣営は設定の順に選び、いなければ第三陣営→誰でも)、そのうちインポスターの人数分を
/// インポスターだと思い込んで赤く見る。思い込みの役職がマッドスニッチの時は、タスクを決めた数終えてから赤く見る。
/// 自覚の設定が ON なら、3 人が全員死ぬと本当の役職が分かる。
/// </summary>
public sealed class Fanatic : RoleBase, IKillFlashSeeable, IDeathReasonSeeable
{
    // 役職の元: TownOfHost-Pko (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Fanatic),
            player => new Fanatic(player),
            CustomRoles.Fanatic,
            () => OptionCanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 38900,
            SetupOptionItem,
            "fnt",
            "#ff1919"
        );
    public Fanatic(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.ForRecompute
    )
    {
        canSeeKillFlash = Options.MadmateCanSeeKillFlash.GetBool();
        canSeeDeathReason = Options.MadmateCanSeeDeathReason.GetBool();
        shownCount = 0;
        targets = new byte[] { byte.MaxValue, byte.MaxValue, byte.MaxValue };
        cantRoles = OptionCantOmoikomiRoles.Select(o => o.GetRole()).Where(r => r != CustomRoles.NotAssigned).ToList();
    }
    const int CantSlots = 10;
    readonly List<CustomRoles> cantRoles;

    private static OptionItem OptionCanVent;
    public static FilterOptionItem OptionOmoikomiRole;
    public static OptionItem OptionOmoikomi;
    public static OptionItem OptionOmoikomiPick1;
    public static OptionItem OptionOmoikomiPick2;
    public static OptionItem OptionOmoikomiPick3;
    public static OptionItem OptionCanJikaku;
    static readonly List<FilterOptionItem> OptionCantOmoikomiRoles = new();
    private static bool canSeeKillFlash;
    private static bool canSeeDeathReason;
    // 赤く見せた人数と、思い込む 3 人
    int shownCount;
    readonly byte[] targets;

    enum OptionName
    {
        FanaticOmoikomi,
        FanaticOmoikomiRole,
        FanaticOmoikomiPick1,
        FanaticOmoikomiPick2,
        FanaticOmoikomiPick3,
        FanaticCanJikaku,
        FanaticCantOmoikomiroles
    }
    public static readonly CustomRoleTypes[] PickTypes =
    {
        CustomRoleTypes.Impostor,
        CustomRoleTypes.Crewmate,
        CustomRoleTypes.Neutral,
    };
    public static void SetupOptionItem()
    {
        var pickStrings = PickTypes.Select(x => x.ToString()).ToArray();
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
        // 既定はマッドスニッチ (hamo と同じ)
        OptionOmoikomiRole = FilterOptionItem.Create(RoleInfo, OptionName.FanaticOmoikomiRole, SelectionIndex(CustomRoles.MadSnitch), false, null, false, true, false, false, false, InvalidRoles);
        OptionOmoikomi = BooleanOptionItem.Create(RoleInfo, OptionName.FanaticOmoikomi, true, false);
        OptionOmoikomiPick1 = StringOptionItem.Create(RoleInfo, OptionName.FanaticOmoikomiPick1, pickStrings, 1, false, OptionOmoikomi);
        OptionOmoikomiPick2 = StringOptionItem.Create(RoleInfo, OptionName.FanaticOmoikomiPick2, pickStrings, 1, false, OptionOmoikomi);
        OptionOmoikomiPick3 = StringOptionItem.Create(RoleInfo, OptionName.FanaticOmoikomiPick3, pickStrings, 1, false, OptionOmoikomi);
        OptionCanJikaku = BooleanOptionItem.Create(RoleInfo, OptionName.FanaticCanJikaku, false, false);
        // 思い込みの相手に選ばない役職 (1 行・1 つの一覧で何個でも選ぶ)
        OptionCantOmoikomiRoles.Clear();
        for (int i = 0; i < CantSlots; i++)
        {
            var o = FilterOptionItem.Create(RoleInfo, OptionName.FanaticCantOmoikomiroles, 0, false, OptionOmoikomi, true, true, true, true, false);
            o.SetKeyName($"FanaticCantOmoikomiroles{i}");
            OptionCantOmoikomiRoles.Add(o);
        }
        FilterOptionItem.LinkCollapsed(", ", null, OptionCantOmoikomiRoles.ToArray());
        Options.OverrideTasksData.Create(RoleInfo);
        RoleAddAddons.Create(RoleInfo);
    }
    /// <summary>役職を選ぶ設定の、その役職の番号 (FilterOptionItem の並びと同じ数え方)</summary>
    static int SelectionIndex(CustomRoles role)
    {
        var list = new List<CustomRoles> { CustomRoles.NotAssigned };
        list.AddRange(EnumHelper.GetAllValues<CustomRoles>().Where(r => r > CustomRoles.NotAssigned && r < CustomRoles.MaxMain && r is not CustomRoles.GM));
        list.AddRange(EnumHelper.GetAllValues<CustomRoles>().Where(r => r > CustomRoles.StartAddon && r < CustomRoles.MaxAddon));
        var i = list.IndexOf(role);
        return i < 0 ? 0 : i;
    }
    // 思い込んでも働きの無い (キルやインポスターとのつながりが要る) マッドメイトは選べない
    static CustomRoles[] InvalidRoles() => new[]
    {
        CustomRoles.MadAvenger,
        CustomRoles.MadChanger,
        CustomRoles.MadSheriff,
    };

    public bool? CheckKillFlash(MurderInfo info) => canSeeKillFlash;
    public bool CheckSeeDeathReason(PlayerControl seen) => canSeeDeathReason;
    CustomRoles BelievedRole => OptionOmoikomiRole.GetRole();
    public override CustomRoles TellResults(PlayerControl player) => BelievedRole == CustomRoles.NotAssigned ? CustomRoles.NotAssigned : BelievedRole;
    public override CustomRoles? DisplayedRole => CanSeeTrueRole() || BelievedRole == CustomRoles.NotAssigned ? null : BelievedRole;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = Options.MadmateVentCooldown.GetFloat();
        AURoleOptions.EngineerInVentMaxTime = Options.MadmateVentMaxTime.GetFloat();
    }

    public override void Add()
    {
        // 配役が出そろってから選ぶ
        _ = After(() =>
        {
            if (!AmongUsClient.Instance.AmHost || Player == null) return;
            ChooseTargets();
        }, 2f, "Fanatic.Assign");
    }

    private bool KnowsImpostor() => MyTaskState.HasCompletedEnoughCountOfTasks(MadSnitch.TaskTriggerCount);

    private bool CanSeeTrueRole()
    {
        if (OptionCanJikaku == null || !OptionCanJikaku.GetBool() || Player == null) return false;
        if (targets.Any(t => t == byte.MaxValue)) return false;
        return targets.All(t => Utils.GetPlayerById(t)?.IsAlive() != true);
    }
    bool CanPick(PlayerControl pc, int slot)
        => pc != null && pc != Player && pc.IsAlive() && !cantRoles.Contains(pc.GetCustomRole())
        && !targets.Where((t, i) => i != slot).Contains(pc.PlayerId);

    void ChooseTargets()
    {
        if (shownCount > 0 || !OptionOmoikomi.GetBool()) return;
        var picks = new[] { OptionOmoikomiPick1, OptionOmoikomiPick2, OptionOmoikomiPick3 };
        for (int slot = 0; slot < 3; slot++)
        {
            var type = PickTypes[picks[slot].GetValue()];
            // 設定の陣営 → いなければ第三陣営 → いなければ誰でも
            var pool = Main.AllAlivePlayerControls.Where(pc => CanPick(pc, slot) && pc.Is(type)).ToList();
            if (pool.Count == 0) pool = Main.AllAlivePlayerControls.Where(pc => CanPick(pc, slot) && pc.Is(CustomRoleTypes.Neutral)).ToList();
            if (pool.Count == 0) pool = Main.AllAlivePlayerControls.Where(pc => CanPick(pc, slot)).ToList();
            if (pool.Count > 0) targets[slot] = pool[IRandom.Instance.Next(pool.Count)].PlayerId;
        }
        Logger.Info($"思い込む相手: {string.Join(", ", targets.Select(t => Utils.GetPlayerById(t)?.GetNameWithRole() ?? "-"))}", "Fanatic");
        // マッドスニッチと思い込んだ時は、タスクを終えてから赤く見る (相手だけは決めておく)
        if (BelievedRole == CustomRoles.MadSnitch && !KnowsImpostor()) return;
        ShowImpostors();
    }

    /// <summary>3 人のうち、インポスターの人数分 (1〜3 人) をランダムに赤く見せる</summary>
    private void ShowImpostors()
    {
        if (shownCount > 0) return;
        var impostors = Main.AllPlayerControls.Count(pc => pc.Is(CustomRoleTypes.Impostor));
        var count = UnityEngine.Mathf.Clamp(impostors, 1, 3);
        var chosen = targets.Where(t => t != byte.MaxValue).OrderBy(_ => IRandom.Instance.Next(int.MaxValue)).Take(count).ToList();
        foreach (var t in chosen)
        {
            NameColorManager.Add(Player.PlayerId, t, "#ff1919");
            shownCount++;
        }
        if (shownCount > 0) Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override bool OnCompleteTask()
    {
        if (OptionOmoikomi.GetBool() && BelievedRole == CustomRoles.MadSnitch && KnowsImpostor())
            ShowImpostors();
        return true;
    }

    // 死んだ人には、思い込みの役職の横に本当の役職 (盲信者) を書き足して見せる
    public override void OverrideDisplayRoleNameAsSeen(PlayerControl seer, bool isMeeting, ref TownOfHostL.Core.RoleNameView view)
    {
        seer ??= Player;
        if (seer.IsAlive() || CanSeeTrueRole() || BelievedRole == CustomRoles.NotAssigned) return;
        view.SetMainRole(Utils.GetRoleColor(BelievedRole),
            $"{Utils.GetRoleName(BelievedRole)}({Utils.ColorString(RoleInfo.RoleColor, GetString("Fanatic"))})");
    }
}
