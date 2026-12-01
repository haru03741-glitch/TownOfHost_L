using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Roles.Core;
using UnityEngine;

using static TownOfHostL.Translator;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 本編のかくれんぼの足の速さの決まり。
/// 全力疾走: 隠れる側がペットをかわいがると少しの間速くなり、その後は息切れで遅くなる。
/// 次に走れるまでの時間は、鬼の近くにいるほど早く進む (危ない所にいた人ほど多く走れる)。
/// 最後の 1 人: 捕まっていない隠れる側が 1 人になったら、その人が速くなる。
/// </summary>
public static class VanillaHnsDash
{
    private const float NearRange = 5f;
    private const float TickInterval = 0.1f;
    private const float NearBonus = 3f;
    private const string Why = "dash";
    private const string WhyLast = "last";

    private enum State { Running, Tired, Charging }

    private sealed class Runner
    {
        public State State;
        public float Left;
    }

    private static readonly Dictionary<byte, Runner> runners = new();
    private static byte? last;
    private static int mostHiders;
    private static float sinceTick;

    public static bool Enabled => Options.VanillaHnsDash.GetBool();
    private static float LastSpeed => Options.VanillaHnsLastSpeed.GetInt() / 100f;
    internal static bool NeedsTick => Enabled || LastSpeed > 1f;

    internal static void Reset()
    {
        runners.Clear();
        last = null;
        mostHiders = 0;
    }

    /// <summary>ペットで走れる人か。ペットの能力を持つ役職の人は、その能力を使う。</summary>
    public static bool CanDash(PlayerControl pc)
        => Enabled && VanillaHnsRoleSwap.IsLivingHider(pc)
           && VanillaHideAndSeekRoles.RoleOf(pc.PlayerId) is not (CustomRoles.HASPortalMaker or CustomRoles.HASMimic);

    /// <summary>次の全力疾走をすぐ使えるようにする (凍った人を助けた褒美)。走っている間と息切れの間は効かない。</summary>
    internal static void Refill(byte id)
    {
        if (runners.TryGetValue(id, out var r) && r.State == State.Charging) runners.Remove(id);
    }

    /// <summary>ペットをかわいがった時 (ホストのみ)。</summary>
    internal static void OnPet(PlayerControl pc)
    {
        if (!CanDash(pc) || VanillaHnsFreeze.IsFrozen(pc.PlayerId) || !GameManager.Instance || !GameManager.Instance.GameHasStarted) return;
        if (runners.TryGetValue(pc.PlayerId, out var r))
        {
            if (r.State == State.Charging)
                VanillaHnsIntroNotice.ShowOwn(pc, string.Format(GetString("VanillaHns.DashWait"), Mathf.CeilToInt(r.Left)), 2f);
            return;
        }
        float seconds = Options.VanillaHnsDashDuration.GetInt();
        runners[pc.PlayerId] = new Runner { State = State.Running, Left = seconds };
        VanillaHnsSpeed.Set(pc.PlayerId, Why, Options.VanillaHnsDashSpeed.GetInt() / 100f);
        VanillaHnsIntroNotice.ShowOwn(pc, GetString("VanillaHns.DashOn"), seconds);
        Logger.Info($"{pc.Data.PlayerName} が全力疾走", nameof(VanillaHnsDash));
    }

    internal static void Tick()
    {
        sinceTick += Time.fixedDeltaTime;
        if (sinceTick < TickInterval) return;
        TickRunners(sinceTick);
        TickLast();
        sinceTick = 0f;
    }

    private static void TickRunners(float dt)
    {
        if (runners.Count == 0) return;
        var seekers = Players.All.Where(pc => VanillaHnsRoleSwap.IsSeeker(pc) && !pc.Data.IsDead).ToList();
        foreach (var (id, r) in runners.ToArray())
        {
            var pc = Players.ById(id);
            if (!VanillaHnsRoleSwap.IsLivingHider(pc))
            {
                runners.Remove(id);
                VanillaHnsSpeed.Clear(id, Why);
                continue;
            }
            // 凍っている人の「助けを待つ」の知らせは消さない
            bool frozen = VanillaHnsFreeze.IsFrozen(id);
            bool near = r.State == State.Charging && !frozen
                && seekers.Any(s => Vector2.Distance(s.transform.position, pc.transform.position) <= NearRange);
            r.Left -= near ? dt * NearBonus : dt;
            if (r.Left > 0f) continue;
            switch (r.State)
            {
                case State.Running:
                    r.State = State.Tired;
                    r.Left = Options.VanillaHnsDashTired.GetInt();
                    VanillaHnsSpeed.Set(id, Why, Options.VanillaHnsDashTiredSpeed.GetInt() / 100f);
                    if (r.Left > 0f && !frozen) VanillaHnsIntroNotice.ShowOwn(pc, GetString("VanillaHns.DashTired"), r.Left);
                    break;
                case State.Tired:
                    r.State = State.Charging;
                    r.Left = Options.VanillaHnsDashCooldown.GetInt();
                    VanillaHnsSpeed.Clear(id, Why);
                    break;
                default:
                    runners.Remove(id);
                    if (!frozen) VanillaHnsIntroNotice.ShowOwn(pc, GetString("VanillaHns.DashReady"), 2f);
                    break;
            }
        }
    }

    private static void TickLast()
    {
        if (LastSpeed <= 1f) return;
        var free = Players.All.Where(VanillaHnsFreeze.IsFreeHider).ToList();
        mostHiders = Math.Max(mostHiders, free.Count);
        // 鬼ごっこは隠れる側の数が変わらない
        byte? now = free.Count == 1 && mostHiders > 1 && !VanillaHnsCatch.Tag ? free[0].PlayerId : null;
        if (now == last) return;
        if (last is { } before) VanillaHnsSpeed.Clear(before, WhyLast);
        last = now;
        if (now is not { } id) return;
        VanillaHnsSpeed.Set(id, WhyLast, LastSpeed);
        VanillaHnsIntroNotice.ShowOwn(free[0], GetString("VanillaHns.LastOne"), 5f);
        Logger.Info($"{free[0].Data.PlayerName} が最後の 1 人", nameof(VanillaHnsDash));
    }
}
