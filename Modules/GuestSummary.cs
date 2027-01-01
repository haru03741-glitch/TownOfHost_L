using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using TownOfHostL.Roles.Core;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class GuestSummary
{
    private const int MaxBytes = 880;
    private const float Top = 46.5f, Row = 1.8f, CharWidth = 1.25f, NameLineHeight = 2f, BottomLine = -33f;
    private static OptionItem Enabled;

    private sealed class Line
    {
        public bool Won, Alive;
        public string Name, NameColor, Task, Vital, Role, RoleShort, RoleColor;
    }

    public static void SetupCustomOption()
    {
        Enabled = StringOptionItem.Create("GuestSummary", new string[] { "ColoredOff", "ColoredOn" }, 1, TabGroup.ModMainSettings, false)
            .SetColor(Color.cyan)
            .SetGameMode(CustomGameMode.All).SetNeedsRoles();
    }

    private static List<Line> lines;

    public static void Prepare(ICollection<byte> winners)
    {
        lines = null;
        if (Enabled == null || !Enabled.GetBool()) return;
        var list = new List<Line>();
        foreach (var id in PlayerState.AllPlayerStates.Keys.OrderByDescending(winners.Contains))
        {
            try
            {
                var state = PlayerState.GetByPlayerId(id);
                var role = state.GetNowMainRole();
                if (role == CustomRoles.NotAssigned) continue;
                list.Add(new Line
                {
                    Won = winners.Contains(id),
                    Alive = !state.IsDead,
                    Name = (Main.AllPlayerNames.TryGetValue(id, out var n) ? n ?? "" : "").RemoveHtmlTags(),
                    NameColor = Short(Main.PlayerColors.TryGetValue(id, out var c) ? c : Color.white),
                    Task = Utils.GetProgressTextFor(id).RemoveHtmlTags().Trim(),
                    Vital = Utils.GetVitalText(id).RemoveHtmlTags(),
                    Role = RoleText.GetRoleNameText(id, true).RemoveHtmlTags().Trim(),
                    RoleShort = Utils.GetRoleName(role).RemoveHtmlTags(),
                    RoleColor = Short(Utils.GetRoleColor(role).ToReadableColor()),
                });
            }
            catch (Exception ex) { Logger.Exception(ex, "GuestSummary"); }
        }
        if (list.Count > 0) lines = list;
    }

    private static string Short(Color color)
    {
        static char Digit(float v) => "0123456789abcdef"[Mathf.Clamp(Mathf.RoundToInt(v * 15f), 0, 15)];
        return $"<#{Digit(color.r)}{Digit(color.g)}{Digit(color.b)}>";
    }

    private static float WidthOf(string text) => text.Sum(ch => ch < 0x2000 ? 0.6f : 1f);
    private static string Num(float v) => v.ToString("0.#", CultureInfo.InvariantCulture);
    private static string Cut(string text, int length) => text.Length > length ? text[..length] : text;

    private static float LeftEdge(PlayerControl seer) => seer.GetClient()?.PlatformData?.Platform switch
    {
        Platforms.IPhone => 35f,
        Platforms.Android => 42f,
        _ => 46.5f,
    };

    public static string AddTo(string head, string balance, PlayerControl seer)
    {
        if (lines == null) return head + balance;
        head = head.Replace("<color=#", "<#");
        int newlines = head.Count(ch => ch == '\n');
        for (int level = 0; level <= 6; level++)
        {
            var text = head + Block(level, newlines, LeftEdge(seer));
            if (Encoding.UTF8.GetByteCount(text) <= MaxBytes) return text;
        }
        Logger.Warn($"役職の一覧が長くて入りません ({lines.Count} 人)", "GuestSummary");
        return head + balance;
    }

    private static string Block(int level, int newlines, float left)
    {
        float last = -newlines * NameLineHeight;
        var sb = new StringBuilder();
        sb.Append("<line-height=").Append(Num(Row)).Append("><align=left><size=1.1><voffset=").Append(Num(Top - last + Row)).Append("><indent=-").Append(Num(left)).Append('>');
        bool titled = level <= 4;
        if (titled) sb.Append("\n<#fff>").Append(GetString("RoleSummaryText"));
        float name = lines.Max(l => WidthOf(l.Name)) + 2f, task = lines.Max(l => WidthOf(l.Task)) + 0.6f, vital = lines.Max(l => WidthOf(l.Vital)) + 0.6f;
        string Column(float chars) => $"<pos=-{Num(left - chars * CharWidth)}>";
        foreach (var l in lines)
        {
            sb.Append('\n');
            if (level == 0)
            {
                sb.Append(l.Won ? "<#fd0>★" : "　").Append(l.NameColor).Append(l.Name)
                  .Append(Column(name)).Append("<#ff8>").Append(l.Task)
                  .Append(Column(name + task)).Append("<#fff>").Append(l.Vital)
                  .Append(Column(name + task + vital)).Append(l.RoleColor).Append(l.Role);
                continue;
            }
            bool colored = level <= 2;
            sb.Append(colored ? l.NameColor : l.RoleColor).Append(l.Won ? "★" : "　");
            sb.Append(Cut(l.Name, level <= 4 ? 10 : level == 5 ? 5 : 4));
            if (level <= 3 && l.Task != "") sb.Append(colored ? " <#ff8>" : " ").Append(colored ? l.Task : l.Task.Trim('(', ')'));
            if (level <= 1 || !l.Alive) sb.Append(colored ? " <#fff>" : " ").Append(l.Vital);
            sb.Append(' ');
            if (colored) sb.Append(l.RoleColor);
            sb.Append(level <= 1 ? l.Role : level <= 5 ? l.RoleShort : Cut(l.RoleShort, 6));
        }
        sb.Append("\n</indent></size><voffset=").Append(Num(BottomLine - last + Row * (lines.Count + (titled ? 2 : 1)))).Append("><alpha=#00>.");
        return sb.ToString();
    }
}
