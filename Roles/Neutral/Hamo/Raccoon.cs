using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Core.Win;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

// 役職の元: TownOfHost-hamo (Roles/Neutral/RaccoonParent.cs・RaccoonChild.cs)
public abstract class RaccoonBase : RoleBase, IKiller, IRoomTasker
{
    protected RaccoonBase(SimpleRoleInfo info, PlayerControl player) : base(info, player, () => HasTask.False)
    {
        GrabbedTargetId = byte.MaxValue;
        InvestigatedTargetId = byte.MaxValue;
    }

    public static bool IsRaccoon(PlayerControl pc) => pc != null && (pc.Is(CustomRoles.RaccoonParent) || pc.Is(CustomRoles.RaccoonChild));

    public byte GrabbedTargetId;
    protected byte InvestigatedTargetId;
    protected bool investigateReady;

    protected abstract bool KillOnMeetingIfGrabbing { get; }
    protected abstract string ColorCode { get; }

    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;
    public abstract float CalculateKillCooldown();

    public override bool KnowsRoleOf(PlayerControl seen, bool isMeeting) => IsRaccoon(seen);

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        var target = info.AttemptTarget;
        if (!Is(info.AttemptKiller) || target == null || info.AttemptKiller == target) return;
        if (IsRaccoon(target))
        {
            info.DoKill = false;
            if (AmongUsClient.Instance.AmHost && Player.IsAlive())
            {
                MyState.DeathReason = CustomDeathReason.Suicide;
                Kill.Suicide(Player);
            }
            return;
        }
        if (GrabbedTargetId == byte.MaxValue)
        {
            info.DoKill = false;
            Grab(target);
        }
        else if (GrabbedTargetId == target.PlayerId)
        {
            ReleaseGrab();
        }
        else info.DoKill = false;
    }

    void Grab(PlayerControl target)
    {
        GrabbedTargetId = target.PlayerId;
        InvestigatedTargetId = byte.MaxValue;
        investigateReady = false;
        nextTpAt = 0f;
        lastTpPos = new(float.MaxValue, float.MaxValue);
        PlayerState.GetByPlayerId(target.PlayerId).CanUseMovingPlatform = false;
        MyState.CanUseMovingPlatform = false;
        ((IRoomTasker)this).AddRoomTaker(Player.PlayerId);
        Player.SetKillCooldown();
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    protected void ReleaseGrab(bool keepInvestigation = false)
    {
        if (GrabbedTargetId != byte.MaxValue)
        {
            var st = PlayerState.GetByPlayerId(GrabbedTargetId);
            if (st != null) st.CanUseMovingPlatform = true;
        }
        if (MyState != null) MyState.CanUseMovingPlatform = true;
        GrabbedTargetId = byte.MaxValue;
        if (!keepInvestigation)
        {
            InvestigatedTargetId = byte.MaxValue;
            investigateReady = false;
        }
        if (Player != null) Utils.NotifyRoles(SpecifySeer: Player);
    }

    public bool IsAssignRoomTask() => GrabbedTargetId != byte.MaxValue && !investigateReady;
    public void OnComplete(int completeroom)
    {
        if (GrabbedTargetId == byte.MaxValue) return;
        InvestigatedTargetId = GrabbedTargetId;
        investigateReady = true;
        ReleaseGrab(keepInvestigation: true);
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (!AmongUsClient.Instance.AmHost || GrabbedTargetId == byte.MaxValue || !KillOnMeetingIfGrabbing) return;
        var grabbed = Utils.GetPlayerById(GrabbedTargetId);
        if (grabbed == null || !grabbed.IsAlive() || !Player.IsAlive()) return;
        Kill.Attempt(Player, grabbed, realKiller: Player);
    }

    public override void OnStartMeeting()
    {
        if (!investigateReady) ReleaseGrab();
    }

    public override void AfterMeetingTasks()
    {
        if (investigateReady && GrabbedTargetId == byte.MaxValue)
        {
            investigateReady = false;
            InvestigatedTargetId = byte.MaxValue;
        }
    }

    const float TpInterval = 0.2f, TpMinMove = 0.3f;
    float nextTpAt;
    Vector2 lastTpPos = new(float.MaxValue, float.MaxValue);

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInTask || GrabbedTargetId == byte.MaxValue) return;
        var target = Utils.GetPlayerById(GrabbedTargetId);
        if (!Player.IsAlive() || target == null || !target.IsAlive() || target.Data.Disconnected)
        {
            ReleaseGrab();
            return;
        }
        if (target.MyPhysics.Animations.IsPlayingAnyLadderAnimation() || Player.MyPhysics.Animations.IsPlayingAnyLadderAnimation()) return;
        var position = (Vector2)Player.transform.position;
        if (Time.time < nextTpAt || Vector2.Distance(position, lastTpPos) < TpMinMove) return;
        nextTpAt = Time.time + TpInterval;
        lastTpPos = position;
        target.RpcSnapTo(position);
    }

    public override void OnDestroy()
    {
        if (GrabbedTargetId != byte.MaxValue) ReleaseGrab();
    }

    public override void OnPlayerDead(PlayerControl player)
    {
        if (player != null && GrabbedTargetId == player.PlayerId) ReleaseGrab();
    }
    public override void OnPlayerLeft(byte playerId)
    {
        if (GrabbedTargetId == playerId) ReleaseGrab();
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || seer.PlayerId != seen.PlayerId || !Player.IsAlive()) return "";
        string size = isForHud ? "" : "<size=60%>";
        string color = ColorCode;
        if (investigateReady && InvestigatedTargetId != byte.MaxValue)
        {
            var investigated = Utils.GetPlayerById(InvestigatedTargetId);
            var role = investigated?.GetCustomRole() ?? CustomRoles.NotAssigned;
            return $"{size}<color={color}>{string.Format(GetString("RaccoonParentLowerTextResult"), investigated?.GetRealName() ?? "?", Utils.GetRoleName(role))}</color>";
        }
        if (isForMeeting) return "";
        if (GrabbedTargetId == byte.MaxValue)
            return $"{size}<color={color}>{GetString("RaccoonParentLowerTextIdle")}</color>";
        var roomText = ((IRoomTasker)this).GetLowerText(seer, color);
        if (!string.IsNullOrEmpty(roomText)) return $"{size}{roomText}";
        var targetName = Utils.GetPlayerById(GrabbedTargetId)?.GetRealName() ?? "?";
        return $"{size}<color={color}>{string.Format(GetString("RaccoonParentLowerTextGrabbing"), targetName)}</color>";
    }

    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("RaccoonGrabButton");
        return GrabbedTargetId == byte.MaxValue;
    }
}

