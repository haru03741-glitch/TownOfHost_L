using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using Hazel;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TownOfHostL.Attributes;
using TownOfHostL.Core;
using TownOfHostL.Modules.Net;

namespace TownOfHostL.Modules;

public static class DissolveKill
{
    public static float DissolveSeconds = 1.2f;
    private const float RevertDelay = 2f;
    private const int MaxTargets = 8;
    private const float HandledLifetime = 5f;
    public const float KillSettle = 0.3f;
    private const float BusyLead = 1.5f;
    private const float BusyTail = 1.2f;
    private static readonly List<float> dissolveEnds = new();

    public static bool IsBusy
    {
        get
        {
            if (dissolveEnds.Count == 0) return false;
            float now = UnityEngine.Time.realtimeSinceStartup;
            bool busy = false;
            for (int i = dissolveEnds.Count - 1; i >= 0; i--)
            {
                float end = dissolveEnds[i];
                if (now > end + BusyTail) { dissolveEnds.RemoveAt(i); continue; }
                if (now >= end - BusyLead) busy = true;
            }
            return busy;
        }
    }

    public static void NoteDissolve(float seconds)
    {
        if (seconds <= 0f || AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
        dissolveEnds.Add(UnityEngine.Time.realtimeSinceStartup + KillSettle + seconds);
    }

    public static float ViperSeconds
        => Roles.Impostor.NormalViper.RoleInfo.IsEnable ? Roles.Impostor.NormalViper.DissolveTime : Utils.ViperDissolveTime;

    private static readonly Dictionary<byte, (HashSet<int> Clients, float At)> handled = new();
    private static readonly Dictionary<byte, int> optionHolds = new();
    private static readonly Dictionary<(byte Seer, byte Killer), (int Count, RoleTypes Original)> roleHolds = new();

    [GameModuleInitializer]
    public static void Init()
    {
        handled.Clear();
        optionHolds.Clear();
        roleHolds.Clear();
        dissolveEnds.Clear();
    }

    public static bool Overrides(byte seerId) => optionHolds.ContainsKey(seerId);

    public static void Prepare(PlayerControl killer, PlayerControl target)
    {
        try
        {
            PrepareCore(killer, target);
        }
        catch (Exception ex)
        {
            Logger.Exception(ex, "DissolveKill");
        }
    }

    private static void PrepareCore(PlayerControl killer, PlayerControl target)
    {
        var client = AmongUsClient.Instance;
        if (killer == null || target == null || client == null || !client.AmHost) return;
        if (!GameStates.IsInTask || GameStates.IsMeeting) return;
        if (killer.Is(RoleTypes.Viper)) return;

        var seers = new List<(PlayerControl Seer, int ClientId, RoleTypes Was)>();
        foreach (var seer in Main.AllPlayerControls)
        {
            if (!seer || seer.AmOwner || CustomNetObject.Is(seer) || seer.Data == null || seer.Data.Disconnected) continue;
            if (seer.PlayerId == killer.PlayerId) continue;
            int clientId = seer.GetClientId();
            if (clientId < 0 || ModClientSync.IsPeer(clientId)) continue;
            var was = RoleView.Living(killer, seer);
            if (RoleView.IsDesync(seer) && !RoleView.IsKillerRole(was)) continue;
            seers.Add((seer, clientId, was));
        }
        if (seers.Count == 0) return;
        if (seers.Count > MaxTargets)
        {
            Logger.Info($"見る人が {seers.Count} 人いるので、溶ける死体にせず今までの消し方に任せます", "DissolveKill");
            return;
        }

        var sentTo = new HashSet<int>();
        var held = new List<byte>();
        foreach (var (seer, clientId, was) in seers)
        {
            var options = PlayerGameOptionsSender.Of(seer.PlayerId);
            if (options == null) continue;
            Hold(seer.PlayerId, killer.PlayerId, was);
            try
            {
                var bytes = options.BuildBytes();
                if (bytes == null) throw new InvalidOperationException("設定を組み立てられませんでした");
                Send(clientId, killer, RoleTypes.Viper, bytes);
                RoleView.NoteByClientId(clientId, killer, RoleTypes.Viper, transient: true);
                options.NoteSent(bytes);
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, "DissolveKill");
                Release(seer.PlayerId, killer.PlayerId);
                continue;
            }
            held.Add(seer.PlayerId);
            sentTo.Add(clientId);
        }
        if (held.Count == 0) return;
        float now = UnityEngine.Time.realtimeSinceStartup;
        handled[target.PlayerId] = (sentTo, now);
        NoteDissolve(DissolveSeconds);
        Logger.Info($"{target.GetNameWithRole().RemoveHtmlTags()} の死体を、{sentTo.Count} 人の画面で溶ける死体にします", "DissolveKill");

        var capKiller = killer;
        byte killerId = killer.PlayerId;
        _ = new LateTask(() => Revert(capKiller, killerId, held), RevertDelay, "DissolveKillRevert");
    }

