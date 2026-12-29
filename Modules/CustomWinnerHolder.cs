using System.Collections.Generic;
using Hazel;

using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;

namespace TownOfHostL
{
    public static partial class CustomWinnerHolder
    {
        public static CustomWinner WinnerTeam;
        public static HashSet<CustomRoles> AdditionalWinnerRoles;
        public static HashSet<CustomRoles> WinnerRoles;
        public static HashSet<byte> WinnerIds;
        public static HashSet<byte> NeutralWinnerIds;
        public static HashSet<byte> CantWinPlayerIds;
        public static HashSet<CustomWinner> winners;

        [GameModuleInitializer, PluginModuleInitializer]
        public static void Reset()
        {
            WinnerTeam = CustomWinner.Default;
            WinPriority = -1;
            AdditionalWinnerRoles = new();
            WinnerRoles = new();
            WinnerIds = new();
            NeutralWinnerIds = new();
            CantWinPlayerIds = new();
            winners = new();
        }
        public static void ResetAndSetWinner(CustomWinner winner)
        {
            if (GameEndChecker.EndingStarted || !Modules.RoleMoves.TryTranslate(ref winner)) return;
            Reset();
            WinnerTeam = winner;
            winners.Add(winner);
        }

    }
}
