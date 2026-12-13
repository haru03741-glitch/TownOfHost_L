using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Common;

/// <summary>
/// ヤドリギ: ヤドリギの下で待ち合わせ。2 人に付く。
/// 2 人がタスクターンに決まった秒数だけ続けて近くにいると「約束」が結ばれ、次の会議だけ 2 人とも票が増える。
/// 約束はそのターンに 1 回だけで、会議が終わると解ける。どちらかが死ぬと、それ以降は結べない。
///
/// 見せ方は名前の横の印だけ (2 人の画面だけ)。ためている間は葉 (♣) が 3 段で増え、結ばれた時はハートが大きく跳ねてから落ち着く。
/// 名前の書き換えは、ためる 3 回・跳ねる 2 回・解ける 1 回まで
/// </summary>
public static class Mistletoe
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Mistletoe,
        AddOnGroup.Buff,
        "#4FA35B",
        "Mt",
        setupOptions: SetupCustomOption,
        onAdd: Add,
        flags: RoleFlags.Pair,
        chatCommand: "ヤドリギ");

    const string Leaf = "#4FA35B", Heart = "#E0353E", Unlit = "#7d8a7f";
    const int Steps = 3;

    private static OptionItem OptionSeconds;
    private static OptionItem OptionRange;
    private static OptionItem OptionVotes;
    private static OptionItem OptionResetWhenApart;
    private static OptionItem OptionSeeEachOther;
    private static OptionItem OptionNoImpostorPair;
    private static OptionItem OptionAware;

    private static readonly Dictionary<byte, byte> partners = new();
    private static byte first = byte.MaxValue;
    private static float charge;
    private static int step;
    private static bool bound;
    // 結ばれた時の跳ね (0: 大きい・1: 少し大きい・-1: 普段)
    private static int pop = -1;
    private static bool subscribed;
    // 確かめ用: 1 人でも印を出す (自分を相手に見立てる)
    private static bool preview;

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Mistletoe, new(1, 1, 1));
        var parent = CustomRoleSpawnChances[CustomRoles.Mistletoe];
        OptionSeconds = FloatOptionItem.Create("MistletoeSeconds", new(1f, 30f, 0.5f), 5f, TabGroup.Addons, false).SetParent(parent)
            .SetValueFormat(OptionFormat.Seconds);
        OptionRange = FloatOptionItem.Create("MistletoeRange", new(0.5f, 3f, 0.25f), 1.25f, TabGroup.Addons, false).SetParent(parent)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionVotes = IntegerOptionItem.Create("MistletoeVotes", new(1, 3, 1), 1, TabGroup.Addons, false).SetParent(parent)
            .SetValueFormat(OptionFormat.Votes);
        OptionResetWhenApart = BooleanOptionItem.Create("MistletoeResetWhenApart", true, TabGroup.Addons, false).SetParent(parent);
        OptionSeeEachOther = BooleanOptionItem.Create("MistletoeSeeEachOther", true, TabGroup.Addons, false).SetParent(parent);
        OptionNoImpostorPair = BooleanOptionItem.Create("MistletoeNoImpostorPair", true, TabGroup.Addons, false).SetParent(parent);
        OptionAware = BooleanOptionItem.Create("MistletoeAware", true, TabGroup.Addons, false).SetParent(parent);
    }

    [GameModuleInitializer]
    public static void Init()
    {
        partners.Clear();
        first = byte.MaxValue;
        ResetCharge();
        subscribed = false;
        preview = false;
    }

    static void ResetCharge()
    {
        charge = 0f;
        step = 0;
        bound = false;
        pop = -1;
    }

    public static void Add(byte playerId) { }

    public static void Assign(List<PlayerControl> players)
    {
        if (CustomRoles.Mistletoe.GetRealCount() <= 0) return;
        var list = players.Where(pc => pc != null && !pc.Is(CustomRoles.Mistletoe)).ToList();
        if (list.Count < 2) return;
        var rnd = IRandom.Instance;
        var a = list[rnd.Next(list.Count)];
        list.Remove(a);
        // インポスター同士の組にしない (2 人で票を増やせると強すぎる)
        if (OptionNoImpostorPair.GetBool() && LAddOnAssign.TeamOf(a) == 1)
            list.RemoveAll(pc => LAddOnAssign.TeamOf(pc) == 1);
        if (list.Count == 0) return;
        var b = list[rnd.Next(list.Count)];
        var visible = OptionAware.GetBool();
        foreach (var pc in new[] { a, b }) LAddOnAssign.Give(pc, CustomRoles.Mistletoe, visible);
        partners[a.PlayerId] = b.PlayerId;
        partners[b.PlayerId] = a.PlayerId;
        first = a.PlayerId;
        Subscribe();
    }

    static void Subscribe()
    {
        if (subscribed) return;
        subscribed = true;
        CustomRoleManager.OnFixedUpdateOthers.Add(OnFixedUpdate);
        CustomRoleManager.MarkOthers.Add(GetMarkOthers);
        CustomRoleManager.LowerOthers.Add(GetLowerOthers);
    }

    // ---- ためる ----

    private static void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || preview || player == null || player.PlayerId != first) return;
        if (!GameStates.IsInTask || bound) return;
        if (!partners.TryGetValue(first, out var otherId)) return;
        var other = Utils.GetPlayerById(otherId);
        if (other == null || !player.IsAlive() || !other.IsAlive()) return;

        bool near = Vector2.Distance(player.GetTruePosition(), other.GetTruePosition()) <= OptionRange.GetFloat();
        if (near) charge += Time.fixedDeltaTime;
        else if (OptionResetWhenApart.GetBool()) charge = 0f;
        else return;

        var seconds = OptionSeconds.GetFloat();
        if (charge >= seconds)
        {
            bound = true;
            Logger.Info($"{player.GetNameWithRole()} と {other.GetNameWithRole()} の約束が結ばれた", nameof(Mistletoe));
            PlayPop();
            return;
        }
        // 葉は 1/3 ごとに増える (最初の葉は、少しでも近くにいれば出る)
        int s = charge <= 0f ? 0 : Mathf.Clamp(1 + (int)(charge / seconds * Steps), 1, Steps);
        if (s != step)
        {
            step = s;
            NotifyPair();
        }
    }

    static void PlayPop()
    {
        pop = 0;
        NotifyPair();
        _ = new LateTask(() => { if (bound && pop == 0) { pop = 1; NotifyPair(); } }, 0.18f, "MistletoePop1");
        _ = new LateTask(() => { if (bound && pop == 1) { pop = -1; NotifyPair(); } }, 0.5f, "MistletoePop2");
    }

    static void NotifyPair()
    {
        foreach (var id in partners.Keys)
        {
            var pc = Utils.GetPlayerById(id);
            if (pc != null) Utils.NotifyRoles(SpecifySeer: pc);
        }
        if (preview) Utils.NotifyRoles(SpecifySeer: PlayerControl.LocalPlayer);
    }

    public static int OnVote(byte voter, int numVotes)
    {
        if (bound && partners.ContainsKey(voter) && numVotes > 0)
        {
            var target = Utils.GetPlayerById(partners[voter]);
            // 相手が会議までに死んでいたら、約束は果たされない
            if (target != null && target.IsAlive()) numVotes += OptionVotes.GetInt();
        }
        return numVotes;
    }

    /// <summary>会議が終わったら約束を解く</summary>
    public static void AfterMeetingTasks()
    {
        if (partners.Count == 0 && !preview) return;
        var had = bound || step > 0;
        ResetCharge();
        if (had) NotifyPair();
    }

    // ---- 見せ方 ----

    static bool InPair(PlayerControl pc) => pc != null && (partners.ContainsKey(pc.PlayerId) || preview && pc.AmOwner);
    static bool IsPartner(PlayerControl seer, PlayerControl seen)
        => preview ? seen == seer : partners.TryGetValue(seer.PlayerId, out var p) && p == seen.PlayerId;

    private static string GetMarkOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting)
    {
        seen ??= seer;
        if (!InPair(seer)) return "";
        if (!OptionAware.GetBool() && !preview) return "";
        bool self = seen == seer;
        if (!self && !IsPartner(seer, seen)) return "";

        if (bound)
        {
            return pop switch
            {
                0 => $"<size=200%><color={Heart}>♥</color></size>",
                1 => $"<size=140%><color={Heart}>♥</color></size>",
                _ => $"<color={Heart}>♥</color>",
            };
        }
        if (!isForMeeting && step > 0)
        {
            // ためている: 3 枚の葉のうち、たまった分が緑になる
            var lit = new string('♣', step);
            var unlit = new string('♣', Steps - step);
            return $"<color={Leaf}>{lit}</color><color={Unlit}>{unlit}</color>";
        }
        // 普段は、相手の名前の横に小さい葉の印
        if (!self && (OptionSeeEachOther.GetBool() || preview)) return $"<size=80%><color={Leaf}>♣</color></size>";
        return "";
    }

    private static string GetLowerOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting, bool isForHud)
    {
        seen ??= seer;
        if (!isForMeeting || !bound || seer != seen || !InPair(seer)) return "";
        return Utils.ColorString(Utils.GetRoleColor(CustomRoles.Mistletoe),
            string.Format(Translator.GetString("MistletoeBoundLower"), OptionVotes?.GetInt() ?? 1));
    }

    /// <summary>確かめ用 (DevBridge): 0〜3 = 葉の段・pop = 結ばれた跳ね・off = 消す</summary>
    public static void Preview(string what)
    {
        preview = what != "off";
        Subscribe();
        ResetCharge();
        if (what == "pop") { bound = true; PlayPop(); return; }
        if (what == "demo")
        {
            // 葉が 1 枚ずつ増えてから結ばれる、までを続けて流す (動画の撮影用)
            for (int i = 1; i <= Steps; i++)
            {
                int n = i;
                _ = new LateTask(() => { step = n; Utils.NotifyRoles(SpecifySeer: PlayerControl.LocalPlayer); }, 0.9f * (i - 1), "MistletoeDemo");
            }
            _ = new LateTask(() => { step = 0; bound = true; PlayPop(); }, 0.9f * Steps, "MistletoeDemoPop");
            return;
        }
        if (int.TryParse(what, out var s)) step = Mathf.Clamp(s, 0, Steps);
        Utils.NotifyRoles(SpecifySeer: PlayerControl.LocalPlayer);
    }
}
