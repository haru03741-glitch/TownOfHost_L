using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using Hazel;

namespace TownOfHostL.Roles.Neutral;

public sealed class DoppelGanger : PortedRole, ILNKiller, ISchrodingerCatOwner, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(DoppelGanger),
            player => new DoppelGanger(player),
            CustomRoles.DoppelGanger,
            () => RoleTypes.Shapeshifter,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 51100,
            SetupOptionItem,
            "dg",
            "#47266e",
            true,
            assignInfo: new RoleAssignInfo(CustomRoles.DoppelGanger, CustomRoleTypes.Neutral)
            {
                AssignCountRule = new(1, 1, 1)
            },
                flags: RoleFlags.NeutralKiller
            );
    public DoppelGanger(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCooldown = OptionKillCooldown.GetFloat();
        shapecountup = OptionShapeCountUp.GetFloat();
        Cankill = false;
        Target = byte.MaxValue;
        Afterkill = false;
        SecondsWin = false;
        Seconds = 0;
        Count = 0;
        IsKilled = false;
        win = false;
    }

    static OptionItem OptionKillCooldown;
    static OptionItem OptionShepeCoolDown;
    static OptionItem OptionAddWinCount;
    static OptionItem OptionSoloWinCount;
    static OptionItem OptionShapeCountUp;
    static float KillCooldown;
    static float shapecountup;
    bool Cankill;
    bool Afterkill;
    bool SecondsWin;
    float Seconds;
    int Count;
    byte Target;
    bool win;
    bool IsKilled;
    public SchrodingerCat.TeamType SchrodingerCatChangeTo => SchrodingerCat.TeamType.DoppelGanger;

    enum OptionName
    {
        DoppelGangerAddWinCount,
        DoppelGangerSoloWinCount,
        DoppelGangerShapeCountUp
    }

    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 1);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 25f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionShepeCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0f, 180f, 0.5f), 20f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionShapeCountUp = FloatOptionItem.Create(RoleInfo, OptionName.DoppelGangerShapeCountUp, new(0, 0.9f, 0.1f), 0.1f, false);
        OptionAddWinCount = FloatOptionItem.Create(RoleInfo, OptionName.DoppelGangerAddWinCount, new(0f, 300f, 1f), 45f, false);
        OptionSoloWinCount = FloatOptionItem.Create(RoleInfo, OptionName.DoppelGangerSoloWinCount, new(0f, 300f, 1f), 70f, false);
        RoleAddAddons.Create(RoleInfo);
    }
    public float CalculateKillCooldown() => KillCooldown;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;
    public void ApplySchrodingerCatOptions(IGameOptions option)
    {
        option.SetVision(false);
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.ShapeshifterCooldown = OptionShepeCoolDown.GetFloat();
        AURoleOptions.ShapeshifterDuration = 0f;
        AURoleOptions.ShapeshifterLeaveSkin = false;
    }

    public override bool OnCheckShapeshift(PlayerControl target, ref bool animate)
    {
        if (Is(target))
        {
            animate = false;
            return false;
        }
        Cankill = true;
        Target = target.PlayerId;
        _ = new LateTask(() => Utils.NotifyRoles(), 1f, "DoppelSetNotify", true);
        return true;
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        Player.RpcShapeshift(Player, false);
        Cankill = false;
        Target = byte.MaxValue;
        Afterkill = false;
    }
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        var (killer, target) = info.AppearanceTuple;

        if (Target == byte.MaxValue || target.PlayerId != Target || !Cankill || Afterkill)
        {
            info.DoKill = false;
            return;
        }
    }
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        var (killer, target) = info.AppearanceTuple;
        if (Target == byte.MaxValue || target.PlayerId != Target || !Cankill || Afterkill)
            return;

        if (info.CanKill && info.DoKill)
        {
            Afterkill = true;
            IsKilled = true;
        }
    }
    public override string GetProgressText(bool comms = false)
    {
        if (false)
        {
            return Utils.ColorString(Palette.Purple, $"({Count})");
        }
        return "";
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen, bool isForMeeting = false)
    {
        seen ??= seer;
        if (seer == seen || seen.PlayerId == Target)
        {
            var AddDenominator = OptionAddWinCount.GetFloat();
            var SoloWinDenominator = OptionSoloWinCount.GetFloat();
            if (!Player.IsAlive()) return "";
            if (SecondsWin) return Utils.ColorString(Palette.Purple.ShadeColor(-0.5f), $"({Count}/{SoloWinDenominator}) {Utils.AdditionalAliveWinnerMark}");
            else if (Target != byte.MaxValue)
                return Utils.ColorString(Palette.Purple.ShadeColor(-0.3f), $"({Count}/{AddDenominator})");
            else
                return Utils.ColorString(Palette.Purple.ShadeColor(-0.1f), $"({Count}/{AddDenominator})");
        }
        return "";
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!player.IsAlive()) return;
        var UseingShape = false;
        if (Afterkill)
        {
            UseingShape = true;
            Seconds += Time.fixedDeltaTime;
        }
        else
            if (Target != byte.MaxValue)
            {
                UseingShape = true;
                Seconds += Time.fixedDeltaTime * shapecountup;
            }

        if (UseingShape is false) return;

        if (OptionAddWinCount.GetFloat() <= Seconds && !SecondsWin)
        {
            SecondsWin = true;
            if (AmongUsClient.Instance.AmHost) { }//念のためホスト側から同期
        }
        if (OptionSoloWinCount.GetFloat() <= Seconds)
        {
            win = true;
            if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.DoppelGanger, Player.PlayerId, false))
            {
                CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);
            }
            Cankill = false;
            Target = byte.MaxValue;
            Afterkill = false;
            return;
        }
        if (Count != (int)Seconds)
        {
            Count = (int)Seconds;
            Utils.NotifyRoles(SpecifySeer: Player);
        }
    }

    public bool CheckWin(ref CustomRoles winnerRole) => Player.IsAlive() && SecondsWin && !win;

    public override void CheckWinner(GameOverReason reason)
    {
    }
}
