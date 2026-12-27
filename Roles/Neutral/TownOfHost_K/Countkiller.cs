using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;

public sealed class CountKiller : PortedRole, ILNKiller, ISchrodingerCatOwner, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(CountKiller),
            player => new CountKiller(player),
            CustomRoles.CountKiller,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 50800,
            SetupOptionItem,
            "ck",
            "#FF1493",
            true,
            assignInfo: new RoleAssignInfo(CustomRoles.CountKiller, CustomRoleTypes.Neutral)
            {
                AssignCountRule = new(1, 1, 1)
            },
            flags: RoleFlags.NeutralKiller
        );
    public CountKiller(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        VictoryCount = OptionVictoryCount.GetInt();
        SoloVictoryCount = OptionSoloVictoryCount.GetInt();
        KillCooldown = OptionKillCooldown.GetFloat();
        CanVent = OptionCanVent.GetBool();
        KillCount = 0;
        WinFlag = false;
    }
    static OptionItem OptionKillCooldown;
    static OptionItem OptionAddWin;
    static OptionItem OptionAddWinToSoloWin;
    private static OptionItem OptionVictoryCount;
    private static OptionItem OptionSoloVictoryCount;
    public static OptionItem OptionCanVent;

    enum OptionName
    {
        CountKillerVictoryCount, CountKillerAddWin, CountKillerAddWinToSoloWin, CountKillerSoloVictoryCount
    }
    private int VictoryCount;
    private int SoloVictoryCount;
    public static bool CanVent;
    private static float KillCooldown;
    int KillCount = 0;
    bool WinFlag;
    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 1);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 20f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionVictoryCount = IntegerOptionItem.Create(RoleInfo, OptionName.CountKillerVictoryCount, new(1, 10, 1), 5, false)
        .SetValueFormat(OptionFormat.Times);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
        OptionAddWin = BooleanOptionItem.Create(RoleInfo, OptionName.CountKillerAddWin, true, false);
        OptionAddWinToSoloWin = BooleanOptionItem.Create(RoleInfo, OptionName.CountKillerAddWinToSoloWin, false, false, OptionAddWin);
        OptionSoloVictoryCount = IntegerOptionItem.Create(RoleInfo, OptionName.CountKillerSoloVictoryCount, new(1, 15, 1), 8, false, OptionAddWinToSoloWin)
            .SetValueFormat(OptionFormat.Times);
        RoleAddAddons.Create(RoleInfo);
    }
    public SchrodingerCat.TeamType SchrodingerCatChangeTo => SchrodingerCat.TeamType.CountKiller;
    public float CalculateKillCooldown() => KillCooldown;
    public override void Add()
    {
        var playerId = Player.PlayerId;
        KillCooldown = OptionKillCooldown.GetFloat();

        VictoryCount = OptionVictoryCount.GetInt();
        SoloVictoryCount = OptionSoloVictoryCount.GetInt();
        Logger.Info($"{Utils.GetPlayerById(playerId)?.GetNameWithRole().RemoveHtmlTags()} : 後{VictoryCount - KillCount}発", "CountKiller");
    }
    public bool CanUseKillButton() => Player.IsAlive() && VictoryCount > 0 && KillCount < GetFinalVictoryCount();
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => CanVent;
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (Is(info.AttemptKiller) && !info.IsSuicide)
        {
            (var killer, var target) = info.AttemptTuple;
            if (target.Is(CustomRoles.SchrodingerCat))
            {
                return;
            }
            KillCount++;
            Logger.Info($"{killer.GetNameWithRole()} : 残り{GetFinalVictoryCount() - KillCount}発", "CountKiller");
            killer.ResetKillCooldown();

            if (KillCount >= VictoryCount)
            {
                Win();
                WinFlag = true;
            }

            if (OptionAddWin.GetBool() && OptionAddWinToSoloWin.GetBool() && KillCount >= GetSecondStageVictoryCount())
            {
                ForceSoloWin();
            }
        }
        return;
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if ((seen == seer) && WinFlag && OptionAddWin.GetBool()) return Utils.AdditionalWinnerMark;
        return "";
    }
    public void Win()
    {
        if (OptionAddWin.GetBool()) return;
        ForceSoloWin();
    }

    private void ForceSoloWin()
    {
        if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.CountKiller, Player.PlayerId))
        {
            CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);
        }
    }
    private int GetSecondStageVictoryCount() => System.Math.Max(VictoryCount + 1, SoloVictoryCount);
    private int GetFinalVictoryCount() => OptionAddWin.GetBool() && OptionAddWinToSoloWin.GetBool() ? GetSecondStageVictoryCount() : VictoryCount;
    public override string GetProgressText(bool comms = false)
    => Utils.ColorString(RoleInfo.RoleColor, $"({KillCount}/{GetFinalVictoryCount()})");
    public bool CheckWin(ref CustomRoles winnerRole) => OptionAddWin.GetBool() && WinFlag;
}
