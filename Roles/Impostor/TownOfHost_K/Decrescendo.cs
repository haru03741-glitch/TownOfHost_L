using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Impostor;

public sealed class Decrescendo : PortedRole, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Decrescendo),
            player => new Decrescendo(player),
            CustomRoles.Decrescendo,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 3300,
            SetupOptionItem,
            "De"
);
    public Decrescendo(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCount = 0;
        Decrescending = false;
        NowKillCool = OptionNomalKillCool.GetFloat();
        NowVision = Main.DefaultImpostorVision;
    }
    public bool CanBeLastImpostor { get; } = false;
    static OptionItem OptionNomalKillCool;//通常キルク
    static OptionItem OptionMaxKillCool;//最大キルク
    static OptionItem OptionKillCoolx;//倍率
    static OptionItem OptionDecVision;//視野変更するか
    static OptionItem OptionVisionx;//視野変更の倍率
    static OptionItem OptionMinVision;//最低視野
    static OptionItem OptionDecCantVent;//ベント使えるか
    static OptionItem OptionDecKillcount;//弱化開始キル数
    enum OptionName
    {
        DecrescendoDecKillCount,
        DecrescendoMaxKillcooldown,
        DecrescendoKillCoolx,
        DecrescendoDecVision,
        DecrescendoVisionx,
        DecrescendoMinVision,
        DecrescendoCanUseVent
    }
    /// <summary>弱化中か</summary>
    bool Decrescending;
    int KillCount;
    float NowKillCool;
    float NowVision;
    static void SetupOptionItem()
    {
        OptionDecKillcount = IntegerOptionItem.Create(RoleInfo, OptionName.DecrescendoDecKillCount, new(0, 15, 1), 3, false);
        OptionNomalKillCool = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0, 180, 0.5f), 25, false).SetValueFormat(OptionFormat.Seconds);
        OptionKillCoolx = FloatOptionItem.Create(RoleInfo, OptionName.DecrescendoKillCoolx, new(1, 2, 0.05f), 1.25f, false).SetValueFormat(OptionFormat.Multiplier);
        OptionMaxKillCool = FloatOptionItem.Create(RoleInfo, OptionName.DecrescendoMaxKillcooldown, new(0, 180, 0.5f), 60, false).SetValueFormat(OptionFormat.Seconds);
        OptionDecVision = BooleanOptionItem.Create(RoleInfo, OptionName.DecrescendoDecVision, true, false);
        OptionVisionx = FloatOptionItem.Create(RoleInfo, OptionName.DecrescendoVisionx, new(0, 1, 0.05f), 0.75f, false, OptionDecVision).SetValueFormat(OptionFormat.Multiplier);
        OptionMinVision = FloatOptionItem.Create(RoleInfo, OptionName.DecrescendoMinVision, new(0, 1, 0.05f), 0.1f, false, OptionDecVision).SetValueFormat(OptionFormat.Multiplier);
        OptionDecCantVent = BooleanOptionItem.Create(RoleInfo, OptionName.DecrescendoCanUseVent, true, false);
    }
    public float CalculateKillCooldown()
    {
        //弱化前なら通常
        if (!Decrescending) return OptionNomalKillCool.GetFloat();
        return NowKillCool;
    }
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (!info.DoKill || !info.CanKill) return;
        var (killer, target) = info.AppearanceTuple;
        if (killer.PlayerId != Player.PlayerId) return;

        Logger.Info($"{KillCount} / {OptionDecKillcount.GetInt()}", "Decrescend");
        KillCount++;
        if (OptionDecKillcount.GetInt() <= KillCount)
        {
            Decrescending = true;

            NowKillCool = NowKillCool * OptionKillCoolx.GetFloat();
            NowVision = NowVision * OptionVisionx.GetFloat();

            if (OptionMaxKillCool.GetFloat() <= NowKillCool) NowKillCool = OptionMaxKillCool.GetFloat();
            if (NowVision <= OptionMinVision.GetFloat()) NowVision = OptionMinVision.GetFloat();
            _ = new LateTask(() =>
            {
                killer.ResetKillCooldown();
                killer.SetKillCooldown(delay: true);
            }, 0.2f, "Decrecend SyncSetting");
        }
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        //弱化中じゃない or 視界は変更しないなら返す
        if (!Decrescending || !OptionDecVision.GetBool()) return;
        if (!AmongUsClient.Instance.AmHost) return;
        opt.SetFloat(FloatOptionNames.ImpostorLightMod, NowVision);
    }
    public bool CanUseImpostorVentButton()
    {
        //弱化中かつ設定が有効の場合のみ返す
        if (Decrescending && !OptionDecCantVent.GetBool()) return false;
        else return true;
    }
    public override string GetProgressText(bool comms = false) => Decrescending ? Utils.ColorString(StringHelper.CodeColor("#cccccc"), "(´・ω・｀)") : Utils.ColorString(Palette.ImpostorRed, $"({KillCount}/{OptionDecKillcount.GetInt()})");

    public override void CheckWinner(GameOverReason reason)
    {
        var deccount = OptionDecKillcount.GetInt() - KillCount;
    }
}
