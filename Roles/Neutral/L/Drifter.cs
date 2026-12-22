using System.Collections.Generic;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

// 漂流者: 決まった間隔で、マップのどこかのベントの所へ流される (少し前に名前の下で知らせる)。
// 違う部屋を決めた数だけまわると、勝ちの条件がそろう (生き残って勝った陣営に相乗り / その場で単独勝利)。
// 設定で、キルされそうになった時に流されて逃げられる。
public sealed class Drifter : RoleBase, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Drifter),
            player => new Drifter(player),
            CustomRoles.Drifter,
            () => OptionCanVent?.GetBool() == true ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuL + 500,
            SetupOptionItem,
            "dft",
            "#4fa3c7"
        );

    public Drifter(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.False)
    {
        timer = OptionFirstDrift.GetFloat();
        dodgesLeft = OptionDodges.GetInt();
    }

    private static OptionItem OptionInterval;
    private static OptionItem OptionFirstDrift;
    private static OptionItem OptionWarn;
    private static OptionItem OptionRoomsNeeded;
    private static OptionItem OptionCountDriftRoom;
    private static OptionItem OptionCanVent;
    private static OptionItem OptionVentCooldown;
    private static OptionItem OptionDodges;
    private static OptionItem OptionResetAfterMeeting;
    private static OptionItem OptionWinMode;
    private static OptionItem OptionLooksCrew;
    private static OptionItem OptionSplash;

    private enum OptionName
    {
        DrifterInterval,
        DrifterFirstDrift,
        DrifterWarn,
        DrifterRoomsNeeded,
        DrifterCountDriftRoom,
        DrifterDodges,
        DrifterResetAfterMeeting,
        DrifterWinMode,
        DrifterLooksCrew,
        DrifterSplash,
    }

    private static readonly string[] WinModes = { "DrifterWinMode.Share", "DrifterWinMode.Solo" };
    private const int WinShare = 0, WinSolo = 1;

    private static void SetupOptionItem()
    {
        OptionInterval = FloatOptionItem.Create(RoleInfo, OptionName.DrifterInterval, new(10f, 180f, 5f), 40f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionFirstDrift = FloatOptionItem.Create(RoleInfo, OptionName.DrifterFirstDrift, new(5f, 180f, 5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionWarn = FloatOptionItem.Create(RoleInfo, OptionName.DrifterWarn, new(0f, 15f, 1f), 5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionRoomsNeeded = IntegerOptionItem.Create(RoleInfo, OptionName.DrifterRoomsNeeded, new(1, 15, 1), 6, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionCountDriftRoom = BooleanOptionItem.Create(RoleInfo, OptionName.DrifterCountDriftRoom, false, false);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        OptionVentCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.VentCooldown, new(0f, 60f, 2.5f), 20f, false, OptionCanVent)
            .SetValueFormat(OptionFormat.Seconds);
        OptionDodges = IntegerOptionItem.Create(RoleInfo, OptionName.DrifterDodges, new(0, 5, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptionResetAfterMeeting = BooleanOptionItem.Create(RoleInfo, OptionName.DrifterResetAfterMeeting, true, false);
        OptionWinMode = StringOptionItem.Create(RoleInfo, OptionName.DrifterWinMode, WinModes, WinShare, false);
        OptionLooksCrew = BooleanOptionItem.Create(RoleInfo, OptionName.DrifterLooksCrew, true, false);
        // 流された所と流れ着いた所に水しぶきのドット絵を出す (みんなに見える)
        OptionSplash = BooleanOptionItem.Create(RoleInfo, OptionName.DrifterSplash, true, false);
        SoloWinOption.Create(RoleInfo, defo: 25);
    }

    private float timer;
    private int dodgesLeft;
    private int shownSecond = -1;
    private float roomScan;
    private readonly HashSet<SystemTypes> visited = new();
    /// <summary>流された先の部屋 (数えない設定の時、そこを出るまで数えない)。null = 無し</summary>
    private SystemTypes? blockedRoom;
    private bool justDrifted;

    private int Need => OptionRoomsNeeded.GetInt();
    private bool Done => visited.Count >= Need;

    public override CustomRoles TellResults(PlayerControl player)
        => OptionLooksCrew.GetBool() ? CustomRoles.Crewmate : CustomRoles.NotAssigned;

    public override void ApplyGameOptions(IGameOptions opt)
    {
        if (!OptionCanVent.GetBool()) return;
        AURoleOptions.EngineerCooldown = OptionVentCooldown.GetFloat();
        AURoleOptions.EngineerInVentMaxTime = 0f;
    }

    public override void OnFixedUpdate(PlayerControl _)
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInTask || !Player.IsAlive()) return;
        float dt = Time.fixedDeltaTime;

        if ((roomScan -= dt) <= 0f)
        {
            roomScan = 0.5f;
            ScanRoom();
        }

        timer -= dt;
        if (timer <= 0f)
        {
            // ベントやはしごの中では流さず、出てくるのを少し待つ
            if (Player.inVent || Player.onLadder || Player.inMovingPlat) { timer = 1f; return; }
            Drift(GetString("DrifterDrifted"));
            timer = Mathf.Max(OptionInterval.GetFloat(), 5f); // 0 を選んでも、毎フレーム流して送信をあふれさせない
            shownSecond = -1;
            return;
        }
        int sec = timer <= OptionWarn.GetFloat() ? Mathf.CeilToInt(timer) : -1;
        if (sec != shownSecond)
        {
            shownSecond = sec;
            Utils.NotifyRoles(SpecifySeer: Player);
        }
    }

    private void ScanRoom()
    {
        var room = Player.GetPlainShipRoom();
        SystemTypes? now = room == null || room.RoomId == SystemTypes.Hallway ? null : room.RoomId;
        if (justDrifted)
        {
            justDrifted = false;
            if (!OptionCountDriftRoom.GetBool()) blockedRoom = now;
        }
        if (blockedRoom != null && now != blockedRoom) blockedRoom = null;
        if (now == null || now == blockedRoom || visited.Contains(now.Value)) return;
        visited.Add(now.Value);
        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} が {now.Value} に着いた ({visited.Count}/{Need})", nameof(Drifter));
        Utils.NotifyRoles(SpecifySeer: Player);
        if (Done && OptionWinMode.GetValue() == WinSolo) WinNow();
    }

    /// <summary>ランダムなベントの所へ流す</summary>
    private bool Drift(string message)
    {
        var vents = ShipStatus.Instance?.AllVents;
        if (vents == null || vents.Length == 0) return false;
        var here = (Vector2)Player.transform.position;
        Vector2 dest = here;
        // 今いる所のすぐ近くには流さない
        for (int i = 0; i < 8; i++)
        {
            var v = vents[IRandom.Instance.Next(vents.Length)];
            dest = v.transform.position;
            if (Vector2.Distance(dest, here) > 4f) break;
        }
        if (!Player.RpcSnapTo(dest)) return false;
        if (OptionSplash.GetBool())
        {
            // 一発物は 1 秒に 1 つまでなので、流れ着いた所のしぶきは少し後に出す
            TownOfHostL.Core.RoleFx.Splash(here);
            var at = dest;
            _ = new LateTask(() => { if (GameStates.IsInTask) TownOfHostL.Core.RoleFx.Splash(at); }, 1.1f, "Drifter_Splash");
        }
        justDrifted = true;
        roomScan = 0.6f;
        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} が流された → {dest}", nameof(Drifter));
        Utils.SendMessage(message, Player.PlayerId, Utils.ColorString(RoleInfo.RoleColor, GetString("Drifter")));
        Utils.NotifyRoles(SpecifySeer: Player);
        return true;
    }

    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        if (dodgesLeft <= 0 || info.IsSuicide || !info.CanKill) return true;
        var (killer, target) = info.AppearanceTuple;
        if (!Drift(GetString("DrifterDodged"))) return true;
        dodgesLeft--;
        killer.SetKillCooldown(ForceProtect: true, target: target);
        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} は流されてキルを避けた (残り {dodgesLeft})", nameof(Drifter));
        return false;
    }

    public override void AfterMeetingTasks()
    {
        if (OptionResetAfterMeeting.GetBool()) timer = OptionInterval.GetFloat();
        shownSecond = -1;
    }

    private void WinNow()
    {
        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} が部屋をまわりきって勝った", nameof(Drifter));
        if (CustomWinnerHolder.ResetAndSetAndChWinner((CustomWinner)CustomRoles.Drifter, Player.PlayerId))
        {
            CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);
            CustomWinnerHolder.CantWinPlayerIds.Remove(Player.PlayerId);
        }
    }

    public bool CheckWin(ref CustomRoles winnerRole)
        => OptionWinMode.GetValue() == WinShare && Player.IsAlive() && Done;

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(Done ? Color.green : RoleInfo.RoleColor, $"({visited.Count}/{Need})");

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen) || !Player.IsAlive() || shownSecond < 0) return "";
        // 波の印を秒ごとに入れ替えて、揺れて見せる
        var wave = shownSecond % 2 == 0 ? "〜～〜" : "～〜～";
        var text = $"{wave} {string.Format(GetString("DrifterWarnText"), shownSecond)} {wave}";
        return isForHud ? $"<color={RoleInfo.RoleColorCode}>{text}</color>" : $"<size=60%><color={RoleInfo.RoleColorCode}>{text}</color></size>";
    }
}
