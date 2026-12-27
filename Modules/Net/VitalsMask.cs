using System.Collections.Generic;
using AmongUs.GameOptions;
using HarmonyLib;
using Hazel;
using UnityEngine;
using TownOfHostL.Attributes;

namespace TownOfHostL.Modules.Net;

public static class VitalsMask
{
    static readonly Dictionary<byte, float> masked = new();
    static readonly HashSet<byte> seers = new();
    static bool resendPending;
    const float FollowUpDelay = 0.3f;
    static float followUpAt;
    static bool writing;
    const float TickInterval = 0.1f;
    const float KeepAliveInterval = 1f;
    static float nextKeepAlive;
    const float MinResendInterval = 0.2f;
    static float nextResendAllowed;
    static bool inStream;
    static float nextTick;
    static readonly Dictionary<byte, HashSet<byte>> pendingReal = new();

    public static bool HasAny => masked.Count > 0;
    public static bool IsMasked(byte playerId) => masked.Count > 0 && masked.ContainsKey(playerId);
    public static bool ShowsChatOf(byte playerId) => seers.Count > 0 && IsMasked(playerId);
    public static bool SkipsGhostRoleFor(byte seerId, byte deadId) => seers.Count > 0 && GameStates.IsInTask && seers.Contains(seerId) && IsMasked(deadId);

    [GameModuleInitializer]
    public static void Init()
    {
        masked.Clear();
        seers.Clear();
        pendingReal.Clear();
        resendPending = false;
        followUpAt = 0f;
        nextTick = 0f;
        nextKeepAlive = 0f;
        nextResendAllowed = 0f;
        inStream = false;
    }

