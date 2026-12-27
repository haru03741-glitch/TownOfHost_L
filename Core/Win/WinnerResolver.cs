using System;
using System.Linq;

using TownOfHostL.Roles.AddOns;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Core.Win;

/// <summary>
/// 試合の終わりが決まった後に、誰が勝つかを決める。
/// 段の順: 基本の勝者 → 単独勝利の上書き → 勝者が空なら詰め直し → 追加勝利 → 後から決める勝ち方 → 確定敗北。
/// 全滅 (None) と廃村 (Draw) では基本の勝者より後の段を飛ばす。
/// 役職の勝ち方は役職のクラス (ISoloWinner・IAdditionalWinner・IAdditionalWinGranter・ILateWinner・WinsWithBaseTeam)、
/// 属性の勝ち方は AddOnInfo.Win と印 (NoTeamWin・NeverWins) で宣言し、ここでは役職の名前を並べない。
/// </summary>
public static class WinnerResolver
{
    public sealed class Context
    {
        public readonly CustomWinner Original;
        /// <summary>後から決める勝ち方 (妖狐など) が書き換えることがある</summary>
        public GameOverReason Reason;
        public bool Overridden;
        public Context(CustomWinner original, GameOverReason reason)
        {
            Original = original;
            Reason = reason;
        }
    }

    private static readonly SoloWinTier[] SoloWinTiers = (SoloWinTier[])Enum.GetValues(typeof(SoloWinTier));

    /// <returns>終わり方 (役職が書き換えた時はその値)</returns>
    public static GameOverReason Resolve(GameOverReason reason)
    {
        Roles.AddOns.Hamo.AmnesiaAddOn.Suspended = true;
        var ctx = new Context(CustomWinnerHolder.WinnerTeam, reason);

        AddBaseTeamWinners(ctx);
        if (ctx.Original is CustomWinner.Draw or CustomWinner.None) return ctx.Reason;

        foreach (var tier in SoloWinTiers) ApplySoloWins(ctx, tier);

        // 上書きが無く、勝者のチームはそのままで、誰も入っていない時だけ詰め直す
        if (!ctx.Overridden && CustomWinnerHolder.WinnerTeam == ctx.Original && CustomWinnerHolder.WinnerIds.Count == 0)
            AddBaseTeamWinners(ctx);

        // 役職が宣言した単独勝利・乗っ取り (WinTakeOverStage.AfterSoloWins)
        WinTakeOvers.RunAfterSoloWins(ref ctx.Reason, ctx.Original);
        // 公証人に公証された人の単独勝利・乗っ取りは無効 (もとのクルー・インポスターの勝ちに戻す)
        TownOfHostL.Roles.Crewmate.Notary.TryRestoreBaseWin(ctx.Original);

        return ResolveAdditional(ctx.Reason);
    }

