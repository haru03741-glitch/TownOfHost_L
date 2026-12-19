using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TownOfHostL.Roles.Core;

using static TownOfHostL.Translator;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 本編のかくれんぼで、TOHL の役職をもらった人にイントロで役職を知らせる。
/// 隠れる側のイントロには自分の名前が出ないが、鬼の名前 (鬼の PlayerInfo の名前) は出る。役職を持つ人にだけ、鬼の名前に
/// 「あなたは〇〇」を足した PlayerInfo を送り (本人宛ての Data)、少したってから元の名前の PlayerInfo を送り直す。
/// SetName は頭上の名前を書き換えるだけで PlayerInfo の名前は変えないので、イントロには届かない (2026-11-08 実機)。
/// 戻すのはホストのイントロの終わりを待たない (ホストが鬼だと、ホストのイントロは隠れる側より長い)。
/// ホスト自身の分は電文を使わず、ホストの画面のイントロの文字に足す。
/// </summary>
[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsIntroNotice
{
    // 書き換えた名前を戻す相手: (鬼, 見る人の clientId)
    private static readonly List<(PlayerControl Seeker, int ClientId)> sent = new();
    private static string hostLine;
    // 配ってから元の名前に戻すまで。隠れる側のイントロが鬼の名前を出し終えた後にする
    private const float RestoreDelay = 10f;
    private const float SendDelay = 0.4f;

    private static string Line(CustomRoles role)
        => $" <size=50%>{string.Format(GetString("VanillaHns.YouAre"), $"<color={Utils.GetRoleColorCode(role)}>{GetString(role.ToString())}</color>")}</size>";

    /// <summary>前の試合の分を捨てる。役職を配る前に呼ぶ (配る役職が無い試合でも)。</summary>
    public static void Reset()
    {
        sent.Clear();
        hostLine = null;
    }

    /// <summary>役職を配った直後に呼ぶ。</summary>
    public static void Send(IReadOnlyDictionary<byte, CustomRoles> assigned)
    {
        sent.Clear();
        hostLine = null;
        if (VanillaHnsHiddenSeeker.SeekerNames.Any())
        {
            SendHidden(assigned);
            return;
        }
        var seekers = Players.All.Where(pc => pc.Data is { Role: not null, Disconnected: false } && pc.Data.Role.IsImpostor).ToList();
        foreach (var (id, role) in assigned)
        {
            var pc = Players.ById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
            if (pc.AmOwner) { hostLine = Line(role); continue; }
            foreach (var seeker in seekers) sent.Add((seeker, pc.OwnerId));
        }
        if (sent.Count == 0) return;
        // 役職を配ったフレームの終わりに、本編が鬼の PlayerInfo を (本当の名前で) 全員へ送る。それより後に届くよう少し待つ。
        // 客のイントロが鬼の名前を読むのは役職を受け取ってから 2 秒ほど後
        var lines = assigned.ToDictionary(p => p.Key, p => Line(p.Value));
        void SendNames()
        {
            // 配役を分けて送った試合では、PlayerInfo を戻し終えるまで待つ (先に送ると戻しで消える)
            if (VanillaHnsRoleSwap.IntroDataDelay is > 0f and var wait)
            {
                _ = new LateTask(SendNames, wait, "VanillaHnsIntroNotice.Wait");
                return;
            }
            foreach (var (seeker, clientId) in sent)
            {
                try
                {
                    var holder = Players.All.FirstOrDefault(p => p.OwnerId == clientId);
                    if (seeker && seeker.Data != null && holder && lines.TryGetValue(holder.PlayerId, out var line))
                        SendData(seeker.Data, clientId, seeker.Data.PlayerName + line);
                }
                catch (System.Exception ex) { Logger.Exception(ex, "VanillaHnsIntroNotice"); }
            }
        }
        _ = new LateTask(SendNames, SendDelay, "VanillaHnsIntroNotice.Send");
        // 試合がすぐ閉じても、書き換えた名前を残さないよう戻す
        _ = new LateTask(Restore, RestoreDelay, "VanillaHnsIntroNotice.Restore", outlivesSession: true);
    }

    // 鬼を隠した試合では、隠れる側のイントロに鬼の名前が出ない。鬼の名前に書き足すと鬼が誰か分かってしまうので、
    // 役職を持つ本人の頭上の名前に、本人にだけ見える形で書き足す (イントロが終わってから少しの間)
    private const float HiddenShowDelay = 7f;
    private const float HiddenShowSeconds = 12f;

    private static void SendHidden(IReadOnlyDictionary<byte, CustomRoles> assigned)
    {
        foreach (var (id, role) in assigned)
        {
            var pc = Players.ById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
            if (pc.AmOwner) { hostLine = Line(role); continue; }
            var line = Line(role);
            _ = new LateTask(() =>
            {
                if (!AmongUsClient.Instance.IsGameStarted || !pc || pc.Data == null || pc.Data.Disconnected) return;
                SendOwnName(pc, pc.Data.PlayerName + "\n" + line);
            }, HiddenShowDelay, "VanillaHnsIntroNotice.Hidden");
            _ = new LateTask(() =>
            {
                if (!pc || pc.Data == null || pc.Data.Disconnected) return;
                SendOwnName(pc, pc.Data.PlayerName);
            }, HiddenShowDelay + HiddenShowSeconds, "VanillaHnsIntroNotice.HiddenRestore", outlivesSession: true);
        }
    }

    private static readonly Dictionary<byte, int> ownNotice = new();
    private static readonly HashSet<byte> showing = new();

    /// <summary>試合中の知らせを、本人の頭上の名前に本人にだけ見せる。</summary>
    internal static void ShowOwn(PlayerControl pc, string text, float seconds)
    {
        if (!pc || pc.Data == null || pc.Data.Disconnected) return;
        // 後から出した知らせを、前の知らせの戻しで消さない
        int token = ownNotice[pc.PlayerId] = ownNotice.GetValueOrDefault(pc.PlayerId) + 1;
        showing.Add(pc.PlayerId);
        PutOwn(pc, text + "\n" + pc.Data.PlayerName);
        _ = new LateTask(() =>
        {
            if (pc && pc.Data != null && !pc.Data.Disconnected && ownNotice.GetValueOrDefault(pc.PlayerId) == token) ClearOwn(pc);
        }, seconds, "VanillaHnsIntroNotice.Own", outlivesSession: true);
    }

    // 結果画面は頭上の名前をそのまま出すので、終わる前に知らせを消す
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.RpcEndGame))]
    private static class GameEndPatch
    {
        public static void Prefix()
        {
            if (!AmongUsClient.Instance.AmHost) return;
            foreach (var id in showing.ToArray()) ClearOwn(Players.ById(id));
            showing.Clear();
        }
    }

    /// <summary>出している知らせを消す。</summary>
    internal static void ClearOwn(PlayerControl pc)
    {
        if (!pc || pc.Data == null || pc.Data.Disconnected) return;
        ownNotice[pc.PlayerId] = ownNotice.GetValueOrDefault(pc.PlayerId) + 1;
        showing.Remove(pc.PlayerId);
        PutOwn(pc, pc.Data.PlayerName);
    }

    private static void PutOwn(PlayerControl pc, string name)
    {
        if (pc.AmOwner) pc.cosmetics.nameText.text = name;
        else SendOwnName(pc, name);
    }

    // 本人の頭上の名前を、本人にだけ書き換える (TOHL が休んでいる間は名前の送り口 RpcSetNamePrivate が使えない)
    private static void SendOwnName(PlayerControl pc, string name)
    {
        var client = AmongUsClient.Instance;
        int clientId = pc.GetClientId();
        if (client == null || !client.AmHost || clientId < 0 || pc.Data == null) return;
        var writer = client.StartRpcImmediately(pc.NetId, (byte)RpcCalls.SetName, Hazel.SendOption.Reliable, clientId);
        writer.Write(pc.Data.NetId);
        writer.Write(name);
        writer.Write(false);
        client.FinishRpcImmediately(writer);
    }

    // 名前を一瞬だけ書き換えて serialize し、すぐ戻す。name が null なら今の名前のまま送る
    private static void SendData(NetworkedPlayerInfo data, int clientId, string name)
    {
        var client = AmongUsClient.Instance;
        if (client == null || !client.AmHost || data == null || client.GetClient(clientId) == null) return;
        var outfit = data.DefaultOutfit;
        string original = outfit.PlayerName;
        var msg = Hazel.MessageWriter.Get(Hazel.SendOption.Reliable);
        try
        {
            msg.StartMessage(6);
            msg.Write(client.GameId);
            msg.WritePacked(clientId);
            msg.StartMessage(1);
            msg.WritePacked(data.NetId);
            if (name != null) outfit.PlayerName = name;
            try { data.Serialize(msg, false); }
            finally { outfit.PlayerName = original; }
            msg.EndMessage();
            msg.EndMessage();
            client.SendOrDisconnect(msg);
        }
        finally
        {
            msg.Recycle();
        }
    }

    private static void Restore()
    {
        foreach (var (seeker, clientId) in sent)
        {
            try
            {
                if (seeker && seeker.Data != null && !seeker.Data.Disconnected) SendData(seeker.Data, clientId, null);
            }
            catch (System.Exception ex) { Logger.Exception(ex, "VanillaHnsIntroNotice"); }
        }
        sent.Clear();
        hostLine = null;
    }

    // IntroCutscene.Instance は本編のかくれんぼのイントロの間も null のままなので (2026-11-08 実機)、始まった時に実体を覚える
    private static IntroCutscene intro;

    [HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.CoBegin))]
    private static class BeginPatch
    {
        public static void Prefix(IntroCutscene __instance) => intro = __instance;
    }

    // 鬼の名前はイントロの途中で ImpostorName に入る。ホストの画面では入った後に書き足す
    // (IntroCutscene に Update が無いので HudManager の毎フレームで見る)
    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    private static class HostPatch
    {
        public static void Postfix()
        {
            if (hostLine == null || !intro) return;
            if (!intro.ImpostorName || !intro.ImpostorName.gameObject.activeInHierarchy) return;
            var text = intro.ImpostorName.text;
            if (string.IsNullOrEmpty(text) || text.EndsWith(hostLine)) return;
            intro.ImpostorName.text = text + hostLine;
        }
    }

    [HarmonyPatch]
    private static class EndPatch
    {
        static System.Reflection.MethodBase TargetMethod() => TownOfHostL.Platform.IntroEndTarget.Method;
        public static void Postfix()
        {
            intro = null;
            if (!AmongUsClient.Instance.AmHost) return;
            Restore();
        }
    }
}
