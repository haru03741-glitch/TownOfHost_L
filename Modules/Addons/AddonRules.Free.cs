using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

public static partial class AddonRules
{
    private const float TickSeconds = 0.5f, NoticeSeconds = 6f, NoticeGap = 5f, SettleSeconds = 1.2f;
    public static readonly HashSet<string> Lasting = new() { "speed", "vision", "killcd", "stop", "nokill", "shield", "novent", "nosab", "noreport", "nobutton", "votes" };

    private static readonly List<(Addons.Part rule, PlayerControl self, PlayerControl other)> pending = new();
    private static readonly Dictionary<Addons.Part, HashSet<byte>[]> always = new();
    private static readonly Dictionary<byte, (string text, float until)> notices = new();
    private static readonly Dictionary<Addons.Part, float> noticedAt = new();
    private static bool listed;
    private static int ticks;
    private static float settledAt;

    private static void InitFree()
    {
        pending.Clear();
        always.Clear();
        notices.Clear();
        noticedAt.Clear();
        listed = false;
        ticks = 0;
        settledAt = 0f;
    }

    private static bool Walking => GameStates.IsInTask && !GameStates.IsMeeting && !GameStates.InMeetingWindow && Time.time >= settledAt;

    private static void StartFree()
    {
        if (!rules.Exists(r => r.Free)) return;
        CustomRoleManager.LowerOthers.Add(NoticeText);
        ArmTick(game);
    }

    private static void ArmTick(int id) => _ = new LateTask(() =>
    {
        if (id != game || !GameStates.IsInGame || GameStates.IsEnded) return;
        try { Tick(); }
        catch (Exception e) { Logger.Exception(e, Tag); }
        ArmTick(id);
    }, TickSeconds, "");

    private static void Tick()
    {
        if (ticks++ % 2 == 0) CheckAlways();
        foreach (var (id, n) in notices.ToArray())
        {
            if (Time.time < n.until) continue;
            notices.Remove(id);
            if (Utils.GetPlayerById(id) is { } pc) Utils.NotifyRoles(SpecifySeer: pc);
        }
        if (GameStates.IsMeeting || GameStates.InMeetingWindow) settledAt = Time.time + SettleSeconds;
        if (!Walking) return;
        RuleEffects.Tick(TickSeconds);
        if (pending.Count == 0) return;
        var now = pending.ToArray();
        pending.Clear();
        foreach (var (rule, self, other) in now) Run(rule, self, other);
    }

    private static void AfterFire(string when)
    {
        if (when is "death" or "start")
            foreach (var r in rules)
                if (r.When == "alive") Try(r, null, null);
        if (when is "death" or "start" or "round" or "task") CheckAlways();
        if (when != "meeting" || listed) return;
        listed = true;
        var text = string.Join("\n", new[] { AbilityTrigger.ListText(), FreeRules.ListText() }.Where(t => t.Length > 0));
        if (text.Length == 0) return;
        int id = game;
        _ = new LateTask(() =>
        {
            if (id == game && GameStates.IsMeeting) Utils.SendMessageAutoSplit(text, true, Translator.GetString("FreeRule.Title"));
        }, 5f, "AddonRules.List");
    }

    private static bool MeetsFree(Addons.Part r)
    {
        switch (r.State)
        {
            case "sab" when !GhostSabotageActive: return false;
            case "nosab" when GhostSabotageActive: return false;
            case "dark" when !Utils.IsActive(SystemTypes.Electrical): return false;
        }
        if (r.TaskMin <= 0) return true;
        var data = GameData.Instance;
        return data && data.TotalTasks > 0 && data.CompletedTasks * 100 >= data.TotalTasks * r.TaskMin;
    }

    private static bool GhostSabotageActive => Roles.Ghost.GhostSabotage.AnyActive;

    private static string KeyOf(Addons.Part r, int step) => $"FreeRule{r.Slot}.{step}";

    private static void CheckAlways()
    {
        if (GameStates.IsEnded) return;
        foreach (var r in rules)
        {
            if (r.When != "always") continue;
            bool on = Meets(r, null);
            if (always.TryGetValue(r, out var given))
            {
                if (!on)
                {
                    always.Remove(r);
                    for (int i = 0; i < r.Steps.Count; i++) RuleEffects.Keep(KeyOf(r, i), null);
                    continue;
                }
            }
            else if (on)
            {
                always[r] = given = r.Steps.Select(_ => new HashSet<byte>()).ToArray();
                if (r.Steps.Exists(s => !Lasting.Contains(s.Do))) Run(r, null, null);
                Logger.Info($"自由ルール {r.Slot}: 条件に合った", Tag);
            }
            else continue;
            for (int i = 0; i < r.Steps.Count; i++)
            {
                var s = r.Steps[i];
                if (!Lasting.Contains(s.Do)) continue;
                if (given[i].Count > 0 && s.Who is "one" or "one_dead") continue;
                var who = s.Who == "same" && i > 0 && Lasting.Contains(r.Steps[i - 1].Do) ? given[i - 1].ToHashSet() : Filter(s, Targets(s.Who, null, null)).Select(p => p.PlayerId).ToHashSet();
                foreach (var id in who) if (given[i].Add(id)) RuleEffects.Set(id, KeyOf(r, i), s.Do, s.Number, 0f);
                foreach (var id in given[i].Where(id => !who.Contains(id)).ToArray())
                {
                    given[i].Remove(id);
                    RuleEffects.Remove(id, KeyOf(r, i));
                }
            }
        }
    }

