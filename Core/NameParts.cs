using System.Text;
using UnityEngine;

using TownOfHostL;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Impostor;
using TownOfHostL.Roles.Neutral;

using TownOfHostL.Core.Modes;
using TownOfHostL.Roles.AddOns;

namespace TownOfHostL.Core;

/// <summary>
/// 名前の表示の部品 (マーク・サフィックス・下段・死因・カモフラで隠すか) を組み立てる。
/// 客へ送る名前 (Utils.NotifyRoles)・ホストの画面の名前 (FixedUpdatePatch)・ホストの会議画面 (MeetingHudPatch) が同じ部品を使う。
/// ここでは送らず、画面にも書かない。並べ方と書き込み先は呼ぶ側が決める。
/// seen を null で渡すのは「seer 自身の名前」を意味する (役職のフックにもそのまま null を渡す)。
/// </summary>
public static class NameParts
{
    public static StringBuilder AppendMark(StringBuilder sb, PlayerControl seer, PlayerControl seen, bool isMeeting)
    {
        sb.Append(seer.GetRoleClass()?.GetMark(seer, seen, isMeeting));
        sb.Append(CustomRoleManager.GetMarkOthers(seer, seen, isMeeting));
        sb.Append(Lovers.GetMark(seer, seen));
        sb.Append(LoverPair.GetMark(seer, seen));
        return sb;
    }
    /// <summary>自分の名前に付けるマーク。通報できなかった時の印を足す</summary>
    public static StringBuilder AppendSelfMark(StringBuilder sb, PlayerControl seer, bool isMeeting)
    {
        AppendMark(sb, seer, null, isMeeting);
        return AppendReportMark(sb, seer);
    }
    /// <summary>通報できなかった直後の印 (自分の名前にだけ付ける)</summary>
    public static StringBuilder AppendReportMark(StringBuilder sb, PlayerControl seer)
    {
        if (ReportDeadBodyPatch.DontReportMarkList.Contains(seer.PlayerId))
            sb.Append(Utils.ColorString(Palette.Orange, "◀×"));
        return sb;
    }

    /// <summary>
    /// 名前の次の行に付けるサフィックス。属性のサフィックスと死体の矢印は自分の名前にしか出ない。
    /// </summary>
    public static StringBuilder AppendSuffix(StringBuilder sb, PlayerControl seer, PlayerControl seen, bool isMeeting)
    {
        sb.Append(seer.GetRoleClass()?.GetSuffix(seer, seen, isMeeting));
        sb.Append(CustomRoleManager.GetSuffixOthers(seer, seen, isMeeting));
        foreach (var subRole in seer.GetCustomSubRoles())
        {
            var getSuffix = AddOnList.Get(subRole)?.GetSuffix;
            if (getSuffix != null) sb.Append(getSuffix(seer, seen, isMeeting));
        }
        if (isMeeting && (seen == null || NativeObject.Same(seer, seen))) sb.Append(RandomSpawn.NextRoomText(seer.PlayerId));
        if (!isMeeting)
        {
            sb.Append(TargetDeadArrow.GetDeadBodiesArrow(seer, seen ?? seer));
            if (seen == null || NativeObject.Same(seer, seen)) AppendOwnNotice(sb, seer);
        }
        return sb;
    }
    /// <summary>
    /// 自分の名前の下に出す知らせ (追放者の陣営・役職の説明)。名前と入れ替えずに、必ず名前を残して下の行に足す。
    /// 名前を入れ替えると、会議の名札・チャット・結果画面など名前を読む画面すべてに文が出る
    /// </summary>
    private static void AppendOwnNotice(StringBuilder sb, PlayerControl seer)
    {
        if (PlayerTraits.LearnsExiledTeam(seer)) AppendLine(sb, Sending.ExiledTeamText());
        // ホストの画面には役職の説明が HUD に出るので、「役職説明を非ホストにも表示する」はホストには足さない
        if (ModeCatalog.IsCatchCat || (!seer.AmOwner && MeetingStates.FirstMeeting && Options.ChangeNameToRoleInfo.GetBool()))
            AppendLine(sb, Utils.ColorString(seer.GetRoleColor(), seer.GetRoleInfo()));
    }
    /// <summary>
    /// 1 つの文を 1 行として足す。前後の改行を落とし、閉じていない文字の大きさの指定は閉じる
    /// (前の文と 1 行につながったり、空の行が挟まったり、大きさが次の行まで続いたりしないように)
    /// </summary>
    public static void AppendLine(StringBuilder sb, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        text = text.Trim('\r', '\n');
        if (text.Length == 0) return;
        if (sb.Length > 0) sb.Append("\r\n");
        sb.Append(text);
        for (int open = Count(text, "<size=") - Count(text, "</size>"); open > 0; open--) sb.Append("</size>");
    }
    private static int Count(string text, string part)
    {
        int count = 0;
        for (int at = text.IndexOf(part, System.StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, System.StringComparison.Ordinal)) count++;
        return count;
    }
    /// <summary>他人 (またはホストの画面での自分) の名前の下に並べる物。役職に関わらない下段の後にサフィックス</summary>
    public static StringBuilder AppendSeenSuffix(StringBuilder sb, PlayerControl seer, PlayerControl seen, bool isMeeting)
    {
        AppendLine(sb, CustomRoleManager.GetLowerTextOthers(seer, seen, isMeeting));
        int lower = sb.Length;
        AppendSuffix(sb, seer, seen, isMeeting);
        // 下段の文と矢印などを 1 行につなげない
        if (lower > 0 && sb.Length > lower && sb[lower] is not ('\r' or '\n')) sb.Insert(lower, "\r\n");
        return sb;
    }
    /// <summary>客へ送る自分の名前の最下段 (ホストは HUD に出すので使わない)</summary>
    public static StringBuilder AppendSelfLower(StringBuilder sb, PlayerControl seer, bool isMeeting)
    {
        AppendLine(sb, VentEnterTask.GetLowerText(seer, isForMeeting: isMeeting));
        AppendLine(sb, HamoMeeting.LowerText(seer, isMeeting));
        AppendLine(sb, seer.GetRoleClass()?.GetLowerText(seer, isForMeeting: isMeeting));
        AppendLine(sb, CustomRoleManager.GetLowerTextOthers(seer, isForMeeting: isMeeting));
        return sb;
    }

