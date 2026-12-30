using System;
using System.Collections.Generic;
using System.Text;
using AmongUs.GameOptions;
using Hazel;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using UnityEngine;
using TownOfHostL.Roles.AddOns.Hamo;

namespace TownOfHostL.Modules;

public static class IntroRolePage
{
    private const string Tag = nameof(IntroRolePage);

    private const float ShowAt = 5.6f;
    private const float NamesAt = 0.3f;
    private const float EndAt = 12f;
    private const float EndAtBeforeMeeting = 14.5f;
    private const float AfterSpawn = 3f;
    private const float MaxSpawnWait = 60f;
    private const float MaxModWait = 40f;
    private const float Stagger = 0.15f;
    private const float EndStagger = 0.25f;
    private const float SendGap = 0.07f;
    private const float EndGap = 0.2f;
    private const float MaxOutfitHold = 25f;
    private const float MaxOutfitHoldAirship = 75f;
    private const float RetryGap = 0.25f;
    private const float ResendGap = 0.3f;

    private const int CoverSize = 12000;
    private const string FontName = "NotoSansJP-Regular SDF";
    private const int MaxNameBytes = 600;
    private const int MaxEndNameBytes = 350;
    private const string BlankName = "<size=0>.";

    private static OptionItem Enabled;
    private static readonly HashSet<byte> planned = new();
    private static readonly HashSet<byte> showing = new();
    private static readonly HashSet<byte> keepRole = new();
    private static readonly HashSet<byte> resending = new();
    private static readonly Dictionary<byte, float> spawnedAt = new();
    private static readonly HashSet<byte> waitingMods = new();
    private static float nextWaitCheck;
    private static int plannedCount;
    private static float plannedAt;
    private static readonly List<(float due, float gap, Action run)> jobs = new();
    private static float nextJobAt;
    private static bool holding;
    private static int generation;

    public static void SetupCustomOption()
    {
        Enabled = StringOptionItem.Create("IntroRolePage", new string[] { "ColoredOff", "IntroRolePage.Some", "IntroRolePage.Everyone" }, 2, TabGroup.ModMainSettings, false)
            .SetColor(Palette.CrewmateBlue)
            .SetGameMode(CustomGameMode.Standard);
    }

    [GameModuleInitializer]
    public static void Init()
    {
        planned.Clear();
        showing.Clear();
        keepRole.Clear();
        resending.Clear();
        spawnedAt.Clear();
        waitingMods.Clear();
        nextWaitCheck = 0f;
        plannedCount = 0;
        plannedAt = 0f;
        jobs.Clear();
        nextJobAt = 0f;
        holding = false;
        generation++;
    }

    public static bool IsPlanned(byte playerId) => planned.Contains(playerId);

    public static bool AnyPlanned => planned.Count > 0;

    public static bool HoldsNames(byte seerId) => showing.Contains(seerId) && GameStates.IsInGame && !GameStates.IsMeeting;

    public static bool HoldsOutfits
        => showing.Count > 0 && GameStates.IsInGame && !GameStates.IsMeeting && Time.realtimeSinceStartup < plannedAt + (GameMap.IsAirship ? MaxOutfitHoldAirship : MaxOutfitHold);

    public static void Tick()
    {
        float now = Time.realtimeSinceStartup;
        if (waitingMods.Count > 0 && now >= nextWaitCheck) CheckWaiting(now);
        if (jobs.Count == 0) return;
        if (now < nextJobAt || now < jobs[0].due) return;
        var job = jobs[0];
        jobs.RemoveAt(0);
        nextJobAt = now + job.gap;
        job.run();
    }

    private static void Enqueue(float due, float gap, Action run)
    {
        int i = jobs.Count;
        while (i > 0 && jobs[i - 1].due > due) i--;
        jobs.Insert(i, (due, gap, run));
    }

