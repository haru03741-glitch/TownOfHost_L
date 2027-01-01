using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using HarmonyLib;
using InnerNet;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Core.Modes;

[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsSeekerPick
{
    private static readonly HashSet<string> picked = new();
    private static int pickedRoom;

    private static readonly List<PlayerControl> pending = new();
    private static readonly Dictionary<byte, PlayerControl> swaps = new();
    private static readonly HashSet<byte> dealt = new();
    private static bool redirecting;

    private static string ConnectionKey(ClientData client) => $"#{client.Id}";
    private static string KeyOf(ClientData client)
        => string.IsNullOrWhiteSpace(client.ProductUserId) ? ConnectionKey(client) : client.ProductUserId.Trim();

    private static HashSet<string> Picked()
    {
        int room = AmongUsClient.Instance ? AmongUsClient.Instance.GameId : 0;
        if (room != pickedRoom)
        {
            picked.Clear();
            pickedRoom = room;
        }
        return picked;
    }

    public static List<ClientData> Candidates()
    {
        var list = new List<ClientData>();
        if (!AmongUsClient.Instance) return list;
        foreach (var client in AmongUsClient.Instance.allClients)
            if (client != null && client.Character && client.Character.Data != null && !client.Character.Data.Disconnected) list.Add(client);
        list.Sort((a, b) => a.Character.PlayerId.CompareTo(b.Character.PlayerId));
        return list;
    }

    public static bool IsPicked(ClientData client) => Picked().Contains(KeyOf(client)) || Picked().Contains(ConnectionKey(client));

    public static void Toggle(ClientData client)
    {
        if (Candidates().All(c => c.Id != client.Id)) return;
        var set = Picked();
        bool on = !IsPicked(client);
        set.Remove(KeyOf(client));
        set.Remove(ConnectionKey(client));
        if (on) set.Add(KeyOf(client));
        Logger.Info($"鬼の指名: {client.PlayerName} = {on}", nameof(VanillaHnsSeekerPick));
    }

    public static int StateKey()
    {
        var hash = new HashCode();
        foreach (var client in Candidates())
        {
            hash.Add(client.Id);
            hash.Add(client.Character.Data.PlayerName);
            hash.Add(client.Character.Data.DefaultOutfit.ColorId);
            hash.Add(IsPicked(client));
        }
        return hash.ToHashCode();
    }

    internal static int PendingCount => pending.Count;

    internal const int MaxHiddenSeekers = 5;

    private static List<ClientData> Participants() => Candidates().Where(c => !c.Character.Data.IsDead).ToList();

    internal static void Begin()
    {
        pending.Clear();
        swaps.Clear();
        dealt.Clear();
        redirecting = false;
        ClearVanillaPick();
        foreach (var client in Participants())
            if (IsPicked(client) && !VanillaHnsMatch.IsGM(client.Character)) pending.Add(client.Character);
        var rand = IRandom.Instance;
        for (int i = pending.Count - 1; i > 0; i--)
        {
            int j = rand.Next(i + 1);
            (pending[i], pending[j]) = (pending[j], pending[i]);
        }
        if (Options.EnableGM.GetBool())
        {
            // GM に鬼が当たらないよう、足りない分の鬼を先に決めておく
            var rest = Participants().Select(c => c.Character).Where(pc => !VanillaHnsMatch.IsGM(pc) && pending.All(p => p.PlayerId != pc.PlayerId)).ToList();
            while (pending.Count < Options.VanillaHnsSeekers.GetInt() && rest.Count > 1)
            {
                var pc = rest[rand.Next(rest.Count)];
                rest.Remove(pc);
                pending.Add(pc);
            }
            if (pending.Count == 0) pending.AddRange(rest);
            PlayerState.GetByPlayerId(PlayerControl.LocalPlayer.PlayerId)?.SetMainRole(CustomRoles.GM, resetList: true);
        }
        if (pending.Count > 0)
            Logger.Info("指名: " + string.Join(", ", pending.Select(pc => pc.Data.PlayerName)), nameof(VanillaHnsSeekerPick));
    }

    internal static void ClearVanillaPick()
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
        if (GameOptionsManager.Instance == null || GameOptionsManager.Instance.currentGameMode != GameModes.HideNSeek) return;
        var opts = GameOptionsManager.Instance?.currentHideNSeekGameOptions;
        if (opts != null && opts.ImpostorPlayerID != -1) opts.ImpostorPlayerID = -1;
        var live = GameManager.Instance ? GameManager.Instance.LogicOptions?.TryCast<LogicOptionsHnS>() : null;
        if (live?.GameOptions != null && live.GameOptions.ImpostorPlayerID != -1) live.GameOptions.ImpostorPlayerID = -1;
    }

    internal static void SkipGone()
    {
        var here = Participants().Select(c => c.Character.PlayerId).ToHashSet();
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            if (!pc || pc.Data == null || pc.Data.Disconnected || pc.roleAssigned || here.Contains(pc.PlayerId)) continue;
            pc.roleAssigned = true;
            Logger.Info($"{pc.Data.PlayerName} は接続が切れているので、イントロの開始で待たない", nameof(VanillaHnsSeekerPick));
        }
    }

    internal static bool WasDealt(byte playerId) => dealt.Contains(playerId);

    internal static void End()
    {
        try
        {
            foreach (var client in Participants())
            {
                var pc = client.Character;
                if (dealt.Contains(pc.PlayerId)) continue;
                Logger.Warn($"{pc.Data.PlayerName} に役職が配られていないので、隠れる側にします", nameof(VanillaHnsSeekerPick));
                Deal(pc, RoleTypes.Engineer, false);
            }
        }
        finally
        {
            pending.Clear();
            swaps.Clear();
        }
    }

    private static void Deal(PlayerControl pc, RoleTypes role, bool canOverride)
    {
        dealt.Add(pc.PlayerId);
        redirecting = true;
        try { pc.RpcSetRole(role, canOverride); }
        finally { redirecting = false; }
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.ExitGame))]
    private static class ExitPatch
    {
        public static void Postfix() => picked.Clear();
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSetRole))]
    private static class RpcSetRolePatch
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] RoleTypes roleType, [HarmonyArgument(1)] bool canOverrideRole)
        {
            if (redirecting || !VanillaHnsRules.Assigning) return true;
            try
            {
                var target = __instance;
                while (swaps.TryGetValue(target.PlayerId, out var other)) target = other;
                if (RoleManager.IsImpostorRole(roleType) && pending.Count > 0)
                {
                    int own = pending.FindIndex(pc => pc.PlayerId == target.PlayerId);
                    var seeker = pending[Math.Max(own, 0)];
                    pending.RemoveAt(Math.Max(own, 0));
                    if (own < 0) swaps[seeker.PlayerId] = target;
                    target = seeker;
                }
                if (target.PlayerId == __instance.PlayerId)
                {
                    dealt.Add(target.PlayerId);
                    return true;
                }
                Logger.Info($"{roleType}: {__instance.Data?.PlayerName} の代わりに {target.Data?.PlayerName} へ配る", nameof(VanillaHnsSeekerPick));
                Deal(target, roleType, canOverrideRole);
                return false;
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, nameof(VanillaHnsSeekerPick));
                return true;
            }
        }
    }
}
