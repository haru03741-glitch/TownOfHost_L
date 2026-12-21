using System;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Impostor;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Madmate;

// 子狼: 親狼と組みで出るマッドメイト (ふつうには出ない)。親狼とお互いに見える。
// 親狼が死んだターンの会議の後にタスクが配られ、全部終えるとキルの能力を得る (インポスターも含め誰でもキルできる)。
// 親狼が決めた回数子育てしないまま死んだ時は、キルの能力を得られない。
public sealed class ChildWolf : RoleBase, IKiller, IKillFlashSeeable, IDeathReasonSeeable
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(ChildWolf),
            player => new ChildWolf(player),
            CustomRoles.ChildWolf,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.MadL + 0,
            null,
            "cwf",
            "#a94444",
            isDesyncImpostor: true,
            introSound: () => GetIntroSound(RoleTypes.Impostor),
            flags: RoleFlags.DontShowOption,
            taskCount: pc => TaskData
        );

    public ChildWolf(PlayerControl player)
    : base(RoleInfo, player, () => GrowingIds.Contains(player.PlayerId) ? HasTask.ForRecompute : HasTask.False)
    {
        killsLeft = OptionKillCount?.GetInt() ?? 2;
        growing = false;
        canKill = false;
        noAbility = false;
        Holdings.Subscribe(CustomRoleManager.OnPlayerDeadOthers, OnPlayerDeadOthers);
    }

    private static OptionItem OptionTasks;
    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionKillCount;
    private enum OptionName
    {
        ChildWolfTasks,
        ChildWolfKillCooldown,
        ChildWolfKillCount,
    }

    // タスクを配られた子狼 (配られるまではタスクを持たない)
    private static readonly System.Collections.Generic.HashSet<byte> GrowingIds = new();
    [Attributes.GameModuleInitializer]
    public static void Init() => GrowingIds.Clear();

    // 親狼が死んで、次の会議の後にタスクを配る
    private bool parentDied;
    private bool growing;
    private bool canKill;
    private bool noAbility;
    private bool cooldownOnSpawn;
    private int killsLeft;

    /// <summary>親狼の設定の中に、子狼の設定を作る</summary>
    public static void SetupChildOptions(SimpleRoleInfo roleInfo)
    {
        OptionTasks = IntegerOptionItem.Create(roleInfo, OptionName.ChildWolfTasks, new(0, 99, 1), 6, false).KeepRule()
            .SetValueFormat(OptionFormat.Pieces);
        OptionKillCooldown = FloatOptionItem.Create(roleInfo, OptionName.ChildWolfKillCooldown, new(0f, 180f, 1f), 45f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionKillCount = IntegerOptionItem.Create(roleInfo, OptionName.ChildWolfKillCount, new(0, 15, 1), 2, false)
            .SetValueFormat(OptionFormat.Times);
    }

    private static (bool, int, int) TaskData
    {
        get
        {
            var n = OptionTasks?.GetInt() ?? 6;
            var shortCap = Main.NormalOptions?.NumShortTasks ?? n;
            var shorts = Math.Min(n, shortCap);
            return (false, n - shorts, shorts);
        }
    }

    public bool CheckKillFlash(MurderInfo info) => Options.MadmateCanSeeKillFlash.GetBool();
    public bool CheckSeeDeathReason(PlayerControl seen) => Options.MadmateCanSeeDeathReason.GetBool();
    public override CustomRoles TellResults(PlayerControl player) => Options.MadTellOpt();

    public override bool KnowsRoleOf(PlayerControl seen, bool isMeeting) => seen.GetRoleClass() is ParentWolf && ParentWolf.IsPair(seen, Player);

    public bool CanKill => canKill && killsLeft > 0;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;
    public float CalculateKillCooldown() => OptionKillCooldown?.GetFloat() ?? 45f;
    public override RoleTypes? AfterMeetingRole => CanKill ? RoleTypes.Impostor : RoleTypes.Crewmate;

    public override bool CanTask() => growing && !canKill;

    private void OnPlayerDeadOthers(byte deadId, CustomDeathReason reason)
    {
        if (!AmongUsClient.Instance.AmHost || parentDied) return;
        var dead = Utils.GetPlayerById(deadId);
        if (dead?.GetRoleClass() is not ParentWolf parent || !ParentWolf.IsPair(dead, Player)) return;
        ParentGone(parent.Raised, "親狼が死んだ");
    }

    /// <summary>組の親狼がいなくなった (死んだ・役職が外れた)。次の会議の後から育ち始める</summary>
    public void ParentGone(int raised, string why)
    {
        if (!AmongUsClient.Instance.AmHost || parentDied) return;
        parentDied = true;
        // 子育てが足りないまま親がいなくなった
        noAbility = raised < ParentWolf.RaisesNeeded;
        Logger.Info($"{why} (子育て {raised}/{ParentWolf.RaisesNeeded})", nameof(ChildWolf));
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost || !parentDied || growing || !Player.IsAlive()) return;
        growing = true;
        if (noAbility) return;
        GrowingIds.Add(Player.PlayerId);

        if ((OptionTasks?.GetInt() ?? 6) <= 0)
        {
            cooldownOnSpawn = true;
            Awaken();
            return;
        }
        // タスクを配る (RpcSetTasks で、役職のタスク数で配り直される)
        var state = MyTaskState;
        var (_, l, s) = TaskData;
        state.AllTasksCount = l + s;
        state.CompletedTasksCount = 0;
        Player.Data.RpcSetTasks(Array.Empty<byte>());
        Player.SyncSettings();
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override bool OnCompleteTask()
    {
        if (growing && !canKill && !noAbility && MyTaskState.IsTaskFinished) Awaken();
        return true;
    }

    // 会議明けに (タスク 0 で) キルの能力を得た時のキルクールは、湧いた後に入れる (追放の演出の前に入れても、演出の後に戻る)
    public override void OnSpawn(bool initialState = false)
    {
        if (!cooldownOnSpawn) return;
        cooldownOnSpawn = false;
        _ = After(() => { if (CanKill && Player.IsAlive() && GameStates.IsInTask) Player.SetKillCooldown(); }, 2f, "ChildWolf KillCooldown");
    }

    private void Awaken()
    {
        canKill = true;
        Logger.Info($"{Player.GetNameWithRole()} がキルの能力を得た", nameof(ChildWolf));
        Player.ResetKillCooldown();
        if (GameStates.IsInTask) RoleView.SendIfChanged(Player, Player, RoleTypes.Impostor);
        Player.SyncSettings();
        Player.SetKillCooldown();
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (info.IsSuicide) return;
        killsLeft--;
        if (killsLeft <= 0 && GameStates.IsInTask) RoleView.SendIfChanged(Player, Player, RoleTypes.Crewmate);
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override int? UsesRemaining => canKill ? killsLeft : null;
    public override string GetProgressText(bool comms = false)
    {
        if (!canKill) return "";
        return Utils.ColorString(killsLeft > 0 ? RoleInfo.RoleColor : Color.gray, $"({killsLeft})");
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen) || !parentDied || !noAbility) return "";
        return Utils.ColorString(Color.gray, GetString("ChildWolfNoAbility"));
    }
}
