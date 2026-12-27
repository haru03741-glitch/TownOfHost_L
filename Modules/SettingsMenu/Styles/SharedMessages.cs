// 文の形は https://github.com/hamodayo/TownOfHost-hamo と https://github.com/KYMario/TownOfHost-K (どちらも GPL-3.0) の
// Utils.SendMessage・RoleDescription・UtilsOption・UtilsLog に合わせている
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TownOfHostL.Roles.Core;
using TownOfHostL.SettingsUI;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>TOH-K と hamo で同じ形の、システムメッセージの見た目</summary>
internal abstract class SharedMessages : MessageStyle
{
    /// <summary>役職の一覧で、1 行に並べる数</summary>
    protected abstract int PerRow { get; }

    public override string Header(TabGroup tab)
    {
        var (name, color) = tab switch
        {
            TabGroup.ImpostorRoles => ("Impostors", "#ff1919"),
            TabGroup.MadmateRoles => ("MadMates", "#ff7f50"),
            TabGroup.CrewmateRoles => ("CrewMates", "#132ed2"),
            TabGroup.NeutralRoles => ("Neutrals", "#808080"),
            TabGroup.UnitRoles => ("Combinations", "#f7c114"),
            TabGroup.GhostRoles => ("Ghosts", "#8989d9"),
            _ => ("Add-Ons", "#ee82ee"),
        };
        int count = Options.CustomRoleCounts.Keys.Where(r => r.IsEnable() && RoleOrder.TabOf(r) == tab).Sum(r => r.GetCount());
        return $"<color={color}><b>☆{name}</b>({count})</color>";
    }

    public override string RoleName(CustomRoles role)
    {
        string mark = role.IsAddOn() || role.IsOtherAddOn() ? "Ⓐ" : role.IsImpostor() ? "Ⓘ" : role.IsMadmate() ? "Ⓜ" : role.IsNeutral() ? "Ⓝ" : role.GetCustomRoleTypes() == CustomRoleTypes.Unit ? "Ⓞ" : "Ⓒ";
        return $"<{Utils.GetRoleColorCode(role)}>{mark}{Utils.GetRoleName(role)}</color>";
    }

    public override string RoleRows(IEnumerable<CustomRoles> roles)
        => string.Join("\n", roles.Chunk(PerRow).Select(pair => string.Join("　", pair.Select(r => $"{RoleName(r)}:{(r.GetChance() == 100 ? r.GetCount().ToString() : $"{r.GetChance()}%x{r.GetCount()}")}"))));

    public override void SendRoleCard(CustomRoles role, string name, string intro, string infoLong, string settings, byte to, string title)
    {
        const string body = "<size=57%>", small = "<size=50%><line-height=1.4pic>";
        var sb = new StringBuilder();
        sb.Append($"<{Utils.GetRoleColorCode(role)}><b><size=150%>{name}</size>\n");
        if (!string.IsNullOrEmpty(intro)) sb.Append($"<size=90%>{intro.Trim()}</size>\n");
        sb.Append("</b></color><size=65%>");
        sb.Append($"{GetString("Team")}:{Utils.RoleTeamText(role).RemoveHtmlTags()}    {GetString("Count")}:{Utils.RoleCountText(role).RemoveHtmlTags()}    {GetString("Basis")}:{Utils.RoleBaseText(role).RemoveHtmlTags()}\n");
        var from = RoleFrom.GetText(role);
        if (!string.IsNullOrEmpty(from)) sb.Append(from).Append('\n');
        if (RoleSet.PackLine(role) is { Length: > 0 } packs) sb.Append(packs).Append('\n');
        sb.Append("</size><size=30%>\n</size>").Append(body).Append(infoLong.Trim());
        settings = settings.RemoveColorTags().Trim();
        if (title.Length == 0) title = DefaultTitle;
        if (settings.Length == 0) { Utils.SendMessageAutoSplit(sb.ToString(), true, title, to, body); return; }
        var whole = $"{sb}\n</size>{small}\n{settings}";
        if (Utils.FitsWith(title, whole)) { Utils.SendMessageAutoSplit(whole, true, title, to, small); return; }
        Utils.SendMessageAutoSplit(sb.ToString(), true, title, to, body);
        Utils.SendMessageAutoSplit(small + settings, false, "", to, small);
    }

    public override void SendLastResult(byte to)
    {
        const string rows = "<size=65%>";
        var sb = new StringBuilder("<align=\"center\">");
        sb.Append(GetString("LastResult")).Append(string.Format(GetString("LastResult.GameCount"), GameLog.GameCount)).Append('\n');
        sb.Append("<size=80%>").Append(SetEverythingUpPatch.LastWinsText.RemoveSizeTags().Trim().Color(((CustomRoles)CustomWinnerHolder.WinnerTeam).GetRoleInfo()?.RoleColor ?? Palette.DisabledGrey)).Append("</size></align>\n").Append(rows);
        foreach (var id in Main.winnerList) sb.Append("\n★ ").Append(Utils.SummaryTexts(id, true));
        foreach (var id in PlayerState.AllPlayerStates.Keys.Where(id => !Main.winnerList.Contains(id))) sb.Append("\n　 ").Append(Utils.SummaryTexts(id, true));
        var (done, all) = LastTasks;
        sb.Append("\n   ~~~~~~~~~~~~~~~~~~~~~~~~~~~~~\n").Append(string.Format(GetString("Result.Task"), $"{done}/{all}"));
        Utils.SendMessageAutoSplit(sb.ToString(), true, DefaultTitle, to, rows);
    }
}
