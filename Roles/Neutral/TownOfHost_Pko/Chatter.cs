using TownOfHostL.Core.Win;
using AmongUs.GameOptions;
using HarmonyLib;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Neutral;

public sealed class Chatter : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Chatter),
            player => new Chatter(player),
            CustomRoles.Chatter,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 50600,
            SetupOptionItem,
            "ct",
            "#FF66B2",
            winTakeOvers: [new(WinTakeOverStage.AfterSoloWins, 320, (ref GameOverReason reason, CustomWinner team) => CheckWin(ref reason))]
        );

    public Chatter(PlayerControl player) : base(RoleInfo, player, () => HasTask.False)
    {
        ChatTimeLimit = OptionChatTimeLimit.GetFloat();
        timeSinceLastChat = 0f;
        meetingActiveTimer = 0f;
    }

    static OptionItem OptionChatTimeLimit;
    static float ChatTimeLimit;

    public float timeSinceLastChat;
    public float meetingActiveTimer;

    static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 15);

        OptionChatTimeLimit = FloatOptionItem.Create(RoleInfo, "ChatterTimeLimit", new(5f, 120f, 2.5f), 20f, false)
            .SetValueFormat(OptionFormat.Seconds);
    }

    protected override void OnChat()
    {
        if (!GameStates.IsMeeting) return;
        timeSinceLastChat = 0f;
        Utils.NotifyRoles();
    }

    public override void OnStartMeeting()
    {
        timeSinceLastChat = 0f;
        meetingActiveTimer = 0f;
    }


    protected override void OnMeetingUpdate(MeetingHud meeting)
    {
        if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
        if (!GameStates.IsInGame || !GameStates.IsMeeting) return;
        if (Player == null || !Player || Player.Data == null || Player.Data.Disconnected) return;
        if (!Player.IsAlive()) return;
        if ((int)meeting.state >= 3) return;

        meetingActiveTimer += Time.deltaTime;
        if (meetingActiveTimer <= 10f) return;

        timeSinceLastChat += Time.deltaTime;
        if (timeSinceLastChat < ChatTimeLimit) return;

        var chatterId = Player.PlayerId;
        timeSinceLastChat = -9999f;

        Utils.SendMessage(
            string.Format(GetString("Chatter.Fainted"), Player.ColoredName()),
            title: GetString("MSKillTitle"));

        _ = new LateTask(() =>
        {
            if (!GameStates.IsInGame || !GameStates.IsMeeting || AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost)
                return;

            var chatter = Utils.GetPlayerById(chatterId);
            if (chatter == null || !chatter || chatter.Data == null || chatter.Data.Disconnected || !chatter.IsAlive())
                return;

            var playerState = PlayerState.GetByPlayerId(chatterId);
            if (playerState == null || playerState.IsDead) return;

            playerState.DeathReason = CustomDeathReason.Suicide;
            chatter.SetRealKiller(chatter);
            MeetingVoteManager.ResetVoteManager(chatterId);

            if (!chatter.IsModClient() && !chatter.AmOwner) chatter.RpcMeetingKill(chatter);
            CustomRoleManager.OnMurderPlayer(chatter, chatter);

        }, Main.LagTime, "ChatterKill");

        Utils.AddGameLog("Chatter", string.Format(GetString("Chatter.LogDeath"), Player.ColoredName()));
    }

    public static bool CheckWin(ref GameOverReason reason)
    {
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.GetRoleClass() is not Chatter) continue;
            if (!pc.IsAlive()) continue;

            if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Chatter, pc.PlayerId))
            {
                CustomWinnerHolder.NeutralWinnerIds.Add(pc.PlayerId);
                reason = GameOverReason.ImpostorsByKill;
                return true;
            }
        }
        return false;
    }
}

