using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Common;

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
    private static int pop = -1;
    private static bool subscribed;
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
            if (target != null && target.IsAlive()) numVotes += OptionVotes.GetInt();
        }
        return numVotes;
    }

    public static void AfterMeetingTasks()
    {
        if (partners.Count == 0 && !preview) return;
        var had = bound || step > 0;
        ResetCharge();
        if (had) NotifyPair();
    }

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
            var lit = new string('♣', step);
            var unlit = new string('♣', Steps - step);
            return $"<color={Leaf}>{lit}</color><color={Unlit}>{unlit}</color>";
        }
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

    public static void Preview(string what)
    {
        preview = what != "off";
        Subscribe();
        ResetCharge();
        if (what == "pop") { bound = true; PlayPop(); return; }
        if (what == "demo")
        {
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
