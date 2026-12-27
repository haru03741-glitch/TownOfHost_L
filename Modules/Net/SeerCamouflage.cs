using System.Collections.Generic;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Attributes;

namespace TownOfHostL.Modules.Net;

public static class SeerCamouflage
{
    const int PerChunk = 4;
    const float ChunkGap = 0.25f;

    static readonly HashSet<byte> seers = new();
    static readonly Dictionary<byte, int> generation = new();
    static readonly Dictionary<byte, bool> pending = new();

    static NetworkedPlayerInfo.PlayerOutfit UnknownOutfit => new NetworkedPlayerInfo.PlayerOutfit().Set("", 15, "", "", "", "");

    public static bool IsActive(byte seerId) => seers.Count > 0 && seers.Contains(seerId);

    [GameModuleInitializer]
    public static void Init()
    {
        seers.Clear();
        generation.Clear();
        pending.Clear();
    }

    public static void Begin(PlayerControl seer)
    {
        if (seer == null || !AmongUsClient.Instance.AmHost || !seers.Add(seer.PlayerId)) return;
        Logger.Info($"見分けられなくする: {seer.GetNameWithRole()}", nameof(SeerCamouflage));
        Utils.NotifyRolesNow(SpecifySeer: seer);
        Request(seer, disguise: true);
    }

    public static void End(PlayerControl seer)
    {
        if (seer == null || !seers.Remove(seer.PlayerId)) return;
        Logger.Info($"見分けを戻す: {seer.GetNameWithRole()}", nameof(SeerCamouflage));
        Utils.NotifyRolesNow(SpecifySeer: seer);
        Request(seer, disguise: false);
    }

    static void Request(PlayerControl seer, bool disguise)
    {
        int gen = generation.GetValueOrDefault(seer.PlayerId) + 1;
        generation[seer.PlayerId] = gen;
        if (!CanSend())
        {
            pending[seer.PlayerId] = disguise;
            return;
        }
        pending.Remove(seer.PlayerId);
        Send(seer, disguise, gen);
    }

    static bool CanSend() => !GameDataSerializePatch.DontTouch && !AntiBlackout.IsCached && !GameManagerWindow.InWindow;

