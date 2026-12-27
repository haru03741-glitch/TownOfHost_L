using TownOfHostL.Core.Win;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.CatchCat;

static class GameEnd
{
    public static readonly GameEndRuleSet Rules = new(CheckGameEndByLivingPlayers);

    public static bool CheckGameEndByLivingPlayers(out GameOverReason reason)
    {
        reason = GameOverReason.ImpostorsByKill;

        int[] counts = Common.CountLivingPlayersByPredicates(
            pc => pc.Is(CustomRoles.CCRedLeader),
            pc => pc.Is(CustomRoles.CCBlueLeader),
            pc => pc.Is(CustomRoles.CCYellowLeader),
            pc => pc.Is(CustomRoles.CCNoCat),
            pc => pc.Is(CustomRoles.CCRedCat),
            pc => pc.Is(CustomRoles.CCBlueCat),
            pc => pc.Is(CustomRoles.CCYellowCat)
        );
        int Leader = counts[0] + counts[1] + counts[2];
        int NoCat = counts[3];
        int RedTeam = counts[0] + counts[4];
        int BlueTeam = counts[1] + counts[5];
        int YellowTeam = counts[2] + counts[6];

        if (Leader == 0 && NoCat == 0)
        {
            reason = GameOverReason.ImpostorsByKill;
            CustomWinnerHolder.ResetAndSetWinner(CustomWinner.None);
        }
        else if (Leader == 1)
        {
            reason = GameOverReason.ImpostorsByKill;
            if (counts[0] == 1)
            {
                CustomWinnerHolder.ResetAndSetWinner(CustomWinner.RedL);
                CustomWinnerHolder.AdditionalWinnerRoles.Add(CustomRoles.CCRedCat);
                CustomWinnerHolder.WinnerRoles.Add(CustomRoles.CCRedLeader);
                CustomWinnerHolder.WinnerRoles.Add(CustomRoles.CCRedCat);
            }
            else if (counts[1] == 1)
            {
                CustomWinnerHolder.ResetAndSetWinner(CustomWinner.BlueL);
                CustomWinnerHolder.AdditionalWinnerRoles.Add(CustomRoles.CCBlueCat);
                CustomWinnerHolder.WinnerRoles.Add(CustomRoles.CCBlueLeader);
                CustomWinnerHolder.WinnerRoles.Add(CustomRoles.CCBlueCat);
            }
            else if (counts[2] == 1)
            {
                CustomWinnerHolder.ResetAndSetWinner(CustomWinner.YellowL);
                CustomWinnerHolder.AdditionalWinnerRoles.Add(CustomRoles.CCYellowCat);
                CustomWinnerHolder.WinnerRoles.Add(CustomRoles.CCYellowLeader);
                CustomWinnerHolder.WinnerRoles.Add(CustomRoles.CCYellowCat);
            }
        }
        else if (NoCat <= 0)
        {
            reason = GameOverReason.ImpostorsByKill;

            if (RedTeam > BlueTeam && RedTeam > YellowTeam)
            {
                CustomWinnerHolder.ResetAndSetWinner(CustomWinner.RedL);
                CustomWinnerHolder.AdditionalWinnerRoles.Add(CustomRoles.CCRedCat);
                CustomWinnerHolder.WinnerRoles.Add(CustomRoles.CCRedLeader);
                CustomWinnerHolder.WinnerRoles.Add(CustomRoles.CCRedCat);
            }
            else if (RedTeam < BlueTeam && BlueTeam > YellowTeam)
            {
                CustomWinnerHolder.ResetAndSetWinner(CustomWinner.BlueL);
                CustomWinnerHolder.AdditionalWinnerRoles.Add(CustomRoles.CCBlueCat);
                CustomWinnerHolder.WinnerRoles.Add(CustomRoles.CCBlueLeader);
                CustomWinnerHolder.WinnerRoles.Add(CustomRoles.CCBlueCat);
            }
            else if (RedTeam < YellowTeam && BlueTeam < YellowTeam)
            {
                CustomWinnerHolder.ResetAndSetWinner(CustomWinner.YellowL);
                CustomWinnerHolder.AdditionalWinnerRoles.Add(CustomRoles.CCYellowCat);
                CustomWinnerHolder.WinnerRoles.Add(CustomRoles.CCYellowLeader);
                CustomWinnerHolder.WinnerRoles.Add(CustomRoles.CCYellowCat);
            }
        }
        else if (Leader == 0)
        {
            reason = GameOverReason.ImpostorDisconnect;
            CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Draw);
        }
        else return false;

        return true;
    }
}