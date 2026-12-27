using System;
using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

/// <summary>
/// 第三陣営のイントロの陣営の画面に、同じ陣営の仲間も並べる (ジャッカルと波動砲ジャッカルなど)。
/// 並べるのは、試合の中でも仲間だと見えている人だけ (見えない設定の仲間をイントロでばらさない)。
/// MOD なしの客の画面は、本編が「その客の画面でインポスターの人」を並べるので、仲間をインポスターで送っておく。
/// インポスターどうしは StandardIntroHelper が同じやり方で送っている。
/// </summary>
public static class IntroMates
{
    // 役職を送ってから客の役職の画面が終わるまでが約 8.5 秒
    private const float HoldSeconds = 9f;

    /// <summary>seer のイントロに seen を仲間として並べるか (ホストのみ)</summary>
    public static bool Shows(PlayerControl seer, PlayerControl seen)
    {
        if (SuddenDeath.Active || seer == null || seen == null || seer.PlayerId == seen.PlayerId) return false;
        if (!seer.GetScreenRole().IsNeutral() || !seen.GetScreenRole().IsNeutral() || !SameTeam(seer, seen)) return false;
        return NameColorManager.KnowsMate(seer, seen);
    }

    /// <summary>インポスターの仲間どうしとして、互いのイントロに並ぶか (ホストのみ)</summary>
    public static bool ImpostorPair(PlayerControl a, PlayerControl b)
    {
        if (a.PlayerId == b.PlayerId) return false;
        foreach (var role in new[] { a.GetScreenRole(), b.GetScreenRole() })
            if (role.GetCustomRoleTypes() != CustomRoleTypes.Impostor || role.GetRoleInfo()?.IsDesyncImpostor == true) return false;
        return !Roles.AddOns.Hamo.HamoAddOns.OneWolf.Separates(a, b);
    }

    private static bool SameTeam(PlayerControl a, PlayerControl b)
    {
        var type = a.GetCountTypes();
        if (type is not (CountTypes.Crew or CountTypes.None or CountTypes.OutOfGame or CountTypes.Impostor) && type == b.GetCountTypes()) return true;
        return a.GetScreenRole().GetRoleInfo()?.IntroTeam is CustomRoles team && b.GetScreenRole().GetRoleInfo()?.IntroTeam == team;
    }

    /// <summary>自分の画面に並べる仲間を足す。ホストは役職から、MOD を入れた客は、ホストが仲間として送ってきた人から選ぶ</summary>
    public static void AddTo(Il2CppSystem.Collections.Generic.List<PlayerControl> team)
    {
        var me = PlayerControl.LocalPlayer;
        if (!me.GetScreenRole().IsNeutral()) return;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.AmOwner) continue;
            if (AmongUsClient.Instance.AmHost ? Shows(me, pc) : pc.Data?.Role != null && pc.Data.Role.IsImpostor) team.Add(pc);
        }
    }

    /// <summary>seer の客の画面で、仲間をインポスターにする (ホストのみ)。いつもは別の見え方の仲間は、イントロの後で戻す</summary>
    public static void Send(PlayerControl seer)
    {
        foreach (var seen in Main.AllPlayerControls)
        {
            if (!Shows(seer, seen)) continue;
            var mate = seen;
            bool stays = RoleView.Default(mate, seer) == RoleTypes.Impostor;
            _ = new LateTask(() =>
            {
                if (!Valid(seer, mate)) return;
                mate.RpcSetRoleDesync(RoleTypes.Impostor, seer.GetClientId(), transient: !stays);
            }, 0.1f, "IntroMates.Send");
            if (stays) continue;
            _ = new LateTask(() =>
            {
                if (Valid(seer, mate) && mate.IsAlive() && GameStates.IsInGame) RoleView.Send(mate, seer, RoleView.Living(mate, seer));
            }, HoldSeconds, "IntroMates.End");
        }
    }

    private static bool Valid(PlayerControl seer, PlayerControl mate)
        => seer != null && mate != null && seer.Data != null && !seer.Data.Disconnected && seer.GetClientId() >= 0 && !GameStates.IsLobby;
}