    static void FlushPending()
    {
        if (pending.Count == 0 || AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost || !CanSend()) return;
        foreach (var (seerId, disguise) in new List<KeyValuePair<byte, bool>>(pending))
        {
            pending.Remove(seerId);
            var seer = Utils.GetPlayerById(seerId);
            if (seer != null) Send(seer, disguise, generation.GetValueOrDefault(seerId));
        }
    }

    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.FixedUpdate))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class TickPatch
    {
        public static void Postfix() => FlushPending();
    }

    static void Send(PlayerControl seer, bool disguise, int gen)
    {
        if (seer.AmOwner)
        {
            SetLocally(seer, disguise);
            return;
        }
        if (seer.LacksClient("SeerCamouflage")) return;
        int clientId = seer.GetClientId();

        var groups = new List<List<byte>>();
        foreach (var target in Main.AllPlayerControls)
        {
            if (target.PlayerId == seer.PlayerId || target.Data == null || target.Data.Disconnected) continue;
            if (disguise && !target.IsAlive()) continue;
            if (groups.Count == 0 || groups[^1].Count >= PerChunk) groups.Add(new());
            groups[^1].Add(target.PlayerId);
        }

        byte seerId = seer.PlayerId;
        for (int i = 0; i < groups.Count; i++)
        {
            var targets = groups[i];
            void SendChunk()
            {
                if (generation.GetValueOrDefault(seerId) != gen || !GameStates.IsInGame) return;
                var seerNow = Utils.GetPlayerById(seerId);
                if (seerNow == null || seerNow.LacksClient("SeerCamouflage")) return;
                if (!CanSend())
                {
                    // 送れない間 (暗転対策の退避など) は、送れるようになってから全員分を送り直す
                    pending[seerId] = disguise;
                    return;
                }
                var writer = MessageWriter.Get(SendOption.Reliable);
                try
                {
                    writer.StartMessage(6);
                    writer.Write(AmongUsClient.Instance.GameId);
                    writer.WritePacked(clientId);
                    int written = 0;
                    foreach (var id in targets)
                    {
                        var target = Utils.GetPlayerById(id);
                        if (target == null || target.Data == null || target.Data.Disconnected) continue;
                        if (disguise && !target.IsAlive()) continue;
                        WriteTarget(writer, target, disguise);
                        written++;
                    }
                    writer.EndMessage();
                    if (written > 0) AmongUsClient.Instance.SendOrDisconnect(writer);
                }
                finally { writer.Recycle(); }
                ResendNames(seerId, targets);
            }
            if (i == 0) SendChunk();
            else _ = new LateTask(SendChunk, ChunkGap * i, "SeerCamouflage");
        }
    }

    static void WriteTarget(MessageWriter writer, PlayerControl target, bool disguise)
    {
        var data = target.Data;
        Dictionary<PlayerOutfitType, NetworkedPlayerInfo.PlayerOutfit> saved = null;
        if (disguise)
        {
            saved = new();
            foreach (var kv in data.Outfits) saved[kv.Key] = kv.Value;
            data.Outfits[PlayerOutfitType.Default] = UnknownOutfit;
            if (saved.ContainsKey(PlayerOutfitType.Shapeshifted)) data.Outfits[PlayerOutfitType.Shapeshifted] = UnknownOutfit;
        }
        GameDataSerializePatch.SerializeMessageCount++;
        uint dirty = data.DirtyBits;
        try
        {
            writer.StartMessage(1);
            writer.WritePacked(data.NetId);
            data.Serialize(writer, false);
            writer.EndMessage();
        }
        finally
        {
            data.DirtyBits = dirty;
            GameDataSerializePatch.SerializeMessageCount--;
            if (saved != null) foreach (var kv in saved) data.Outfits[kv.Key] = kv.Value;
        }
        if (!target.IsAlive()) return;

        PlayerControl shiftTo = null;
        if (!disguise && Main.CheckShapeshift.TryGetValue(target.PlayerId, out var shifted) && shifted
            && Main.ShapeshiftTarget.TryGetValue(target.PlayerId, out var toId) && toId != target.PlayerId)
            shiftTo = Utils.GetPlayerById(toId);
        writer.StartMessage(2);
        writer.WritePacked(target.NetId);
        writer.Write((byte)RpcCalls.Shapeshift);
        writer.WriteNetObject(shiftTo ?? target);
        writer.Write(false);
        writer.EndMessage();
    }

    static void ResendNames(byte seerId, List<byte> targets)
    {
        var seer = Utils.GetPlayerById(seerId);
        if (seer == null || Main.LastNotifyNames == null) return;
        foreach (var id in targets)
        {
            var target = Utils.GetPlayerById(id);
            if (target == null) continue;
            if (Main.LastNotifyNames.TryGetValue((id, seerId), out var name) && name != null)
                target.RpcSetNamePrivate(name, true, seer, force: true);
        }
    }

    static void SetLocally(PlayerControl seer, bool disguise)
    {
        foreach (var target in Main.AllPlayerControls)
        {
            if (target.PlayerId == seer.PlayerId || target.Data == null || !target.IsAlive()) continue;
            try
            {
                if (disguise) target.RawSetOutfit(UnknownOutfit, PlayerOutfitType.Default);
                else
                {
                    var type = target.CurrentOutfitType == PlayerOutfitType.Shapeshifted ? PlayerOutfitType.Shapeshifted : PlayerOutfitType.Default;
                    if (!target.Data.Outfits.TryGetValue(type, out var outfit) || outfit == null) (type, outfit) = (PlayerOutfitType.Default, target.Data.DefaultOutfit);
                    target.RawSetOutfit(outfit, type);
                }
            }
            catch (System.Exception ex) { Logger.Exception(ex, nameof(SeerCamouflage)); }
        }
        Utils.NotifyRoles(SpecifySeer: seer);
    }
}