    private static List<PlayerControl> Filter(Addons.Step s, List<PlayerControl> list)
        => s.OnlyRole.Length == 0 ? list : list.Where(p => HasRole(p, s.OnlyRole)).ToList();

    private static void RunFree(Addons.Part r, PlayerControl self, PlayerControl other)
    {
        if (!Walking && r.Steps.Exists(s => !Lasting.Contains(s.Do)))
        {
            if (!pending.Exists(p => p.rule == r && p.self == self) && !(r.When == "meeting" && r.Steps.Exists(s => s.Do == "meeting"))) pending.Add((r, self, other));
            return;
        }
        var last = new List<PlayerControl>();
        var touched = new HashSet<byte>();
        for (int i = 0; i < r.Steps.Count; i++)
        {
            var s = r.Steps[i];
            bool lasting = Lasting.Contains(s.Do);
            if (lasting && r.When == "always") continue;
            try
            {
                var targets = FreeRules.NoTarget.Contains(s.Do) ? new() : s.Who == "same" ? last : Filter(s, Targets(s.Who, self, other));
                if (targets.Count == 0 && !FreeRules.NoTarget.Contains(s.Do)) continue;
                last = targets;
                Logger.Info($"自由ルール {r.Slot}: {r.When} → {s.Do} ({targets.Count} 人)", Tag);
                foreach (var pc in targets) touched.Add(pc.PlayerId);
                if (lasting) foreach (var pc in targets) RuleEffects.Set(pc.PlayerId, KeyOf(r, i), s.Do, s.Number, s.Lasts);
                else Instant(s, targets, self);
            }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
        Notice(r, touched);
    }

    private static void Instant(Addons.Step s, List<PlayerControl> targets, PlayerControl self)
    {
        switch (s.Do)
        {
            case "unattr":
                if (!Addons.TryRole(s.Role, out var role) || role < CustomRoles.StartAddon) break;
                foreach (var pc in targets.Where(p => p.Is(role))) { pc.RpcReplaceSubRole(role, true); pc.MarkDirtySettings(); }
                Utils.NotifyRoles();
                break;
            case "revive":
                foreach (var pc in targets) if (!pc.IsAlive()) Revive.Request(pc.PlayerId);
                break;
            case "ability":
                foreach (var pc in targets) AbilityTrigger.Use(pc, "自由ルール");
                break;
            case "win_crew": ChatCommandTable.EndWith(CustomWinner.Crewmate); break;
            case "win_imp": ChatCommandTable.EndWith(CustomWinner.Impostor); break;
            case "draw": ChatCommandTable.EndWith(CustomWinner.Draw); break;
            case "comms" or "critical": Sabotage(s.Do); break;
            default:
                picked = targets;
                try { Do(null, 0, s, self, null); }
                finally { picked = null; }
                break;
        }
    }

    private static List<PlayerControl> picked;

    private static void Notice(Addons.Part r, HashSet<byte> touched)
    {
        if (r.Notify.Length == 0 || r.Notify == "who" && touched.Count == 0) return;
        if (noticedAt.TryGetValue(r, out var at) && Time.time - at < NoticeGap) return;
        noticedAt[r] = Time.time;
        var text = FreeRules.Describe(r);
        var to = Main.AllPlayerControls.Where(p => r.Notify == "all" || touched.Contains(p.PlayerId)).ToList();
        if (GameStates.IsMeeting)
        {
            if (r.Notify == "all") Utils.SendMessage(text, title: Translator.GetString("FreeRule.Title"));
            else foreach (var pc in to) Utils.SendMessage(text, pc.PlayerId, Translator.GetString("FreeRule.Title"));
            return;
        }
        foreach (var pc in to)
        {
            notices[pc.PlayerId] = ($"<size=80%><color=#ffe9b0>{text.Replace(" → ", "\n→ ")}</color></size>", Time.time + NoticeSeconds);
            Utils.NotifyRoles(SpecifySeer: pc);
        }
    }

    private static string NoticeText(PlayerControl seer, PlayerControl seen, bool isForMeeting, bool isForHud)
        => isForMeeting || !seer || (seen && seen != seer) || !notices.TryGetValue(seer.PlayerId, out var n) ? "" : n.text;
}
