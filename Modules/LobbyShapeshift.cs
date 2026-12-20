using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Core.Modes;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// ロビーで他の人の姿に変身する (ホストのみ・MOD の無い人にも効く)。
/// ・ペットをかわいがると変身し、もう一度かわいがると戻る。ペットの無い人は /ss (名前・色・番号で相手を選べる)。
/// ・変身はホストが全員へ送る Shapeshift。本編の Shapeshift の処理はロビーかどうかを見ないので、MOD の無い人の画面でも変身する。
/// ・ロビーには船 (ShipStatus) が無く、本編のシェイプシフターの選択画面は 1 人目の札を作る所で例外になるので、変身の役職は渡さない。
/// ・変身先がペットを持たないと、変身した姿からペットが消えて「かわいがる」が押せなくなるので、演出の後に本人のペットを付け直す。
/// ・開始の秒読みが始まったら全員を戻す。後から入った人には、変身中の人の分を送り直す。
/// ・送信は全員分を合わせて <see cref="SendInterval"/> に 1 本まで (同じ種類の Reliable を短い間に続けて出さない)。
/// </summary>
public static class LobbyShapeshift
{
    private const string Tag = "LobbyShapeshift";
    // 続けて押した時に受け付けない間 (変身の演出は 1 秒ほど)
    private const float PressCooldown = 1.5f;
    // ペットを付け直すまでの待ち。演出の終わりに本編が変身先の外見を着せ直すので、その後に送る
    private const float PetFixDelay = 1.3f;
    // 全員分を合わせた送信の間隔
    private const float SendInterval = 0.2f;
    // 入ってきた人に変身中の人の分を送り直すまでの待ち (入室の直後はデータを受け取りきっていない)
    private const float JoinResendDelay = 3f;

    public static readonly string[] TargetModes = { "LobbyShapeshiftTarget.Nearest", "LobbyShapeshiftTarget.Random", "LobbyShapeshiftTarget.InOrder" };
    private const int TargetNearest = 0, TargetRandom = 1;

    // 変身中の人 → (相手, 変身した時刻)
    private static readonly Dictionary<byte, (byte target, float at)> shifted = new();
    private static readonly Dictionary<byte, float> lastPressAt = new();
    // 送る順番待ち。shift = false はペットの付け直し
    private static readonly List<(byte pc, byte target, bool animate, bool shift)> queue = new();
    private static float nextSendAt;
    private static float joinResendAt = -1f;

    private static bool Enabled => Options.LobbyShapeshift != null && Options.LobbyShapeshift.GetBool()
        && AmongUsClient.Instance && AmongUsClient.Instance.AmHost
        && GameStates.IsLobby && !GameStates.IsFreePlay && !AmongUsClient.Instance.IsGameStarted
        && (!GameStartManager.InstanceExists || GameStartManager.Instance.startState == GameStartManager.StartingStates.NotStarting);

    public static bool IsShifted(byte playerId) => shifted.ContainsKey(playerId);

    public static void OnGameJoined()
    {
        shifted.Clear();
        lastPressAt.Clear();
        queue.Clear();
        joinResendAt = -1f;
    }

    public static void OnPlayerJoined()
    {
        if (shifted.Count > 0) joinResendAt = Time.realtimeSinceStartup + JoinResendDelay;
    }

    public static void OnPlayerLeft(byte playerId)
    {
        shifted.Remove(playerId);
        lastPressAt.Remove(playerId);
        // 抜けた人に変身していた人は戻す
        foreach (var id in shifted.Where(kv => kv.Value.target == playerId).Select(kv => kv.Key).ToList())
            Revert(Utils.GetPlayerById(id), false);
    }

    /// <summary>ロビーでペットをかわいがった (ホストのみ・PetAbility から)</summary>
    public static void OnPet(PlayerControl pc)
    {
        if (HostLobbyExit.Pending) return;
        if (!Enabled || !CanUse(pc)) return;
        Toggle(pc, null);
    }