    private static bool IsBusy(PlayerControl pc)
        => GameStates.IsMeeting || GameStates.InMeetingWindow || GameDataSerializePatch.DontTouch
            || AntiBlackout.IsCached || AntiBlackout.IsRevertPending
            || Flashlight.IsHolding(pc.PlayerId) || GameManagerWindow.InWindow;

    public static string PageName(PlayerControl seer, PlayerControl target)
    {
        ResendSoon(seer.PlayerId);
        return seer.PlayerId == target.PlayerId ? Compose(seer) : BlankName;
    }

    private static void ResendSoon(byte id)
    {
        if (!resending.Add(id)) return;
        Enqueue(Time.realtimeSinceStartup + ResendGap, SendGap, () =>
        {
            resending.Remove(id);
            Run(id, SendNames);
        });
    }

    public static bool ForEveryone => Enabled != null && Enabled.GetValue() == 2;

    public static bool Plan(PlayerControl pc, bool keepsRole)
    {
        if (Enabled == null || Enabled.GetValue() == 0 || pc.AmOwner || pc.IsModClient()) return false;
        if (Flashlight.Has(pc)) return false;
        // AirShip の初手会議は、湧く場所を選ぶ画面を閉じるためにすぐ始めるので、役職は会議のチャットで知らせる
        if (GameMap.IsAirship && Options.firstturnmeeting)
        {
            if (!Main.ShowRoleInfoAtMeeting.Contains(pc.PlayerId)) Main.ShowRoleInfoAtMeeting.Add(pc.PlayerId);
            return false;
        }

        int index = plannedCount++;
        if (index == 0)
        {
            plannedAt = Time.realtimeSinceStartup;
            HoldMods();
        }
        byte id = pc.PlayerId;
        int gen = generation;
        planned.Add(id);
        if (keepsRole) keepRole.Add(id);
        float now = Time.realtimeSinceStartup;
        float show = now + ShowAt + index * Stagger;
        Enqueue(show, SendGap, () => Run(id, Show));
        Enqueue(show + NamesAt, SendGap, () => Run(id, SendNames));
        Enqueue(now + (Options.firstturnmeeting ? EndAtBeforeMeeting : EndAt) + index * EndStagger, EndGap, () => Finish(id, gen));
        return true;
    }

    private static void Finish(byte id, int gen)
    {
        var pc = Utils.GetPlayerById(id);
        if (pc != null && GameStates.IsInGame && pc.IsAlive() && IsBusy(pc))
        {
            Enqueue(Time.realtimeSinceStartup + RetryGap, 0f, () => Finish(id, gen));
            return;
        }
        if (pc != null && WaitsSpawn(pc))
        {
            Enqueue(Time.realtimeSinceStartup + RetryGap, 0f, () => Finish(id, gen));
            return;
        }
        IntroSelfRole.ReleaseOne(id);
    }

