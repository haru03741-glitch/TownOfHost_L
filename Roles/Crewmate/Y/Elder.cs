using System.Linq;
using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;
public sealed class Elder : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
         SimpleRoleInfo.Create(
            typeof(Elder),
            player => new Elder(player),
            CustomRoles.Elder,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewY + 1900,
            SetupOptionItem,
            "長老",
            "#2B6442"
        );
    public Elder(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        DiaInLife = OptionDiaInLife.GetBool();
        Lifetime = OptionLifetime.GetFloat();
        TimeMoveMeeting = OptionTimeMoveMeeting.GetBool();
    }

    private static OptionItem OptionDiaInLife;
    private static OptionItem OptionLifetime;
    private static OptionItem OptionTimeMoveMeeting;
    private bool IsUseGuard;
    private static bool DiaInLife;
    private float Lifetime;
    private static bool TimeMoveMeeting;

    enum OptionName
    {
        ElderDiaInLife,
        ElderLifetime,
        ElderTimeMoveMeeting,
    }
    private static void SetupOptionItem()
    {
        OptionDiaInLife = BooleanOptionItem.Create(RoleInfo, OptionName.ElderDiaInLife, false, false);
        OptionLifetime = FloatOptionItem.Create(RoleInfo, OptionName.ElderLifetime, new(5f, 1800f, 5f), 900f, false, OptionDiaInLife)
                .SetValueFormat(OptionFormat.Seconds);
        OptionTimeMoveMeeting = BooleanOptionItem.Create(RoleInfo, OptionName.ElderTimeMoveMeeting, false, false, OptionDiaInLife);
    }

    public override void Add()
    {
        IsUseGuard = false;
    }

    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        (var killer, var target) = info.AttemptTuple;
        if (killer.GetCustomRole().IsDirectKillRole()) return true;

        if (IsTaskFinished)
        {
            PlayerState.GetByPlayerId(killer.PlayerId).DeathReason = CustomDeathReason.CounterAttack;
            Kill.Force(target, killer);
            return true;
        }

        if (!IsUseGuard)
        {
            info.CanKill = false;
            IsUseGuard = true;
            killer.RpcProtectedMurderPlayer(target);
            killer.SetKillCooldown();
            return true;
        }

        ChangeRole();
        return true;
    }
    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (Utils.GetPlayerInfoById(Player.PlayerId) != exiled) return;
        if (PlayerState.GetByPlayerId(Player.PlayerId).GetTaskState().IsTaskFinished) return;

        _ = new LateTask(() => ChangeRole(), 0.5f, "ElderChangeRoleByExile");
    }
    public override void OnAfterMeetingDeath(CustomDeathReason reason)
    {
        if (MyState.GetTaskState().IsTaskFinished) return;

        ChangeRole();
    }
    bool senilityStarted;
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!DiaInLife || !Player.IsAlive() || senilityStarted) return;
        if (!GameStates.IsInTask && !TimeMoveMeeting) return;
        if (GameStates.Intro) return;

        Lifetime -= Time.fixedDeltaTime;

        if (Lifetime <= 0f)
        {
            MyState.DeathReason = CustomDeathReason.Senility;
            senilityStarted = Kill.Suicide(Player);
            if (!senilityStarted) return;
            if (!IsTaskFinished) {
                ChangeRole();
            }
        }
    }

    public static void ChangeRole()
    {
        var crewPlayers = Main.AllAlivePlayerControls.Where(player => player.Is(CustomRoleTypes.Crewmate));
        foreach (var player in crewPlayers)
        {
            player.RpcSetCustomRole(CustomRoles.Crewmate);
        }
        Utils.NotifyRoles(ForceLoop: true);
        Utils.MarkEveryoneDirtySettings();
    }
}