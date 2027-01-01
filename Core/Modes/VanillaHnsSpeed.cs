using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Modules;

namespace TownOfHostL.Core.Modes;

[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsSpeed
{
    private const float Stopped = 0.0001f;

    private static readonly Dictionary<byte, Dictionary<string, float>> factors = new();
    private static readonly Dictionary<byte, (float Speed, float? Vision)> sent = new();
    private static readonly Dictionary<byte, float?> visions = new();
    private static readonly OptionSender sender = new();

    private static bool closed;

    internal static bool NeedsTick => factors.Count > 0;

    internal static void Reset()
    {
        closed = false;
        factors.Clear();
        visions.Clear();
        sent.Clear();
    }

    public static void Set(byte id, string why, float factor)
    {
        if (closed) return;
        if (!factors.TryGetValue(id, out var map)) factors[id] = map = new();
        map[why] = factor;
    }

    public static void SetVision(byte id, float? vision)
    {
        if (closed) return;
        factors.TryAdd(id, new());
        visions[id] = vision;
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

    /// GameManager を出し直すと全員に同じ設定が届くので、人ごとの速さと視界を送り直す。
    internal static void Resend() => sent.Clear();

    internal static void Tick()
    {
        foreach (var id in factors.Keys)
        {
            var now = (Speed: Of(id), Vision: visions.GetValueOrDefault(id));
            if (sent.GetValueOrDefault(id, (1f, null)) == now) continue;
            sent[id] = now;
            if (Players.ById(id) is not { } pc || pc.AmOwner || pc.Data == null || pc.Data.Disconnected) continue;
            sender.Send(pc, w => sender.WriteOptions(w, now.Speed, now.Vision));
            Logger.Info($"{pc.Data.PlayerName} の速さ ×{now.Speed:0.##}・視界 {now.Vision?.ToString("0.##") ?? "そのまま"}", nameof(VanillaHnsSpeed));
        }
    }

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

        public void WriteOptions(MessageWriter w, float factor, float? vision)
        {
            var o = Options;
            float speed = o.PlayerSpeedMod, crew = o.CrewLightMod, seeker = o.ImpostorLightMod;
            try
            {
                o.PlayerSpeedMod = speed * factor;
                if (vision is { } light) o.CrewLightMod = o.ImpostorLightMod = light;
                var bytes = Serialize(o.Cast<IGameOptions>());
                if (bytes == null) return;
                for (byte i = 0; i < GameManager.Instance.LogicComponents.Count; i++)
                    if (GameManager.Instance.LogicComponents[i].TryCast<LogicOptions>() != null) WriteOptionsData(w, bytes, i);
            }
            finally
            {
                o.PlayerSpeedMod = speed;
                o.CrewLightMod = crew;
                o.ImpostorLightMod = seeker;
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

    [HarmonyPatch(typeof(GameManager), nameof(GameManager.RpcEndGame))]
    private static class EndPatch
    {
        public static void Prefix()
        {
            if (!AmongUsClient.Instance.AmHost) return;
            try
            {
                foreach (var map in factors.Values) map.Clear();
                visions.Clear();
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
