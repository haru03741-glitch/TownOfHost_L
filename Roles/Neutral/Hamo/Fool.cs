using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;
//設定、こんびのしょりへん
public sealed class Fool : PortedRole, IKiller, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Fool),
            player => new Fool(player),
            CustomRoles.Fool,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 76500,
            null,
            "Fool",
            "#8b6d61",
            true,
            tab: TabGroup.UnitRoles,
            flags: RoleFlags.DontShowOption | RoleFlags.NeutralKiller
        );
    public Fool(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.False
    )
    {
        IsKillerKilled = false;

        canvent = OptionCanVent.GetBool();
        hasimpostorvision = OptionHasImpostorVision.GetBool();
        killcool = OptionKillcooldown.GetFloat();
        Isresultimposotr = OptionIsTellResultImposotr.GetBool();
        winalive = OptionWinAlive.GetBool();
    }
    //愚か者の設定
    static OptionItem OptionCanVent; static bool canvent;
    static OptionItem OptionHasImpostorVision; static bool hasimpostorvision;
    static OptionItem OptionKillcooldown; static float killcool;
    static OptionItem OptionIsTellResultImposotr; static bool Isresultimposotr;
    static OptionItem OptionWinAlive; static bool winalive;
    static OptionItem OptionTellResult;
    // 占い結果に出す役職(試合中は同じものを出し続ける)
    CustomRoles? disguise;
    bool IsKillerKilled;
    enum OptionName
    {
        FoolIsTellResultImpostor,
        WolfBoyTellResult,
        FoolAlivetoWin
    }
    public static void FoolSetupOptionItem(SimpleRoleInfo info)
    {
        OptionKillcooldown = FloatOptionItem.Create(info, GeneralOption.KillCooldown, OptionBaseCoolTime, 32.5f, false).SetInfo(Utils.GetRoleColorAndName(CustomRoles.Fool)).SetValueFormat(OptionFormat.Seconds);
        OptionKillcooldown.SetKeyName("FoolKillCooldown"); // 鵺の設定の中に並ぶので、鵺のキルクールと分ける
        OptionCanVent = BooleanOptionItem.Create(info, GeneralOption.CanVent, true, false).SetInfo(Utils.GetRoleColorAndName(CustomRoles.Fool));
        OptionHasImpostorVision = BooleanOptionItem.Create(info, GeneralOption.ImpostorVision, true, false).SetInfo(Utils.GetRoleColorAndName(CustomRoles.Fool));
        OptionIsTellResultImposotr = BooleanOptionItem.Create(info, OptionName.FoolIsTellResultImpostor, true, false).SetInfo(Utils.GetRoleColorAndName(CustomRoles.Fool));
        // 狼少年・大狼と同じく「インポスター」だけだと、インポスターの素の役職がいない時にすぐ分かるので、役職からランダムも選べる
        OptionTellResult = StringOptionItem.Create(info, OptionName.WolfBoyTellResult, new[] { "TellResultImpostor", "TellResultRandomRole" }, 0, false, OptionIsTellResultImposotr).SetInfo(Utils.GetRoleColorAndName(CustomRoles.Fool));
        OptionWinAlive = BooleanOptionItem.Create(info, OptionName.FoolAlivetoWin, false, false).SetInfo(Utils.GetRoleColorAndName(CustomRoles.Fool));
    }
    float IKiller.CalculateKillCooldown() => killcool;
    bool IKiller.CanUseSabotageButton() => false;
    bool IKiller.CanUseImpostorVentButton() => canvent;
    public override void ApplyGameOptions(IGameOptions opt) => opt.SetVision(hasimpostorvision);
    public override CustomRoles TellResults(PlayerControl player)
        => Isresultimposotr ? disguise ??= TownOfHostL.Roles.Crewmate.WolfBoy.PickDisguise(OptionTellResult.GetValue() == 1, CustomRoleTypes.Impostor, CustomRoles.Impostor) : CustomRoles.NotAssigned;

    void IKiller.OnMurderPlayerAsKiller(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;
        if (Is(killer) && (target.IsNeutralKiller() || target.GetCustomRole().IsImpostor()))
        {
            IsKillerKilled = true;
            Logger.Info($"{target.Data.PlainName()}はニュートラルキラー", "Fool");
        }
    }
    public bool CheckWin(ref CustomRoles winnerRole)
    {
        if (CustomWinnerHolder.WinnerTeam is CustomWinner.Crewmate)
        {
            return (Player.IsAlive() && winalive) || IsKillerKilled;
        }
        return false;
    }
}