    /// <summary>/ss [相手]: 相手を付けると、その人に変身する (変身中でも乗り換える)。付けないと、変身と戻すを切り替える</summary>
    public static void Command(ChatCommandContext c)
    {
        var pc = c.Player;
        if (pc == null) return;
        void Reply(string text)
        {
            if (pc.AmOwner) HostNote.Post(text);
            else Utils.SendMessage(text, pc.PlayerId, GetString("LobbyShapeshift.Header"));
        }
        if (!GameStates.IsLobby) { Reply(GetString("LobbyShapeshift.LobbyOnly")); return; }
        if (!Enabled) { Reply(GetString("LobbyShapeshift.Disabled")); return; }
        if (!CanUse(pc)) return;
        var arg = string.Join(" ", c.Args.Skip(1)).Trim();
        PlayerControl target = null;
        if (arg.Length > 0)
        {
            if (arg is "off" or "戻る" or "解除")
            {
                if (shifted.ContainsKey(pc.PlayerId)) Revert(pc, true);
                return;
            }
            target = FindTarget(arg);
            if (target == null || target == pc) { Reply(string.Format(GetString("LobbyShapeshift.NotFound"), arg)); return; }
        }
        Toggle(pc, target);
    }

    private static bool CanUse(PlayerControl pc)
    {
        if (pc == null || pc.Data == null || pc.Data.Disconnected || Core.CustomNetObject.Is(pc)) return false;
        float now = Time.realtimeSinceStartup;
        if (lastPressAt.TryGetValue(pc.PlayerId, out var last) && now - last < PressCooldown) return false;
        lastPressAt[pc.PlayerId] = now;
        return true;
    }

    private static void Toggle(PlayerControl pc, PlayerControl target)
    {
        if (target == null && shifted.ContainsKey(pc.PlayerId))
        {
            Revert(pc, true);
            return;
        }
        target ??= PickTarget(pc);
        if (target == null) return;
        Shift(pc, target);
    }

    private static IEnumerable<PlayerControl> Candidates(PlayerControl pc)
        => Main.AllPlayerControls.Where(p => p != null && p != pc && p.Data != null && !p.Data.Disconnected && !Core.CustomNetObject.Is(p));

    private static PlayerControl PickTarget(PlayerControl pc)
    {
        var list = Candidates(pc).OrderBy(p => p.PlayerId).ToList();
        if (list.Count == 0) return null;
        switch (Options.LobbyShapeshiftTarget.GetValue())
        {
            case TargetNearest:
                {
                    var from = pc.GetTruePosition();
                    return list.OrderBy(p => Vector2.Distance(p.GetTruePosition(), from)).First();
                }
            case TargetRandom:
                return list[IRandom.Instance.Next(list.Count)];
            default:
                {
                    // 前に変身した相手の次の番号の人 (初めては自分の次の番号の人)
                    byte after = shifted.TryGetValue(pc.PlayerId, out var s) ? s.target : pc.PlayerId;
                    return list.FirstOrDefault(p => p.PlayerId > after) ?? list[0];
                }
        }
    }

