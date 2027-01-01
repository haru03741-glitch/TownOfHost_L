using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using InnerNet;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules.Net;

/// /bo: 暗転したまま・画面が固まったまま (動けない・HUD が出ない・湧き位置の選択や演出から抜けられない) の人を、試合へ戻す (本編の客にも効く)。
/// その前に、全員の本当の生死・本人の視界・名前を送り直す (ずれていると、暗転や「みんな死んでいる」見え方になる)。
public static class ScreenRescue
{
    private const string Tag = nameof(ScreenRescue);
    private const float CutsceneSeconds = 11f;
    private const float Cooldown = 13f;

    private static readonly Dictionary<byte, float> lastAt = new();
    private static readonly Dictionary<byte, float> cutsceneUntil = new();
    private const float CutsceneMargin = 1f;
    private const float AirshipSpawnSeconds = 22f;
    private const float SpawnChosenMargin = 1f;
    private const float SpawnIgnoreSeconds = 2f;
    private static readonly Dictionary<byte, float> awaitingSpawn = new();
    private static int generation;

    [GameModuleInitializer]
    public static void Init()
    {
        lastAt.Clear();
        cutsceneUntil.Clear();
        awaitingSpawn.Clear();
        generation++;
    }

    private static void OnSnapTo(byte id)
    {
        if (!awaitingSpawn.TryGetValue(id, out var startedAt)) return;
        float now = Time.realtimeSinceStartup;
        if (now - startedAt < SpawnIgnoreSeconds) return;
        awaitingSpawn.Remove(id);
        if (!cutsceneUntil.TryGetValue(id, out var until)) return;
        float afterRescue = startedAt + CutsceneSeconds + CutsceneMargin;
        cutsceneUntil[id] = Mathf.Min(until, Mathf.Max(now + SpawnChosenMargin, afterRescue));
    }

