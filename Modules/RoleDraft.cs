using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using TownOfHostL.Core.Modes;
using TownOfHostL.Roles;
using TownOfHostL.Roles.Core;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class RoleDraft
{
    private enum Phase { None, Ban, Pick }

    private static readonly string[] OnOff = { "ColoredOff", "ColoredOn" };
    private static OptionItem beforeStart;
    private static OptionItem pick, pickChoices, pickTime, pickFill;
    private static OptionItem ban, banEveryone, banRandom, banPlayers, banEach, banTime, banAddOns, banShowName;

    private static Phase phase;
    private static float endAt;
    private static int gameId;
    private static bool done, startAfter, toldTen;
    private static readonly HashSet<CustomRoles> banned = new();
    private static readonly Dictionary<byte, List<CustomRoles>> bansBy = new();
    private static readonly HashSet<byte> banners = new();
    private static readonly Dictionary<byte, List<CustomRoles>> offers = new();
    private static readonly Dictionary<byte, CustomRoles> chosen = new();

    public static bool Running => phase != Phase.None;
    public static bool IsBanned(CustomRoles role) => banned.Count > 0 && banned.Contains(role);
    public static IReadOnlyCollection<CustomRoles> Banned => banned;

    public static void SetupCustomOption()
    {
        TextOptionItem.Create("Head.RoleDraft", TabGroup.ModMainSettings).SetColor(Palette.LightBlue).SetGameMode(CustomGameMode.Standard);
        pick = Toggle("RoleDraft", false).SetColor(Palette.LightBlue);
        pickChoices = Number("RoleDraftChoices", 2, 5, 1, 3, pick);
        pickTime = Seconds("RoleDraftTime", pick).SetValueFormat(OptionFormat.Seconds);
        pickFill = Toggle("RoleDraftFill", true, pick);
        ban = Toggle("RoleBan", false).SetColor(Palette.LightBlue);
        banEveryone = Toggle("RoleBanEveryone", false, ban);
        banRandom = Toggle("RoleBanRandom", true, ban);
        banPlayers = Number("RoleBanPlayers", 1, 15, 1, 3, banRandom).SetValueFormat(OptionFormat.Players);
        banEach = Number("RoleBanEach", 1, 5, 1, 1, ban);
        banTime = Seconds("RoleBanTime", ban).SetValueFormat(OptionFormat.Seconds);
        banAddOns = Toggle("RoleBanAddOns", true, ban);
        banShowName = Toggle("RoleBanShowName", true, ban);
        beforeStart = Toggle("RoleDraftBeforeStart", true).SetColor(Palette.LightBlue);
    }

    private static OptionItem Toggle(string name, bool on, OptionItem parent = null)
        => Under(StringOptionItem.Create(name, OnOff, on ? 1 : 0, TabGroup.ModMainSettings, false), parent);
    private static OptionItem Number(string name, int min, int max, int step, int value, OptionItem parent)
        => Under(IntegerOptionItem.Create(name, new(min, max, step), value, TabGroup.ModMainSettings, false), parent);
    private static OptionItem Seconds(string name, OptionItem parent)
        => Under(IntegerOptionItem.Create(name, new(10, 120, 1), 30, TabGroup.ModMainSettings, false).KeepRule(), parent);
    private static OptionItem Under(OptionItem o, OptionItem parent)
    {
        if (parent != null) o.SetParent(parent);
        return o.SetGameMode(CustomGameMode.Standard);
    }

    private static bool Usable => Options.CurrentGameMode == CustomGameMode.Standard && ModeCatalog.Current.UsesStandardRoles && (pick.GetBool() || ban.GetBool());
    private static string PickTitle => Utils.ColorString(Palette.LightBlue, GetString("RoleDraft"));
    private static string BanTitle => Utils.ColorString(new Color32(255, 110, 110, 255), GetString("RoleBan"));
    private static string NameOf(CustomRoles role) => Utils.ColorString(Utils.GetRoleColor(role), Utils.GetRoleName(role)) + RoleMerge.Tail(role) + RoleMoves.Tail(role);
    private static IEnumerable<PlayerControl> Players => Main.AllPlayerControls.Where(p => p && !(Options.EnableGM.GetBool() && p.AmOwner));

    private static void Tell(string text, string title, byte to = byte.MaxValue) => Utils.SendMessageAutoSplit(text, true, title, to);
    private static void Reply(PlayerControl to, string text, string title) => Tell(text, title, (to ? to : PlayerControl.LocalPlayer).PlayerId);

    public static bool HoldsStart()
    {
        if (!AmongUsClient.Instance.AmHost || !Usable) return false;
        if (Running) return true;
        if (done || !beforeStart.GetBool() || !GameStates.IsLobby) return false;
        return Begin(true);
    }

    public static void Command(ChatCommandContext c)
    {
        switch (c.Arg(1).ToLowerInvariant())
        {
            case "stop" or "cancel" or "やめる" or "中止":
                if (!Running) { Reply(c.Player, GetString("RoleDraft.NotRunning"), PickTitle); return; }
                Reset();
                Tell(GetString("RoleDraft.Stopped"), PickTitle);
                return;
            case "next" or "次":
                if (!Running) { Reply(c.Player, GetString("RoleDraft.NotRunning"), PickTitle); return; }
                endAt = Time.time;
                return;
        }
        if (Running) { Reply(c.Player, GetString("RoleDraft.Already"), PickTitle); return; }
        if (!GameStates.IsLobby) { Reply(c.Player, GetString("LobbyPoll.LobbyOnly"), PickTitle); return; }
        if (!Usable) { Reply(c.Player, GetString("RoleDraft.TurnOn"), PickTitle); return; }
        Begin(false);
    }

    private static bool Begin(bool thenStart)
    {
        Reset();
        gameId = AmongUsClient.Instance.GameId;
        startAfter = thenStart;
        if (ban.GetBool()) BeginBan();
        else BeginPick();
        return Running;
    }

    private static void BeginBan()
    {
        var all = Players.ToList();
        if (banEveryone.GetBool()) banners.UnionWith(all.Select(p => p.PlayerId));
        else if (banRandom.GetBool()) banners.UnionWith(all.OrderBy(_ => IRandom.Instance.Next(int.MaxValue)).Take(banPlayers.GetInt()).Select(p => p.PlayerId));
        else banners.Add(PlayerControl.LocalPlayer.PlayerId);
        Enter(Phase.Ban, banTime.GetInt());
        var who = banEveryone.GetBool() ? GetString("RoleBan.Everyone") : string.Join("、", banners.Select(Name));
        Tell(string.Format(GetString("RoleBan.Start"), who, banEach.GetInt(), banTime.GetInt()), BanTitle);
        Logger.Info($"禁止役職を選べる人: {string.Join(",", banners)}", nameof(RoleDraft));
    }

    private static string Name(byte id) => Utils.GetPlayerById(id) is { } p ? p.GetPlainName() : $"{id}";

    public static void BanCommand(ChatCommandContext c)
    {
        var who = c.Player ? c.Player : PlayerControl.LocalPlayer;
        var word = string.Join(' ', c.Args.Skip(1)).Trim();
        if (word == "") { Reply(who, banned.Count == 0 ? GetString("RoleBan.None") : string.Format(GetString("RoleBan.List"), BannedNames()), BanTitle); return; }
        if (phase != Phase.Ban) { Reply(who, GetString("RoleBan.NotNow"), BanTitle); return; }
        if (!banners.Contains(who.PlayerId)) { Reply(who, GetString("RoleBan.NotYou"), BanTitle); return; }
        if (!ChatCommands.TryGetRoleByName(word, out var role, out var candidates))
        {
            Reply(who, candidates.Count > 1 ? string.Format(GetString("Message.RoleAmbiguous"), word, ChatCommands.RoleCandidates(candidates)) : string.Format(GetString("Message.SelectRolesNoRole"), word), BanTitle);
            return;
        }
        Ban(who, role);
    }

    private static void Ban(PlayerControl who, CustomRoles role)
    {
        if (role.IsAddOn() ? !banAddOns.GetBool() : !CustomRolesHelper.AllMainRoles.Contains(role) || role is CustomRoles.Crewmate or CustomRoles.Impostor or CustomRoles.GM)
        {
            Reply(who, string.Format(GetString("RoleBan.CannotBan"), NameOf(role)), BanTitle);
            return;
        }
        if (!bansBy.TryGetValue(who.PlayerId, out var mine)) bansBy[who.PlayerId] = mine = new();
        if (mine.Remove(role))
        {
            banned.Remove(role);
            Reply(who, string.Format(GetString("RoleBan.TakenBack"), NameOf(role)), BanTitle);
            return;
        }
        if (banned.Contains(role)) { Reply(who, string.Format(GetString("RoleBan.Already"), NameOf(role)), BanTitle); return; }
        if (mine.Count >= banEach.GetInt()) { Reply(who, string.Format(GetString("RoleBan.Full"), string.Join("、", mine.Select(NameOf))), BanTitle); return; }
        mine.Add(role);
        banned.Add(role);
        Logger.Info($"{who.Data?.PlayerName} が {role.Key()} を禁止にした", nameof(RoleDraft));
        if (banShowName.GetBool()) Tell(string.Format(GetString("RoleBan.Said"), who.GetPlainName(), NameOf(role)), BanTitle);
        else Reply(who, string.Format(GetString("RoleBan.Done"), NameOf(role)), BanTitle);
    }

    private static string BannedNames() => string.Join("、", banned.Select(NameOf));

    private static void EndBan()
    {
        Tell(banned.Count == 0 ? GetString("RoleBan.None") : string.Format(GetString("RoleBan.List"), BannedNames()), BanTitle);
        foreach (var id in SelectRoles.Reserved.Where(r => IsBanned(r.Value)).Select(r => r.Key).ToList()) SelectRoles.OnPlayerLeft(id);
        BeginPick();
    }

    private static void BeginPick()
    {
        if (!pick.GetBool()) { Finish(); return; }
        offers.Clear();
        chosen.Clear();
        var players = Players.Where(p => !SelectRoles.Reserved.ContainsKey(p.PlayerId)).OrderBy(_ => IRandom.Instance.Next(int.MaxValue)).ToList();
        var made = RoleAssignManager.MakeDraft(players.Count, pickChoices.GetInt(), pickFill.GetBool(), SelectRoles.Reserved.Values.ToList());
        for (int i = 0; i < players.Count && i < made.Count; i++) offers[players[i].PlayerId] = made[i];
        if (offers.Count == 0) { Finish(); return; }
        Enter(Phase.Pick, pickTime.GetInt() + Mathf.CeilToInt(offers.Count * 0.5f));
        Tell(string.Format(GetString("RoleDraft.Start"), pickTime.GetInt()), PickTitle);
        foreach (var (id, roles) in offers)
        {
            if (roles.Count == 1)
            {
                chosen[id] = roles[0];
                Tell(string.Format(GetString("RoleDraft.OnlyOne"), NameOf(roles[0])), PickTitle, id);
                continue;
            }
            var sb = new StringBuilder(GetString("RoleDraft.Offer"));
            for (int i = 0; i < roles.Count; i++) sb.Append($"\n{i + 1}: {NameOf(roles[i])}　{GetString($"{roles[i].Key()}Info").RemoveHtmlTags()}");
            Tell(sb.ToString(), PickTitle, id);
        }
    }

    public static bool TryInput(PlayerControl player, string text)
    {
        if (!Running || !player || AmongUsClient.Instance.GameId != gameId) return false;
        var t = text.Trim().Normalize(NormalizationForm.FormKC);
        if (phase == Phase.Pick)
        {
            if (!int.TryParse(t, out var n) || !offers.TryGetValue(player.PlayerId, out var roles) || roles.Count < 2 || n < 1 || n > roles.Count) return false;
            chosen[player.PlayerId] = roles[n - 1];
            Tell(string.Format(GetString("RoleDraft.Chosen"), NameOf(roles[n - 1])), PickTitle, player.PlayerId);
            return true;
        }
        if (!banners.Contains(player.PlayerId) || t.Length == 0 || t[0] == '/') return false;
        if (!ChatCommands.TryGetRoleByName(t, out var role) || GetString(role.Key()).RemoveHtmlTags() != t) return false;
        Ban(player, role);
        return true;
    }

    private static void Enter(Phase next, int seconds)
    {
        phase = next;
        endAt = Time.time + seconds;
        toldTen = seconds <= 15;
    }

    private static void EndPick()
    {
        foreach (var (id, roles) in offers)
        {
            if (!Utils.GetPlayerById(id)) continue;
            if (!chosen.TryGetValue(id, out var role))
            {
                role = roles[IRandom.Instance.Next(roles.Count)];
                Tell(string.Format(GetString("RoleDraft.Late"), NameOf(role)), PickTitle, id);
            }
            SelectRoles.Set(id, role);
        }
        Logger.Info($"ドラフトの結果: {string.Join(", ", SelectRoles.Reserved.Select(r => $"{r.Key}={r.Value.Key()}"))}", nameof(RoleDraft));
        Tell(GetString("RoleDraft.End"), PickTitle);
        Finish();
    }

    private static void Finish()
    {
        phase = Phase.None;
        done = true;
        if (!startAfter) return;
        startAfter = false;
        _ = new LateTask(() =>
        {
            if (!GameStates.IsLobby || !GameStartManager.InstanceExists || !done) return;
            var manager = GameStartManager.Instance;
            if (manager.startState == GameStartManager.StartingStates.NotStarting) manager.BeginGame();
        }, 2f, "RoleDraft.Start");
    }

    public static void OnPlayerLeft(byte playerId)
    {
        banners.Remove(playerId);
        offers.Remove(playerId);
        chosen.Remove(playerId);
    }

    // 試合に使った予約は済んだ物なので、試合中に入れた次の予約まで Reset で消さない
    [Attributes.GameModuleInitializer]
    public static void ForgetOffers() => offers.Clear();

    public static void Reset()
    {
        phase = Phase.None;
        if (offers.Count > 0) foreach (var id in offers.Keys) SelectRoles.OnPlayerLeft(id);
        done = startAfter = false;
        banned.Clear();
        bansBy.Clear();
        banners.Clear();
        offers.Clear();
        chosen.Clear();
    }

    [HarmonyPatch(typeof(LobbyBehaviour))]
    [PatchBundle(PatchBundles.Host)]
    private static class LobbyPatch
    {
        [HarmonyPatch(nameof(LobbyBehaviour.Start)), HarmonyPostfix]
        public static void Start() => Reset();

        [HarmonyPatch(nameof(LobbyBehaviour.Update)), HarmonyPostfix]
        public static void Update()
        {
            if (!Running || !AmongUsClient.Instance.AmHost) return;
            if (AmongUsClient.Instance.GameId != gameId || !Usable) { Reset(); return; }
            float left = endAt - Time.time;
            bool all = phase == Phase.Ban
                ? banners.All(id => bansBy.TryGetValue(id, out var b) && b.Count >= banEach.GetInt())
                : offers.Keys.All(chosen.ContainsKey);
            if (all && left > 3f) endAt = Time.time + 3f;
            if (!toldTen && left <= 10f && !all)
            {
                toldTen = true;
                Tell(string.Format(GetString("LobbyPoll.TimeLeft"), 10), phase == Phase.Ban ? BanTitle : PickTitle);
            }
            if (left > 0f) return;
            if (phase == Phase.Ban) EndBan(); else EndPick();
        }
    }
}