    private static void Revert(PlayerControl killer, byte killerId, List<byte> held)
    {
        var client = AmongUsClient.Instance;
        bool alive = killer != null && killer.IsAlive();
        foreach (var seerId in held)
        {
            var original = Release(seerId, killerId);
            if (client == null || !client.AmHost || !GameStates.IsInGame) continue;
            try
            {
                var seer = Utils.GetPlayerById(seerId);
                if (seer == null || seer.Data == null || seer.Data.Disconnected) continue;
                int clientId = seer.GetClientId();
                if (clientId < 0) continue;
                var options = PlayerGameOptionsSender.Of(seerId);
                RoleTypes? role = alive ? original : null;
                if (GameStates.IsMeeting)
                {
                    options?.SetDirty();
                    continue;
                }
                var bytes = options?.BuildBytes();
                if (!role.HasValue && bytes == null) continue;
                Send(clientId, killer, role, bytes);
                if (role.HasValue) RoleView.RecordByClientId(clientId, killer, role.Value);
                if (bytes != null) options.NoteSent(bytes);
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, "DissolveKill");
            }
        }
    }

    private static void Send(int clientId, PlayerControl killer, RoleTypes? role, Il2CppStructArray<byte> options)
    {
        var client = AmongUsClient.Instance;
        var m = MessageWriter.Get(SendOption.Reliable);
        try
        {
            m.StartMessage(6);
            m.Write(client.GameId);
            m.WritePacked(clientId);
            if (options != null) PlayerGameOptionsSender.WriteOptions(m, options);
            if (role.HasValue)
            {
                m.StartMessage(2);
                m.WritePacked(killer.NetId);
                m.Write((byte)RpcCalls.SetRole); // 画面の表は呼び元が送った後で覚える
                m.Write((ushort)role.Value);
                m.Write(true);
                m.EndMessage();
            }
            m.EndMessage();
            client.SendOrDisconnect(m);
        }
        finally
        {
            m.Recycle();
        }
    }

    private static void Hold(byte seerId, byte killerId, RoleTypes was)
    {
        optionHolds[seerId] = optionHolds.GetValueOrDefault(seerId) + 1;
        var key = (seerId, killerId);
        if (roleHolds.TryGetValue(key, out var h)) roleHolds[key] = (h.Count + 1, h.Original);
        else roleHolds[key] = (1, was);
    }

    private static RoleTypes? Release(byte seerId, byte killerId)
    {
        if (optionHolds.TryGetValue(seerId, out int n))
        {
            if (n <= 1) optionHolds.Remove(seerId);
            else optionHolds[seerId] = n - 1;
        }
        var key = (seerId, killerId);
        if (!roleHolds.TryGetValue(key, out var h)) return null;
        if (h.Count > 1)
        {
            roleHolds[key] = (h.Count - 1, h.Original);
            return null;
        }
        roleHolds.Remove(key);
        return h.Original;
    }

    public static HashSet<int> TakeHandled(byte playerId)
        => handled.Remove(playerId, out var h) && UnityEngine.Time.realtimeSinceStartup - h.At <= HandledLifetime ? h.Clients : null;
}
