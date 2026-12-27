using System.Collections.Generic;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

// 切断される本数の4割に収まる。残りは、数を決められない送り元 (死亡に伴う1本など) と大人数の余裕に回す。
public static class SnapToBudget
{
    const float Capacity = 100f;
    const float RefillPerSecond = 4f;
    const float MaxDebt = 20f;

    const float WarnWindow = 6f;
    const int WarnCount = 200;

    static float tokens = Capacity;
    static float refilledAt;
    static float lastRefuseLogAt = -1f;
    static readonly Queue<float> sentAt = new();
    static float lastWarnAt = -WarnWindow;

    static void Refill(float now)
    {
        tokens = Mathf.Min(Capacity, tokens + (now - refilledAt) * RefillPerSecond);
        refilledAt = now;
    }

    public static bool CanSend()
    {
        if (!OfficialServer.IsActive) return true;
        float now = Time.realtimeSinceStartup;
        Refill(now);
        if (tokens >= 1f) return true;

        if (now - lastRefuseLogAt > 1f)
        {
            lastRefuseLogAt = now;
            Logger.Warn("SnapTo の送信が多すぎるため、TP を取りやめました", "SnapToBudget");
        }
        return false;
    }

    public static bool HasHeadroom(float reserve)
    {
        if (!OfficialServer.IsActive) return true;
        Refill(Time.realtimeSinceStartup);
        return tokens >= reserve;
    }

    public static void Record()
    {
        float now = Time.realtimeSinceStartup;
        Refill(now);
        tokens = Mathf.Max(-MaxDebt, tokens - 1f);

        sentAt.Enqueue(now);
        while (sentAt.Count > 0 && now - sentAt.Peek() > WarnWindow) sentAt.Dequeue();
        if (sentAt.Count >= WarnCount && now - lastWarnAt > WarnWindow)
        {
            lastWarnAt = now;
            Logger.Warn($"SnapTo が直近{WarnWindow}秒で{sentAt.Count}本 (公式サーバーは約330本で切断)", "SnapToBudget");
        }
    }
}
