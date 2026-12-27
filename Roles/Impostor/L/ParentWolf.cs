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

    public static bool BlocksTeamChat(PlayerControl pc)
        => pc != null && pc.GetRoleClass() is ParentWolf && OptionCanUseTeamChat?.GetBool() != true;

    private static readonly Dictionary<byte, byte> pairs = new();
    [Attributes.GameModuleInitializer]
    public static void InitPairs() => pairs.Clear();

    private static void MakePairs()
    {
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
    public static bool IsPair(PlayerControl parent, PlayerControl child)
    {
        if (parent == null || child == null) return false;
        MakePairs();
        return pairs.TryGetValue(parent.PlayerId, out var id) && id == child.PlayerId;
    }

    private PlayerControl Child => Main.AllPlayerControls.FirstOrDefault(pc => pc.GetRoleClass() is ChildWolf && IsPair(Player, pc));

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
        return isForMeeting ? $"<size=60%>{text}</size>" : text;
    }
}
