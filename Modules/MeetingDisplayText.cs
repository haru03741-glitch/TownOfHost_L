// 会議の画面の左上に日数と会議の理由を出す。並べ方は TownOfHost-K と End K not を参考にしたが、
// 見た目 (オレンジの Day.N・★ と下線) は似ないよう TOH_L の形 (水色の「◇ N日目」・■ の印) にしている。
// hamo の画面パックを入れて「会議の画面」を ON にした時だけ、hamo と同じ形 (Day.N・★ と下線) で出す
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Impostor;
using TownOfHostL.Roles.Madmate;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class MeetingDisplayText
{
    private const float BottomLine = 2.35f;
    private static (int day, int size, float step) Scale(int lines)
        => lines <= 2 ? (85, 100, 1.1f) : lines == 3 ? (70, 80, 0.85f) : (60, 65, 0.7f);
    private const int MaxLines = 4;
    private const float FitChars = 9f;
    public static int FitSize(string line, int size)
    {
        float width = 0f;
        foreach (var c in line.RemoveHtmlTags()) width += c < 0x2000 ? 0.6f : 1f;
        return width * size <= FitChars * 100f ? size : (int)(FitChars * 100f / width);
    }

    private static bool Hamo => Main.SettingsStyle?.Value == Packs.UIHM && Packs.UiOn(Packs.UIHM);

    private static List<string> Lines()
    {
        var lines = new List<string>();
        string reason = Reason();
        string day = Hamo ? $"<#fc9003>Day.{MeetingStates.Day}</color>" : $"<color={DayColor}>{string.Format(GetString("MDisplay.Day"), MeetingStates.Day)}</color>";
        int bakeries = Main.AllAlivePlayerControls.Count(p => p.Is(CustomRoles.Bakery));
        if (bakeries > 0)
            day += $" <color={Utils.GetRoleColorCode(CustomRoles.Bakery)}>§</color>" + (bakeries > 1 ? $"<color=#ffffff>×{bakeries}</color>" : "");
        lines.Add(day);
        if (reason != "") lines.Add(Hamo ? $"<u>{reason}</u>" : reason);

        void Add(string text)
        {
            text = text?.Trim('\r', '\n');
            if (!string.IsNullOrEmpty(text)) lines.Add(text);
        }
        Add(EvilIgnition.AddMeetingDisplay().Item1);
        Add(Revenge());
        if (Hamo) Add($"<color=#999900>{GetString("MDisplay.GuessInfo")}</color>");
        return lines;
    }
    private const string DayColor = "#8fdcff";
    private static string Mark(UnityEngine.Color color) => Utils.ColorString(color, Hamo ? "★" : "■") + (Hamo ? "" : " ");

    private static string Reason()
    {
        if (ReportDeadBodyPatch.BannerInfo is { } banner)
            return $"{Mark(StringHelper.CodeColor(banner.color))}{GetString(banner.info).Color(StringHelper.CodeColor(banner.color))}";
        var dead = ReportDeadBodyPatch.ReportTarget;
        var nimrod = Nimrod.AddMeetingDisplay().Item1;
        if (nimrod == "") nimrod = MadNimrod.AddMeetingDisplay().Item1;
        if (nimrod != "") return $"{Mark(Utils.GetRoleColor(CustomRoles.Nimrod))}{nimrod.Trim().Color(Utils.GetRoleColor(CustomRoles.Nimrod))}";
        string body;
        if (dead == null) body = GetString("MDisplay.Button");
        else if (ReportDeadBodyPatch.SpecialMeeting) return "";
        else
        {
            string name = Options.GetNameChangeModes() == NameChange.Color ? Palette.GetColorName(dead.DefaultOutfit.ColorId) : dead.PlainName() ?? "";
            if (name.Length > MaxNameLength) name = name[..MaxNameLength] + "…";
            UnityEngine.Color color = Main.PlayerColors.TryGetValue(dead.PlayerId, out var c) ? c : UnityEngine.Color.white;
            body = string.Format(GetString("MDisplay.ReportBody"), Utils.ColorString(color, name));
        }
        var reporter = ReportDeadBodyPatch.reporter;
        UnityEngine.Color star = reporter != null && Main.PlayerColors.TryGetValue(reporter.PlayerId, out var rc) ? rc : UnityEngine.Color.white;
        return $"{Mark(star)}<color=#ffffff>{body}</color>";
    }
    private const int MaxNameLength = 10;

    private static string Revenge()
    {
        if (!Options.ShowRevengeTarget.GetBool() || MeetingHudPatch.RevengeTargetPlayer.Count == 0) return "";
        string text;
        if (MeetingHudPatch.RevengeTargetPlayer.Count >= 2) text = GetString("MDisplay.RevengeMultiple");
        else
        {
            var (exiled, target) = MeetingHudPatch.RevengeTargetPlayer[0];
            text = $"{Palette.GetColorName(target.DefaultOutfit.ColorId).Color(target.Color)}<={Palette.GetColorName(exiled.DefaultOutfit.ColorId).Color(exiled.Color)}";
        }
        return $"<color=#ffffff>{GetString("MDisplay.RevengeHeader")}: {text}</color>";
    }

    public static string AddTo(string name)
    {
        var lines = Lines();
        int rows = 1;
        foreach (var c in name.Trim('\r', '\n')) if (c == '\n') rows++;
        float lift = BottomLine - 0.5f * (rows - 1);

        var sb = new StringBuilder("<line-height=0>");
        int count = System.Math.Min(lines.Count, MaxLines);
        var (daySize, size, step) = Scale(count);
        if (Hamo) daySize = size;
        int SizeOf(int i) => i == 0 ? daySize : Hamo && i == lines.Count - 1 ? size * 6 / 10 : size;
        for (int i = 0; i < count; i++)
            sb.Append("<voffset=").Append(Em(lift + step * (count - 1 - i))).Append("><size=").Append(FitSize(lines[i], SizeOf(i))).Append("%>").Append(lines[i]).Append("</size></voffset>\n");
        sb.Append("</line-height>").Append(name);
        sb.Append("<line-height=0>\n<voffset=").Append(Em(-(lift + step * (count - 1)))).Append("><size=").Append(size).Append("%>ㅤ</size></voffset></line-height>");
        return sb.ToString();
    }
    private static string Em(float value) => value.ToString("0.##", CultureInfo.InvariantCulture) + "em";

    public static PlayerControl TopPlate()
    {
        PlayerControl top = null;
        foreach (var p in Main.AllAlivePlayerControls)
            if (top == null || p.PlayerId < top.PlayerId) top = p;
        return top;
    }
}
