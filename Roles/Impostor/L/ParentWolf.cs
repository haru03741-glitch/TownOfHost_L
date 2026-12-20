using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Madmate;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

// 親狼: 子狼 (マッドメイト) と組みで出る。お互いに見える。子狼が死ぬと後追いする (親狼が死んでも子狼は死なない)。
// 子育て: 子狼の近くでファントムのボタンを押す (1 ターン 1 回)。決めたターンの間子育てしないと、ターンの終わりに自殺する。
// 決めた回数子育てしないまま親狼が死ぬと、子狼はキルの能力を得られない。仲間には「親狼」として見え、秘匿チャットを使えない (設定)。
public sealed class ParentWolf : RoleBase, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(ParentWolf),
            player => new ParentWolf(player),
            CustomRoles.ParentWolf,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpL + 900,
            SetupOptionItem,
            "pwf",
            assignInfo: new RoleAssignInfo(CustomRoles.ParentWolf, CustomRoleTypes.Impostor)
            {
                AssignUnitRoles = [CustomRoles.ParentWolf, CustomRoles.ChildWolf]
            }
        );

    public ParentWolf(PlayerControl player)
    : base(RoleInfo, player)
    {
        killCooldown = OptionKillCooldown.GetFloat();
        cooldown = OptionCooldown.GetFloat();
        turnsLeft = OptionDeathTurns.GetInt();
        Holdings.Subscribe(CustomRoleManager.OnPlayerDeadOthers, OnPlayerDeadOthers);
    }

    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionCooldown;
    private static OptionItem OptionDeathTurns;
    private static OptionItem OptionExtendTurns;
    private static OptionItem OptionRaisesNeeded;
    private static OptionItem OptionNotify;
    private static OptionItem OptionCanUseTeamChat;
    private enum OptionName
    {
        ParentWolfDeathTurns,
        ParentWolfExtendTurns,
        ParentWolfRaisesNeeded,
        ParentWolfNotify,
        ParentWolfCanUseTeamChat,
    }

    private static float killCooldown;
    private static float cooldown;
    public static int RaisesNeeded => OptionRaisesNeeded?.GetInt() ?? 4;

    private int turnsLeft;
    private bool raisedThisTurn;
    private bool announceRaise;
    public int Raised { get; private set; }

    private const float RaiseRange = 2f;

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 1f), 40f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0f, 255f, 1f), 35f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionDeathTurns = IntegerOptionItem.Create(RoleInfo, OptionName.ParentWolfDeathTurns, new(0, 99, 1), 3, false)
            .SetValueFormat(OptionFormat.Turns).SetZeroNotation(OptionZeroNotation.Infinity);
        OptionExtendTurns = IntegerOptionItem.Create(RoleInfo, OptionName.ParentWolfExtendTurns, new(0, 99, 1), 2, false)
            .SetValueFormat(OptionFormat.Turns);
        OptionRaisesNeeded = IntegerOptionItem.Create(RoleInfo, OptionName.ParentWolfRaisesNeeded, new(0, 99, 1), 4, false)
            .SetValueFormat(OptionFormat.Times);
        OptionNotify = BooleanOptionItem.Create(RoleInfo, OptionName.ParentWolfNotify, true, false);
        OptionCanUseTeamChat = BooleanOptionItem.Create(RoleInfo, OptionName.ParentWolfCanUseTeamChat, false, false);
        ChildWolf.SetupChildOptions(RoleInfo);
    }

    /// <summary>インポスターの秘匿チャットを使えない親狼か</summary>
    public static bool BlocksTeamChat(PlayerControl pc)
        => pc != null && pc.GetRoleClass() is ParentWolf && OptionCanUseTeamChat?.GetBool() != true;

    // 親狼と子狼の組 (親 → 子)
    private static readonly Dictionary<byte, byte> pairs = new();
    [Attributes.GameModuleInitializer]
    public static void InitPairs() => pairs.Clear();

    /// <summary>組の相手がまだ決まっていない親狼と子狼を 1 対 1 で結ぶ</summary>
    private static void MakePairs()
    {
        // 途中で別の役職になった人の組は解く (抜けた人・死んだ人の組は残す)
        foreach (var (parentId, childId) in pairs.ToArray())
            if (Utils.GetPlayerById(parentId)?.GetRoleClass() is not (null or ParentWolf)
                || Utils.GetPlayerById(childId)?.GetRoleClass() is not (null or ChildWolf)) pairs.Remove(parentId);
        foreach (var parent in Main.AllPlayerControls)
        {
            if (parent.GetRoleClass() is not ParentWolf || pairs.ContainsKey(parent.PlayerId)) continue;
            var child = Main.AllPlayerControls.FirstOrDefault(pc => pc.GetRoleClass() is ChildWolf && !pairs.ContainsValue(pc.PlayerId));
            if (child == null) return;
            pairs[parent.PlayerId] = child.PlayerId;
            Logger.Info($"{parent.GetNameWithRole()} の子狼は {child.GetNameWithRole()}", nameof(ParentWolf));
        }
    }
    /// <summary>組の親狼と子狼か</summary>
    public static bool IsPair(PlayerControl parent, PlayerControl child)
    {
        if (parent == null || child == null) return false;
        MakePairs();
        return pairs.TryGetValue(parent.PlayerId, out var id) && id == child.PlayerId;
    }

    private PlayerControl Child => Main.AllPlayerControls.FirstOrDefault(pc => pc.GetRoleClass() is ChildWolf && IsPair(Player, pc));

    // 死なずに役職だけ外れた時も、組の子狼には親がいなくなったのと同じに伝える (伝えないと子狼が育たないまま残る)
    public override void OnDestroy()
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.InGame || GameEndChecker.EndingStarted || Player == null || !Player.IsAlive()) return;
        if (!pairs.TryGetValue(Player.PlayerId, out var childId)) return;
        if (Utils.GetPlayerById(childId)?.GetRoleClass() is ChildWolf child) child.ParentGone(Raised, "親狼の役職が外れた");
    }

    public float CalculateKillCooldown() => killCooldown;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = cooldown;
        AURoleOptions.PhantomDuration = 1f;
    }
    public override string GetAbilityButtonText() => GetString("ParentWolfButtonText");

    public override bool KnowsRoleOf(PlayerControl seen, bool isMeeting) => seen.GetRoleClass() is ChildWolf && IsPair(Player, seen);

    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        // 押しても、キルボタンのクールは変えない
        AdjustKillCooldown = true;
        var child = Child;
        if (raisedThisTurn || child == null || !child.IsAlive()
            || Vector2.Distance(Player.transform.position, child.transform.position) > RaiseRange)
        {
            ResetCooldown = false;
            return;
        }
        raisedThisTurn = true;
        announceRaise = OptionNotify.GetBool();
        Raised++;
        turnsLeft += OptionExtendTurns.GetInt();
        Logger.Info($"{Player.GetNameWithRole()} が子育てした ({Raised} 回)", nameof(ParentWolf));
        Utils.NotifyRoles(SpecifySeer: Player);
        Utils.NotifyRoles(SpecifySeer: child);
    }

    public override void OnStartMeeting()
    {
        if (!Player.IsAlive()) return;
        // ターンの終わり
        if (!raisedThisTurn) turnsLeft--;
        raisedThisTurn = false;
        if (turnsLeft <= 0 && OptionDeathTurns.GetInt() > 0)
        {
            MyState.DeathReason = CustomDeathReason.Suicide;
            Player.SetRealKiller(Player);
            MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Suicide, Player.PlayerId);
            Logger.Info($"{Player.GetNameWithRole()} は子育てしなかったので自殺する", nameof(ParentWolf));
        }
    }

    public override string MeetingAddMessage()
    {
        if (!announceRaise) return "";
        announceRaise = false;
        return GetString("ParentWolfRaisedNotice");
    }

    // 組の子狼が死ぬと後追い
    private void OnPlayerDeadOthers(byte deadId, CustomDeathReason reason)
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return;
        var dead = Utils.GetPlayerById(deadId);
        if (dead?.GetRoleClass() is not ChildWolf || !IsPair(Player, dead)) return;
        MyState.DeathReason = CustomDeathReason.FollowingSuicide;
        Player.SetRealKiller(Player);
        if (GameStates.IsMeeting) Player.RpcExileV3(CustomDeathReason.FollowingSuicide);
        else Kill.Suicide(Player);
    }

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(RoleInfo.RoleColor, $"({Raised}/{RaisesNeeded})");

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || !Is(seen) || !Player.IsAlive() || OptionDeathTurns.GetInt() <= 0) return "";
        var text = Utils.ColorString(raisedThisTurn ? Color.gray : RoleInfo.RoleColor, string.Format(GetString("ParentWolfTurnsLeft"), turnsLeft));
        // 会議の名札からはみ出さないように
        return isForMeeting ? $"<size=60%>{text}</size>" : text;
    }
}