    [HarmonyLib.HarmonyPatch(typeof(CustomNetworkTransform), nameof(CustomNetworkTransform.HandleRpc))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class SnapToPatch
    {
        public static void Prefix(CustomNetworkTransform __instance, byte callId)
        {
            if (callId != (byte)RpcCalls.SnapTo || awaitingSpawn.Count == 0 || !__instance) return;
            var pc = __instance.myPlayer;
            if (pc != null) OnSnapTo(pc.PlayerId);
        }
    }

    public static bool InCutscene
    {
        get
        {
            if (cutsceneUntil.Count == 0) return false;
            float now = Time.realtimeSinceStartup;
            foreach (var (id, until) in cutsceneUntil)
            {
                if (now >= until) continue;
                var pc = Utils.GetPlayerById(id);
                if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
                return true;
            }
            return false;
        }
    }

    public static void HostCommand(ChatCommandContext c)
    {
        var words = c.Args.Where(a => a.Length > 0).ToArray();
        List<PlayerControl> targets;
        if (words.Length < 2) targets = Main.AllPlayerControls.Where(p => p != null).ToList();
        else
        {
            var arg = string.Join(" ", words.Skip(1));
            var pc = byte.TryParse(arg, out var id) ? Utils.GetPlayerById(id) : ChatCommands.FindPlayer(arg);
            if (pc == null)
            {
                Reply(c.Player, GetString("ScreenRescue.NotFound"));
                return;
            }
            targets = new() { pc };
        }
        Run(c.Player, targets);
    }

    public const float AutoRescueGap = 0.4f;

    public static int AutoRescue(IEnumerable<PlayerControl> targets)
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInGame || GameEndChecker.BlocksRoleSend) return 0;
        var list = targets.Where(pc => pc != null && pc.Data != null && !pc.Data.Disconnected && !pc.AmOwner && !TownOfHostL.Core.CustomNetObject.Is(pc)).ToList();
        if (list.Count == 0) return 0;
        for (int i = 0; i < list.Count; i++)
        {
            var pc = list[i];
            void Go()
            {
                if (pc == null || pc.Data == null || pc.Data.Disconnected || !GameStates.IsInGame || GameEndChecker.BlocksRoleSend) return;
                if (MeetingStates.MeetingCalled) return;
                try { Rescue(pc); }
                catch (Exception ex) { Logger.Exception(ex, Tag); }
            }
            if (i == 0) Go();
            else _ = new LateTask(Go, i * AutoRescueGap, "ScreenRescue.Auto");
        }
        HostNote.Post(string.Format(GetString("ScreenRescue.Auto"), string.Join("・", list.Select(pc => pc.GetPlainName()))));
        return list.Count;
    }

    public static void SelfCommand(ChatCommandContext c) => Run(c.Player, new() { c.Player });

    private static void Run(PlayerControl by, List<PlayerControl> targets)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!GameStates.IsInGame || GameEndChecker.BlocksRoleSend)
        {
            Reply(by, GetString("ScreenRescue.NotInGame"));
            return;
        }
        Logger.Info($"/bo を打った人: {by?.GetRealName()}・直す人 {targets.Count} 人", Tag);
        var done = new List<string>();
        var waiting = new List<string>();
        foreach (var pc in targets)
        {
            if (pc == null || pc.Data == null || pc.Data.Disconnected || TownOfHostL.Core.CustomNetObject.Is(pc)) continue;
            try
            {
                if (!Rescue(pc, manual: true)) waiting.Add(pc.GetPlainName());
                else done.Add(pc.GetPlainName());
            }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
        var text = done.Count > 0 ? string.Format(GetString("ScreenRescue.Done"), string.Join("・", done)) : "";
        if (waiting.Count > 0) text += (text != "" ? "\n" : "") + string.Format(GetString("ScreenRescue.Wait"), string.Join("・", waiting));
        if (text != "") Reply(by, text);
    }

    private static void Reply(PlayerControl to, string text)
    {
        if (to == null || to.AmOwner) HostNote.Post(text);
        else Utils.SendMessageAutoSplit(text, true, sendTo: to.PlayerId);
    }

    private static bool Rescue(PlayerControl pc, bool manual = false)
    {
        float now = Time.realtimeSinceStartup;
        if (lastAt.TryGetValue(pc.PlayerId, out var last) && now - last < Cooldown) return false;
        lastAt[pc.PlayerId] = now;

        if (!TownOfHostL.Core.Modes.PatchBundleSet.StandardLive)
        {
            Logger.Info($"{pc.GetPlainName()} の画面を直す (かくれんぼ)", Tag);
            if (pc.AmOwner) ResetLocal();
            else
            {
                SendRealPlayers(pc);
                foreach (var seen in Main.AllPlayerControls) if (seen && seen.Data != null) Main.LastNotifyNames[(seen.PlayerId, pc.PlayerId)] = seen.Data.PlayerName;
                TownOfHostL.Core.Modes.VanillaHnsMeeting.ReplayFor(pc);
            }
            return true;
        }

        bool calm = GameStates.IsInTask && !ExileController.Instance && !MeetingHud.Instance && !MeetingStates.MeetingCalled
                    && !AntiBlackout.IsCached && !AntiBlackout.IsRevertPending
                    && !GameManagerWindow.InWindow && !GameDataSerializePatch.DontTouch
                    && !(manual && (Revive.HasHeldReport || ExtendedPlayerControl.NoCheckMeetingWaiting));
        Logger.Info($"{pc.GetNameWithRole().RemoveHtmlTags()} の画面を直す ({(calm ? "全部" : "見え方だけ")})", Tag);
        Incidents.Add(Incidents.Kind.Blackout, string.Format(Translator.GetString(calm ? "Incident.Rescue" : "Incident.RescueView"), pc.GetRealName()));

        FixVision(pc);
        if (!calm)
        {
            Utils.NotifyRoles(SpecifySeer: pc, ForceLoop: true);
            return true;
        }
        if (pc.AmOwner)
        {
            ResetLocal();
            Utils.NotifyRoles(SpecifySeer: pc, ForceLoop: true);
            return true;
        }

        SendRealPlayers(pc);
        var dummies = new List<PlayerControl>();
        bool ready = SoloExile.Prepare(pc, dummies, out var ghosts);
        if (ghosts.Count > 0) SendPlayers(pc, ghosts, asAlive: true);
        if (!SendCloseMeeting(pc))
        {
            if (ghosts.Count > 0) SendRealPlayers(pc);
            Utils.NotifyRoles(SpecifySeer: pc, ForceLoop: true);
        }
        else
        {
            SoloExile.Begin(pc, dummies, ghosts, inMeeting: false);
            if (!ready) _ = new LateTask(() => { if (GameStates.IsInTask && !MeetingHud.Instance && pc != null) SoloExile.Fill(pc, dummies); }, HeadcountFiller.AfterClose, "ScreenRescue.Fill");
        }
        return true;
    }

    private static bool SendCloseMeeting(PlayerControl pc)
    {
        if (!HudManager.InstanceExists || HudManager.Instance.MeetingPrefab == null) return false;
        int clientId = pc.GetClientId();
        if (clientId < 0) return false;
        var client = AmongUsClient.Instance;
        uint hudId = client.NetIdCnt;
        client.NetIdCnt = hudId + 1U;
        var writer = MessageWriter.Get(SendOption.Reliable);
        try
        {
            writer.StartMessage(6);
            writer.Write(client.GameId);
            writer.WritePacked(clientId);
            writer.StartMessage(4);
            writer.WritePacked(HudManager.Instance.MeetingPrefab.SpawnId);
            writer.WritePacked(-2);
            writer.Write((byte)SpawnFlags.None);
            writer.WritePacked(1);
            writer.WritePacked(hudId);
            writer.StartMessage(1);
            writer.WritePacked(0);
            writer.EndMessage();
            writer.EndMessage();
            writer.StartMessage(2);
            writer.WritePacked(hudId);
            writer.Write((byte)RpcCalls.CloseMeeting);
            writer.EndMessage();
            writer.EndMessage();
            client.SendOrDisconnect(writer);
        }
        finally { writer.Recycle(); }

        byte id = pc.PlayerId;
        uint netId = hudId;
        int gen = generation;
        float now = Time.realtimeSinceStartup;
        if (GameMap.IsAirship && !pc.Data.IsDead)
        {
            awaitingSpawn[id] = now;
            cutsceneUntil[id] = now + AirshipSpawnSeconds;
        }
        else cutsceneUntil[id] = now + CutsceneSeconds + CutsceneMargin;
        _ = new LateTask(() => AfterCutscene(id, netId, gen), CutsceneSeconds, "ScreenRescue.After");
        return true;
    }

    private static void AfterCutscene(byte id, uint hudId, int gen)
    {
        if (gen != generation) return;
        SoloExile.End(id);
        if (!awaitingSpawn.ContainsKey(id)) cutsceneUntil.Remove(id);
        if (!GameStates.IsInGame) return;
        var pc = Utils.GetPlayerById(id);
        if (pc == null || pc.Data == null || pc.Data.Disconnected) return;
        int clientId = pc.GetClientId();
        if (clientId < 0) return;
        var writer = MessageWriter.Get(SendOption.Reliable);
        try
        {
            writer.StartMessage(6);
            writer.Write(AmongUsClient.Instance.GameId);
            writer.WritePacked(clientId);
            writer.StartMessage(5);
            writer.WritePacked(hudId);
            writer.EndMessage();
            writer.EndMessage();
            AmongUsClient.Instance.SendOrDisconnect(writer);
        }
        finally { writer.Recycle(); }

        // 待たせる道を通らずに会議が始まっていたら、生死と役職は送らない (会議中の SetRole と PlayerInfo は暗転対策の控えと食い違う)。
        // 会議の終わりに暗転対策が全員の生死と見え方を送り直す
        if (MeetingHud.Instance || MeetingStates.MeetingCalled || ExileController.Instance || !GameStates.IsInTask)
        {
            Logger.Warn($"{pc.GetNameWithRole().RemoveHtmlTags()} の画面の戻しの演出中に会議が始まったので、見え方は会議の後の送り直しに任せる", Tag);
            return;
        }

        SendRealPlayers(pc);
        if (GameEndChecker.BlocksRoleSend) return;
        bool sentRole = false;
        foreach (var t in Main.AllPlayerControls)
        {
            if (t == null || t.Data == null || t.Data.Disconnected || TownOfHostL.Core.CustomNetObject.Is(t)) continue;
            if (!t.IsAlive() && t.PlayerId != pc.PlayerId) continue;
            sentRole |= RoleView.SendIfChanged(t, pc, t.IsAlive() ? RoleView.Living(t, pc) : RoleView.Screen(t, pc));
        }
        if (sentRole) Revive.BeginSettling();
        FixVision(pc);
        if (GameStates.IsInTask && !MeetingHud.Instance)
        {
            TaskTurnChat.Reopen(pc);
            if (pc.IsAlive()) pc.RpcResetAbilityCooldown();
        }
        Utils.NotifyRoles(SpecifySeer: pc, ForceLoop: true);
        Logger.Info($"{pc.GetNameWithRole().RemoveHtmlTags()} の画面の戻しを終えた", Tag);
    }

    // 暗転 (キルフラッシュ・通報などの視界 0) を解き、本人の設定を送り直す
    private static void FixVision(PlayerControl pc)
    {
        var state = PlayerState.GetByPlayerId(pc.PlayerId);
        if (state != null) state.IsBlackOut = false;
        pc.MarkDirtySettings();
    }

    private static void SendRealPlayers(PlayerControl pc)
    {
        if (GameData.Instance) SendPlayers(pc, GameData.Instance.AllPlayers.ToArray(), asAlive: false);
    }

    internal static void SendPlayers(PlayerControl pc, IEnumerable<NetworkedPlayerInfo> players, bool asAlive)
    {
        int clientId = pc.GetClientId();
        if (clientId < 0) return;
        var writer = MessageWriter.Get(SendOption.Reliable);
        GameDataSerializePatch.SerializeMessageCount++;
        try
        {
            writer.StartMessage(6);
            writer.Write(AmongUsClient.Instance.GameId);
            writer.WritePacked(clientId);
            foreach (var data in players)
            {
                if (data == null) continue;
                if (writer.Length > 500)
                {
                    writer.EndMessage();
                    AmongUsClient.Instance.SendOrDisconnect(writer);
                    writer.Clear(SendOption.Reliable);
                    writer.StartMessage(6);
                    writer.Write(AmongUsClient.Instance.GameId);
                    writer.WritePacked(clientId);
                }
                var dirty = data.DirtyBits;
                bool wasDead = data.IsDead;
                if (asAlive) data.IsDead = false;
                try
                {
                    writer.StartMessage(1);
                    writer.WritePacked(data.NetId);
                    data.Serialize(writer, true);
                    writer.EndMessage();
                }
                finally
                {
                    data.IsDead = wasDead;
                    data.DirtyBits = dirty;
                }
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

    private static void ResetLocal()
    {
        var hud = HudManager.Instance;
        var me = PlayerControl.LocalPlayer;
        if (!hud || !me) return;
        if (Minigame.Instance)
        {
            try { Minigame.Instance.ForceClose(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
        if (IntroCutscene.Instance) UnityEngine.Object.Destroy(IntroCutscene.Instance.gameObject);
        if (hud.FullScreen)
        {
            hud.FullScreen.color = Color.clear;
            hud.FullScreen.gameObject.SetActive(false);
        }
        me.moveable = true;
        me.NetTransform.Halt();
        if (hud.PlayerCam) hud.PlayerCam.SetTarget(me);
        if (me.Data != null && me.Data.Role != null && !me.Data.IsDead) hud.SetHudActive(me, me.Data.Role, true);
        else hud.SetHudActive(true);
    }
}
