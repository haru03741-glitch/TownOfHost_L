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

/// <summary>
/// /bo: 暗転したまま・画面が固まったまま (動けない・HUD が出ない・湧き位置の選択や演出から抜けられない) の人を、試合へ戻す (本編の客にも効く)。
///
/// タスクの場面では、本人の画面にだけ見えない会議を出してすぐ閉じる。本編は会議を閉じると「誰も追放されなかった」の演出を経て、
/// 開いていた画面 (湧き位置の選択など) を閉じ、HUD・操作・画面の暗さを全部戻してタスクの場面へ戻す (ExileController.ReEnableGameplay)。
/// 演出の終わりに本人の手元の頭数で試合の終わりを判定して黒いまま止まらないよう、会議から抜ける時 (MeetingEscape) と同じく頭数をそろえる。
/// その前に、全員の本当の生死・本人の視界・名前を送り直す (ずれていると、暗転や「みんな死んでいる」見え方になる)。
/// 会議・追放の演出の間は、本物の会議の画面を壊さないよう、視界と名前だけを直す。ホスト自身は手元で同じ戻しをする。
/// </summary>
public static class ScreenRescue
{
    private const string Tag = nameof(ScreenRescue);
    // 閉じてから「誰も追放されなかった」の演出が終わるまで (実機で約 10 秒)。終わってから見え方を戻し、会議を消す
    private const float CutsceneSeconds = 11f;
    // 同じ人へ続けて使える間隔 (演出の途中で重ねない)
    private const float Cooldown = 13f;

    private static readonly Dictionary<byte, float> lastAt = new();
    // 見えない会議を閉じた人ごとの、演出が終わって見え方を戻し終える時刻。
    // 本編では追放の演出の途中に会議が届くことはない。その途中の客へ本物の会議が届くと、その客だけ会議の画面に入れず、
    // 会議のチャットも流れないまま残る (2026-12-18 のログで 3 回。3 回とも戻しの 6〜8 秒後の会議)。この間の会議は待たせる (InCutscene)
    private static readonly Dictionary<byte, float> cutsceneUntil = new();
    // AfterCutscene の LateTask が遅れても、見張りが先に切れないための余裕
    private const float CutsceneMargin = 1f;
    // エアシップは演出 (約 7 秒) の後に湧き位置の選択 (制限 10 秒) が続く。その途中に会議が届いても、
    // その客は選び終えるまで会議の画面に入れず、選んだ後も会議の画面にタスクの一覧やスティックが重なる (2026-12-19 実機)。
    // 選んだ場所への SnapTo が届くまで待つ。届かない時の上限は、戻しから選び終えるまで実機で約 18 秒かかったのに余裕を足した物
    private const float AirshipSpawnSeconds = 22f;
    // 選んだ客は SnapTo を送ってから選ぶ画面を閉じるので、閉じ終わるまでの分
    private const float SpawnChosenMargin = 1f;
    // 戻しの直前に送られた SnapTo を、選び終えた印と取り違えない
    private const float SpawnIgnoreSeconds = 2f;
    // エアシップで、湧き位置の SnapTo を待っている人と、戻しを始めた時刻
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

