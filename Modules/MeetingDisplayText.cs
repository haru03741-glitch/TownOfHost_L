// 会議の画面の左上に日数と会議の理由を出す見せ方は、TownOfHost-K を参考にした
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Impostor;
using TownOfHostL.Roles.Madmate;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 会議の画面の左上に、日数・会議の理由・役職の知らせを出す。
/// MOD なしのクライアントには会議の画面に文字を足せないので、左上の名札 (生きている人のうち PlayerId が最も小さい人) の
/// 名前に書いて、名札の上の空きへ持ち上げる
/// </summary>
public static class MeetingDisplayText
{
    // 名前の文字の大きさに対する高さ。名札の上の空き (会議の題の左) に 4 行まで入る
    private const float BottomLine = 2.1f;
    private const float LineStep = 0.75f;
    private const int MaxLines = 4;
    private const string Size = "<size=65%>";

    private static List<string> Lines()
    {
        var lines = new List<string>();
        string reason = Reason();
        string day = string.Format(GetString("MDisplay.Day"), MeetingStates.Day).Color(Palette.Orange);
        // 名札の幅で折り返すと行が重なるので、長くなりうる会議の名前や知らせは 1 行ずつ分ける
        if (reason == "") lines.Add(day);
        else if (ReportDeadBodyPatch.BannerInfo == null) lines.Add($"{day}  {reason}");
        else { lines.Add(day); lines.Add(reason); }

        void Add(string text)
        {
            text = text?.Trim('\r', '\n');
            if (!string.IsNullOrEmpty(text)) lines.Add(text);
        }
        Add(Bakery.AddMeetingDisplay().Item1);
        Add(EvilIgnition.AddMeetingDisplay().Item1);
        Add(Nimrod.AddMeetingDisplay().Item1);
        Add(MadNimrod.AddMeetingDisplay().Item1);
        Add(Revenge());
        return lines;
    }

    private static string Reason()
    {
        // 会議の名前 (初手強制会議など)
        if (ReportDeadBodyPatch.BannerInfo is { } banner) return GetString(banner.info).Color(StringHelper.CodeColor(banner.color));
        var dead = ReportDeadBodyPatch.ReportTarget;
        if (dead == null) return GetString("MDisplay.Button").Color(UnityEngine.Color.white);
        if (ReportDeadBodyPatch.SpecialMeeting) return "";
        var colorText = Palette.GetColorName(dead.DefaultOutfit.ColorId).Color(dead.Color);
        return $"<color=#ffffff>{string.Format(GetString("MDisplay.ReportBody"), colorText)}</color>";
    }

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

    /// <summary>左上の名札の名前に、左上の文を足す</summary>
    public static string AddTo(string name)
    {
        var lines = Lines();
        // 名前が数行 (役職の行など) の時は、1 行目の高さが名札の真ん中から離れているので、その分を差し引く
        int rows = 1;
        foreach (var c in name.Trim('\r', '\n')) if (c == '\n') rows++;
        float lift = BottomLine - 0.5f * (rows - 1);

        var sb = new StringBuilder("<line-height=0>");
        int count = System.Math.Min(lines.Count, MaxLines);
        for (int i = 0; i < count; i++)
            sb.Append("<voffset=").Append(Em(lift + LineStep * (count - 1 - i))).Append('>').Append(Size).Append(lines[i]).Append("</size></voffset>\n");
        sb.Append("</line-height>").Append(name);
        // 下にも同じ高さを足して、名前が名札の真ん中から下がらないようにする
        sb.Append("<line-height=0>\n<voffset=").Append(Em(-(lift + LineStep * (count - 1)))).Append('>').Append(Size).Append("ㅤ</size></voffset></line-height>");
        return sb.ToString();
    }
    private static string Em(float value) => value.ToString("0.##", CultureInfo.InvariantCulture) + "em";

    /// <summary>左上の名札の人 (本編は生きている人を PlayerId の順に上から並べる)</summary>
    public static PlayerControl TopPlate()
    {
        PlayerControl top = null;
        foreach (var p in Main.AllAlivePlayerControls)
            if (top == null || p.PlayerId < top.PlayerId) top = p;
        return top;
    }
}
