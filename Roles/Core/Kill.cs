using TownOfHostL.Modules;

namespace TownOfHostL.Roles.Core;

public static class Kill
{
    public static bool Force(PlayerControl killer, PlayerControl target, bool dissolveBody = false)
    {
        if (!AmongUsClient.Instance.AmHost || killer == null || !CanDie(target)) return false;
        Send(killer, target, dissolveBody, noBody: false);
        return true;
    }

    public static bool Attempt(PlayerControl killer, PlayerControl target, PlayerControl realKiller = null,
        CustomDeathReason deathReason = CustomDeathReason.Kill, int killPower = 1)
    {
        if (!AmongUsClient.Instance.AmHost || killer == null || !CanDie(target)) return false;
        // 会議・追放の演出・暗転対策の窓の間と、一時的な幽霊は、キルボタンのキルと同じく通さない
        if (MeetingHud.Instance != null || ExileController.Instance != null || AntiBlackout.IsCached || TempGhost.IsGhost(target))
        {
            Logger.Info($"{killer.GetNameWithRole().RemoveHtmlTags()} → {target.GetNameWithRole().RemoveHtmlTags()}: 今は殺せない時なので止めます", "Kill");
            return false;
        }

        var info = new MurderInfo(killer, target, killer, target, false, killPower, 0, deathReason);
        if (!FirstTurnMeeting.AllowKill(info, deathReason)) return false;
        if (!CustomRoleManager.CheckGuards(info, out var guardianGuarded)) return false;
        if (CustomRoleManager.ResolveGuard(info, guardianGuarded)) return false;
        if (!info.CanKill) return false;
        var victim = info.AppearanceTarget;
        if (!CanDie(victim)) return false;
        if (realKiller != null) victim.SetRealKiller(realKiller);
        CustomRoleManager.CheckMurderInfos[info.AppearanceKiller.PlayerId] = info;
        Send(info.AppearanceKiller, victim, dissolveBody: false, noBody: false);
        return true;
    }

    public static bool Suicide(PlayerControl player) => Force(player, player);

    internal static void Send(PlayerControl appearanceKiller, PlayerControl appearanceTarget, bool dissolveBody, bool noBody)
    {
        if (GameEndChecker.BlocksRoleSend) return;
        // ホストの追放の締めから暗転対策の戻しまで (2 秒) は、本編の客がまだ追放の締めの判定 (生存インポスターと生存クルーの数) をしていないことがある。
        // この間に死を送ると客の手元の頭数が減って暗転しうる (殺されたのが最後のインポスターなら 0 人になる) ので、戻しの後まで待たせる
        if (AntiBlackout.IsRevertPending)
        {
            Logger.Info($"{appearanceKiller.GetNameWithRole().RemoveHtmlTags()} → {appearanceTarget.GetNameWithRole().RemoveHtmlTags()}: 暗転対策の戻しの前なので、キルを戻しの後まで待たせます", "Kill");
            AntiBlackout.RunAfterRevert(() =>
            {
                if (appearanceKiller == null || appearanceTarget == null) return;
                if (appearanceTarget.Data == null || appearanceTarget.Data.Disconnected || !appearanceTarget.IsAlive())
                {
                    if (appearanceKiller.IsAlive() && appearanceTarget.Data != null) appearanceKiller.RpcFailedMurderPlayer(appearanceTarget);
                    return;
                }
                Send(appearanceKiller, appearanceTarget, dissolveBody, noBody);
            });
            return;
        }
        if (noBody)
        {
            DeadBodyEraser.ExileInsteadOfMurder(appearanceKiller, appearanceTarget);
            return;
        }
        DecoyClone.ReleaseOwner(appearanceTarget.PlayerId);
        if (dissolveBody) DissolveKill.Prepare(appearanceKiller, appearanceTarget);
        appearanceKiller.RpcMurderPlayer(appearanceTarget, true);
    }

    private static bool CanDie(PlayerControl target)
    {
        if (target == null || target.Data == null || target.Data.Disconnected || TownOfHostL.Core.CustomNetObject.Is(target)) return false;
        if (target.IsAlive()) return true;
        Logger.Info($"{target.GetNameWithRole().RemoveHtmlTags()} は既に死んでいるので、キルを送りません", "Kill");
        return false;
    }
}