    /// <summary>エアシップで、戻した人が湧き位置を選んだ (SnapTo が届いた)。見え方を戻し終えていれば、待たせるのを終える</summary>
    private static void OnSnapTo(byte id)
    {
        if (!awaitingSpawn.TryGetValue(id, out var startedAt)) return;
        float now = Time.realtimeSinceStartup;
        if (now - startedAt < SpawnIgnoreSeconds) return;
        awaitingSpawn.Remove(id);
        if (!cutsceneUntil.TryGetValue(id, out var until)) return;
        // 見え方の戻し (AfterCutscene) がまだなら、それが終わるまでは待たせたまま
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

    /// <summary>
    /// 誰かの画面で、見えない会議を閉じた後の演出が走っている (見え方を戻し終えるまで) か。
    /// この間の通報・ボタン・確認なしの会議は、終わるまで待たせる (Revive.HoldReport・NoCheckStartMeeting)
    /// </summary>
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

    /// <summary>ホスト・モデレーター: /bo で全員、/bo ID か名前 でその人</summary>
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

    /// <summary>
    /// ホストが自動で直す (SpawnStuckWatch: エアシップで湧き位置を選べないまま止まった人)。直した人の名前をホストに知らせる。
    /// 直した (続けて使い過ぎでない) 人の数を返す
    /// </summary>
    /// <summary>自動の戻しで、1 人ずつずらす秒数</summary>
    public const float AutoRescueGap = 0.4f;

    public static int AutoRescue(IEnumerable<PlayerControl> targets)
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInGame || GameEndChecker.BlocksRoleSend) return 0;
        var list = targets.Where(pc => pc != null && pc.Data != null && !pc.Data.Disconnected && !pc.AmOwner && !TownOfHostL.Core.CustomNetObject.Is(pc)).ToList();
        if (list.Count == 0) return 0;
        // 1 人の戻しで他の全員の情報を送る (15 人なら 1 人 3KB ほど)。全員を同じ瞬間に戻すと 1 秒に 40KB を超え、
        // 公式サーバーに送りすぎでホストが切られうるので、AutoRescueGap 秒ずつずらす
        for (int i = 0; i < list.Count; i++)
        {
            var pc = list[i];
            void Go()
            {
                if (pc == null || pc.Data == null || pc.Data.Disconnected || !GameStates.IsInGame || GameEndChecker.BlocksRoleSend) return;
                // ずらしている間に会議が開き始めたら、本物の会議の画面を壊さないよう見えない会議と重ねない (会議明けの湧く場面で SpawnStuckWatch がまた見張る)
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

    /// <summary>他の人: /bo で自分の画面を直す</summary>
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

    /// <summary>1 人を直す。続けて使い過ぎた時は false</summary>
    private static bool Rescue(PlayerControl pc, bool manual = false)
    {
        float now = Time.realtimeSinceStartup;
        if (lastAt.TryGetValue(pc.PlayerId, out var last) && now - last < Cooldown) return false;
        lastAt[pc.PlayerId] = now;

        // 会議を開くと決めた後 (会議の画面が来る前) に見えない会議を閉じると、その演出の途中に本物の会議が届くので、見え方だけにする
        bool calm = GameStates.IsInTask && !ExileController.Instance && !MeetingHud.Instance && !MeetingStates.MeetingCalled
                    && !AntiBlackout.IsCached && !AntiBlackout.IsRevertPending
                    && !GameManagerWindow.InWindow && !GameDataSerializePatch.DontTouch
                    // /bo は誰でも打てる。保留した会議があるのに演出を始め直すと、続けて打たれる間ずっと会議が開かないので、見え方だけにする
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

        // 本当の生死をそろえてから、演出の終わりの試合終了の判定用の頭数をそろえ、見えない会議を閉じる
        SendRealPlayers(pc);
        var ghosts = new List<NetworkedPlayerInfo>();
        bool ready = MeetingEscape.PrepareView(pc, new List<PlayerControl>());
        if (!ready)
        {
            // 生きている人が少ない時は、死んだクルーを演出の間だけ本人の画面で生きていることにして、頭数を足す
            var dead = Main.AllPlayerControls
                .Where(t => t != null && t.PlayerId != pc.PlayerId && t.Data != null && !t.Data.Disconnected && t.Data.IsDead
                            && !TownOfHostL.Core.CustomNetObject.Is(t) && LooksCrewGhost(t, pc))
                .Select(t => t.Data).ToList();
            for (int n = 1; n <= dead.Count && !ready; n++)
            {
                if (!MeetingEscape.PrepareView(pc, new List<PlayerControl>(), n)) continue;
                ready = true;
                ghosts = dead.Take(n).ToList();
            }
        }
        // それでもそろえられない (生きている人が 2 人以下など) 時は、演出を通さずに見え方だけ直す
        if (!ready)
        {
            Logger.Info($"{pc.GetNameWithRole().RemoveHtmlTags()} の画面の頭数をそろえられないので、見え方だけ直す", Tag);
            Utils.NotifyRoles(SpecifySeer: pc, ForceLoop: true);
            return true;
        }
        if (ghosts.Count > 0) SendPlayers(pc, ghosts, asAlive: true);
        if (!SendCloseMeeting(pc))
        {
            if (ghosts.Count > 0) SendRealPlayers(pc);
            Utils.NotifyRoles(SpecifySeer: pc, ForceLoop: true);
        }
        return true;
    }

    // 本人の画面で、クルーの幽霊に見えている (生きていることにした時にクルーとして数えられる)
    private static bool LooksCrewGhost(PlayerControl t, PlayerControl seer)
    {
        var role = RoleView.Screen(t, seer);
        return role != RoleTypes.ImpostorGhost && !RoleView.IsKillerRole(role) && !t.Is(CustomRoleTypes.Impostor);
    }

    // 見えない会議を出して閉じる。演出が終わってから会議を消し、見え方を戻す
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
            // 見えない会議を出す (投票欄は無し)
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
            // すぐ閉じる (「誰も追放されなかった」の演出を経て、タスクの場面へ戻る)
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
        // 死んでいる人には湧き位置の選択が出ない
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
        // エアシップで湧き位置をまだ選んでいない人は、選び終えるまで待たせたまま (OnSnapTo)
        if (!awaitingSpawn.ContainsKey(id)) cutsceneUntil.Remove(id);
        if (!GameStates.IsInGame) return;
        var pc = Utils.GetPlayerById(id);
        if (pc == null || pc.Data == null || pc.Data.Disconnected) return;
        int clientId = pc.GetClientId();
        if (clientId < 0) return;
        // 会議を消す (本人の手元に残すと、次の本物の会議の画面が壊れる)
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

        // 演出の間だけ生きていることにした人を、本当の生死へ戻す
        SendRealPlayers(pc);
        if (GameEndChecker.BlocksRoleSend) return;
        // 頭数をそろえるために変えて見せた役職を、今の見え方へ戻す (本人の役職も送り直す)
        bool sentRole = false;
        foreach (var t in Main.AllPlayerControls)
        {
            if (t == null || t.Data == null || t.Data.Disconnected || TownOfHostL.Core.CustomNetObject.Is(t)) continue;
            if (!t.IsAlive() && t.PlayerId != pc.PlayerId) continue;
            sentRole |= RoleView.SendIfChanged(t, pc, t.IsAlive() ? RoleView.Living(t, pc) : RoleView.Screen(t, pc));
        }
        // 本編の客は SetRole の直後に会議が来ると会議の画面が壊れるので、落ち着くまで通報を預かる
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

    // 全員の本当の PlayerInfo (生死) を本人へ送る
    private static void SendRealPlayers(PlayerControl pc)
    {
        if (GameData.Instance) SendPlayers(pc, GameData.Instance.AllPlayers.ToArray(), asAlive: false);
    }

    // PlayerInfo を本人へだけ送る。asAlive の時は生きていることにして送る (ホストの手元の値は変えない)
    private static void SendPlayers(PlayerControl pc, IEnumerable<NetworkedPlayerInfo> players, bool asAlive)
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
                // 宛先 1 人への書き出しで dirty を消すと、他の客へ配るはずの更新が届かなくなる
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

    // ホスト自身の画面を戻す (本編が会議の後に行う戻しと同じ所を手元で直す)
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