    // MOD を入れた人は役職画面が出ないので、出ている人が動けるようになるまで一緒に待つ
    private static void HoldMods()
    {
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc.Data == null || pc.Data.Disconnected || pc.GetCustomRole().IsSpectator() || TownOfHostL.Core.CustomNetObject.Is(pc)) continue;
            if (!pc.AmOwner && !pc.IsModClient()) continue;
            waitingMods.Add(pc.PlayerId);
            PlayerGameOptionsSender.SetDirty(pc.PlayerId);
        }
        if (waitingMods.Count > 0) CustomRoleManager.LowerOthers.Add(WaitText);
    }

    private static void CheckWaiting(float now)
    {
        nextWaitCheck = now + 0.1f;
        if (!GameStates.IsInGame) return;
        foreach (var id in new List<byte>(waitingMods))
        {
            var pc = Utils.GetPlayerById(id);
            if (pc != null && planned.Count > 0 && now < plannedAt + MaxModWait && !GameStates.IsMeeting && !SpawnedLongAgo(pc, now)) continue;
            waitingMods.Remove(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
            PlayerGameOptionsSender.SetDirty(id);
            if (!GameStates.IsMeeting) Utils.NotifyRoles(SpecifySeer: pc);
        }
        if (waitingMods.Count == 0) CustomRoleManager.LowerOthers.Remove(WaitText);
    }

    // AirShip は選ぶ時間が人ごとに違うので、全員を待たずに、自分が選んでから役職画面と同じだけ止まる
    private static bool SpawnedLongAgo(PlayerControl pc, float now)
        => GameMap.IsAirship && !StillPicking(pc.PlayerId, now);

    public static string HudWaitText => waitingMods.Count > 0 && !GameStates.IsMeeting && PlayerControl.LocalPlayer && waitingMods.Contains(PlayerControl.LocalPlayer.PlayerId)
        ? $"<color=#bfe6ff>{Translator.GetString("IntroRolePage.Waiting")}</color>" : "";

    private static string WaitText(PlayerControl seer, PlayerControl seen, bool isForMeeting, bool isForHud)
        => isForMeeting || seer == null || seen != null && seen != seer || seer.AmOwner || !waitingMods.Contains(seer.PlayerId) ? ""
            : $"<size=80%><color=#bfe6ff>{Translator.GetString("IntroRolePage.Waiting")}</color></size>";

    private static bool StillPicking(byte id, float now)
    {
        if (!GameMap.IsAirship) return true;
        if (RandomSpawn.CustomNetworkTransformPatch.FirstTP.TryGetValue(id, out var waiting) && waiting) return true;
        if (!spawnedAt.TryGetValue(id, out var at)) spawnedAt[id] = at = now;
        return now < at + AfterSpawn;
    }

    private static bool WaitsSpawn(PlayerControl pc)
    {
        if (!GameMap.IsAirship || pc.Data == null || pc.Data.Disconnected || !pc.IsAlive() || !planned.Contains(pc.PlayerId)) return false;
        float now = Time.realtimeSinceStartup;
        return now < plannedAt + MaxSpawnWait && StillPicking(pc.PlayerId, now);
    }

    private static void At(float time, int gen, Action action)
    {
        _ = new LateTask(() =>
        {
            if (gen != generation) return;
            if (Time.realtimeSinceStartup < time) At(time, gen, action);
            else action();
        }, Mathf.Clamp(time - Time.realtimeSinceStartup, 0f, 0.1f), "");
    }

    private static void Run(byte id, Action<PlayerControl> action)
    {
        var pc = Utils.GetPlayerById(id);
        if (!planned.Contains(id) || !IntroSelfRole.IsPending(pc) || !Usable(pc)) return;
        try { action(pc); }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
    }

    private static bool Usable(PlayerControl pc)
        => pc.Data != null && !pc.Data.Disconnected && pc.IsAlive() && pc.GetClientId() >= 0
            && GameStates.IsInGame && !GameEndChecker.BlocksRoleSend && !IsBusy(pc);

    private static void Show(PlayerControl pc)
    {
        showing.Add(pc.PlayerId);
        var role = keepRole.Contains(pc.PlayerId) ? RoleView.SelfRole(pc) : RoleTypes.Crewmate;
        Send(pc, w =>
        {
            WriteRole(w, pc, RoleTypes.CrewmateGhost);
            WriteLife(w, pc, dead: false);
            WriteRole(w, pc, role);
        }, "影を消す");
        RoleView.Note(pc, pc, role, transient: true);
        PlayerGameOptionsSender.SetDirty(pc.PlayerId);
        HoldReports();
    }

    private static void SendNames(PlayerControl pc)
    {
        if (!showing.Contains(pc.PlayerId)) return;
        Send(pc, w =>
        {
            WriteTasks(w, pc, new Il2CppStructArray<byte>((long)0));
            WriteName(w, pc, Compose(pc));
            foreach (var other in Main.AllPlayerControls)
                if (other != null && other.Data != null && other.PlayerId != pc.PlayerId) WriteName(w, other, BlankName);
        }, "役職の画面");
    }

    public static void OnTasksSent()
    {
        float due = Time.realtimeSinceStartup + ResendGap;
        foreach (var id in showing)
            Enqueue(due, SendGap, () => Run(id, SendNames));
    }

    public static bool End(PlayerControl pc, RoleTypes role)
    {
        planned.Remove(pc.PlayerId);
        if (!showing.Remove(pc.PlayerId)) return false;
        Send(pc, w =>
        {
            string name = NameNow(pc, pc);
            WriteName(w, pc, Encoding.UTF8.GetByteCount(name) <= MaxEndNameBytes ? name : pc.Data.PlayerName.RemoveHtmlTags());
            WriteRealTasks(w, pc);
            WriteLife(w, pc, dead: true);
            WriteRole(w, pc, role);
            WriteLife(w, pc, dead: false);
            WriteRole(w, pc, role);
        }, "終わり");
        RoleView.Note(pc, pc, role, transient: false);
        Restore(pc);
        Revive.BeginSettling();
        return true;
    }

    public static void Cancel(byte playerId)
    {
        planned.Remove(playerId);
        if (!showing.Remove(playerId)) return;
        var pc = Utils.GetPlayerById(playerId);
        if (pc == null || pc.Data == null || pc.Data.Disconnected || pc.GetClientId() < 0 || !GameStates.IsInGame) return;
        try
        {
            Send(pc, w => WriteRealTasks(w, pc), "やめる");
            Restore(pc);
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
    }

    public static void OnDied(PlayerControl pc)
    {
        if (showing.Contains(pc.PlayerId) || planned.Contains(pc.PlayerId)) Cancel(pc.PlayerId);
    }

    private static void Restore(PlayerControl pc)
    {
        PlayerGameOptionsSender.SetDirty(pc.PlayerId);
        foreach (var target in Main.AllPlayerControls)
        {
            if (target == null || target.Data == null) continue;
            target.RpcSetNamePrivate(NameNow(pc, target), true, pc, force: true);
        }
    }

    private static string NameNow(PlayerControl seer, PlayerControl target)
        => Main.LastNotifyNames.TryGetValue((target.PlayerId, seer.PlayerId), out var name) && !string.IsNullOrEmpty(name) ? name
            : Main.AllPlayerNames.TryGetValue(target.PlayerId, out var plain) ? plain
            : target.Data.PlayerName;

    private static void HoldReports()
    {
        Revive.BeginSettling();
        if (holding) return;
        holding = true;
        At(Time.realtimeSinceStartup + 1f, generation, () =>
        {
            holding = false;
            if (showing.Count > 0 && GameStates.IsInGame) HoldReports();
        });
    }

    public static void ApplyGameOptions(byte playerId, IGameOptions opt)
    {
        if (!GameStates.IsInGame || GameStates.IsMeeting) return;
        if (waitingMods.Contains(playerId)) opt.SetFloat(FloatOptionNames.PlayerSpeedMod, 0f);
        if (!showing.Contains(playerId)) return;
        opt.SetFloat(FloatOptionNames.PlayerSpeedMod, 0f);
        opt.SetInt(Int32OptionNames.TaskBarMode, (int)TaskBarMode.Invisible);
    }

    private static string Compose(PlayerControl pc)
    {
        var role = pc.GetRoleClass()?.DisplayedRole ?? pc.GetScreenRole();
        bool forgets = HamoAddOns.Amnesia.Has(pc);
        string head = $"<font=\"{FontName}\"><line-height=0><size={CoverSize}%><color=#000>█</color></size><br><color={Readable(Utils.GetRoleColor(role))}>"
            + Line(Translator.GetString("IntroRolePage.Title"), 357, 40.3f)
            + Line(forgets ? HamoAddOns.Amnesia.TeamName(pc).name : Utils.GetRoleName(role), 640, 70.5f);
        if (forgets) return head;
        string info = Translator.GetString($"{role.Key()}Info").RemoveHtmlTags();
        if (string.IsNullOrWhiteSpace(info) || info.Contains("INVALID")) return head;
        string text = head + Line(info, 218, 146f);
        return Encoding.UTF8.GetByteCount(text) > MaxNameBytes ? head : text;
    }

    internal static string Readable(Color color)
    {
        const float min = 0.5f;
        float light = color.r * 0.3f + color.g * 0.59f + color.b * 0.11f;
        if (light < min && color.maxColorComponent < 0.9f) color = Color.Lerp(color, Color.white, (min - light) / (1f - light));
        return "#" + TownOfHostL.Platform.HtmlColor.ToRgb(color);
    }

    private const float EmAt100 = 5.04f;
    private const float BaseLine = 416f;
    private const float MaxLineWidth = 230f;

    private static string Line(string text, int size, float bottom)
    {
        float width = 0f;
        foreach (char c in text.RemoveHtmlTags()) width += c < 0x250 ? 0.6f : 1f;
        if (width * size * EmAt100 / 100f > MaxLineWidth) size = (int)(MaxLineWidth * 100f / (width * EmAt100));
        float raise = (BaseLine - bottom) * 100f / (size * EmAt100);
        return FormattableString.Invariant($"<size={size}%><voffset={raise:0.##}em>{text}</voffset></size><br>");
    }

    private static void Send(PlayerControl pc, Action<MessageWriter> body, string what)
    {
        var writer = MessageWriter.Get(SendOption.Reliable);
        GameDataSerializePatch.SerializeMessageCount++;
        try
        {
            writer.StartMessage(6);
            writer.Write(AmongUsClient.Instance.GameId);
            writer.WritePacked(pc.GetClientId());
            body(writer);
            writer.EndMessage();
            AmongUsClient.Instance.SendOrDisconnect(writer);
            Logger.Info($"{pc.PlayerId} へ {what} ({writer.Length} バイト)", Tag);
        }
        finally
        {
            GameDataSerializePatch.SerializeMessageCount--;
            writer.Recycle();
        }
    }

    private static void StartRpc(MessageWriter w, uint netId, RpcCalls call)
    {
        w.StartMessage(2);
        w.WritePacked(netId);
        w.Write((byte)call);
    }

    private static void WriteRole(MessageWriter w, PlayerControl pc, RoleTypes role)
    {
        StartRpc(w, pc.NetId, RpcCalls.SetRole); // 画面の表は送った後で覚える (Show・End)
        w.Write((ushort)role);
        w.Write(true);
        w.EndMessage();
    }

    private static void WriteLife(MessageWriter w, PlayerControl pc, bool dead)
    {
        bool now = pc.Data.IsDead;
        pc.Data.IsDead = dead;
        try
        {
            w.StartMessage(1);
            w.WritePacked(pc.Data.NetId);
            pc.Data.Serialize(w, true);
            w.EndMessage();
        }
        finally { pc.Data.IsDead = now; }
    }

    private static void WriteRealTasks(MessageWriter w, PlayerControl pc)
        => WriteTasks(w, pc, RpcSetTasksPatch.taskIds.TryGetValue(pc.PlayerId, out var tasks) ? tasks : new Il2CppStructArray<byte>((long)0));

    private static void WriteTasks(MessageWriter w, PlayerControl pc, Il2CppStructArray<byte> tasks)
    {
        StartRpc(w, pc.Data.NetId, RpcCalls.SetTasks);
        w.WriteBytesAndSize(tasks);
        w.EndMessage();
    }

    private static void WriteName(MessageWriter w, PlayerControl pc, string name)
    {
        StartRpc(w, pc.NetId, RpcCalls.SetName);
        w.Write(pc.Data.NetId);
        w.Write(name);
        w.EndMessage();
    }
}
