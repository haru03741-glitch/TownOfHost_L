using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Ghost;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class AddonRules
{
    private const string Tag = "AddonRules";
    private const float MinTimer = 10f, MinGap = 1f, SettleSeconds = 1.2f;
    private static readonly HashSet<string> Personal = new() { "task", "kill", "vent", "pet", "alltask", "sabotage" };
    private static List<Addons.Part> rules = new();
    private static readonly Dictionary<(Addons.Part, byte), float> firedAt = new();
    private static readonly Dictionary<(Addons.Part, byte), int> used = new();
    private static readonly Dictionary<string, float> speedAt = new();
    private static readonly System.Random rnd = new();
    private static readonly Dictionary<byte, float> kcdNext = new(), kcdAt = new();
    private static int game, ventNow = -1;

    [GameModuleInitializer]
    public static void Init()
    {
        game++;
        firedAt.Clear();
        used.Clear();
        speedAt.Clear();
        kcdNext.Clear();
        kcdAt.Clear();
        rules = Addons.Active.SelectMany(a => a.Parts).Where(p => p.Kind == "rule" && p.Steps.Count > 0).ToList();
        if (rules.Count > 0) Logger.Info($"アドオンの仕掛け: {rules.Count} 個", Tag);
    }

    private static bool Ready => rules.Count > 0 && AmongUsClient.Instance && AmongUsClient.Instance.AmHost && TownOfHostL.Core.Modes.ModeCatalog.IsPlain;

    // 役職・会議・サボタージュの仕掛けは、それが無いかくれんぼでは起こさない
    private static bool Possible(string step)
        => TownOfHostL.Core.Modes.PatchBundleSet.StandardLive || step is not ("lights" or "sabotage" or "fix" or "attr" or "role" or "kcd");

    public static void OnGameStart()
    {
        if (!Ready) return;
        Fire("start", null);
        foreach (var r in rules.Where(r => r.When == "timer" && r.Seconds < 9999f)) Arm(r, game);
    }

    private static void Arm(Addons.Part rule, int id)
    {
        _ = new LateTask(() =>
        {
            if (id != game || !GameStates.IsInGame || GameStates.IsEnded) return;
            if (GameStates.IsInTask) Try(rule, null, null);
            Arm(rule, id);
        }, Math.Max(rule.Seconds, MinTimer), "AddonRules.Timer");
    }

    public static void Fire(string when, PlayerControl self, PlayerControl other = null, int vent = -1)
    {
        if (!Ready) return;
        // 会議の後は、暗転対策の戻しが終わって、みんなが歩けるようになってから
        if (when == "round" && GameStates.InMeetingWindow) { WaitRound(game, 40); return; }
        ventNow = vent;
        foreach (var r in rules)
            if (r.When == when) Try(r, self, other);
    }

    private const int WaitPerMeeting = 2000;

    private static void WaitField(int id, int left, Action action) => _ = new LateTask(() =>
    {
        if (id != game || !GameStates.IsInGame || GameStates.IsEnded || left <= 0) return;
        if (GameStates.IsMeeting || GameStates.InMeetingWindow || !GameStates.IsInTask) { WaitField(id, left - 1, action); return; }
        _ = new LateTask(() =>
        {
            if (id != game || !GameStates.IsInGame || GameStates.IsEnded) return;
            try { action(); }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }, SettleSeconds, "AddonRules.Field");
    }, 0.3f, "");

    private static void WaitRound(int id, int left) => _ = new LateTask(() =>
    {
        if (id != game || !GameStates.IsInGame || GameStates.IsEnded || GameStates.IsMeeting) return;
        if (GameStates.InMeetingWindow && left > 0) WaitRound(id, left - 1);
        else _ = new LateTask(() =>
        {
            if (id == game && GameStates.IsInGame && !GameStates.IsEnded) Fire("round", null);
        }, SettleSeconds, "AddonRules.Round");
    }, 0.3f, "");

    private static void Try(Addons.Part r, PlayerControl self, PlayerControl other)
    {
        try
        {
            if (!Meets(r, self)) return;
            var key = (r, Personal.Contains(r.When) && self ? self.PlayerId : byte.MaxValue);
            if (firedAt.TryGetValue(key, out var at) && Time.time - at < Math.Max(r.Cooldown, MinGap)) return;
            if (r.Uses > 0 && used.GetValueOrDefault(key) >= r.Uses) return;
            if (r.Percent < 100 && rnd.Next(100) >= r.Percent) return;
            firedAt[key] = Time.time;
            used[key] = used.GetValueOrDefault(key) + 1;
            int id = game;
            if (r.When == "vent" && ventNow >= 0 && r.Steps.Any(s => s.Do is "warp" or "goto" or "swap" or "shuffle"))
            {
                int vent = ventNow;
                _ = new LateTask(() =>
                {
                    if (id == game && GameStates.IsInTask && self && self.IsAlive() && self.inVent) self.MyPhysics.RpcBootFromVent(vent);
                }, Math.Max(r.Delay, 0.8f), "AddonRules.Boot");
                _ = new LateTask(() =>
                {
                    if (id == game && GameStates.IsInGame && !GameStates.IsEnded) Run(r, self, other);
                }, Math.Max(r.Delay, 0.8f) + 0.8f, "AddonRules.AfterVent");
                return;
            }
            if (r.Delay <= 0f) { Run(r, self, other); return; }
            _ = new LateTask(() =>
            {
                if (id == game && GameStates.IsInGame && !GameStates.IsEnded) Run(r, self, other);
            }, r.Delay, "AddonRules.Delay");
        }
        catch (Exception e) { Logger.Exception(e, Tag); }
    }

    private static bool Meets(Addons.Part r, PlayerControl self)
    {
        if (r.IfRole.Length > 0 && !(self && HasRole(self, r.IfRole))) return false;
        if (r.IfTeam.Length > 0 && !(self && InTeam(self, r.IfTeam))) return false;
        int alive = Main.AllAlivePlayerControls.Count(), day = MeetingStates.Day;
        return alive >= r.AliveMin && alive <= r.AliveMax && day >= r.DayMin && day <= r.DayMax;
    }

    private static bool HasRole(PlayerControl pc, string key) => Addons.TryRole(key, out var role) && pc.Is(role);
    private static bool InTeam(PlayerControl pc, string team) => pc.GetCustomRole().GetCustomRoleTypes() == team switch
    {
        "imp" => CustomRoleTypes.Impostor,
        "mad" => CustomRoleTypes.Madmate,
        "neu" => CustomRoleTypes.Neutral,
        _ => CustomRoleTypes.Crewmate,
    };

    private static void Run(Addons.Part r, PlayerControl self, PlayerControl other)
    {
        for (int i = 0; i < r.Steps.Count; i++)
        {
            var s = r.Steps[i];
            try { Do(r, i, s, self, other); }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }

    private static void Do(Addons.Part r, int index, Addons.Step s, PlayerControl self, PlayerControl other, bool waited = false)
    {
        if (!Possible(s.Do)) return;
        var targets = Targets(s.Who.Length > 0 ? s.Who : r.Who, self, other);
        if (s.OnlyRole.Length > 0) targets = targets.Where(p => HasRole(p, s.OnlyRole)).ToList();
        if (s.OnlyTeam.Length > 0) targets = targets.Where(p => InTeam(p, s.OnlyTeam)).ToList();
        bool noTarget = s.Do is "lights" or "sabotage" or "fix";
        if (!noTarget && targets.Count == 0) return;
        Logger.Info($"仕掛け: {r.When} → {s.Do} ({targets.Count} 人)", Tag);
        if (s.Do == "say") { Say(s, targets, self, other, s.Who.Length > 0 ? s.Who : r.Who); return; }
        if (s.Do == "kcd") { foreach (var pc in targets) if (pc.IsAlive()) KillCooldown(pc.PlayerId, Math.Max(s.Number, 1f)); return; }
        if (!GameStates.IsInTask || GameStates.IsMeeting || GameStates.InMeetingWindow)
        {
            if (!waited && (r.When == "exile" || r.When == "death" && r.Delay <= 0f)) WaitField(game, WaitPerMeeting, () => Do(r, index, s, self, other, true));
            return;
        }
        switch (s.Do)
        {
            case "speed": Speed(r, index, s, targets, false); break;
            case "stop": Speed(r, index, s, targets, true); break;
            case "warp":
                if (RandomSpawn.ForCurrentMap() is { } map) foreach (var pc in Movable(targets)) map.RandomTeleport(pc);
                break;
            case "goto": Goto(s.Value, Movable(targets)); break;
            case "shuffle": Shuffle(Movable(targets)); break;
            case "pull":
                if (self && !self.inVent) foreach (var pc in Movable(targets)) if (pc != self) pc.RpcSnapTo(self.transform.position);
                break;
            case "swap":
                var to = Movable(targets).FirstOrDefault(p => p != self);
                if (to && self && Movable(new() { self }).Count > 0) Shuffle(new() { self, to });
                break;
            case "lights": Lights(); break;
            case "sabotage": Sabotage(s.Value); break;
            case "fix": GhostSabotageFix(); break;
            case "kill": foreach (var pc in targets) if (pc.IsAlive()) Kill.Suicide(pc); break;
            case "attr": Give(s.Role, targets, true); break;
            case "role": Give(s.Role, targets, false); break;
            case "meeting":
                var caller = targets.FirstOrDefault(p => p.IsAlive());
                if (!caller) break;
                if (!TownOfHostL.Core.Modes.PatchBundleSet.StandardLive) { caller.NoCheckStartMeeting(null); break; }
                if (!ReportDeadBodyPatch.SabotageBlocksMeeting) { ReportDeadBodyPatch.ExReportDeadBody(caller, null, false); break; }
                GhostSabotageFix();
                int id = game;
                _ = new LateTask(() =>
                {
                    if (id == game && GameStates.IsInTask && !GameStates.IsMeeting && caller && caller.IsAlive()) ReportDeadBodyPatch.ExReportDeadBody(caller, null, false);
                }, 1f, "AddonRules.Meeting");
                break;
        }
    }

    private static void KillCooldown(byte pid, float seconds)
    {
        bool waiting = kcdNext.ContainsKey(pid);
        kcdNext[pid] = seconds;
        if (waiting) return;
        int id = game;
        _ = new LateTask(() =>
        {
            if (id != game) return;
            if (!kcdNext.Remove(pid, out var latest) || !GameStates.IsInGame || GameStates.IsEnded) return;
            kcdAt[pid] = Time.time;
            if (Utils.GetPlayerById(pid) is { } pc && pc.IsAlive()) pc.SetKillCooldown(latest);
        }, Math.Max(0.1f, kcdAt.GetValueOrDefault(pid, -10f) + 1f - Time.time), "AddonRules.Kcd");
    }

    private static List<PlayerControl> Targets(string who, PlayerControl self, PlayerControl other)
    {
        var alive = Main.AllAlivePlayerControls.ToList();
        var rest = alive.Where(p => p != self).ToList();
        switch (who)
        {
            case "self": return self ? new() { self } : new();
            case "other": return other ? new() { other } : new();
            case "one": return alive.Count == 0 ? alive : new() { alive[rnd.Next(alive.Count)] };
            case "one_other": return rest.Count == 0 ? rest : new() { rest[rnd.Next(rest.Count)] };
            case "others": return rest;
            case "near":
                if (!self) return new();
                var near = rest.OrderBy(p => Vector2.Distance(p.transform.position, self.transform.position)).FirstOrDefault();
                return near ? new() { near } : new();
            case "imp" or "mad" or "crew" or "neu": return alive.Where(p => InTeam(p, who)).ToList();
            case "dead": return Dead();
            case "one_dead":
                var dead = Dead();
                return dead.Count == 0 ? dead : new() { dead[rnd.Next(dead.Count)] };
            default: return alive;
        }
    }

    private static List<PlayerControl> Dead() => Main.AllPlayerControls.Where(p => !p.IsAlive() && !p.GetCustomRole().IsSpectator()).ToList();

    private static List<PlayerControl> Movable(List<PlayerControl> list) => list.Where(p => p && p.IsAlive() && !p.inVent && !p.onLadder && !p.inMovingPlat).ToList();

    private static string NameOf(PlayerControl pc) => pc && pc.Data != null ? pc.Data.PlayerName.RemoveHtmlTags() : "";

    private static void Say(Addons.Step s, List<PlayerControl> targets, PlayerControl self, PlayerControl other, string who)
    {
        var text = s.Value.Replace("<", "＜").Replace("\\n", "\n").Replace("{name}", NameOf(self)).Replace("{other}", NameOf(other))
            .Replace("{alive}", Main.AllAlivePlayerControls.Count().ToString()).Replace("{day}", MeetingStates.Day.ToString());
        if (text.Trim().Length == 0) return;
        if (text.Length > 300) text = text[..300];
        var title = Translator.GetString("Addons.SayTitle");
        if (who is "all" or "" && s.OnlyRole.Length == 0 && s.OnlyTeam.Length == 0) Utils.SendMessage(text, title: title);
        else foreach (var pc in targets) Utils.SendMessage(text, pc.PlayerId, title);
    }

    private static void Speed(Addons.Part r, int index, Addons.Step s, List<PlayerControl> targets, bool stop)
    {
        string key = $"Addon{rules.IndexOf(r)}.{index}";
        float sec = Mathf.Clamp(s.Lasts <= 0f ? 10f : s.Lasts, 1f, stop ? 15f : 120f), rate = Mathf.Clamp(s.Number <= 0f ? 1.5f : s.Number, 0.2f, 3f);
        int id = game;
        float now = Time.time;
        foreach (var pc in targets.Where(p => p.IsAlive()))
        {
            byte pid = pc.PlayerId;
            if (!TownOfHostL.Core.Modes.PatchBundleSet.StandardLive)
            {
                TownOfHostL.Core.Modes.VanillaHnsSpeed.Set(pid, key, stop ? 0f : rate);
                speedAt[key + pid] = now;
                _ = new LateTask(() =>
                {
                    if (id == game && speedAt.TryGetValue(key + pid, out var last) && last == now) TownOfHostL.Core.Modes.VanillaHnsSpeed.Clear(pid, key);
                }, sec, "AddonRules.SpeedEnd");
                continue;
            }
            if (stop) PlayerSpeed.Freeze(pid, key);
            else PlayerSpeed.Multiply(pid, key, rate);
            pc.MarkDirtySettings();
            speedAt[key + pid] = now;
            _ = new LateTask(() =>
            {
                if (id != game || (speedAt.TryGetValue(key + pid, out var latest) && latest != now)) return;
                PlayerSpeed.Remove(pid, key);
                Utils.GetPlayerById(pid)?.MarkDirtySettings();
            }, sec, "AddonRules.SpeedEnd");
        }
    }

    private static void Goto(string room, List<PlayerControl> list)
    {
        if (RandomSpawn.ForCurrentMap() is not { } map) return;
        var spot = map.Positions.Where(p => p.Key.Equals(room, StringComparison.OrdinalIgnoreCase) || (room == "Storage" && p.Key == "Strage")).Select(p => (Vector2?)p.Value).FirstOrDefault();
        foreach (var pc in list)
        {
            if (spot is { } at) pc.RpcSnapTo(at);
            else map.RandomTeleport(pc);
        }
    }

    private static void Shuffle(List<PlayerControl> list)
    {
        if (list.Count < 2) return;
        var spots = list.Select(p => (Vector2)p.transform.position).ToList();
        var order = Enumerable.Range(0, list.Count).OrderBy(_ => rnd.Next()).ToList();
        for (int i = 0; i < order.Count; i++) list[order[i]].RpcSnapTo(spots[order[(i + 1) % order.Count]]);
    }

    private static void Give(string key, List<PlayerControl> targets, bool attribute)
    {
        if (!Addons.TryRole(key, out var role) || (role.IsAttribute()) != attribute) return;
        if (!attribute && !(Options.CustomRoleSpawnChances?.ContainsKey(role) == true || role is CustomRoles.Crewmate or CustomRoles.Impostor)) return;
        if (GhostRoles.IsGhostRole(role)) return;
        foreach (var pc in targets.Where(p => p.IsAlive() && !p.Is(role)))
        {
            if (attribute) pc.RpcSetCustomRole(role);
            else pc.RpcChangeRole(role);
            pc.MarkDirtySettings();
        }
        Utils.NotifyRoles();
    }

    private static void GhostSabotageFix()
    {
        foreach (var type in new[] { SystemTypes.Electrical, SystemTypes.Comms, SystemTypes.Reactor, SystemTypes.Laboratory, SystemTypes.LifeSupp, SystemTypes.HeliSabotage })
            GhostSabotage.Fix(type);
    }

    private static void Sabotage(string kind)
    {
        var ship = ShipStatus.Instance;
        if (!ship || GhostSabotage.AnyActive) return;
        if (kind == "lights") { Lights(); return; }
        var type = kind == "comms" ? SystemTypes.Comms : Utils.GetCriticalSabotageSystemType();
        if (ship.Systems.ContainsKey(type)) ship.RpcUpdateSystem(type, 128);
    }

    private static void Lights()
    {
        var ship = ShipStatus.Instance;
        if (!ship || !ship.Systems.ContainsKey(SystemTypes.Electrical) || Utils.IsActive(SystemTypes.Electrical)) return;
        var sw = ship.Systems[SystemTypes.Electrical].TryCast<SwitchSystem>();
        if (sw == null) return;
        byte on = 0;
        for (int i = 0; i < 5; i++) if (rnd.Next(2) == 0) on |= (byte)(1 << i);
        if (on == 0) on = 0b10101;
        sw.ActualSwitches = (byte)(sw.ExpectedSwitches ^ on);
        sw.IsDirty = true;
    }
}
