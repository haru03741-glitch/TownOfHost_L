using System.Collections.Generic;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Madmate;

// マッドディヴォート: インポスターが見えない。キルボタンをインポスターに押すと、自分は自害し (死因 自殺)、相手のキルクールがずっと減る。
// 相手には次の会議で「マッドディヴォートから捧げ物を貰いました」と知らせる。インポスター以外に押すと、自分のキルクールがずっと増える。
public sealed class MadDevote : RoleBase, IKiller, IKillFlashSeeable, IDeathReasonSeeable
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadDevote),
            player => new MadDevote(player),
            CustomRoles.MadDevote,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.MadL + 400,
            SetupOptionItem,
            "mdv",
            isDesyncImpostor: true,
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );

    public MadDevote(PlayerControl player)
    : base(RoleInfo, player)
    {
        killCooldown = OptionKillCooldown.GetFloat();
        failIncrease = OptionFailIncrease.GetFloat();
        canVent = OptionCanVent.GetBool();
        canSeeImpostor = OptionCanSeeImpostor.GetBool();
    }

    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionFailIncrease;
    private static OptionItem OptionDecrease;
    private static OptionItem OptionCanVent;
    private static OptionItem OptionCanSeeImpostor;
    private enum OptionName
    {
        MadDevoteFailIncrease,
        MadDevoteDecrease,
        MadDevoteCanSeeImpostor,
    }

    private static float killCooldown;
    private static float failIncrease;
    private static bool canVent;
    private static bool canSeeImpostor;
    private float penalty;

    // 捧げ物で減ったキルクール (インポスターごと)
    private static readonly Dictionary<byte, float> Offerings = new();
    // 次の会議で知らせる人
    private static readonly HashSet<byte> ToNotify = new();
    [GameModuleInitializer]
    public static void Init()
    {
        Offerings.Clear();
        ToNotify.Clear();
    }

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 1f), 25f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionFailIncrease = FloatOptionItem.Create(RoleInfo, OptionName.MadDevoteFailIncrease, new(0f, 180f, 1f), 12f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionDecrease = FloatOptionItem.Create(RoleInfo, OptionName.MadDevoteDecrease, new(0f, 180f, 1f), 12f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        OptionCanSeeImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.MadDevoteCanSeeImpostor, false, false);
        Options.SetUpAddOnOptions(RoleInfo.RoleName, RoleInfo.Tab);
    }

    public bool? CheckKillFlash(MurderInfo info) => Options.MadmateCanSeeKillFlash.GetBool();
    public bool CheckSeeDeathReason(PlayerControl seen) => Options.MadmateCanSeeDeathReason.GetBool();
    public override CustomRoles TellResults(PlayerControl player) => Options.MadTellOpt();

    public float CalculateKillCooldown() => killCooldown + penalty;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => canVent;
    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("MadDevoteButtonText");
        return true;
    }

    public override void Add()
    {
        if (!canSeeImpostor) return;
        foreach (var pc in Main.AllPlayerControls)
            if (pc.Is(CustomRoleTypes.Impostor)) Holdings.NameColor(Player.PlayerId, pc.PlayerId, pc.GetRoleColorCode());
    }

    public bool OnCheckMurderBeforeGuards(MurderInfo info)
    {
        var target = info.AttemptTarget;
        if (target.Is(CustomRoleTypes.Impostor))
        {
            Offerings[target.PlayerId] = (Offerings.TryGetValue(target.PlayerId, out var v) ? v : 0f) + OptionDecrease.GetFloat();
            ToNotify.Add(target.PlayerId);
            target.ResetKillCooldown();
            target.SyncSettings();
            Logger.Info($"{Player.GetNameWithRole()} が {target.GetNameWithRole()} に捧げ物をした", nameof(MadDevote));
            MyState.DeathReason = CustomDeathReason.Suicide;
            Player.SetRealKiller(Player);
            Kill.Suicide(Player);
        }
        else
        {
            penalty += failIncrease;
            Player.ResetKillCooldown();
            Player.SyncSettings();
            Player.SetKillCooldown();
            Logger.Info($"{Player.GetNameWithRole()} の捧げ物は外れた (キルクール +{failIncrease})", nameof(MadDevote));
        }
        return false;
    }

    /// <summary>捧げ物を貰ったインポスターのキルクールを減らす (ResetKillCooldown から呼ぶ)</summary>
    public static void AdjustKillCooldown(PlayerControl player)
    {
        if (player == null || !Offerings.TryGetValue(player.PlayerId, out var dec)) return;
        Main.AllPlayerKillCooldown[player.PlayerId] = Mathf.Max(0.1f, Main.AllPlayerKillCooldown[player.PlayerId] - dec);
    }

    public override void OnStartMeeting()
    {
        if (ToNotify.Count == 0) return;
        foreach (var id in ToNotify)
            _ = new LateTask(() => Utils.SendMessage(GetString("MadDevoteOffered"), id, Utils.ColorString(Palette.ImpostorRed, GetString("MadDevote"))), 4f, "MadDevote Notify");
        ToNotify.Clear();
    }
}
