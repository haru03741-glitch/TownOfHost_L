using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Modules;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 本編のかくれんぼで、足の速さを 1 人ずつ変える部品。誰をどうするかは使う側 (捕まえた後の隙・氷鬼・全力疾走・最後の 1 人) が決める。
/// 客は手元の設定で自分の速さを決めるので、速さだけを替えた設定を本人に送る。ホスト自身は手元の計算に掛ける。
/// </summary>
[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsSpeed
{
    // 止める時も 0 にはしない
    private const float Stopped = 0.0001f;

    // 理由ごとの倍率。同じ人に重なったら掛ける
    private static readonly Dictionary<byte, Dictionary<string, float>> factors = new();
    private static readonly Dictionary<byte, float> sent = new();
    private static readonly OptionSender sender = new();

    // 試合の終わりに全員を戻した後は、次の試合の配役まで速さを替えない
    private static bool closed;

    internal static void Reset()
    {
        closed = false;
        factors.Clear();
        sent.Clear();
    }

    /// <summary>倍率を掛ける。0 で止まる。送るのは次の Tick (同じコマの変更は 1 通にまとまる)。</summary>
    public static void Set(byte id, string why, float factor)
    {
        if (closed) return;
        if (!factors.TryGetValue(id, out var map)) factors[id] = map = new();
        map[why] = factor;
    }

    public static void Clear(byte id, string why)
    {
        if (factors.TryGetValue(id, out var map)) map.Remove(why);
    }

    public static float Of(byte id)
    {
        float f = 1f;
        if (factors.TryGetValue(id, out var map))
            foreach (var x in map.Values) f *= x;
        return f <= 0f ? Stopped : f;
    }

    internal static void Tick()
    {
        foreach (var id in factors.Keys)
        {
            float now = Of(id);
            if (sent.GetValueOrDefault(id, 1f) == now) continue;
            sent[id] = now;
            if (Players.ById(id) is not { } pc || pc.AmOwner || pc.Data == null || pc.Data.Disconnected) continue;
            sender.Send(pc, w => sender.WriteOptions(w, now));
            Logger.Info($"{pc.Data.PlayerName} の速さ ×{now:0.##}", nameof(VanillaHnsSpeed));
        }
    }

    /// <summary>
    /// 殺さずに捕まえた鬼のキルを済ませる。失敗したキル (FailedError) は何も出ないので、本人にだけ守られたキルを返す。
    /// 守りのはじける演出が手応えになり、キルボタンも少し待つ (かくれんぼのキルの待ち時間は客の手元で 1 秒に決まり、延ばせない)。
    /// </summary>
    public static void FinishCatch(PlayerControl seeker, PlayerControl target)
    {
        if (seeker.AmOwner)
        {
            seeker.MurderPlayer(target, MurderResultFlags.FailedProtected);
            return;
        }
        var writer = AmongUsClient.Instance.StartRpcImmediately(seeker.NetId, (byte)RpcCalls.MurderPlayer, SendOption.Reliable, seeker.OwnerId);
        writer.WriteNetObject(target);
        writer.Write((int)MurderResultFlags.FailedProtected);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }

    private sealed class OptionSender : GameOptionsSender
    {
        public override IGameOptions BasedGameOptions => null;
        public override bool IsDirty { get; protected set; }
        public override IGameOptions BuildGameOptions() => null;

        public HideNSeekGameOptionsV12 Options => GameOptionsManager.Instance.currentHideNSeekGameOptions;

        // 部屋の設定を書き換えて書き出し、すぐ戻す (同じコマの中なので、全員宛ての送信には混ざらない)
        public void WriteOptions(MessageWriter w, float factor)
        {
            var o = Options;
            float speed = o.PlayerSpeedMod;
            try
            {
                o.PlayerSpeedMod = speed * factor;
                var bytes = Serialize(o.Cast<IGameOptions>());
                if (bytes == null) return;
                for (byte i = 0; i < GameManager.Instance.LogicComponents.Count; i++)
                    if (GameManager.Instance.LogicComponents[i].TryCast<LogicOptions>() != null) WriteOptionsData(w, bytes, i);
            }
            finally
            {
                o.PlayerSpeedMod = speed;
            }
        }

        public void Send(PlayerControl pc, Action<MessageWriter> write)
        {
            var msg = MessageWriter.Get(SendOption.Reliable);
            try
            {
                msg.StartMessage(6);
                msg.Write(AmongUsClient.Instance.GameId);
                msg.WritePacked(pc.OwnerId);
                int head = msg.Length;
                write(msg);
                // 中身の無いパケットは送らない
                if (msg.Length == head) return;
                msg.EndMessage();
                AmongUsClient.Instance.SendOrDisconnect(msg);
            }
            finally { msg.Recycle(); }
        }
    }

    [HarmonyPatch(typeof(LogicOptionsHnS), nameof(LogicOptionsHnS.GetPlayerSpeedMod))]
    private static class HostSpeedPatch
    {
        public static void Postfix([HarmonyArgument(0)] PlayerControl pc, ref float __result)
        {
            if (factors.Count == 0 || pc == null || !pc.AmOwner || !AmongUsClient.Instance.AmHost) return;
            __result *= Of(pc.PlayerId);
        }
    }

    // 試合が終わったら、次のロビーへ持ち越さないよう元の速さへ戻す
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.RpcEndGame))]
    private static class EndPatch
    {
        public static void Prefix()
        {
            if (!AmongUsClient.Instance.AmHost) return;
            try
            {
                foreach (var map in factors.Values) map.Clear();
                Tick();
            }
            catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsSpeed)); }
            Reset();
            closed = true;
        }
    }

    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Start))]
    private static class LobbyPatch
    {
        public static void Postfix()
        {
            Reset();
            VanillaHnsFreeze.Reset();
        }
    }
}
