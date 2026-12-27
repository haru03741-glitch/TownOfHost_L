using System.Collections.Generic;
using System.Linq;

using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

/// <summary>インフェクト・インフェクデッドの感染。決めた数の会議が過ぎると、会議の始めに役職がインフェクデッドになる。本人には知らせない</summary>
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
