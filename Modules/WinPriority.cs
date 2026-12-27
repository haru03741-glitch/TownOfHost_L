using System.Collections.Generic;
using System.Linq;
using System.Text;

using TownOfHostL.Roles.Core;

using static TownOfHostL.Translator;

namespace TownOfHostL;

/// <summary>
/// 第三陣営の勝利優先度。同じ時に複数の陣営が勝った時、大きい方が単独で勝ち、同じなら一緒に勝つ。
/// クルー・インポスターは -1 (どの第三陣営よりも低い)。
/// 他の陣営の勝ちに乗るだけの役 (追加勝利) も優先度を持ち、勝った陣営の優先度がそれ以下の時だけ乗れる
/// (どれも 0 のままなら、今までどおりどの勝ちにも乗る)。
/// </summary>
public static class WinPriority
{
    /// <summary>勝ちに乗るだけで、自分の陣営として勝つことの無い役 (/wp で分けて出す)</summary>
    private static readonly HashSet<CustomRoles> RideOnly =
    [
        CustomRoles.Opportunist, CustomRoles.Pursuer, CustomRoles.SchrodingerCat, CustomRoles.SchrodingerCatKiller,
        CustomRoles.ShiftApprove, CustomRoles.Freeter, CustomRoles.Ogre, CustomRoles.Totocalcio, CustomRoles.StrayCat,
        CustomRoles.Autocrat, CustomRoles.BakeCat, CustomRoles.Banker, CustomRoles.Chameleon, CustomRoles.Connector, CustomRoles.Cupid,
        CustomRoles.Duelist, CustomRoles.Fool, CustomRoles.LifeSaver, CustomRoles.Obolus, CustomRoles.Pharaoh,
    ];

    /// <summary>役職の設定を作った後に呼ぶ。第三陣営で、まだ優先度の設定が無ければ作る</summary>
    public static void EnsureOption(SimpleRoleInfo info)
    {
        if (info == null || info.CustomRoleType != CustomRoleTypes.Neutral) return;
        if (SoloWinOption.AllData.ContainsKey(info.RoleName)) return;
        if (!IsListed(info)) return;
        SoloWinOption.Create(info);
    }

    /// <summary>設定の画面に出る役 (他の役から生まれる式神・スタンドなどは、出現率の設定が隠れている)</summary>
    private static bool IsListed(SimpleRoleInfo info)
        => !info.RoleName.IsDontShowOptionRole()
        && Options.CustomRoleSpawnChances.TryGetValue(info.RoleName, out var spawn) && !spawn.IsHidden;

    /// <summary>
    /// 勝者のチームの優先度。人数で勝つ陣営 (ジャッカルなど) は、陣営の中で有効な役の設定のうち大きい物。
    /// 設定の無いチーム (クルー・インポスターなど) は -1
    /// </summary>
    public static int Of(CustomWinner winner)
    {
        var role = (CustomRoles)winner;
        var best = SoloWinOption.AllData.TryGetValue(role, out var own) ? own.OptionWin.GetInt() : -1;
        foreach (var info in CustomRoleManager.AllRolesInfo.Values)
        {
            var faction = info.KillingFaction;
            if (faction == null || faction.Winner != winner) continue;
            foreach (var member in faction.WinnerRoles.Append(info.RoleName))
            {
                if (!member.IsEnable() || !SoloWinOption.AllData.TryGetValue(member, out var opt)) continue;
                if (opt.OptionWin.GetInt() > best) best = opt.OptionWin.GetInt();
            }
        }
        return best;
    }

    /// <summary>
    /// 勝ちに乗る役 (追加勝利) が、今の勝者に乗れるか。役の優先度が今の勝者の優先度より小さければ乗れない。
    /// 設定の無い役 (第三陣営でない属性の勝ちなど) はいつも乗れる
    /// </summary>
    public static bool CanRide(CustomRoles role)
        => !SoloWinOption.AllData.TryGetValue(role, out var d) || d.OptionWin.GetInt() >= CustomWinnerHolder.WinPriority;

    /// <summary>役職の優先度。設定が無ければ -1</summary>
    public static int OfRole(CustomRoles role)
        => SoloWinOption.AllData.TryGetValue(role, out var d) ? d.OptionWin.GetInt() : -1;

    /// <summary>/wp : 有効な第三陣営の勝利優先度を大きい順に出す。/wp all で無効な役も含める</summary>
    public static void Command(ChatCommandContext c, byte sendTo)
    {
        if (Options.HideGameSettings.GetBool() && sendTo != byte.MaxValue)
        {
            Utils.SendMessageAutoSplit(GetString("Message.HideGameSettings"), true, sendTo: sendTo);
            return;
        }
        var all = c.Args.Skip(1).Any(a => a is "all" or "a" or "全部" or "全");
        var neutrals = CustomRoleManager.AllRolesInfo.Values
            .Where(i => i.CustomRoleType == CustomRoleTypes.Neutral && IsListed(i))
            .Where(i => RoleSet.Has(i.RoleName) && (all || i.RoleName.IsEnable()))
            .ToArray();

        var sb = new StringBuilder();
        sb.Append(GetString("WinPriority.Head")).Append('\n');
        var ranked = neutrals.Where(i => SoloWinOption.AllData.ContainsKey(i.RoleName) && !RideOnly.Contains(i.RoleName))
            .OrderByDescending(i => OfRole(i.RoleName)).ThenBy(i => i.ConfigId).ToArray();
        if (ranked.Length == 0) sb.Append(GetString(all ? "WinPriority.None" : "WinPriority.NoneEnabled")).Append('\n');
        int? last = null;
        foreach (var info in ranked)
        {
            var p = OfRole(info.RoleName);
            var num = last == p ? "　　" : $"<b>{p,2}</b>";
            last = p;
            sb.Append(num).Append("　").Append(Utils.ColorString(Utils.GetRoleColor(info.RoleName), Utils.GetRoleName(info.RoleName))).Append('\n');
        }
        sb.Append(GetString("WinPriority.Base")).Append('\n');
        var riders = neutrals.Where(i => RideOnly.Contains(i.RoleName)).ToArray();
        if (riders.Length > 0)
        {
            sb.Append(GetString("WinPriority.Riders"))
              .Append(string.Join("・", riders.OrderByDescending(i => OfRole(i.RoleName)).Select(i => $"{Utils.ColorString(Utils.GetRoleColor(i.RoleName), Utils.GetRoleName(i.RoleName))} <b>{System.Math.Max(0, OfRole(i.RoleName))}</b>")))
              .Append('\n');
        }
        sb.Append(GetString("WinPriority.Foot"));
        Utils.SendMessageAutoSplit(sb.ToString(), true, GetString("WinPriority.Title"), sendTo);
    }
}