    /// <summary>名前 (一部でよい)・色の名前・番号で相手を探す</summary>
    private static PlayerControl FindTarget(string arg)
    {
        if (byte.TryParse(arg, out var id)) return Utils.GetPlayerById(id);
        var byColor = Main.AllPlayerControls.Where(p => p?.Data != null && !Core.CustomNetObject.Is(p)
            && string.Equals(Palette.GetColorName(p.Data.DefaultOutfit.ColorId), arg, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byColor.Count == 1) return byColor[0];
        return ChatCommands.FindPlayer(arg);
    }

    private static void Shift(PlayerControl pc, PlayerControl target)
    {
        Enqueue(pc.PlayerId, target.PlayerId, true, true);
        shifted[pc.PlayerId] = (target.PlayerId, Time.realtimeSinceStartup);
        Logger.Info($"{pc.GetPlainName()} が {target.GetPlainName()} に変身した", Tag);
        // 変身先がペットを持たないと、変身した姿にペットが無くなって「かわいがる」が消える (戻せなくなる)
        var ownPet = pc.Data.DefaultOutfit.PetId;
        if (PetAbility.IsPet(ownPet) && !PetAbility.IsPet(target.Data.DefaultOutfit.PetId))
        {
            byte pid = pc.PlayerId, tid = target.PlayerId;
            _ = new LateTask(() =>
            {
                var p = Utils.GetPlayerById(pid);
                if (p == null || p.Data == null || !GameStates.IsLobby) return;
                if (!shifted.TryGetValue(pid, out var s) || s.target != tid) return;
                Enqueue(pid, pid, false, false);
            }, PetFixDelay, "LobbyShapeshiftPet");
        }
    }

    private static void Revert(PlayerControl pc, bool animate)
    {
        if (pc == null) return;
        var shiftedAt = shifted.TryGetValue(pc.PlayerId, out var s) ? s.at : -1f;
        shifted.Remove(pc.PlayerId);
        if (pc.Data == null || pc.Data.Disconnected) return;
        Enqueue(pc.PlayerId, pc.PlayerId, animate, true);
        Logger.Info($"{pc.GetPlainName()} が元の姿に戻った", Tag);
        // 変身の演出の途中で戻しが届くと、演出の終わりに本編が変身先の姿を着せ直し、本人の画面だけ変身したまま残る
        // (2026-12-16 の報告: 変身の 0.55 秒後に秒読みで戻し、試合が始まっても本人の姿が戻らなかった)。演出が終わった後にもう一度戻す
        if (shiftedAt >= 0f)
        {
            float left = ShiftAnimationTime - (Time.realtimeSinceStartup - shiftedAt);
            if (left > 0f)
            {
                byte id = pc.PlayerId;
                _ = new LateTask(() =>
                {
                    var p = Utils.GetPlayerById(id);
                    if (p == null || p.Data == null || p.Data.Disconnected || shifted.ContainsKey(id)) return;
                    if (!GameStates.IsLobby || !AmongUsClient.Instance || AmongUsClient.Instance.IsGameStarted) return;
                    Enqueue(id, id, false, true);
                    Logger.Info($"{p.GetPlainName()} の変身の演出が終わったので、もう一度戻す", Tag);
                }, left + 0.2f, "LobbyShapeshiftRevertAgain");
            }
        }
    }

    // 変身の演出の長さ (少し長めに見る)
    private const float ShiftAnimationTime = 1.5f;

    /// <summary>全員を元の姿に戻す (開始の秒読み・設定を切った時)</summary>
    public static void RevertAll(string why)
    {
        if (shifted.Count == 0) return;
        foreach (var id in shifted.Keys.ToList()) Revert(Utils.GetPlayerById(id), false);
        Logger.Info($"全員を元の姿に戻した ({why})", Tag);
    }

    /// <summary>
    /// ホストが抜ける前に全員を元の姿へ戻す (<see cref="HostLobbyExit"/> から)。戻す人がいたら true。
    /// wait なら普段の間隔 (0.2 秒に 1 本) で出し、出し終わる見込みの秒数を seconds に返す。待てない時は今すぐ全部出す
    /// </summary>
    internal static bool RevertAllForExit(bool wait, out float seconds)
    {
        seconds = 0f;
        if (shifted.Count == 0 || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !GameStates.IsLobby) return false;
        RevertAll("exit");
        if (wait) seconds = queue.Count * SendInterval + 0.3f;
        else Flush(int.MaxValue);
        return true;
    }

    /// <summary>出していない変身・戻しがある</summary>
    internal static bool HasPending => queue.Count > 0;

    // 全員へ 1 本ずつ送る (宛先の違う Shapeshift を 1 つの束に入れない)。ホストの手元も同じように変える。
    // 役職をまだ持たない人 (入室してから試合をしていない人) は、本編が演出の終わりに Data.Role を変身の役職として読む所で
    // NullReferenceException を出す。演出の最後の 1 歩なので、見た目は変わらない (2026-12-07 機械語と実機で確認)
    private static void Enqueue(byte pc, byte target, bool animate, bool shift)
    {
        // 同じ人の前の変身・戻しがまだ出ていなければ、新しい方だけを出す (ペットの付け直しは残す)
        if (shift) queue.RemoveAll(q => q.shift && q.pc == pc);
        queue.Add((pc, target, animate, shift));
        Flush(1);
    }

    private static void Flush(int max)
    {
        float now = Time.realtimeSinceStartup;
        while (queue.Count > 0 && max > 0)
        {
            if (max != int.MaxValue && now < nextSendAt) return;
            var q = queue[0];
            queue.RemoveAt(0);
            var pc = Utils.GetPlayerById(q.pc);
            var target = Utils.GetPlayerById(q.target);
            // 抜けかけの人 (クライアントがもう無い人) には送らない
            if (pc == null || target == null || pc.Data == null || pc.Data.Disconnected || pc.GetClientId() < 0 || target.GetClientId() < 0) continue;
            if (q.shift) Send(pc, target, q.animate);
            else if (PetAbility.IsPet(pc.Data.DefaultOutfit.PetId)) Core.Modes.VanillaHideAndSeekRoles.SetPet(pc, pc.Data.DefaultOutfit.PetId);
            nextSendAt = now + SendInterval;
            max--;
        }
    }

    private static void Send(PlayerControl pc, PlayerControl target, bool animate)
    {
        pc.Shapeshift(target, animate);
        var writer = AmongUsClient.Instance.StartRpcImmediately(pc.NetId, (byte)RpcCalls.Shapeshift, SendOption.Reliable);
        writer.WriteNetObject(target);
        writer.Write(animate);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
        // コマンド隠しで PlayerInfo を隠している MOD なしの客には、上の変身が描けないので送り直す
        Net.ChatShield.RelayLobbyShapeshift(pc, target);
    }

    /// <summary>0.5 秒ごと (HostNameTick): 時間切れと、使えなくなった時の戻しと、入ってきた人への送り直し</summary>
    public static void Update()
    {
        if (shifted.Count == 0 || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
        if (!GameStates.IsLobby) { shifted.Clear(); queue.Clear(); return; }
        if (!Enabled) { RevertAll("off"); return; }
        if (joinResendAt >= 0f && Time.realtimeSinceStartup >= joinResendAt)
        {
            joinResendAt = -1f;
            foreach (var (id, s) in shifted.ToList())
                if (!queue.Exists(q => q.shift && q.pc == id)) Enqueue(id, s.target, false, true);
        }
        float limit = Options.LobbyShapeshiftDuration.GetFloat();
        if (limit <= 0f) return;
        float now = Time.realtimeSinceStartup;
        foreach (var (id, s) in shifted.ToList())
            if (now - s.at >= limit) Revert(Utils.GetPlayerById(id), true);
    }

    // 開始の秒読みが始まったら戻す (試合の始まりに変身の見た目を持ち込まない)
    // (開始ボタンの処理は、色やキルクールの検査で開始を断った時にも後置が呼ばれるので、秒読みに入る処理の方で受ける)
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.ReallyBegin))]
    static class BeginPatch
    {
        public static void Postfix()
        {
            if (AmongUsClient.Instance && AmongUsClient.Instance.AmHost) RevertAll("countdown");
        }
    }

    // 秒読みを通らずに始める時 (コマンド・自動開始など)
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.StartGame))]
    static class StartGamePatch
    {
        public static void Prefix()
        {
            if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
            RevertAll("start");
            // 試合の始まりより前に出し切る (人数分までなので短い間に収まる)
            Flush(int.MaxValue);
        }
    }

    // 順番待ちを出す (ロビーの間だけ毎フレーム)
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Update))]
    static class LobbyUpdatePatch
    {
        public static void Postfix()
        {
            if (queue.Count > 0 && AmongUsClient.Instance && AmongUsClient.Instance.AmHost) Flush(1);
        }
    }
}