    public static void Mask(byte playerId, float duration)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        masked[playerId] = duration > 0f ? Time.time + duration : 0f;
        Logger.Info($"バイタルで生きているように見せる: {playerId} ({(duration > 0f ? $"{duration}秒" : "会議まで")})", nameof(VitalsMask));
        if (seers.Count > 0) resendPending = true;
    }

    public static void EndAll()
    {
        if (masked.Count == 0 && seers.Count == 0) return;
        Logger.Info($"バイタルの嘘を全部戻す (死者 {masked.Count}・見る人 {seers.Count})", nameof(VitalsMask));
        var victims = new List<byte>(masked.Keys);
        masked.Clear();
        // 送れない間 (暗転対策の退避中は IsDead が偽りの値) は預かり、送れるようになってから送る
        var canSend = CanSend();
        foreach (var seerId in seers)
        {
            if (!canSend)
            {
                if (!pendingReal.TryGetValue(seerId, out var set)) pendingReal[seerId] = set = new();
                set.UnionWith(victims);
            }
            else if (Utils.GetPlayerById(seerId) is { } seer) Send(seer, victims, fake: false);
        }
        seers.Clear();
        resendPending = false;
        followUpAt = 0f;
    }

    // 試合開始の直後は PlayerInfo の送信を止めている。暗転対策の退避中は IsDead が偽りの値になっている。
    // 鬼の体の差し替えの窓の間は GameManager が無いか、かくれんぼの物
    static bool CanSend() => !GameDataSerializePatch.DontTouch && !AntiBlackout.IsCached && !GameManagerWindow.InWindow;

    static bool CanSee(PlayerControl pc)
        => pc != null && pc.Data != null && !pc.Data.Disconnected && pc.IsAlive()
        && !masked.ContainsKey(pc.PlayerId) && !pc.Is(RoleTypes.Scientist);

    static float EnterDistance()
    {
        var speed = Main.NormalOptions?.PlayerSpeedMod ?? 1f;
        return DisableDevice.UsableDistance() + 2.5f * System.Math.Max(1f, speed);
    }

    static readonly List<Vector2> consoles = new();
    static int consolesMap = -1;
    static List<Vector2> VitalsConsoles()
    {
        var map = (int)GameMap.Base;
        if (map == consolesMap) return consoles;
        consolesMap = map;
        consoles.Clear();
        switch (GameMap.Base)
        {
            case MapNames.Polus: consoles.Add(DisableDevice.Pos("PolusVital")); break;
            case MapNames.Airship: consoles.Add(DisableDevice.Pos("AirshipVital")); break;
            case MapNames.Fungle: consoles.Add(DisableDevice.Pos("FungleVital")); break;
        }
        return consoles;
    }

    static bool NearVitals(PlayerControl pc, float distance)
    {
        var pos = pc.GetTruePosition();
        foreach (var c in VitalsConsoles())
            if (Vector2.Distance(pos, c) <= distance) return true;
        return false;
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class TickPatch
    {
        public static void Postfix(PlayerControl __instance)
        {
            if ((masked.Count == 0 && seers.Count == 0 && pendingReal.Count == 0) || __instance != PlayerControl.LocalPlayer || !AmongUsClient.Instance.AmHost) return;
            if (pendingReal.Count > 0) FlushPendingReal();
            var now = Time.time;
            if (followUpAt > 0f && now >= followUpAt)
            {
                followUpAt = 0f;
                ResendAll(followUp: true);
            }
            if (seers.Count > 0 && now >= nextKeepAlive)
            {
                nextKeepAlive = now + KeepAliveInterval;
                ResendAll(followUp: true);
            }
            if (resendPending) ResendAll();
            if (now < nextTick) return;
            nextTick = now + TickInterval;
            try { Tick(now); }
            catch (System.Exception ex) { Logger.Exception(ex, nameof(VitalsMask)); }
        }
    }

    static void Tick(float now)
    {
        if (!GameStates.IsInTask || !CanSend()) return;

        List<byte> ended = null;
        foreach (var (id, until) in masked)
        {
            var pc = Utils.GetPlayerById(id);
            if ((until > 0f && now >= until) || pc == null || pc.Data == null || pc.Data.Disconnected || pc.IsAlive())
                (ended ??= new()).Add(id);
        }
        if (ended != null)
        {
            foreach (var id in ended) masked.Remove(id);
            var real = new List<byte>();
            foreach (var id in ended)
                if (Utils.GetPlayerById(id) is { Data.Disconnected: false }) real.Add(id);
            if (real.Count > 0)
                foreach (var seerId in seers)
                    if (Utils.GetPlayerById(seerId) is { } seer) Send(seer, real, fake: false);
        }

        var enter = EnterDistance();
        var leave = enter + 1f;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.AmOwner) continue;
            var active = seers.Contains(pc.PlayerId);
            var want = masked.Count > 0 && CanSee(pc) && NearVitals(pc, active ? leave : enter);
            if (want == active) continue;
            if (want)
            {
                seers.Add(pc.PlayerId);
                Send(pc, new List<byte>(masked.Keys), fake: true);
            }
            else
            {
                seers.Remove(pc.PlayerId);
                if (pc.Data != null && !pc.Data.Disconnected) Send(pc, new List<byte>(masked.Keys), fake: false);
            }
        }
    }

    static void FlushPendingReal()
    {
        if (!GameStates.IsInGame || GameData.Instance == null)
        {
            pendingReal.Clear();
            return;
        }
        if (!CanSend()) return;
        foreach (var (seerId, set) in pendingReal)
            if (Utils.GetPlayerById(seerId) is { } seer) Send(seer, new List<byte>(set), fake: false);
        pendingReal.Clear();
    }

    static void ResendAll(bool followUp = false)
    {
        var now = Time.time;
        if (!followUp && now < nextResendAllowed) return;
        nextResendAllowed = now + MinResendInterval;
        resendPending = false;
        if (masked.Count == 0 || seers.Count == 0 || !GameStates.IsInTask || !CanSend()) return;
        var victims = new List<byte>(masked.Keys);
        foreach (var seerId in seers)
            if (Utils.GetPlayerById(seerId) is { } seer) Send(seer, victims, fake: true);
        if (!followUp && followUpAt <= 0f) followUpAt = Time.time + FollowUpDelay;
    }

    static bool Send(PlayerControl seer, List<byte> victims, bool fake)
    {
        try { return SendTo(seer, victims, fake); }
        catch (System.Exception ex) { Logger.Exception(ex, nameof(VitalsMask)); return false; }
    }

    static bool SendTo(PlayerControl seer, List<byte> victims, bool fake)
    {
        if (victims.Count == 0 || seer.AmOwner || seer.LacksClient(nameof(VitalsMask))) return false;
        var writer = MessageWriter.Get(SendOption.Reliable);
        try
        {
            writer.StartMessage(6);
            writer.Write(AmongUsClient.Instance.GameId);
            writer.WritePacked(seer.GetClientId());
            var written = 0;
            foreach (var id in victims)
            {
                var data = Utils.GetPlayerById(id)?.Data;
                if (data == null || data.Disconnected) continue;
                WriteData(writer, data, fake);
                written++;
            }
            writer.EndMessage();
            if (written == 0) return false;
            AmongUsClient.Instance.SendOrDisconnect(writer);
            return true;
        }
        finally { writer.Recycle(); }
    }

    static void WriteData(MessageWriter writer, NetworkedPlayerInfo data, bool fake)
    {
        var isDead = data.IsDead;
        var dirty = data.DirtyBits;
        writing = true;
        GameDataSerializePatch.SerializeMessageCount++;
        try
        {
            if (fake) data.IsDead = false;
            writer.StartMessage(1);
            writer.WritePacked(data.NetId);
            data.Serialize(writer, false);
            writer.EndMessage();
        }
        finally
        {
            data.IsDead = isDead;
            data.DirtyBits = dirty;
            GameDataSerializePatch.SerializeMessageCount--;
            writing = false;
        }
    }

    public static bool TrySplitBroadcast(NetworkedPlayerInfo data)
    {
        if (!inStream || writing || seers.Count == 0 || data == null || data.DirtyBits == 0 || !IsMasked(data.PlayerId)
            || !AmongUsClient.Instance.AmHost || !GameStates.IsInTask || !CanSend()) return false;
        var one = new List<byte> { data.PlayerId };
        var sent = 0;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.AmOwner || pc.Data == null || pc.Data.Disconnected) continue;
            if (Send(pc, one, fake: seers.Contains(pc.PlayerId))) sent++;
        }
        return sent > 0;
    }

    [HarmonyPatch(typeof(NetworkedPlayerInfo), nameof(NetworkedPlayerInfo.Serialize))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class SerializePatch
    {
        public static void Postfix(NetworkedPlayerInfo __instance, bool __result)
        {
            if (writing || !__result || seers.Count == 0 || !IsMasked(__instance.PlayerId)) return;
            resendPending = true;
        }
    }

    [HarmonyPatch(typeof(InnerNet.InnerNetClient), nameof(InnerNet.InnerNetClient.SendAllStreamedObjects))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class AfterStreamPatch
    {
        public static void Prefix() => inStream = true;
        public static void Postfix()
        {
            inStream = false;
            if (resendPending && AmongUsClient.Instance.AmHost) ResendAll();
        }
    }

    [HarmonyPatch(typeof(VitalsMinigame), nameof(VitalsMinigame.Update))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class HostVitalsPatch
    {
        public static void Postfix(VitalsMinigame __instance)
        {
            if (masked.Count == 0 || !AmongUsClient.Instance.AmHost || !CanSee(PlayerControl.LocalPlayer)) return;
            var panels = __instance.vitals;
            if (panels == null) return;
            foreach (var panel in panels)
            {
                if (panel == null || !panel.IsDead || panel.PlayerInfo == null || !masked.ContainsKey(panel.PlayerInfo.PlayerId)) continue;
                panel.SetAlive();
            }
        }
    }
}