    /// <summary>
    /// 勝者の陣営が決まった後の段 (追加勝利 → 後から決める勝ち方 → 確定敗北 → 役職ごとの処理)。
    /// 役職がその場で試合を終わらせる勝ち (ワーカホリックなど) は、単独勝利の上書きを受けずにここだけを通す
    /// </summary>
    public static GameOverReason ResolveAdditional(GameOverReason reason)
    {
        Roles.AddOns.Hamo.AmnesiaAddOn.Suspended = true;
        // 1 人分の例外で、残りの人の追加勝利や後の NeverWins の除外を飛ばさない
        foreach (var pc in Main.AllPlayerControls)
        {
            try { AddAdditionalWinners(pc); }
            catch (Exception ex) { Logger.Exception(ex, "AddAdditionalWinners"); }
        }
        // 抜けた人の役職も拾うので、部屋にいる人ではなく役職の一覧から回す
        foreach (var role in CustomRoleManager.AllActiveRoles.Values.ToArray())
        {
            if (role is not IAdditionalWinGranter granter) continue;
            try { granter.GrantAdditionalWins(); }
            catch (Exception ex) { Logger.Exception(ex, "GrantAdditionalWins"); }
        }

        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.GetRoleClass() is not ILateWinner lateWinner) continue;
            try { lateWinner.CheckLateWin(); }
            catch (Exception ex) { Logger.Exception(ex, "CheckLateWin"); }
        }

        foreach (var pc in Main.AllPlayerControls)
        {
            if (!PlayerTraits.NeverWins(pc)) continue;
            CustomWinnerHolder.WinnerIds.Remove(pc.PlayerId);
            CustomWinnerHolder.CantWinPlayerIds.Add(pc.PlayerId);
        }

        foreach (var pc in Main.AllPlayerControls)
        {
            try { pc.GetRoleClass()?.CheckWinner(reason); }
            catch (Exception ex) { Logger.Exception(ex, "CheckWinner"); }
        }
        try { Roles.Ghost.GhostRoles.CheckWin(); }
        catch (Exception ex) { Logger.Exception(ex, "GhostRoles.CheckWin"); }
        Roles.AddOns.Common.LoverPair.AddBeloved();
        Roles.AddOns.Hamo.HamoAddOns.CheckWin(reason);
        // 支配者の「全員空気」「全員勝利」は、ほかの勝ち負けが全部決まった後に当てる
        Roles.Neutral.Ruler.ApplyGameEndRules();
        return reason;
    }

    /// <summary>クルー勝利・インポスター勝利の時に、その陣営の人を勝者に入れる。</summary>
    private static void AddBaseTeamWinners(Context ctx)
    {
        var team = ctx.Original;
        // サドンデスは残った人 (かチーム) だけの勝ち。足りない役職を埋めたインポスターが残っても、同じ陣営の人は入れない
        if (SuddenDeath.Active) return;
        // 役職が宣言した乗っ取り (WinTakeOverStage.BaseTeamWin)。奪った時は勝者がその役職に置き換わっている
        if (team is CustomWinner.Crewmate or CustomWinner.Impostor && WinTakeOvers.RunBaseTeamWin(ref ctx.Reason, team)) return;
        switch (team)
        {
            case CustomWinner.Crewmate:
                // 切断した人も入れる
                foreach (var pc in PlayerControl.AllPlayerControls)
                {
                    if (pc.Is(CustomRoleTypes.Crewmate) && PlayerTraits.WinsWithBaseTeam(pc))
                        CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
                }
                break;
            case CustomWinner.Impostor:
                foreach (var pc in Main.AllPlayerControls)
                {
                    if ((pc.Is(CustomRoleTypes.Impostor) || pc.Is(CustomRoleTypes.Madmate)) && PlayerTraits.WinsWithBaseTeam(pc))
                        CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
                }
                break;
        }
    }

    /// <summary>1 つの段の単独勝利。最初に当たった人が勝者をリセットし、2 人目からは勝者に足す (チームは後の人の物になる)。</summary>
    private static void ApplySoloWins(Context ctx, SoloWinTier tier)
    {
        var triggered = false;
        // 1 人分の判定の例外で、勝者を決め切らないまま終わり (勝者が空) へ進まないよう、1 人ずつ囲う
        foreach (var pc in Main.AllPlayerControls)
        {
            try
            {
                if (pc.GetRoleClass() is ISoloWinner soloWinner && soloWinner.SoloWinTier == tier
                    && soloWinner.CheckSoloWin(ctx, out var winner))
                    AddSoloWinner(ctx, pc, winner, ref triggered);
            }
            catch (Exception ex) { Logger.Exception(ex, "CheckSoloWin"); }

            foreach (var subRole in pc.GetCustomSubRoles())
            {
                try
                {
                    var win = AddOnList.Get(subRole)?.Win;
                    if (win?.CheckSoloWin != null && win.SoloWinTier == tier && win.CheckSoloWin(ctx, pc))
                        AddSoloWinner(ctx, pc, win.SoloWinner, ref triggered);
                }
                catch (Exception ex) { Logger.Exception(ex, "CheckSoloWin.AddOn"); }
            }
        }
    }

    private static void AddSoloWinner(Context ctx, PlayerControl pc, CustomWinner winner, ref bool triggered)
    {
        // 勝利優先度: 今の勝者より小さければ奪えない。大きければ (同じ段の 1 人目は同じでも) 入れ替え、同じなら一緒に勝つ
        var priority = System.Math.Max(0, TownOfHostL.WinPriority.Of(winner));
        if (priority < CustomWinnerHolder.WinPriority) return;
        if (!triggered || priority > CustomWinnerHolder.WinPriority)
        {
            CustomWinnerHolder.ResetAndSetWinner(winner);
            CustomWinnerHolder.WinPriority = priority;
            ctx.Overridden = true;
            triggered = true;
        }
        else
        {
            CustomWinnerHolder.WinnerTeam = winner;
        }
        CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
    }

    private static void AddAdditionalWinners(PlayerControl pc)
    {
        foreach (var subRole in pc.GetCustomSubRoles())
        {
            var win = AddOnList.Get(subRole)?.Win;
            if (win?.CheckAdditionalWin == null || !win.CheckAdditionalWin(pc)) continue;
            CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
            CustomWinnerHolder.AdditionalWinnerRoles.Add(subRole);
        }

        if (pc.GetRoleClass() is IAdditionalWinner additionalWinner)
        {
            var winnerRole = pc.GetCustomRole();
            // 勝利優先度: 勝った陣営の優先度がこの役より大きければ乗れない
            if (!TownOfHostL.WinPriority.CanRide(pc.GetCustomRole())) return;
            if (additionalWinner.CheckWin(ref winnerRole))
            {
                CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
                CustomWinnerHolder.AdditionalWinnerRoles.Add(winnerRole);
            }
        }
    }
}
