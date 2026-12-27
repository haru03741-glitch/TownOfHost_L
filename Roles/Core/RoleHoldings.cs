using System;
using System.Collections.Generic;
using TownOfHostL.Attributes;
using TownOfHostL.Modules;
    /// 役職が外れても残すのが正しい色 (陣営のつながり・得た知識) は NameColorManager.Add を直に使う

namespace TownOfHostL.Roles.Core;

public sealed class RoleHoldings
{
    private readonly RoleBase owner;
    internal RoleHoldings(RoleBase owner) => this.owner = owner;

    private readonly List<Action> releases = new();
    private readonly HashSet<(byte playerId, string key)> speeds = new();

    public bool IsReleased { get; private set; }

    public void Freeze(byte playerId, string key) => HoldSpeed(playerId, key, () => PlayerSpeed.Freeze(playerId, key));
    public void OverrideSpeed(byte playerId, string key, float speed) => HoldSpeed(playerId, key, () => PlayerSpeed.Override(playerId, key, speed));
    public void MultiplySpeed(byte playerId, string key, float rate) => HoldSpeed(playerId, key, () => PlayerSpeed.Multiply(playerId, key, rate));
    public void AddSpeed(byte playerId, string key, float amount) => HoldSpeed(playerId, key, () => PlayerSpeed.Add(playerId, key, amount));

    public void RemoveSpeed(byte playerId, string key)
    {
        PlayerSpeed.Remove(playerId, key);
        speeds.Remove((playerId, key));
    }
    public void RemoveSpeedFromAll(string key)
    {
        PlayerSpeed.RemoveFromAll(key);
        speeds.RemoveWhere(s => s.key == key);
    }

    private void HoldSpeed(byte playerId, string key, Action apply)
    {
        if (IsReleased) return;
        apply();
        speeds.Add((playerId, key));
    }

    private readonly Dictionary<(byte seerId, byte targetId), string> nameColors = new();

    public void NameColor(byte seerId, byte targetId, string colorCode = "")
    {
        if (IsReleased) return;
        NameColorManager.Add(seerId, targetId, colorCode);
        nameColors[(seerId, targetId)] = colorCode;
    }
    public void RemoveNameColor(byte seerId, byte targetId)
    {
        if (!nameColors.Remove((seerId, targetId))) return;
        NameColorManager.Remove(seerId, targetId);
    }

    public void Subscribe<T>(ICollection<T> registry, T handler) where T : Delegate
    {
        if (handler == null) return;
        if (!ReferenceEquals(handler.Target, owner))
        {
            if (!registry.Contains(handler)) registry.Add(handler);
            return;
        }
        if (IsReleased) return;
        if (!registry.Contains(handler)) registry.Add(handler);
        releases.Add(() => registry.Remove(handler));
    }

    public void SubscribeShared<T>(ICollection<T> registry, T handler) where T : Delegate
    {
        if (handler == null || IsReleased) return;
        var key = (registry, (Delegate)handler);
        sharedCounts.TryGetValue(key, out var count);
        sharedCounts[key] = count + 1;
        if (!registry.Contains(handler)) registry.Add(handler);
        releases.Add(() =>
        {
            if (!sharedCounts.TryGetValue(key, out var n)) return;
            if (n > 1) { sharedCounts[key] = n - 1; return; }
            sharedCounts.Remove(key);
            registry.Remove(handler);
        });
    }

    private static readonly Dictionary<(object registry, Delegate handler), int> sharedCounts = new();
    internal static void ResetShared() => sharedCounts.Clear();

    internal void Release(string ownerName)
    {
        if (IsReleased) return;
        IsReleased = true;
        for (int i = releases.Count - 1; i >= 0; i--) Run(releases[i], ownerName);
        releases.Clear();
        foreach (var ((seerId, targetId), colorCode) in nameColors)
            Run(() =>
            {
                if (NameColorManager.TryGetCode(seerId, targetId, out var now) && now == colorCode) NameColorManager.Remove(seerId, targetId);
            }, ownerName);
        nameColors.Clear();
        if (speeds.Count == 0) return;
        bool send = GameStates.IsInTask && !GameEndChecker.EndingStarted;
        var touched = new HashSet<byte>();
        foreach (var (playerId, key) in speeds)
        {
            PlayerSpeed.Remove(playerId, key);
            touched.Add(playerId);
        }
        speeds.Clear();
        if (!send) return;
        foreach (var playerId in touched) Utils.GetPlayerById(playerId)?.MarkDirtySettings();
    }

    private static void Run(Action release, string ownerName = "")
    {
        try { release(); }
        catch (Exception ex) { Logger.Exception(ex, $"RoleHoldings.Release {ownerName}"); }
    }
}
