using System.Collections.Generic;
using System.Linq;

using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

public static class InfectedTracker
{
    private static readonly Dictionary<byte, int> turnsLeft = new();

    [GameModuleInitializer]
    public static void Reset() => turnsLeft.Clear();

    public static void Infect(byte playerId, int turns) => turnsLeft.TryAdd(playerId, turns);

    public static void OnMeetingStart()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        foreach (var id in turnsLeft.Keys.ToArray())
        {
            if (--turnsLeft[id] > 0) continue;
            turnsLeft.Remove(id);
            var pc = Utils.GetPlayerById(id);
            if (pc != null && pc.IsAlive()) pc.RpcChangeRole(CustomRoles.Infected);
        }
    }
}
