using TownOfHostL.Core.Win;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Neutral;

public sealed class Flatfish : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Flatfish),
            player => new Flatfish(player),
            CustomRoles.Flatfish,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 93100,
            SetupOptionItem,
            "ff",
            "#C39143",
            countType: CountTypes.Crew,
            winTakeOvers: [new(WinTakeOverStage.AfterSoloWins, 220, (ref GameOverReason reason, CustomWinner team) => CheckWin(ref reason))]
        );

    static OptionItem OptionMoveTime;
    static OptionItem OptionSuicide;
    enum OptionName { FlatfishMoveTime, FlatfishSuicide }

    static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 15);
        OptionMoveTime = FloatOptionItem.Create(RoleInfo, OptionName.FlatfishMoveTime, new(0f, 30f, 0.5f), 5f, false).SetValueFormat(OptionFormat.Seconds);
        OptionSuicide = BooleanOptionItem.Create(RoleInfo, OptionName.FlatfishSuicide, false, false);
    }

    public Flatfish(PlayerControl player) : base(RoleInfo, player, () => HasTask.False) { }

    float movedTime;
    Vector2 lastPos;
    bool posInit;
    bool exposedThisTurn;

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !player.IsAlive() || !GameStates.IsInTask || GameStates.CalledMeeting) return;
        var pos = player.GetTruePosition();
        if (!posInit) { lastPos = pos; posInit = true; return; }
        var moved = Vector2.Distance(pos, lastPos) >= 0.01f;
        lastPos = pos;
        if (!moved) return;
        movedTime += Time.fixedDeltaTime;
        if (movedTime < OptionMoveTime.GetFloat()) return;
        if (OptionSuicide.GetBool())
        {
            PlayerState.GetByPlayerId(player.PlayerId).DeathReason = CustomDeathReason.Suicide;
            Kill.Suicide(player);
            return;
        }
        exposedThisTurn = true;
    }

    public override string MeetingAddMessage()
    {
        if (!exposedThisTurn || !Player.IsAlive()) return "";
        return string.Format(GetString("FlatfishExposed"), Player.ColoredName());
    }

    public override void AfterMeetingTasks()
    {
        movedTime = 0f;
        posInit = false;
        exposedThisTurn = false;
    }

    public override string GetProgressText(bool comms = false)
    {
        var left = Mathf.Max(0f, OptionMoveTime.GetFloat() - movedTime);
        return Utils.ColorString(exposedThisTurn ? Color.red : RoleInfo.RoleColor, $"({left:0.0}s)");
    }

    public static bool CheckWin(ref GameOverReason reason)
    {
        if (CustomWinnerHolder.WinnerTeam != CustomWinner.Crewmate) return false;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.GetRoleClass() is not Flatfish || !pc.IsAlive()) continue;
            if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Flatfish, pc.PlayerId))
            {
                CustomWinnerHolder.NeutralWinnerIds.Add(pc.PlayerId);
                return true;
            }
        }
        return false;
    }
}