    /// <summary>seer に seen の死因が見えるなら「(死因)」、見えなければ空</summary>
    public static string DeathReason(PlayerControl seer, PlayerControl seen)
        => seer.KnowDeathReason(seen)
            ? (HamoGhost.SeesKillerColor(seer)
                ? $"({Utils.GetVitalText(seen.PlayerId, true)})"
                : $"({Utils.ColorString(Utils.GetRoleColor(CustomRoles.Doctor), Utils.GetVitalText(seen.PlayerId))})")
            : "";

    /// <summary>
    /// 他人の名前をカモフラで隠すか。会議中は隠さない。
    /// 隠し方 (文字の大きさを 0 にする書き方) は書き込み先で違うので、呼ぶ側が決める。
    /// </summary>
    public static bool HideSeenName(bool isMeeting)
    {
        if (isMeeting) return false;
        if (SuddenDeath.HidesNames) return true;
        if (Utils.IsActive(SystemTypes.Comms) && Options.CommsCamouflage.GetBool() && !Options.IsSyncColorMode) return true;
        return false;
    }

    /// <summary>
    /// 見る人に関わらず、全員の 2 周目 (他人の名前) を組み立て直す状況か。NotifyRoles 1 回につき 1 回だけ見る。
    /// </summary>
    public static bool EveryoneNeedsSeenNames()
    {
        if ((Utils.IsActive(SystemTypes.Comms) && Options.CommsCamouflage.GetBool())
            || ModeCatalog.IsCatchCat
            || Options.GetNameChangeModes() == NameChange.Crew
            || PortedRole.AnyTemporaryName) return true;
        foreach (var needs in CustomRoleManager.EveryoneNeedsSeenNamesOthers)
            if (needs()) return true;
        return false;
    }

    /// <summary>seer が他人の名前を見る必要があるか (役職の宣言と、役職に関わらない状態)</summary>
    public static bool NeedsSeenNames(PlayerControl seer)
        => seer.Data.IsDead || !seer.IsAlive()   // 追放の画面の間は Data.IsDead が全員生存に書き換わっている
            || seer.GetCustomRole().IsImpostor()
            || PlayerState.GetByPlayerId(seer.PlayerId)?.TargetColorData.Count > 0
            || seer.IsCountedNeutralKiller()
            || seer.GetRoleClass()?.NeedsSeenNames == true
            || PlayerTraits.NeedsSeenNames(seer)
            || PlayerTraits.SeesDeathReason(seer)
            || HamoMadmate.SeesImpostors(seer)
            || VentEnterTask.HaveTask(seer)
            || GuessCommand.NeedsNumbers(seer);

    /// <summary>役職の代わりに見せる陣営の名前 (占い・霊媒の「陣営だけ分かる」設定)。マッドはインポスター陣営に数える</summary>
    public static string TeamText(PlayerControl seen)
    {
        var role = seen.GetCustomRole();
        if (role.IsImpostor() || role.IsMadmate())
            return Translator.GetString("TeamImpostor").Color(Palette.ImpostorRed);
        if (role.IsNeutral())
            return Translator.GetString("Neutral").Color(Palette.Orange);
        return Translator.GetString("TeamCrewmate").Color(Palette.CrewmateBlue);
    }
}
