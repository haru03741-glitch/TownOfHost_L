using System.Collections.Generic;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <remarks>ホストから絵札を送る方法は End K not (waffle-ful/Aeterna-End-K-not Modules/SpiritGuideCards.cs) を元にした。</remarks>
public static class SpiritGuideCards
{
    public const byte DeadBody = 20;
    public const byte Vent = 35;
    public const byte PirateFlag = 40;
    public const byte StopHand = 48;
    public const byte Warning = 52;
    public const byte Question = 53;

    private const float MinInterval = 2f;
    private static readonly Dictionary<byte, float> lastSent = new();

    [Attributes.GameModuleInitializer]
    public static void Init() => lastSent.Clear();

    public static bool Send(PlayerControl target, params byte[] cards)
    {
        if (!AmongUsClient.Instance.AmHost || target == null || cards == null || cards.Length == 0) return false;
        if (!GameStates.IsInTask || !Main.introDestroyed || ExileController.Instance) return false;
        if (target.Data == null || target.Data.Disconnected) return false;
        var ship = ShipStatus.Instance;
        if (ship == null || Utils.IsActive(SystemTypes.Comms)) return false;

        float now = Time.realtimeSinceStartup;
        if (lastSent.TryGetValue(target.PlayerId, out var last) && now - last < MinInterval) return false;

        int count = ship.GetSocialMediumSpriteList()?.Count ?? 0;
        var indices = new List<byte>(cards.Length);
        foreach (var c in cards) if (c < count) indices.Add(c);
        if (indices.Count == 0) return false;

        if (target.AmOwner)
        {
            if (ship.socialMediumFeedSystem == null) return false;
            ship.socialMediumFeedSystem.AddImageToFeed(indices.ToArray());
        }
        else
        {
            int clientId = target.GetClientId();
            if (clientId < 0) return false;
            ship.SendSpiritGuideMessage(indices.ToArray(), clientId);
        }
        lastSent[target.PlayerId] = now;
        Logger.Info($"{target.GetNameWithRole()} <= [{string.Join(",", indices)}]", "SpiritGuideCards");
        return true;
    }
}
