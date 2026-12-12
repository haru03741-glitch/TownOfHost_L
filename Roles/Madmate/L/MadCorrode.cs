using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Madmate;

// マッドコロード: キルボタンで相手を【腐敗】させる (決めた秒数で消える)。腐敗中の人の名前の横には、本人とインポスターにだけ ⚠ が見える。
// 腐敗中にキルされると、死体が決めた秒数で溶けて消える。腐敗してから時間が経つほど溶けるまでの秒数が減る。
// 腐敗中に死んだ人には、会議で全員に見える ⚠ が付く (設定)。占いではインポスター、数はクルー。
public sealed class MadCorrode : RoleBase, IKiller, IKillFlashSeeable, IDeathReasonSeeable
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadCorrode),
            player => new MadCorrode(player),
            CustomRoles.MadCorrode,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.MadL + 100,
            SetupOptionItem,
            "mco",
            isDesyncImpostor: true,
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );

    public MadCorrode(PlayerControl player)
    : base(RoleInfo, player)
    {
        killCooldown = OptionKillCooldown.GetFloat();
        usesLeft = OptionUses.GetInt();
        corrodeTime = OptionCorrodeTime.GetFloat();
        meltTime = OptionMeltTime.GetFloat();
        decreasePerSec = OptionDecreasePerSec.GetFloat();
        decreaseMax = OptionDecreaseMax.GetFloat();
        impostorSees = OptionImpostorSees.GetBool();
        markInMeeting = OptionMarkInMeeting.GetBool();
        Holdings.Subscribe(CustomRoleManager.MarkOthers, GetMarkOthers);
        Holdings.Subscribe(CustomRoleManager.OnMurderPlayerOthers, OnMurderOthers);
    }

    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionUses;
    private static OptionItem OptionCorrodeTime;
    private static OptionItem OptionMeltTime;
    private static OptionItem OptionDecreasePerSec;
    private static OptionItem OptionDecreaseMax;
    private static OptionItem OptionImpostorSees;
    private static OptionItem OptionMarkInMeeting;
    private enum OptionName
    {
        MadCorrodeUses,
        MadCorrodeCorrodeTime,
        MadCorrodeMeltTime,
        MadCorrodeDecreasePerSec,
        MadCorrodeDecreaseMax,
        MadCorrodeImpostorSees,
        MadCorrodeMarkInMeeting,
    }

    private static float killCooldown;
    private static float corrodeTime;
    private static float meltTime;
    private static float decreasePerSec;
    private static float decreaseMax;
    private static bool impostorSees;
    private static bool markInMeeting;

    private int usesLeft;
    // 腐敗中の人と、腐敗させた時刻
    private readonly Dictionary<byte, float> corroded = new();
    // 腐敗中に死んだ人
    private readonly HashSet<byte> melted = new();

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 1f), 35f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionUses = IntegerOptionItem.Create(RoleInfo, OptionName.MadCorrodeUses, new(0, 999, 1), 3, false)
            .SetValueFormat(OptionFormat.Times);
        OptionCorrodeTime = FloatOptionItem.Create(RoleInfo, OptionName.MadCorrodeCorrodeTime, new(0f, 999f, 1f), 15f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionMeltTime = FloatOptionItem.Create(RoleInfo, OptionName.MadCorrodeMeltTime, new(0f, 999f, 1f), 25f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionDecreasePerSec = FloatOptionItem.Create(RoleInfo, OptionName.MadCorrodeDecreasePerSec, new(0f, 999f, 0.5f), 1f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionDecreaseMax = FloatOptionItem.Create(RoleInfo, OptionName.MadCorrodeDecreaseMax, new(0f, 999f, 1f), 7f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionImpostorSees = BooleanOptionItem.Create(RoleInfo, OptionName.MadCorrodeImpostorSees, true, false);
        OptionMarkInMeeting = BooleanOptionItem.Create(RoleInfo, OptionName.MadCorrodeMarkInMeeting, true, false);
        Options.SetUpAddOnOptions(RoleInfo.RoleName, RoleInfo.Tab);
    }

    public bool? CheckKillFlash(MurderInfo info) => Options.MadmateCanSeeKillFlash.GetBool();
    public bool CheckSeeDeathReason(PlayerControl seen) => Options.MadmateCanSeeDeathReason.GetBool();
    // 占いではインポスター
    public override CustomRoles TellResults(PlayerControl player) => CustomRoles.Impostor;

    public float CalculateKillCooldown() => killCooldown;
    public bool CanUseKillButton() => Player.IsAlive() && usesLeft > 0;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;
    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("MadCorrodeButtonText");
        return true;
    }

    // キルボタンは腐敗させるだけ
    public bool OnCheckMurderBeforeGuards(MurderInfo info)
    {
        var target = info.AttemptTarget;
        if (usesLeft <= 0) return false;
        usesLeft--;
        corroded[target.PlayerId] = Time.time;
        Player.SetKillCooldown();
        Logger.Info($"{Player.GetNameWithRole()} が {target.GetNameWithRole()} を腐敗させた", nameof(MadCorrode));
        Utils.NotifyRoles();
        return false;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || corroded.Count == 0 || !GameStates.IsInTask) return;
        var expired = corroded.Where(kv => Time.time - kv.Value >= corrodeTime).Select(kv => kv.Key).ToArray();
        if (expired.Length == 0) return;
        foreach (var id in expired) corroded.Remove(id);
        Utils.NotifyRoles();
    }

    private void OnMurderOthers(MurderInfo info)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        var target = info.AttemptTarget;
        if (target == null || !corroded.TryGetValue(target.PlayerId, out var since)) return;
        corroded.Remove(target.PlayerId);
        melted.Add(target.PlayerId);
        if (info.IsMeeting) return;
        var decrease = Mathf.Min((Time.time - since) * decreasePerSec, decreaseMax);
        var wait = Mathf.Max(0f, meltTime - decrease);
        var id = target.PlayerId;
        var day = MeetingStates.Day;
        Logger.Info($"{target.GetNameWithRole()} の死体は {wait} 秒で溶ける", nameof(MadCorrode));
        _ = new LateTask(() =>
        {
            // 会議をまたいだ・生き返った時は消さない。すぐ溶ける時は、死体が出るのを待って消す
            if (!GameStates.IsInTask || MeetingStates.Day != day) return;
            DeadBodyEraser.EraseAfterKill(id);
        }, wait, "MadCorrode Melt");
    }

    public override void AfterMeetingTasks() => corroded.Clear();

    private string GetMarkOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting)
    {
        seen ??= seer;
        if (melted.Contains(seen.PlayerId))
            return isForMeeting && markInMeeting ? Utils.ColorString(RoleInfo.RoleColor, "⚠") : "";
        if (!corroded.ContainsKey(seen.PlayerId) || !seen.IsAlive()) return "";
        if (seer.PlayerId == seen.PlayerId || Is(seer) || (impostorSees && seer.Is(CustomRoleTypes.Impostor)))
            return Utils.ColorString(RoleInfo.RoleColor, "⚠");
        return "";
    }

    public override int? UsesRemaining => usesLeft;
    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(usesLeft > 0 ? RoleInfo.RoleColor : Color.gray, $"({usesLeft})");
}
