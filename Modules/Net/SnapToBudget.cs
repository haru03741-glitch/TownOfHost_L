using System.Collections.Generic;
using UnityEngine;

namespace TownOfHostL.Modules.Net;

// ホストが送る SnapTo の本数を管理する。公式サーバーは SnapTo を直近約6秒で約330本送るとホストを切断する
// (送る速さには関係なく本数で切られる)。
// 公式サーバーでは、最大100本・毎秒4本ずつ回復する財布から1本ずつ払う。任意の6秒で送れるのは約124本で、
// 切断される本数の4割に収まる。残りは、数を決められない送り元 (死亡に伴う1本など) と大人数の余裕に回す。
// 役職の TP は送る前に CanSend で確かめ、財布が空ならその TP を丸ごとやめる (ホストの側だけ動かすと、客と位置がずれる)。
public static class SnapToBudget
{
    const float Capacity = 100f;
    const float RefillPerSecond = 4f;
    // 止められない送信で財布が借りになっても、空けて待つのは最長でこの本数ぶんまで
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

    // SnapTo を 1 本送ってよいか。公式サーバー以外では常に true。数えるのは Record (送信の書き込み口) で行う。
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

    // 財布に reserve 本以上残っているか。途中の見た目だけの TP を、他の TP や仕上げの TP のために控える時に使う
    public static bool HasHeadroom(float reserve)
    {
        if (!OfficialServer.IsActive) return true;
        Refill(Time.realtimeSinceStartup);
        return tokens >= reserve;
    }

    // 見た目を隠し続けるための SnapTo (サイレントキラー) の上限。1 秒にこの本数まで送れ、ふつうの枠からは引かない
    // (引くと、隠している間ずっと他の TP が取りやめになる)。6 秒で 180 本なので、ふつうの枠 (124 本) と合わせても約 330 本に届かない
    const float StreamPerSecond = 30f;
    static float streamTokens = StreamPerSecond;
    static float streamRefilledAt;
    static bool streaming;

    /// <summary>隠し続けるための SnapTo を 1 本送る。上限に届いていれば送らずに false</summary>
    public static bool TryStream(System.Action send)
    {
        if (OfficialServer.IsActive)
        {
            float now = Time.realtimeSinceStartup;
            streamTokens = Mathf.Min(6f, streamTokens + (now - streamRefilledAt) * StreamPerSecond);
            streamRefilledAt = now;
            if (streamTokens < 1f) return false;
            streamTokens -= 1f;
        }
        streaming = true;
        try { send(); }
        finally { streaming = false; }
        return true;
    }

    // ホストが送った SnapTo を 1 本数える。止められない送信もここで払うので、財布は借りになることがある。
    public static void Record()
    {
        float now = Time.realtimeSinceStartup;
        Refill(now);
        if (!streaming) tokens = Mathf.Max(-MaxDebt, tokens - 1f);

        sentAt.Enqueue(now);
        while (sentAt.Count > 0 && now - sentAt.Peek() > WarnWindow) sentAt.Dequeue();
        if (sentAt.Count >= WarnCount && now - lastWarnAt > WarnWindow)
        {
            lastWarnAt = now;
            Logger.Warn($"SnapTo が直近{WarnWindow}秒で{sentAt.Count}本 (公式サーバーは約330本で切断)", "SnapToBudget");
        }
    }
}
