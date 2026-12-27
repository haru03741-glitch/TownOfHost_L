using System.Collections.Generic;
using Hazel;
using InnerNet;
using TownOfHostL.Attributes;

namespace TownOfHostL.Modules.Net;

// 謝辞: PlayerInfo の serialize と本人への Shapeshift で外見を配る方式は Endless Host Roles (Gurge44, GPL-3.0) に倣った。
public static class OutfitSync
{
    static readonly HashSet<byte> pending = new();
    static readonly List<byte> queue = new();
    const float Interval = 0.25f;
    const int PerInterval = 2;
    static float nextSendAt;
    const string MissingCosmeticId = "missing";

    [GameModuleInitializer]
    public static void Init()
    {
        pending.Clear();
        queue.Clear();
        nextSendAt = 0f;
    }

    public static bool Apply(PlayerControl target, NetworkedPlayerInfo.PlayerOutfit outfit)
    {
        if (!AmongUsClient.Instance.AmHost || target == null || outfit == null) return false;
        var data = target.Data;
        var current = data?.DefaultOutfit;
        if (current == null) return false;
        string plate = outfit.NamePlateId is { Length: > 0 } p && p != MissingCosmeticId ? p : null;
        bool samePlate = plate == null || current.NamePlateId == plate;
        string petId = PetAbility.KeepPet(target, outfit.PetId);
        if (current.ColorId == outfit.ColorId && current.HatId == outfit.HatId && current.SkinId == outfit.SkinId
            && current.VisorId == outfit.VisorId && current.PetId == petId && samePlate) return false;

        current.ColorId = outfit.ColorId;
        current.HatId = outfit.HatId ?? "";
        current.SkinId = outfit.SkinId ?? "";
        current.VisorId = outfit.VisorId ?? "";
        current.PetId = petId;
        if (plate != null) current.NamePlateId = plate;

        if (!IsShifted(target)) target.RawSetOutfit(current, PlayerOutfitType.Default);

        if (!queue.Contains(target.PlayerId)) queue.Add(target.PlayerId);
        return true;
    }

    public static void Tick()
    {
        if (queue.Count == 0 || AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
        if (IntroRolePage.HoldsOutfits) return;
        float now = UnityEngine.Time.realtimeSinceStartup;
        if (now < nextSendAt) return;
        nextSendAt = now + Interval;
        SendQueued(PerInterval);
    }

    public static void SendAllNow() => SendQueued(int.MaxValue);

    static void SendQueued(int max)
    {
        int sent = 0;
        while (queue.Count > 0 && sent < max)
        {
            var id = queue[0];
            queue.RemoveAt(0);
            var pc = Utils.GetPlayerById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
            if (Send(pc)) sent++;
        }
    }

    static bool Send(PlayerControl target)
    {
        if (GameDataSerializePatch.DontTouch || AntiBlackout.IsCached)
        {
            Logger.Info($"{target.Data.PlayerName}: 今は PlayerInfo を送れないので外見の送信を後に回す", "OutfitSync");
            pending.Add(target.PlayerId);
            return false;
        }
        pending.Remove(target.PlayerId);
        bool refresh = !IsShifted(target);
        var copiers = refresh ? ShiftedInto(target) : null;
        WriteAndSend(target, target.Data, refresh, copiers);
        if (refresh) ResendNames(target);
        if (copiers != null)
        {
            foreach (var copier in copiers)
            {
                CopyShiftedOutfit(copier, target);
                ResendNames(copier);
            }
        }
        return true;
    }

    static List<PlayerControl> ShiftedInto(PlayerControl target)
    {
        List<PlayerControl> list = null;
        foreach (var (id, shifted) in Main.CheckShapeshift)
        {
            if (!shifted || id == target.PlayerId) continue;
            if (!Main.ShapeshiftTarget.TryGetValue(id, out var to) || to != target.PlayerId) continue;
            var pc = Utils.GetPlayerById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected || pc.Data.IsDead) continue;
            if (pc.CurrentOutfitType != PlayerOutfitType.Shapeshifted) continue;
            (list ??= new()).Add(pc);
        }
        return list;
    }

    static void CopyShiftedOutfit(PlayerControl copier, PlayerControl target)
    {
        var from = target.Data?.DefaultOutfit;
        if (from == null || copier.Data == null || !copier.Data.Outfits.TryGetValue(PlayerOutfitType.Shapeshifted, out var shifted) || shifted == null) return;
        shifted.ColorId = from.ColorId;
        shifted.HatId = from.HatId;
        shifted.SkinId = from.SkinId;
        shifted.VisorId = from.VisorId;
        shifted.PetId = from.PetId;
        if (copier.CurrentOutfitType == PlayerOutfitType.Shapeshifted) copier.RawSetOutfit(shifted, PlayerOutfitType.Shapeshifted);
    }

    static void ResendNames(PlayerControl target)
    {
        if (Main.LastNotifyNames == null || !GameStates.IsInGame) return;
        foreach (var seer in Main.AllPlayerControls)
        {
            if (seer == null || seer.AmOwner) continue;
            if (Main.LastNotifyNames.TryGetValue((target.PlayerId, seer.PlayerId), out var name) && name != null)
                target.RpcSetNamePrivate(name, true, seer, force: true);
        }
    }

    public static void FlushPending()
    {
        if (pending.Count == 0 || !AmongUsClient.Instance.AmHost) return;
        foreach (var id in pending)
            if (!queue.Contains(id)) queue.Add(id);
        pending.Clear();
    }

    static bool IsShifted(PlayerControl pc)
        => pc.CurrentOutfitType == PlayerOutfitType.Shapeshifted
            || (GameStates.IsInGame && Main.CheckShapeshift.TryGetValue(pc.PlayerId, out var s) && s);

    static void WriteAndSend(PlayerControl target, NetworkedPlayerInfo data, bool refresh, List<PlayerControl> copiers)
    {
        var writer = MessageWriter.Get(SendOption.Reliable);
        GameDataSerializePatch.SerializeMessageCount++;
        try
        {
            writer.StartMessage(5);
            writer.Write(AmongUsClient.Instance.GameId);

            writer.StartMessage(1);
            writer.WritePacked(data.NetId);
            data.Serialize(writer, false);
            writer.EndMessage();

            if (copiers != null)
            {
                foreach (var copier in copiers)
                {
                    writer.StartMessage(2);
                    writer.WritePacked(copier.NetId);
                    writer.Write((byte)RpcCalls.Shapeshift);
                    writer.WriteNetObject(target);
                    writer.Write(false);
                    writer.EndMessage();
                }
            }
            if (refresh)
            {
                writer.StartMessage(2);
                writer.WritePacked(target.NetId);
                writer.Write((byte)RpcCalls.Shapeshift);
                writer.WriteNetObject(target);
                writer.Write(false);
                writer.EndMessage();
            }

            writer.EndMessage();
            AmongUsClient.Instance.SendOrDisconnect(writer);
        }
        finally
        {
            GameDataSerializePatch.SerializeMessageCount--;
            writer.Recycle();
        }
    }
}
