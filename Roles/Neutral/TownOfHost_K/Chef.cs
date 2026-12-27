using System.Collections.Generic;
using AmongUs.GameOptions;
using HarmonyLib;
using Hazel;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Madmate;

namespace TownOfHostL.Roles.Neutral;

public sealed class Chef : PortedRole, IKiller, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Chef),
            player => new Chef(player),
            CustomRoles.Chef,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 50700,
            SetUpOptionItem,
            "ch",
            "#c79b2c",
            true,
            introSound: () => GetIntroSound(RoleTypes.Crewmate)
        );
    public Chef(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.False
    )
    {
        ChefTarget = new(GameData.Instance.PlayerCount);
        addwincheck = false;

        CanSeeNowAlivePlayerCount = OptionCanSeeNowAlivePlayer.GetBool();
        TurnStartCooldown = OptionTurnStartCooldown.GetFloat();
    }

    public bool CanKill { get; private set; } = false;
    public List<byte> ChefTarget;
    static OptionItem OptionCanSeeNowAlivePlayer; static bool CanSeeNowAlivePlayerCount;
    static OptionItem OptionTurnStartCooldown; static float TurnStartCooldown;
    public static void SetUpOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 1);
        OptionCanSeeNowAlivePlayer = BooleanOptionItem.Create(RoleInfo, "ArsonistCanSeeAllplayer", false, false);
        OptionTurnStartCooldown = FloatOptionItem.Create(RoleInfo, "ChefTurnStartCooldown", new(0, 180, 0.5f), 10, false).SetValueFormat(OptionFormat.Seconds);
        OverrideKilldistance.Create(RoleInfo);
    }
    bool addwincheck;
    public override bool NeedsSeenNames => true;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;
    public bool CanUseKillButton() => true;
    public override void Add()
    {
        if (SuddenDeath.TeamMode)
        {
            Main.AllPlayerControls.DoIf(pc => SuddenDeath.SameTeam(pc.PlayerId, Player.PlayerId),
            pc => ChefTarget.Add(pc.PlayerId));
        }
    }
    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("ChefButtonText");
        return true;
    }
    public float CalculateKillCooldown() => TurnStartCooldown;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(false);
    }
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;
        if (target.GetRoleClass() is MadPsycho ms)
        {
            info.DoKill = false;
            ms.Psycho(Player, 1);
            return;
        }
        if (ChefTarget.Contains(target.PlayerId))
        {
            info.DoKill = false;
            return;
        }
        killer.SetKillCooldown(1);
        ChefTarget.Add(target.PlayerId);
        Utils.NotifyRoles(SpecifySeer: Player);
        Logger.Info($"Player: {Player.name},Target: {target.name}", "Chef");
        info.DoKill = false;
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen, bool isForMeeting = false)
    {
        //seenが省略の場合seer
        seen ??= seer;
        if (seer == seen)
        {
            var chefdata = GetCheftargetCount();
            return Player.IsAlive() && chefdata.Item1 == chefdata.Item2 ? "<color=#dddd00>★</color>" : "";
        }
        else
            if (ChefTarget.Contains(seen.PlayerId))
                return Utils.ColorString(RoleInfo.RoleColor, "▲");
            else return "";
    }
    public override string GetProgressText(bool comms = false)
    {
        var chefdata = GetCheftargetCount();
        var Denominator = "?";
        if (CanSeeNowAlivePlayerCount || GameStates.CalledMeeting) Denominator = $"{chefdata.Item2}";
        return Utils.ColorString(RoleInfo.RoleColor.ShadeColor(0.25f), $"({chefdata.Item1}/{Denominator})");
    }
    public (int givencount, int allplayercount) GetCheftargetCount()
    {
        int given = 0, all = 0;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc.PlayerId == Player.PlayerId) continue;

            all++;
            if (ChefTarget.Contains(pc.PlayerId))
                given++;
        }
        return (given, all);
    }
    public bool CheckWin(ref CustomRoles winnerRole)
    {
        if (addwincheck) return false;
        var chefdata = GetCheftargetCount();
        if (Player.IsAlive() && chefdata.Item1 == chefdata.Item2)
        {
            return true;
        }
        return false;
    }
    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (!AmongUsClient.Instance.AmHost || Player.PlayerId != exiled.PlayerId) return;
        var chefdata = GetCheftargetCount();
        if (chefdata.Item1 != chefdata.Item2) return;

        addwincheck = CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Chef, Player.PlayerId);
        if (addwincheck)
        {
            CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);
        }
        DecidedWinner = true;
    }
}