public sealed class RaccoonParent : RaccoonBase, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(RaccoonParent),
            player => new RaccoonParent(player),
            CustomRoles.RaccoonParent,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 77030,
            SetupOptionItem,
            "racp",
            "#a0785a",
            isDesyncImpostor: true,
            countType: CountTypes.Raccoon,
            killingFaction: new(CountTypes.Raccoon, (CustomWinner)CustomRoles.RaccoonParent, 600,
                winnerRoles: [CustomRoles.RaccoonParent, CustomRoles.RaccoonChild],
                canWin: () => Main.AllAlivePlayerControls.Any(IsRaccoon)),
            flags: RoleFlags.NeutralKiller
        );

    public RaccoonParent(PlayerControl player) : base(RoleInfo, player)
    {
        CanMakeChild = true;
        PendingChildTargetId = byte.MaxValue;
        followed = false;
        Children.Clear();
    }

    static OptionItem OptionKillCooldown;
    static OptionItem OptionKillOnMeetingIfGrabbing;
    static OptionItem OptionMakeChildCooldown;
    static OptionItem OptionChildKillCooldown;
    static OptionItem OptionChildKillOnMeetingIfGrabbing;

    enum OptionName
    {
        RaccoonParentKillOnMeetingIfGrabbing,
        RaccoonParentKillCooldownAfterEnd,
        RaccoonParentMakeChildCooldown,
        RaccoonChildKillCooldown,
        RaccoonChildKillOnMeetingIfGrabbing,
    }

    static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 1);
        OptionKillOnMeetingIfGrabbing = BooleanOptionItem.Create(RoleInfo, OptionName.RaccoonParentKillOnMeetingIfGrabbing, false, false);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.RaccoonParentKillCooldownAfterEnd, new(0f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionMakeChildCooldown = FloatOptionItem.Create(RoleInfo, OptionName.RaccoonParentMakeChildCooldown, new(0f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionChildKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.RaccoonChildKillCooldown, new(0f, 180f, 0.5f), 35f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionChildKillOnMeetingIfGrabbing = BooleanOptionItem.Create(RoleInfo, OptionName.RaccoonChildKillOnMeetingIfGrabbing, false, false);
        TownOfHostL.Modules.ArtStyles.AddMark(RoleInfo);
    }

    public static float ChildKillCooldown => OptionChildKillCooldown?.GetFloat() ?? 35f;
    public static bool ChildKillOnMeetingIfGrabbing => OptionChildKillOnMeetingIfGrabbing?.GetBool() ?? false;

    bool CanMakeChild;
    byte PendingChildTargetId;
    readonly List<byte> Children = new(2);
    bool followed;

    protected override bool KillOnMeetingIfGrabbing => OptionKillOnMeetingIfGrabbing.GetBool();
    protected override string ColorCode => RoleInfo.RoleColorCode;

    public override float CalculateKillCooldown() => OptionKillCooldown.GetFloat();
    public override RoleTypes? AfterMeetingRole => CanMakeChild ? RoleTypes.Phantom : RoleTypes.Impostor;

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = CanMakeChild ? OptionMakeChildCooldown.GetFloat() : 200f;
    }

    public override bool CanUseAbilityButton() => CanMakeChild;
    bool IUsePhantomButton.IsPhantomRole => CanMakeChild;
    bool IUsePhantomButton.IsresetAfterKill => false;
    public override string GetAbilityButtonText() => GetString("RaccoonParentMakeChild");

    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || !CanMakeChild) return;
        var target = Player.GetKillTarget(true);
        if (target == null || !target.IsAlive() || IsRaccoon(target) || target.Is(CustomRoles.GM))
        {
            ResetCooldown = false;
            return;
        }
        if (Crewmate.Walkure.TryRejectRoleChange(Player, target, Crewmate.Walkure.RoleChangeSource.Jackal)) return;
        CanMakeChild = false;
        PendingChildTargetId = target.PlayerId;
        Utils.AddGameLog("RaccoonParent", string.Format(GetString("log.RaccoonParentMakeChild"), target.ColoredName()));
        Logger.Info($"{target.GetNameWithRole().RemoveHtmlTags()} を次の会議の終わりにアライグマの子にする", "Raccoon");
        Player.MarkDirtySettings();
    }

    public override void AfterMeetingTasks()
    {
        base.AfterMeetingTasks();
        if (!AmongUsClient.Instance.AmHost || PendingChildTargetId == byte.MaxValue) return;
        var target = Utils.GetPlayerById(PendingChildTargetId);
        PendingChildTargetId = byte.MaxValue;
        if (!Player.IsAlive() || target == null || !target.IsAlive() || target.Data.Disconnected) return;
        Logger.Info($"Create RaccoonChild:{target.name} ({target.GetCustomRole().Key()}=>{CustomRoles.RaccoonChild.Key()})", "Raccoon");
        target.RpcSetCustomRole(CustomRoles.RaccoonChild);
        RoleView.ApplyBasisChange(target);
        Children.Add(target.PlayerId);
        PlayerGameOptionsSender.SetDirty(Player.PlayerId);
        PlayerGameOptionsSender.SetDirty(target.PlayerId);
        Utils.NotifyRoles();
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (AmongUsClient.Instance.AmHost && !Player.IsAlive())
        {
            if (followed) return;
            followed = true;
            ReleaseGrab();
            foreach (var id in Children.ToArray())
            {
                var child = Utils.GetPlayerById(id);
                if (child == null || !child.IsAlive() || !child.Is(CustomRoles.RaccoonChild)) continue;
                PlayerState.GetByPlayerId(child.PlayerId).DeathReason = CustomDeathReason.FollowingSuicide;
                child.SetRealKiller(Player);
                if (GameStates.IsMeeting) child.RpcExileV3(CustomDeathReason.FollowingSuicide);
                else Kill.Suicide(child);
                Logger.Info($"{child.GetNameWithRole().RemoveHtmlTags()} は親のアライグマの後を追った", "Raccoon");
            }
            Children.Clear();
            return;
        }
        base.OnFixedUpdate(player);
    }
}

public sealed class RaccoonChild : RaccoonBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(RaccoonChild),
            player => new RaccoonChild(player),
            CustomRoles.RaccoonChild,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 77060,
            SetupOptionItem,
            "racc",
            "#c9a27a",
            isDesyncImpostor: true,
            countType: CountTypes.Raccoon,
            introTeam: CustomRoles.RaccoonParent,
            flags: RoleFlags.NeutralKiller
        );

    public RaccoonChild(PlayerControl player) : base(RoleInfo, player) { }

    static void SetupOptionItem()
    {
        if (Options.CustomRoleSpawnChances.TryGetValue(CustomRoles.RaccoonChild, out var spawn))
            spawn.SetGameMode(CustomGameMode.HideMenu);
    }

    protected override bool KillOnMeetingIfGrabbing => RaccoonParent.ChildKillOnMeetingIfGrabbing;
    protected override string ColorCode => RoleInfo.RoleColorCode;
    public override float CalculateKillCooldown() => RaccoonParent.ChildKillCooldown;
}
