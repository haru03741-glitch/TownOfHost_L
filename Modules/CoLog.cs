using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Roles.Core;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL;

public static class CoLog
{
    private static readonly string[] VentCategory = { "CoCategory.Vent", "ベント系" };
    private static readonly string[] SeerCategory = { "CoCategory.Seer", "占い系" };

    private static readonly Dictionary<byte, (string PlayerName, string Text, Color Color, CustomRoles? Role, string RoleThen)> RoleEntries = new();
    private static readonly Dictionary<byte, (string PlayerName, List<CustomRoles> Roles)> AddonEntries = new();

    private static readonly Dictionary<CustomRoles, int> explained = new();
    private static readonly Dictionary<byte, int> explainCounts = new();
    private static int explainSerial = -1;
    private static OptionItem Explain, ExplainPerPlayer, ExplainPerMeeting, ExplainSameRole, ExplainSettings, ShowInName, ListAtMeeting, AnswerAtEnd;
    private static readonly Dictionary<byte, string> remoteTags = new();
    private static readonly HashSet<byte> tagged = new();

    public static void SetupCustomOption()
    {
        Explain = StringOptionItem.Create("CoExplain", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(new Color32(255, 105, 180, 255))
            .SetGameMode(CustomGameMode.All);
        ExplainPerPlayer = IntegerOptionItem.Create("CoExplainPerPlayer", new(0, 30, 1), 3, TabGroup.ModMainSettings, false).SetParent(Explain)
            .SetValueFormat(OptionFormat.Times)
            .SetGameMode(CustomGameMode.All);
        ExplainPerMeeting = IntegerOptionItem.Create("CoExplainPerMeeting", new(0, 99, 1), 0, TabGroup.ModMainSettings, false).SetParent(Explain)
            .SetValueFormat(OptionFormat.Times)
            .SetGameMode(CustomGameMode.All);
        ExplainSameRole = IntegerOptionItem.Create("CoExplainSameRole", new(0, 30, 1), 1, TabGroup.ModMainSettings, false).SetParent(Explain)
            .SetValueFormat(OptionFormat.Times)
            .SetGameMode(CustomGameMode.All);
        ExplainSettings = StringOptionItem.Create("CoExplainSettings", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(Explain)
            .SetGameMode(CustomGameMode.All);
        ShowInName = Switch("CoShowInName");
        ListAtMeeting = Switch("CoListAtMeeting");
        AnswerAtEnd = Switch("CoAnswerAtEnd");
    }

    private static OptionItem Switch(string name)
        => StringOptionItem.Create(name, new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(new Color32(255, 105, 180, 255))
            .SetGameMode(CustomGameMode.All);

    private const string AnchorOpen = "<link=\"co\">", AnchorClose = "</link>";
    private const int MaxTagAddons = 2;
    private static bool ShowsNames => ShowInName != null && ShowInName.GetBool();

    public static string Tag(byte id)
    {
        if (!ShowsNames) return "";
        if (!AmongUsClient.Instance.AmHost) return remoteTags.GetValueOrDefault(id, "");
        var parts = new List<string>();
        if (RoleEntries.TryGetValue(id, out var claim)) parts.Add(Utils.ColorString(claim.Color.ToReadableColor(), claim.Text));
        if (AddonEntries.TryGetValue(id, out var addons))
        {
            parts.AddRange(addons.Roles.Take(MaxTagAddons).Select(r => Utils.ColorString(Utils.GetRoleColor(r).ToReadableColor(), Utils.GetRoleName(r))));
            if (addons.Roles.Count > MaxTagAddons) parts.Add("…");
        }
        return parts.Count == 0 ? "" : $" <size=65%>CO:{string.Join("+", parts)}</size>";
    }

    public static string SentTag(byte id)
    {
        var tag = Tag(id);
        if (tag != "") tagged.Add(id);
        return tag;
    }

    public static bool NeedsName(byte id, bool isForMeeting) => isForMeeting ? Tag(id) != "" : tagged.Contains(id);
    public static bool NeedsAnyName(bool isForMeeting) => isForMeeting ? ShowsNames && (RoleEntries.Count > 0 || AddonEntries.Count > 0) : tagged.Count > 0;
    public static void NamesRestored() => tagged.Clear();

    public static string NameTag(byte id)
        => SentTag(id) is { Length: > 0 } tag ? $"\n<nobr>{tag.TrimStart()}</nobr>" : "";

    public static string RoleLineTag(byte id)
    {
        if (SentTag(id) == "") return "";
        var shown = RoleEntries.TryGetValue(id, out var claim) ? Utils.ColorString(claim.Color.ToReadableColor(), claim.Text) : AddonNames(AddonEntries[id].Roles.Take(1));
        return $" <size=50%>CO:{shown}</size>";
    }

    public static string PlateTag(byte id) => ShowsNames ? AnchorOpen + (Tag(id) is { Length: > 0 } tag ? $"<line-height=0>\n<voffset=-1em><nobr>{tag.TrimStart()}</nobr></voffset></line-height>" : "") + AnchorClose : "";

    private static void RefreshPlate(byte id)
    {
        if (!ShowsNames || !MeetingHud.Instance) return;
        foreach (var pva in MeetingHud.Instance.playerStates)
        {
            if (pva == null || pva.PlayerId != id || pva.NameText == null) continue;
            var text = pva.NameText.text;
            int open = text.IndexOf(AnchorOpen, StringComparison.Ordinal);
            int close = open < 0 ? -1 : text.IndexOf(AnchorClose, open, StringComparison.Ordinal);
            if (close < 0) continue;
            pva.NameText.text = text[..open] + PlateTag(id) + text[(close + AnchorClose.Length)..];
        }
    }

    private static void ClaimChanged(PlayerControl player)
    {
        if (!ShowsNames) return;
        byte id = player.PlayerId;
        var tag = SentTag(id);
        Modules.ClientEffects.TellClaim(id, tag);
        RefreshPlate(id);
        if (!GameStates.IsMeeting) return;
        tagged.Add(id);
        var name = player.GetRealName(isMeeting: true);
        foreach (var seer in Main.AllPlayerControls)
        {
            if (seer.AmOwner) continue;
            var colored = seer == player ? Utils.ColorString(player.GetRoleColor(true), name) : name.ApplyNameColorData(seer, player, true);
            player.RpcSetNamePrivate(colored + tag, true, seer);
        }
    }

    public static void ReceiveTag(byte id, string tag)
    {
        remoteTags[id] = tag;
        RefreshPlate(id);
    }

    private static string AddonNames(IEnumerable<CustomRoles> roles)
        => string.Join(", ", roles.Select(r => Utils.ColorString(Utils.GetRoleColor(r), Utils.GetRoleName(r))));

    private static IEnumerable<byte> ClaimedIds => RoleEntries.Keys.Union(AddonEntries.Keys).OrderBy(id => id);

    public static void OnMeetingStart()
    {
        if (!AmongUsClient.Instance.AmHost || ListAtMeeting == null || !ListAtMeeting.GetBool()) return;
        var lines = new List<string>();
        foreach (var id in ClaimedIds)
        {
            var parts = new List<string>();
            string name = null;
            if (RoleEntries.TryGetValue(id, out var claim)) { name = claim.PlayerName; parts.Add(Utils.ColorString(claim.Color, claim.Text)); }
            if (AddonEntries.TryGetValue(id, out var addons)) { name ??= addons.PlayerName; parts.Add(AddonNames(addons.Roles)); }
            var pc = Utils.GetPlayerById(id);
            bool alive = pc != null && pc.Data != null && !pc.Data.Disconnected && pc.IsAlive();
            lines.Add($"{(alive ? "" : GetString("Co.DeadMark"))}{name} : {string.Join(" + ", parts)}");
        }
        if (lines.Count > 0) Utils.SendMessage(string.Join("\n", lines), title: GetString("Co.ListTitle"));
    }

    private static string lastAnswer;

    public static void OnGameEnd()
    {
        lastAnswer = null;
        if (!AmongUsClient.Instance.AmHost || AnswerAtEnd == null || !AnswerAtEnd.GetBool()) return;
        var lines = new List<string>();
        foreach (var id in ClaimedIds)
        {
            var state = PlayerState.GetByPlayerId(id);
            if (state == null) continue;
            var parts = new List<string>();
            string name = null;
            if (RoleEntries.TryGetValue(id, out var claim))
            {
                name = claim.PlayerName;
                var last = state.GetNowMainRole();
                var lastName = Utils.GetRoleName(last);
                var lastText = Utils.ColorString(Utils.GetRoleColor(last), lastName);
                var text = Utils.ColorString(claim.Color, claim.Text);
                if (claim.Role == null) text += " " + string.Format(GetString("Co.AnswerRole"), lastText);
                else if (claim.Text == lastName) text += " " + GetString("Co.AnswerRight");
                else if (claim.Text == claim.RoleThen) text += $" {GetString("Co.AnswerRight")} {string.Format(GetString("Co.AnswerLater"), lastText)}";
                else text += $" {GetString("Co.AnswerWrong")} {string.Format(GetString("Co.AnswerRole"), lastText)}";
                parts.Add(text);
            }
            if (AddonEntries.TryGetValue(id, out var addons))
            {
                name ??= addons.PlayerName;
                parts.AddRange(addons.Roles.Select(r => $"{AddonNames(new[] { r })} {GetString(state.SubRoles.Contains(r) ? "Co.AnswerRight" : "Co.AnswerWrong")}"));
            }
            lines.Add($"{name} : {string.Join(" / ", parts)}");
        }
        if (lines.Count == 0) return;
        lastAnswer = string.Join("\n", lines);
    }

    public static void ShowAnswer(byte to)
    {
        if (lastAnswer != null) Utils.SendMessage(lastAnswer, to, GetString("Co.AnswerTitle"));
    }

    private static void Cancelled(PlayerControl player, string what)
    {
        Logger.Info($"{NameOf(player)} CO 取り消し", "CoLog");
        Utils.SendMessage(string.Format(GetString("Co.Cancelled"), NameOf(player), what), title: GetString("Co.CancelTitle"));
        ClaimChanged(player);
    }

    private static bool Full(OptionItem limit, int used) => limit.GetInt() > 0 && used >= limit.GetInt();

    private static void SendExplain(PlayerControl player, CustomRoles role)
    {
        if (Explain == null || !Explain.GetBool()) return;
        if (explainSerial != MeetingStates.Serial)
        {
            explainSerial = MeetingStates.Serial;
            explained.Clear();
            explainCounts.Clear();
        }
        int count = explainCounts.GetValueOrDefault(player.PlayerId);
        int same = explained.GetValueOrDefault(role);
        if (Full(ExplainPerPlayer, count) || Full(ExplainSameRole, same) || Full(ExplainPerMeeting, explainCounts.Values.Sum())) return;
        explainCounts[player.PlayerId] = count + 1;
        explained[role] = same + 1;
        Utils.ShowClaimedRole(role, ExplainSettings.GetBool() && !Options.HideGameSettings.GetBool());
    }

    public static void Reset()
    {
        explained.Clear();
        explainCounts.Clear();
        remoteTags.Clear();
        tagged.Clear();
        RoleEntries.Clear();
        AddonEntries.Clear();
    }

    private static string Join(ChatCommandContext c) => string.Join(" ", c.Args.Skip(1).Where(a => a.Length > 0)).Trim();

    private static CustomRoles? FindByName(string input, Func<CustomRoles, bool> allowed)
    {
        input = input.Trim();
        if (input == "") return null;
        CustomRoles? prefix = null;
        int prefixCount = 0;
        foreach (CustomRoles role in Enum.GetValues(typeof(CustomRoles)))
        {
            if (role <= CustomRoles.NotAssigned || role.IsNotAssignedRoles() || !allowed(role)) continue;
            if (string.Equals(role.ToString(), input, StringComparison.OrdinalIgnoreCase)) return role;
            var name = Utils.GetRoleName(role).RemoveHtmlTags();
            if (string.Equals(name, input, StringComparison.OrdinalIgnoreCase)) return role;
            if (name.StartsWith(input, StringComparison.OrdinalIgnoreCase))
            {
                prefix = role;
                prefixCount++;
            }
        }
        return prefixCount == 1 ? prefix : null;
    }

    private static string FindCategory(string input)
    {
        input = input.Trim();
        if (input == "") return null;
        foreach (var cat in new[] { VentCategory, SeerCategory })
        {
            var name = GetString(cat[0]);
            if (name.Contains(input) || input.Contains(name) || cat[1].Contains(input) || input.Contains(cat[1])) return name;
        }
        return null;
    }

    private static bool CheckCanCo(PlayerControl player)
    {
        if (player == null) return false;
        if (GameStates.IsLobby || !GameStates.IsInGame)
        {
            Utils.SendMessage(GetString("Co.OnlyInGame"), player.PlayerId);
            return false;
        }
        if (player.Data == null || player.Data.IsDead || !player.IsAlive())
        {
            Utils.SendMessage(GetString("Co.Dead"), player.PlayerId);
            return false;
        }
        return true;
    }

    private static string NameOf(PlayerControl player) => Modules.DevTag.Strip(player.GetRealName(isMeeting: true) ?? player.name);

    public static void Co(ChatCommandContext c)
    {
        var player = c.Player;
        var input = Join(c);
        if (input == "")
        {
            if (!RoleEntries.TryGetValue(player.PlayerId, out var old)) Utils.SendMessage(GetString("CommandUsage.Co"), player.PlayerId);
            else if (CheckCanCo(player))
            {
                RoleEntries.Remove(player.PlayerId);
                Cancelled(player, Utils.ColorString(old.Color, old.Text));
            }
            return;
        }
        if (!CheckCanCo(player)) return;
        var role = FindByName(input, r => !r.IsAddOn());
        string text;
        Color color;
        if (role != null)
        {
            text = Utils.GetRoleName(role.Value);
            color = Utils.GetRoleColor(role.Value);
        }
        else
        {
            var cat = FindCategory(input);
            if (cat == null)
            {
                Utils.SendMessage(string.Format(GetString("Co.NotFound"), input), player.PlayerId);
                return;
            }
            text = cat;
            color = Color.white;
        }
        RoleEntries[player.PlayerId] = (NameOf(player), text, color, role, Utils.GetRoleName(player.GetCustomRole()));
        Logger.Info($"{NameOf(player)} CO {text}", "CoLog");
        Utils.SendMessage(string.Format(GetString("Co.Done"), NameOf(player), Utils.ColorString(color, text)), title: GetString("Co.Title"));
        ClaimChanged(player);
        if (role != null) SendExplain(player, role.Value);
    }

    public static void Aco(ChatCommandContext c)
    {
        var player = c.Player;
        var input = Join(c);
        if (input == "")
        {
            if (!AddonEntries.TryGetValue(player.PlayerId, out var old)) Utils.SendMessage(GetString("CommandUsage.Aco"), player.PlayerId);
            else if (CheckCanCo(player))
            {
                AddonEntries.Remove(player.PlayerId);
                Cancelled(player, AddonNames(old.Roles));
            }
            return;
        }
        if (!CheckCanCo(player)) return;
        var role = FindByName(input, r => r.IsAddOn());
        if (role == null)
        {
            Utils.SendMessage(string.Format(GetString("Co.NotFound"), input), player.PlayerId);
            return;
        }
        if (!AddonEntries.TryGetValue(player.PlayerId, out var entry))
        {
            entry = (NameOf(player), new List<CustomRoles>());
            AddonEntries[player.PlayerId] = entry;
        }
        if (!entry.Roles.Contains(role.Value)) entry.Roles.Add(role.Value);
        Logger.Info($"{NameOf(player)} ACO {role.Value}", "CoLog");
        Utils.SendMessage(string.Format(GetString("Co.Done"), NameOf(player), Utils.ColorString(Utils.GetRoleColor(role.Value), Utils.GetRoleName(role.Value))), title: GetString("Co.AddonTitle"));
        ClaimChanged(player);
        SendExplain(player, role.Value);
    }

    public static void List(ChatCommandContext c)
    {
        if (RoleEntries.Count == 0)
        {
            Utils.SendMessage(GetString("CoListEmpty"), c.Player.PlayerId);
            return;
        }
        var sb = new System.Text.StringBuilder(GetString("CoListHeader"));
        foreach (var e in RoleEntries.Values) sb.Append($"\n{e.PlayerName} : {Utils.ColorString(e.Color, e.Text)}");
        Utils.SendMessage(sb.ToString(), c.Player.PlayerId);
    }

    public static void AddonList(ChatCommandContext c)
    {
        if (AddonEntries.Count == 0)
        {
            Utils.SendMessage(GetString("CoListEmpty"), c.Player.PlayerId);
            return;
        }
        var sb = new System.Text.StringBuilder(GetString("AcoListHeader"));
        foreach (var e in AddonEntries.Values)
            sb.Append($"\n{e.PlayerName} : {AddonNames(e.Roles)}");
        Utils.SendMessage(sb.ToString(), c.Player.PlayerId);
    }
}
