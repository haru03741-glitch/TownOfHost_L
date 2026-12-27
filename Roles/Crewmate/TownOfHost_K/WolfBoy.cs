using System.Linq;
using Hazel;
using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Neutral;
using TownOfHostL.Roles.Impostor;

namespace TownOfHostL.Roles.Crewmate;

public sealed class WolfBoy : PortedRole, IKiller, ISchrodingerCatOwner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(WolfBoy),
            player => new WolfBoy(player),
            CustomRoles.WolfBoy,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 37100,
            SetupOptionItem,
            "wb",
            "#727171",
            true,
            introSound: () => GetIntroSound(RoleTypes.Crewmate),
            flags: RoleFlags.CrewKiller | RoleFlags.CountedAsKiller
        );
    public WolfBoy(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.False
    )
    {
        ShotLimit = ShotLimitOpt.GetInt();
        CurrentKillCooldown = KillCooldown.GetFloat();
        HasImpV = ImpostorVision.GetBool();

        CanwinKillcount = optcanwinkillcount.GetInt();
        IsCountCrew = optcountcrew.GetBool();
        IsCountMadmate = optcountmadmate.GetBool();
        IsCountImpostor = optcountimpstor.GetBool();
        IsCountNeutral = optcountneutral.GetBool();
        NowKillcount = 0;
    }

    public static OptionItem KillCooldown;
    public static OptionItem ShotLimitOpt;
    public static OptionItem CanKillAllAlive;
    public static OptionItem Shurenekodotti;
    public static OptionItem ImpostorVision;
    public static OptionItem optcanwinkillcount; static int CanwinKillcount;
    public static OptionItem optcountcrew; static bool IsCountCrew;
    public static OptionItem optcountimpstor; static bool IsCountImpostor;
    public static OptionItem optcountmadmate; static bool IsCountMadmate;
    public static OptionItem optcountneutral; static bool IsCountNeutral;
    public static OptionItem OptionSeenAsImpostor;
    public static OptionItem OptionTellResult;
    public static bool SeenAsImpostor => OptionSeenAsImpostor?.GetBool() ?? true;
    CustomRoles? disguise;
    int NowKillcount;
    enum OptionName
    {
        WolfBoyShotLimit,
        SheriffCanKillAllAlive,
        WolfBoySchrodingerCatTime,
        Wolfboycanwinkillcount,
        WolfBoyCountteam,
        WolfBoySeenAsImpostor,
        WolfBoyTellResult
    }
    public int ShotLimit = 0;
    public float CurrentKillCooldown = 30;
    bool HasImpV;

    public SchrodingerCat.TeamType SchrodingerCatChangeTo => Shurenekodotti.GetBool() ? SchrodingerCat.TeamType.Mad : SchrodingerCat.TeamType.Crew;
    public override CustomRoles TellResults(PlayerControl player)
    {
        if (!SeenAsImpostor) return CustomRoles.NotAssigned;
        return disguise ??= PickDisguise(OptionTellResult.GetValue() == 1, CustomRoleTypes.Impostor, CustomRoles.Impostor);
    }

    public static CustomRoles PickDisguise(bool random, CustomRoleTypes type, CustomRoles pure)
    {
        if (!random) return pure;
        var roles = Options.CustomRoleCounts.Keys
            .Where(r => r is not (CustomRoles.WolfBoy or CustomRoles.Tairou) && r.GetRoleInfo() != null
                && r.GetCustomRoleTypes() == type && r.IsEnable())
            .ToArray();
        return roles.Length == 0 ? pure : roles[IRandom.Instance.Next(roles.Length)];
    }
    private static void SetupOptionItem()
    {
        KillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OverrideKilldistance.Create(RoleInfo);
        optcanwinkillcount = IntegerOptionItem.Create(RoleInfo, OptionName.Wolfboycanwinkillcount, new(0, 14, 1), 2, false).SetZeroNotation(OptionZeroNotation.Off).SetValueFormat(OptionFormat.Players);
        optcountcrew = BooleanOptionItem.Create(RoleInfo, OptionName.WolfBoyCountteam, true, false, optcanwinkillcount);
        optcountcrew.SetKeyName("WolfBoyCountCrew");
        optcountimpstor = BooleanOptionItem.Create(RoleInfo, OptionName.WolfBoyCountteam, false, false, optcanwinkillcount);
        optcountimpstor.SetKeyName("WolfBoyCountImpostor");
        optcountmadmate = BooleanOptionItem.Create(RoleInfo, OptionName.WolfBoyCountteam, false, false, optcanwinkillcount);
        optcountmadmate.SetKeyName("WolfBoyCountMadmate");
        optcountneutral = BooleanOptionItem.Create(RoleInfo, OptionName.WolfBoyCountteam, false, false, optcanwinkillcount);
        optcountneutral.SetKeyName("WolfBoyCountNeutral");
        ShotLimitOpt = IntegerOptionItem.Create(RoleInfo, OptionName.WolfBoyShotLimit, new(1, 15, 1), 15, false)
            .SetValueFormat(OptionFormat.Times);
        CanKillAllAlive = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffCanKillAllAlive, true, false);
        ImpostorVision = BooleanOptionItem.Create(RoleInfo, GeneralOption.ImpostorVision, true, false);
        Shurenekodotti = BooleanOptionItem.Create(RoleInfo, OptionName.WolfBoySchrodingerCatTime, false, false);
        OptionSeenAsImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.WolfBoySeenAsImpostor, true, false);
        OptionTellResult = StringOptionItem.Create(RoleInfo, OptionName.WolfBoyTellResult, new[] { "TellResultImpostor", "TellResultRandomRole" }, 0, false, OptionSeenAsImpostor);
        SaruWarningOption.AddTo(RoleInfo);

        optcountcrew.ReplacementDictionary = new() { { "%role%", Utils.GetRoleColorAndName(CustomRoles.Crewmate) } };
        optcountimpstor.ReplacementDictionary = new() { { "%role%", Utils.GetRoleColorAndName(CustomRoles.Impostor) } };
        optcountmadmate.ReplacementDictionary = new() { { "%role%", Utils.GetRoleColorAndName(CustomRoles.Madmate) } };
        optcountneutral.ReplacementDictionary = new() { { "%role%", $"<#cccccc>{GetString("Neutral")}</color>" } };
    }
    public override void Add()
    {
        var playerId = Player.PlayerId;
        CurrentKillCooldown = KillCooldown.GetFloat();

        ShotLimit = ShotLimitOpt.GetInt();
        Logger.Info($"{Utils.GetPlayerById(playerId)?.GetNameWithRole().RemoveHtmlTags()} : 残り{ShotLimit}発", "WolfBoy");
    }
    public float CalculateKillCooldown() => CanUseKillButton() ? CurrentKillCooldown : 0f;
    public bool CanUseKillButton()
        => Player.IsAlive()
        && (CanKillAllAlive.GetBool() || GameStates.AlreadyDied)
        && ShotLimit > 0;
    public bool CanUseImpostorVentButton() => false;
    public bool CanUseSabotageButton() => false;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(HasImpV);
    }
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (Is(info.AttemptKiller) && !info.IsSuicide)
        {
            (var killer, var target) = info.AttemptTuple;

            Logger.Info($"{killer.GetNameWithRole().RemoveHtmlTags()} : 残り{ShotLimit}発", "WolfBoy");
            if (ShotLimit <= 0)
            {
                info.DoKill = false;
                return;
            }
            ShotLimit--;
            var AlienTairo = false;
            var targetroleclass = target.GetRoleClass();
            if ((targetroleclass as Alien)?.CheckSheriffKill(target) == true) AlienTairo = true;
            if ((targetroleclass as JackalAlien)?.CheckSheriffKill(target) == true) AlienTairo = true;
            if ((targetroleclass as AlienHijack)?.CheckSheriffKill(target) == true) AlienTairo = true;

            if (!CanBeKilledBy(target) || AlienTairo)
            {
                //ターゲットが大狼かつ死因を変える設定なら死因を変える、それ以外はMisfire
                PlayerState.GetByPlayerId(killer.PlayerId).DeathReason =
                        target.Is(CustomRoles.Tairou) && Tairou.TairoDeathReason ? CustomDeathReason.Counter :
                        target.Is(CustomRoles.Alien) && Alien.TairoDeathReason ? CustomDeathReason.Counter :
                        (target.Is(CustomRoles.JackalAlien) && JackalAlien.TairoDeathReason ? CustomDeathReason.Counter :
                        (target.Is(CustomRoles.AlienHijack) && Alien.TairoDeathReason ? CustomDeathReason.Counter : CustomDeathReason.Misfire));
                Kill.Suicide(killer);
                info.DoKill = false;
                return;
            }
            killer.ResetKillCooldown();
        }
        return;
    }
    void IKiller.OnMurderPlayerAsKiller(MurderInfo info)
    {
        var target = info.AttemptTarget;
        switch (target.GetCustomRole().GetCustomRoleTypes())
        {
            case CustomRoleTypes.Crewmate:
                if (IsCountCrew)
                    NowKillcount++;
                break;
            case CustomRoleTypes.Madmate:
                if (IsCountMadmate)
                    NowKillcount++;
                break;
            case CustomRoleTypes.Impostor:
                if (IsCountImpostor)
                    NowKillcount++;
                break;
            case CustomRoleTypes.Neutral:
                if (IsCountNeutral)
                    NowKillcount++;
                break;
        }
    }
    public override string GetProgressText(bool comms = false) => Utils.ColorString(CanUseKillButton() ? Color.yellow : Color.gray, $"({ShotLimit})");
    public static bool CanBeKilledBy(PlayerControl player)
    {
        var cRole = player.GetCustomRole();

        if (player.GetRoleClass() is SchrodingerCat schrodingerCat)
        {
            if (schrodingerCat.Team == SchrodingerCat.TeamType.None)
            {
                Logger.Warn($"狼少年({player.GetRealName()})にキルされたシュレディンガーの猫のロールが変化していません", nameof(WolfBoy));
                return false;
            }
        }

        return cRole.GetCustomRoleTypes() switch
        {
            CustomRoleTypes.Impostor => cRole is not CustomRoles.Tairou,
            _ => true,
        };
    }
    public override void CheckWinner(GameOverReason reason)
    {
        if (Player.IsWinner(CustomWinner.Crewmate) && Player.IsLovers() is false &&
        Player.Is(CustomRoles.Amanojaku) is false)
        {
            // 勝利に必要なキル数に届いていない場合
            if (CanwinKillcount > NowKillcount)
            {
                CustomWinnerHolder.CantWinPlayerIds.Add(Player.PlayerId);
                Logger.Info($"狼少年はキルしてないから負け！", "Wolfboy");
            }
        }
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        if (CanwinKillcount is 0) return "";

        var teamtext = "";
        if (IsCountImpostor) teamtext += $"<#ff1919>{GetString("Impostor")}</color>";
        if (IsCountMadmate) teamtext += $"<#ff7f50>{GetString("Madmate")}</color>";
        if (IsCountCrew) teamtext += $"<#8cffff>{GetString("Crewmate")}</color>";
        if (IsCountNeutral) teamtext += $"<#cccccc>{GetString("Neutral")}</color>";
        return string.Format(GetString("WolfBoy_LowerText"), CanwinKillcount, teamtext);
    }
}
