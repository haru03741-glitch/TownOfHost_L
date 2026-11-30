using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using HarmonyLib;
using InnerNet;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 本編のかくれんぼの鬼を、ホストが何人でも指名する。公開の部屋でも使える。
/// 本編の指名 (ImpostorPlayerID) は 1 人しか選べず、鬼の人数を見ず、公開の部屋では無視される。プレイヤーの番号で覚えるので、
/// 指名した人が抜けて別の人がその番号に入ると、その人が鬼になる。そこで本編の指名は使わず (常に -1)、人そのもので覚える。
/// 本編のくじが選んだ人と指名した人を入れ替えて配るので、全員に役職が 1 回ずつ届く本編の配り方は変わらない。
/// </summary>
[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsSeekerPick
{
    // 指名した人。試合の後にロビーへ戻ると接続が新しくなることがあるので、アカウントで覚える
    private static readonly HashSet<string> picked = new();
    private static int pickedRoom;

    // この配役で、まだ鬼になっていない指名された人
    private static readonly List<PlayerControl> pending = new();
    // くじで選ばれた人の代わりに鬼になった人 → 代わりに隠れる側になる人
    private static readonly Dictionary<byte, PlayerControl> swaps = new();
    private static readonly HashSet<byte> dealt = new();
    private static bool redirecting;

    // アカウントの ID は入室より遅れて届くことがあるので、届くまでは接続の ID で覚える
    private static string ConnectionKey(ClientData client) => $"#{client.Id}";
    private static string KeyOf(ClientData client)
        => string.IsNullOrWhiteSpace(client.ProductUserId) ? ConnectionKey(client) : client.ProductUserId.Trim();

    // 指名は部屋ごと。別の部屋へ持ち越さない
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

    /// <summary>今の部屋にいる、指名できる人 (番号の順)。</summary>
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
        // ボタンを作り直す前に抜けた人
        if (Candidates().All(c => c.Id != client.Id)) return;
        var set = Picked();
        bool on = !IsPicked(client);
        set.Remove(KeyOf(client));
        set.Remove(ConnectionKey(client));
        if (on) set.Add(KeyOf(client));
        Logger.Info($"鬼の指名: {client.PlayerName} = {on}", nameof(VanillaHnsSeekerPick));
    }

    /// <summary>顔ぶれと指名が変わったかを比べる値 (設定画面の組み直し用)。</summary>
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

    /// <summary>配役に加わる指名された人の数 (ホストの配役の間だけ正しい)。</summary>
    internal static int PendingCount => pending.Count;

    /// <summary>鬼を隠す時の鬼の人数の上限。鬼 1 人ごとに客全員へ別々の役職を送るので、一度に送る数を抑える。</summary>
    internal const int MaxHiddenSeekers = 5;

    // 本編の配役 (RoleManager.SelectRoles) が役職を配る相手。秒読みや読み込みの間に抜けた人は入らない
    private static List<ClientData> Participants() => Candidates().Where(c => !c.Character.Data.IsDead).ToList();

    /// <summary>役職を配る前に呼ぶ。</summary>
    internal static void Begin()
    {
        pending.Clear();
        swaps.Clear();
        dealt.Clear();
        redirecting = false;
        ClearVanillaPick();
        foreach (var client in Participants())
            if (IsPicked(client)) pending.Add(client.Character);
        // 指名が鬼の枠より多い時 (隠れる側を 1 人残す) に、いつも同じ人が外れないようにする
        var rand = IRandom.Instance;
        for (int i = pending.Count - 1; i > 0; i--)
        {
            int j = rand.Next(i + 1);
            (pending[i], pending[j]) = (pending[j], pending[i]);
        }
        if (pending.Count > 0)
            Logger.Info("指名: " + string.Join(", ", pending.Select(pc => pc.Data.PlayerName)), nameof(VanillaHnsSeekerPick));
    }

    /// <summary>本編の指名を外す。残っていると、鬼の人数に関わらずその 1 人だけが鬼になる。</summary>
    internal static void ClearVanillaPick()
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
        if (GameOptionsManager.Instance == null || GameOptionsManager.Instance.currentGameMode != GameModes.HideNSeek) return;
        var opts = GameOptionsManager.Instance?.currentHideNSeekGameOptions;
        if (opts != null && opts.ImpostorPlayerID != -1) opts.ImpostorPlayerID = -1;
        var live = GameManager.Instance ? GameManager.Instance.LogicOptions?.TryCast<LogicOptionsHnS>() : null;
        if (live?.GameOptions != null && live.GameOptions.ImpostorPlayerID != -1) live.GameOptions.ImpostorPlayerID = -1;
    }

    /// <summary>
    /// 役職を配る前に呼ぶ。接続が切れた人の体は、接続の一覧から消えた後も少しの間残る。本編はその体を配役から外すのに、
    /// ホストのイントロは残っている体の全員に役職が付いた時にしか始まらず、後から見直されない (ホストだけ画面が暗いまま止まる)。
    /// 残った体はホストの手元でだけ役職の付いた物として扱う。
    /// </summary>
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

    /// <summary>この配役で役職を配った人か。接続の切れた人の体には配らない。</summary>
    internal static bool WasDealt(byte playerId) => dealt.Contains(playerId);

    /// <summary>配役の終わりに呼ぶ。役職の届いていない人がいると全員のイントロが始まらないので、隠れる側として配る。</summary>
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

    // 部屋を出たら指名を消す。LAN の部屋は番号がいつも同じで、部屋の番号では見分けられない
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.ExitGame))]
    private static class ExitPatch
    {
        public static void Postfix() => picked.Clear();
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSetRole))]
    private static class RpcSetRolePatch
    {
        // 鬼の役職の差し替え (VanillaHnsRules) と鬼を隠す処理 (VanillaHnsHiddenSeeker) より前に、配る相手を決める
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] RoleTypes roleType, [HarmonyArgument(1)] bool canOverrideRole)
        {
            if (redirecting || !VanillaHnsRules.Assigning) return true;
            try
            {
                var target = __instance;
                // 代わりに鬼になった人の番が来たら、鬼の枠を譲った人に読み替える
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
