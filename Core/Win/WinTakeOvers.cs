using System.Collections.Generic;

using TownOfHostL.Roles.Core;

namespace TownOfHostL.Core.Win;

public enum WinTakeOverStage
{
    BaseTeamWin,
    OnGameEnd,
    AfterSoloWins,
}

public delegate bool WinTakeOverCheck(ref GameOverReason reason, CustomWinner team);

public sealed class WinTakeOver
{
    public readonly WinTakeOverStage Stage;
    public readonly int Order;
    public readonly WinTakeOverCheck Check;

    public WinTakeOver(WinTakeOverStage stage, int order, WinTakeOverCheck check)
    {
        Stage = stage;
        Order = order;
        Check = check;
    }
}

public static class WinTakeOvers
{
    private static WinTakeOver[][] byStage;
    public static void Forget() => byStage = null;

    private static WinTakeOver[] Get(WinTakeOverStage stage)
    {
        if (byStage == null)
        {
            var lists = new List<WinTakeOver>[System.Enum.GetValues(typeof(WinTakeOverStage)).Length];
            for (var i = 0; i < lists.Length; i++) lists[i] = new();
            foreach (var info in CustomRoleManager.AllRolesInfo.Values)
            {
                if (info.WinTakeOvers == null) continue;
                foreach (var takeOver in info.WinTakeOvers) lists[(int)takeOver.Stage].Add(takeOver);
            }
            byStage = new WinTakeOver[lists.Length][];
            for (var i = 0; i < lists.Length; i++)
            {
                lists[i].Sort((a, b) => a.Order.CompareTo(b.Order));
                byStage[i] = lists[i].ToArray();
            }
        }
        return byStage[(int)stage];
    }

    public static bool RunBaseTeamWin(ref GameOverReason reason, CustomWinner team)
    {
        foreach (var takeOver in Get(WinTakeOverStage.BaseTeamWin))
            if (SafeCheck(takeOver, ref reason, team)) return true;
        return false;
    }

    public static void RunOnGameEnd(ref GameOverReason reason)
    {
        var team = CustomWinnerHolder.WinnerTeam;
        if (team is CustomWinner.Default or CustomWinner.Draw) return;
        if (reason == GameOverReason.ImpostorsBySabotage && team is not CustomWinner.None) return;
        foreach (var takeOver in Get(WinTakeOverStage.OnGameEnd)) SafeCheck(takeOver, ref reason, team);
    }

    public static void RunAfterSoloWins(ref GameOverReason reason, CustomWinner originalTeam)
    {
        if (CustomWinnerHolder.WinnerTeam is CustomWinner.Draw) return;
        if (reason == GameOverReason.ImpostorsBySabotage) return;
        foreach (var takeOver in Get(WinTakeOverStage.AfterSoloWins)) SafeCheck(takeOver, ref reason, originalTeam);
    }

    private static bool SafeCheck(WinTakeOver takeOver, ref GameOverReason reason, CustomWinner team)
    {
        try { return takeOver.Check(ref reason, team); }
        catch (System.Exception ex) { Logger.Exception(ex, "WinTakeOver"); return false; }
    }
}
