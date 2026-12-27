using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;

public sealed class Daoshi : PortedRole, IKiller, IKillFlashSeeable
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Daoshi),
            player => new Daoshi(player),
            CustomRoles.Daoshi,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 93300,
            SetupOptionItem,
            "dao",
            "#7986CB",
            isDesyncImpostor: true,
            countType: CountTypes.Crew,
            killingFaction: new(CountTypes.Daoshi, CustomWinner.Daoshi, 150, winnerRoles: [CustomRoles.Daoshi], addWinners: AddJiangshiWinners)
        );

    static OptionItem OptionKillCooldown;
    static OptionItem OptionMaxJiangshi;
    static OptionItem OptionKillFlash;
    static OptionItem OptionBodyArrow;
    static OptionItem OptionNotify;
    internal static OptionItem OptionJiangshiCooldown;
    internal static OptionItem OptionSightTime;
    static OptionItem OptionCantJiangshiOwnKill;
    enum OptionName { DaoshiMaxJiangshi, DaoshiKillFlash, DaoshiBodyArrow, DaoshiNotify, JiangshiCooldown, JiangshiSightTime, DaoshiCantJiangshiOwnKill }

    static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 1);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 1f), 40f, false).SetValueFormat(OptionFormat.Seconds);
        OptionMaxJiangshi = IntegerOptionItem.Create(RoleInfo, OptionName.DaoshiMaxJiangshi, new(0, 15, 1), 3, false).SetValueFormat(OptionFormat.Players);
        OptionKillFlash = BooleanOptionItem.Create(RoleInfo, OptionName.DaoshiKillFlash, true, false);
        OptionBodyArrow = BooleanOptionItem.Create(RoleInfo, OptionName.DaoshiBodyArrow, false, false);
        OptionNotify = BooleanOptionItem.Create(RoleInfo, OptionName.DaoshiNotify, true, false);
        OptionJiangshiCooldown = FloatOptionItem.Create(RoleInfo, OptionName.JiangshiCooldown, new(0f, 180f, 1f), 25f, false).SetValueFormat(OptionFormat.Seconds);
        OptionSightTime = FloatOptionItem.Create(RoleInfo, OptionName.JiangshiSightTime, new(0f, 999f, 1f), 3f, false).SetValueFormat(OptionFormat.Seconds);
        OptionCantJiangshiOwnKill = BooleanOptionItem.Create(RoleInfo, OptionName.DaoshiCantJiangshiOwnKill, false, false);
    }

    public Daoshi(PlayerControl player) : base(RoleInfo, player, () => HasTask.False) {
        Holdings.Subscribe(CustomRoleManager.InstantWinsOthers, CheckInstantWin);
        Holdings.Subscribe(CustomRoleManager.GameEndCountAdjustersOthers, CountJiangshi);
    }

    public static Daoshi Instance => CustomRoleManager.AllActiveRoles.Values.OfType<Daoshi>().FirstOrDefault();

    const byte WhiteColor = 7;
    bool abilityMode;
    float lastReportAttempt = -10f;
    byte lastReportTarget = byte.MaxValue;
    readonly HashSet<byte> Jiangshi = new();
    readonly Dictionary<byte, float> sight = new();
    readonly List<Vector3> bodyArrows = new();

    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;
    public bool? CheckKillFlash(MurderInfo info) => OptionKillFlash.GetBool();

    public override void Add()
    {
        if (AmongUsClient.Instance.AmHost) SetPetAction(ToggleMode);
    }

    void ToggleMode()
    {
        abilityMode = !abilityMode;
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    // ===== 白色の視界(自分にだけ、他の全員を白色に見せる) =====
    void SendColor(PlayerControl target, byte color)
    {
        if (!AmongUsClient.Instance.AmHost || target == null || target.PlayerId == Player.PlayerId) return;
        var cid = Player.GetClientId();
        if (cid == -1) return;
        if (Player.AmOwner) return; // ホスト本人の場合は見た目の変更をしない(他の人の画面に影響するため)
        var writer = AmongUsClient.Instance.StartRpcImmediately(target.NetId, (byte)RpcCalls.SetColor, SendOption.Reliable, cid);
        writer.Write(target.Data.NetId);
        writer.Write(color);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }

    void ApplyWhiteView()
    {
        foreach (var pc in Main.AllPlayerControls)
            if (pc != null && pc.PlayerId != Player.PlayerId && !sight.ContainsKey(pc.PlayerId)) SendColor(pc, WhiteColor);
    }

    public override void OnIntroEnd() => ApplyWhiteView();
    public override void AfterMeetingTasks() { sight.Clear(); ApplyWhiteView(); }
    public override void OnStartMeeting()
    {
        // 会議中は本来の色に戻す
        RestoreColors();
        foreach (var p in bodyArrows) GetArrow.Remove(Player.PlayerId, p);
        bodyArrows.Clear();
    }

    void RestoreColors()
    {
        foreach (var pc in Main.AllPlayerControls)
            if (pc != null && pc.Data != null) SendColor(pc, (byte)pc.Data.DefaultOutfit.ColorId);
    }

    public override void OnDestroy()
    {
        try
        {
            if (Player != null && AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost && AmongUsClient.Instance.AmConnected) RestoreColors();
        }
        catch (System.Exception e) { Logger.Warn($"Daoshi.OnDestroy: {e.Message}", "Daoshi"); }
    }

    public override bool GetTemporaryName(ref string name, ref bool NoMarker, bool isForMeeting, PlayerControl seer, PlayerControl seen = null)
    {
        seen ??= seer;
        if (isForMeeting || seer.PlayerId != Player.PlayerId || seen.PlayerId == Player.PlayerId || sight.ContainsKey(seen.PlayerId)) return false;
        name = "<size=0>.</size>";
        NoMarker = true;
        return true;
    }

    // ===== キョンシーの霊視 =====
    public void AddSight(byte targetId)
    {
        var target = Utils.GetPlayerById(targetId);
        if (target == null || !target.IsAlive()) return;
        sight[targetId] = Time.time + OptionSightTime.GetFloat();
        if (target.Data != null) SendColor(target, (byte)target.Data.DefaultOutfit.ColorId);
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    protected override void OnTick(float seconds)
    {
        if (sight.Count == 0) return;
        foreach (var (id, until) in sight.ToList())
        {
            if (Time.time < until) continue;
            sight.Remove(id);
            SendColor(Utils.GetPlayerById(id), WhiteColor);
            Utils.NotifyRoles(SpecifySeer: Player);
        }
    }

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        var target = info.AttemptTarget;
        if (target != null && sight.ContainsKey(target.PlayerId)) return;
        info.DoKill = false;
        Player.SetKillCooldown();
    }

    // ===== 通報: 能力モードならキョンシーにする =====
    public override bool CancelReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target, ref DontReportReason reason)
    {
        if (reporter == null || target == null) return false;
        // キョンシーにした人の死体は、ダオシー以外も含めて誰も通報できない
        if (Jiangshi.Contains(target.PlayerId)) { reason = DontReportReason.Other; return true; }
        if (reporter.PlayerId != Player.PlayerId) return false;
        if (!abilityMode) return false;
        // 素早く2回押すと通常通報
        if (lastReportTarget == target.PlayerId && Time.time - lastReportAttempt < 0.6f) return false;
        lastReportAttempt = Time.time;
        lastReportTarget = target.PlayerId;
        if (Jiangshi.Count >= OptionMaxJiangshi.GetInt()) { reason = DontReportReason.Other; return true; }
        // 設定ON: 自分がキルした人の死体はキョンシーにできない(通報もできない・知らせるだけ)
        if (OptionCantJiangshiOwnKill.GetBool() && PlayerState.GetByPlayerId(target.PlayerId)?.GetRealKiller() == Player.PlayerId)
        {
            Utils.SendMessage(GetString("Daoshi.OwnKill"), Player.PlayerId);
            reason = DontReportReason.Other;
            return true;
        }
        var pc = Utils.GetPlayerById(target.PlayerId);
        After(() =>
        {
            // 2回目の通報が来ていなければキョンシーにする
            if (pc == null || GameStates.CalledMeeting || Jiangshi.Contains(pc.PlayerId) || Time.time - lastReportAttempt < 0.55f) return;
            Jiangshi.Add(pc.PlayerId);
            // 死体が残っていると、ほかの人に通報されてしまうので消す
            Modules.DeadBodyEraser.Erase(pc.PlayerId);
            GhostAbility.Make(pc, CustomRoles.Jiangshi);
            Utils.SendMessage(GetString("JiangshiBorn"), pc.PlayerId);
            Utils.NotifyRoles(SpecifySeer: Player);
        }, 0.6f, "Daoshi.MakeJiangshi");
        reason = DontReportReason.Other;
        return true;
    }

    // ===== 死体が出たら矢印 =====
    public override void OnPlayerDead(PlayerControl dead)
    {
        if (!OptionBodyArrow.GetBool() || dead == null || !Player.IsAlive()) return;
        var p = dead.transform.position;
        bodyArrows.Add(p);
        GetArrow.Add(Player.PlayerId, p);
    }

    public override string MeetingAddMessage()
        => OptionNotify.GetBool() && Player.IsAlive() ? GetString("DaoshiExists") : "";

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || seer.PlayerId != Player.PlayerId || seen.PlayerId != Player.PlayerId) return "";
        var mode = Utils.ColorString(RoleInfo.RoleColor, GetString(abilityMode ? "DaoshiModeAbility" : "DaoshiModeReport"));
        var arrows = bodyArrows.Count > 0 ? " " + GetArrow.GetArrows(Player, bodyArrows.ToArray()) : "";
        return mode + arrows;
    }

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(RoleInfo.RoleColor, $"({Jiangshi.Count}/{OptionMaxJiangshi.GetInt()})");

    /// <summary>ダオシーが生きている間、キョンシーもダオシーの陣営に数える</summary>
    private static void CountJiangshi(TownOfHostL.Core.Win.GameEndCounts counts)
    {
        if (Instance?.Player == null || !Instance.Player.IsAlive()) return;
        counts[CountTypes.Daoshi] += Main.AllPlayerControls.Count(p => p.Is(CustomRoles.Jiangshi));
    }
    private static void AddJiangshiWinners()
    {
        foreach (var pc in Main.AllPlayerControls)
        {
            if (!pc.Is(CustomRoles.Daoshi) && !pc.Is(CustomRoles.Jiangshi)) continue;
            CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
            CustomWinnerHolder.NeutralWinnerIds.Add(pc.PlayerId);
        }
    }

    private static bool CheckInstantWin(TownOfHostL.Core.Win.GameEndCounts counts)
    {
        var d = Instance;
        if (d == null || !d.Player.IsAlive()) return false;
        var others = Main.AllAlivePlayerControls.Where(p => p.PlayerId != d.Player.PlayerId).ToList();
        if (d.Jiangshi.Count + 1 <= others.Count) return false;
        if (others.Any(p => p.GetCountTypes() is not CountTypes.Crew || (p.GetRoleClass() is IKiller k && k.CanUseKillButton()))) return false;
        if (!CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Daoshi, d.Player.PlayerId)) return false;
        CustomWinnerHolder.NeutralWinnerIds.Add(d.Player.PlayerId);
        foreach (var id in d.Jiangshi) { CustomWinnerHolder.WinnerIds.Add(id); }
        CustomWinnerHolder.AdditionalWinnerRoles.Add(CustomRoles.Jiangshi);
        return true;
    }

}

public static class Jiangshi
{
    public static void UseAbility(PlayerControl pc, PlayerControl target)
    {
        if (pc == null || !pc.Is(CustomRoles.Jiangshi)) return;
        pc.RpcResetAbilityCooldown();
        var d = Daoshi.Instance;
        if (d == null || target == null) return;
        d.AddSight(target.PlayerId);
        Logger.Info($"キョンシー {pc.Data?.PlainName()} が {target.Data?.PlainName()} を霊視", "Jiangshi");
    }
}
