using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Core.Win;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

// メロス: 仲間のために走り続ける。決めた秒数止まると自殺する。タスクは配られない。
// 生きたまま試合が終わると、インポスターの勝ちでもクルーが乗っ取る。始まった時にメロスがいることを全員に知らせる (設定)。
public sealed class Melos : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Melos),
            player => new Melos(player),
            CustomRoles.Melos,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewL + 300,
            SetupOptionItem,
            "mel",
            "#e8b04b",
            winTakeOvers: [new(WinTakeOverStage.BaseTeamWin, 90, (ref GameOverReason reason, CustomWinner team) => team == CustomWinner.Impostor && TakeOver(ref reason))]
        );

    public Melos(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.False)
    {
        stopLimit = OptionStopLimit.GetInt();
        if (OptionAnnounce.GetBool()) Holdings.Subscribe(CustomRoleManager.LowerOthers, GetLowerOthers);
    }

    private static OptionItem OptionStopLimit;
    private static OptionItem OptionAnnounce;
    private enum OptionName
    {
        MelosStopLimit,
        MelosAnnounce,
    }

    private static int stopLimit;
    private Vector2 lastPos;
    private float stopped;
    private float announceUntil;
    private bool running;
    // 湧いた後に動き出すまでの猶予
    private const float SpawnGrace = 3f;

    private static void SetupOptionItem()
    {
        OptionStopLimit = IntegerOptionItem.Create(RoleInfo, OptionName.MelosStopLimit, new(0, 255, 1), 3, false)
            .SetValueFormat(OptionFormat.Seconds).SetZeroNotation(OptionZeroNotation.Infinity);
        OptionAnnounce = BooleanOptionItem.Create(RoleInfo, OptionName.MelosAnnounce, false, false);
    }

    public override void OnIntroEnd()
    {
        announceUntil = Time.time + 10f;
        if (OptionAnnounce.GetBool()) Utils.NotifyRoles();
    }

    public override void OnStartMeeting() => running = false;
    // エアシップは湧く所を選んだ後に呼ばれる (選んでいる間は動けないので数えない)
    public override void OnSpawn(bool initialState = false)
    {
        running = true;
        stopped = -SpawnGrace;
        lastPos = Player.transform.position;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !running || stopLimit <= 0 || !Player.IsAlive() || !GameStates.IsInTask || GameStates.Intro || GameStates.CalledMeeting) return;
        if (announceUntil > 0f && Time.time >= announceUntil)
        {
            announceUntil = 0f;
            if (OptionAnnounce.GetBool()) Utils.NotifyRoles();
        }
        // 梯子・ぬーん・ジップラインの間は止まったと数えない
        if (TownOfHostL.Roles.Neutral.Tuna.IsUsingMovingPlatform(Player)) { stopped = Mathf.Min(stopped, 0f); lastPos = Player.transform.position; return; }
        Vector2 pos = Player.transform.position;
        if (Vector2.Distance(pos, lastPos) > 0.01f)
        {
            lastPos = pos;
            stopped = 0f;
            return;
        }
        stopped += Time.fixedDeltaTime;
        if (stopped < stopLimit) return;
        running = false;
        MyState.DeathReason = CustomDeathReason.Suicide;
        Player.SetRealKiller(Player);
        Kill.Suicide(Player);
        Logger.Info($"{Player.GetNameWithRole()} は止まったので自殺した", nameof(Melos));
    }

    private string GetLowerOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting, bool isForHud)
    {
        seen ??= seer;
        if (isForMeeting || seer != seen || announceUntil <= 0f || Time.time >= announceUntil) return "";
        return Utils.ColorString(RoleInfo.RoleColor, GetString("MelosAnnounceText"));
    }

    // インポスターの勝ちを、生きているメロスがクルーの勝ちに変える
    private static bool TakeOver(ref GameOverReason reason)
    {
        if (!Main.AllAlivePlayerControls.Any(pc => pc.GetRoleClass() is Melos)) return false;
        CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Crewmate);
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            if (!pc.Is(CustomRoleTypes.Crewmate) || !TownOfHostL.Core.PlayerTraits.WinsWithBaseTeam(pc)) continue;
            CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
        }
        reason = GameOverReason.CrewmatesByVote;
        Logger.Info("メロスが生きているので、クルーが勝ちを乗っ取った", nameof(Melos));
        return true;
    }
}
