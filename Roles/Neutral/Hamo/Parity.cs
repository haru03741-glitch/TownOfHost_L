using TownOfHostL.Core.Win;
using System.Collections.Generic;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;

public sealed class Parity : PortedRole, IKiller, ISystemTypeUpdateHook
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Parity),
            player => new Parity(player),
            CustomRoles.Parity,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 93600,
            SetupOptionItem,
            "par",
            "#9B59B6",
            isDesyncImpostor: true,
            countType: CountTypes.Crew,
            winTakeOvers: [new(WinTakeOverStage.AfterSoloWins, 230, (ref GameOverReason reason, CustomWinner team) => CheckWin())]
        );

    static OptionItem OptionKillCooldown;
    static OptionItem OptionCountSelfVote;
    static OptionItem OptionAdditionalWin;
    static OptionItem OptionCanFixReactor;
    enum OptionName { ParityCountSelfVote, ParityAdditionalWin, ParityCanFixReactor }

    static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 10);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 1f), 35f, false).SetValueFormat(OptionFormat.Seconds);
        OptionCountSelfVote = BooleanOptionItem.Create(RoleInfo, OptionName.ParityCountSelfVote, true, false);
        OptionAdditionalWin = BooleanOptionItem.Create(RoleInfo, OptionName.ParityAdditionalWin, false, false);
        OptionCanFixReactor = BooleanOptionItem.Create(RoleInfo, OptionName.ParityCanFixReactor, false, false);
    }

    public Parity(PlayerControl player) : base(RoleInfo, player, () => HasTask.False) { }

    int votes;
    public bool IsOdd => votes % 2 == 1;

    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();
    public bool CanUseKillButton() => Player.IsAlive() && IsOdd;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;

    public bool UpdateReactorSystem(ReactorSystemType reactorSystem, byte amount) => OptionCanFixReactor.GetBool() || !Player.IsAlive();

    public override bool VotingResults(ref NetworkedPlayerInfo Exiled, ref bool IsTie, Dictionary<byte, int> vote, byte[] mostVotedPlayers, bool ClearAndExile)
    {
        var n = vote != null && vote.TryGetValue(Player.PlayerId, out var c) ? c : 0;
        if (!OptionCountSelfVote.GetBool()
            && MeetingVoteManager.Instance?.AllVotes != null
            && MeetingVoteManager.Instance.AllVotes.TryGetValue(Player.PlayerId, out var mine)
            && mine.VotedFor == Player.PlayerId)
            n -= mine.NumVotes;
        votes = System.Math.Max(0, n);
        return false;
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        Player.ResetKillCooldown();
        Player.MarkDirtySettings();
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(IsOdd ? Palette.ImpostorRed : RoleInfo.RoleColor, $"({GetString(IsOdd ? "ParityOdd" : "ParityEven")}{votes})");

    public static bool CheckWin()
    {
        var won = false;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.GetRoleClass() is not Parity p || !pc.IsAlive() || p.IsOdd) continue;
            if (OptionAdditionalWin.GetBool())
            {
                if (!CustomWinnerHolder.WinnerIds.Contains(pc.PlayerId))
                {
                    CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
                    CustomWinnerHolder.AdditionalWinnerRoles.Add(CustomRoles.Parity);
                }
                continue;
            }
            if (!CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Parity, pc.PlayerId)) continue;
            CustomWinnerHolder.NeutralWinnerIds.Add(pc.PlayerId);
            won = true;
        }
        return won;
    }

}
