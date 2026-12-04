using System.Collections.Generic;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// インフルエンサーの絵札 (本編の SpiritGuideMessage) を 1 人の画面に出す。
/// 送り主のプレイヤーを持たない ShipStatus からの宛先つき RPC で、中身は全員が持っている絵札の番号だけなので、
/// MOD なしのクライアントにも出る。宛先以外の画面には出ない。通信妨害中は受け手が捨てるので送らない。
/// </summary>
/// <remarks>ホストから絵札を送る方法は End K not (waffle-ful/Aeterna-End-K-not Modules/SpiritGuideCards.cs) を元にした。</remarks>
public static class SpiritGuideCards
{
    // 番号は ShipStatus.GetSocialMediumSpriteList の並び (2026.9.29〜2026.12.1)
    public const byte DeadBody = 20;
    public const byte Vent = 35;
    public const byte PirateFlag = 40;
    public const byte StopHand = 48;
    public const byte Warning = 52;
    public const byte Question = 53;

    /// <summary>同じ人へ続けて送る間隔の下限 (秒)</summary>
    private const float MinInterval = 2f;
    private static readonly Dictionary<byte, float> lastSent = new();

    [Attributes.GameModuleInitializer]
    public static void Init() => lastSent.Clear();

    /// <summary>送れたら true。会議中・通信妨害中・間隔の内側・切断済みは送らない</summary>
    public static bool Send(PlayerControl target, params byte[] cards)
    {
        if (!AmongUsClient.Instance.AmHost || target == null || cards == null || cards.Length == 0) return false;
        // イントロが終わるまでは送らない (開始直後の送りを増やさない)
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
