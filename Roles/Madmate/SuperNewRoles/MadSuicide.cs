using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using InnerNet;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Madmate;

public sealed class MadSuicide : PortedRole, IKiller, IUsePhantomButton, IKillFlashSeeable, IDeathReasonSeeable
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadSuicide),
            player => new MadSuicide(player),
            CustomRoles.MadSuicide,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 21000,
            SetupOptionItem,
            "MSu",
            isDesyncImpostor: true,
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );
    public MadSuicide(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.False
    )
    {
        flug = false;
    }
    static OptionItem OptionKillCoolDown;
    static OptionItem OptionKillDeathreason;
    static OptionItem OptionAbilityCoolDown;
    static OptionItem OptionAbilityDeathreason;
    static OptionItem OptionCanusevent;
    static OptionItem OptionKillSuicidetargetkiller;
    public static readonly CustomDeathReason[] deathReasons =
    {
        CustomDeathReason.Kill,CustomDeathReason.Suicide,CustomDeathReason.Misfire,CustomDeathReason.Counter
    };
    enum OptionName
    {
        MadSuicideKillDeathreason,
        MadSuicideAbilityDeathreason,
        MadSuicideKillSuicidetargetkiller
    }

    static void SetupOptionItem()
    {
        var cRolesString = deathReasons.Select(x => $"DeathReason.{x.Key()}".ToString()).ToArray();
        OptionKillCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, OptionBaseCoolTime, 20f, false).SetValueFormat(OptionFormat.Seconds);
        OptionKillDeathreason = StringOptionItem.Create(RoleInfo, OptionName.MadSuicideKillDeathreason, cRolesString, 2, false);
        OptionKillSuicidetargetkiller = BooleanOptionItem.Create(RoleInfo, OptionName.MadSuicideKillSuicidetargetkiller, false, false);
        OptionAbilityCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, OptionBaseCoolTime, 20f, false).SetValueFormat(OptionFormat.Seconds);
        OptionAbilityDeathreason = StringOptionItem.Create(RoleInfo, OptionName.MadSuicideAbilityDeathreason, cRolesString, 0, false);
        OptionCanusevent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
    }
    public bool? CheckKillFlash(MurderInfo info) => Options.MadmateCanSeeKillFlash.GetBool();
    public bool? CheckSeeDeathReason(PlayerControl seen) => Options.MadmateCanSeeDeathReason.GetBool();
    public override CustomRoles TellResults(PlayerControl player) => Options.MadTellOpt();
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = OptionAbilityCoolDown.GetFloat();
    }
    public bool CanUseKillButton() => true;
    public bool CanUseImpostorVentButton() => OptionCanusevent.GetBool();
    public bool CanUseSabotageButton() => false;
    public float CalculateKillCooldown() => OptionKillCoolDown.GetFloat();
    bool IKiller.IsKiller => false;
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;
        info.DoKill = false;

        if (!Player.IsAlive()) return;
        MyState.DeathReason = deathReasons[OptionKillDeathreason.GetValue()];
        if (OptionKillSuicidetargetkiller.GetBool())
        {
            // 暗転対策の戻しの前に死を送ると、MOD なしのクライアントが暗転しうるので待つ
            AntiBlackout.RunAfterRevert(() => DieAsKilledBy(killer, target));
            flug = true;
            return;
        }
        Player.SetRealKiller(Player);
        Kill.Suicide(killer);
    }
    /// 狙った相手に倒されたように、全員の画面へ見せて自分が死ぬ (狙った相手の画面では自殺に見える)
    private static void DieAsKilledBy(PlayerControl suicider, PlayerControl shownKiller)
    {
        if (!GameStates.InGame || suicider == null || shownKiller == null || !suicider.IsAlive()) return;
        suicider.SetRealKiller(suicider);
        foreach (var seer in Main.AllPlayerControls)
        {
            if (seer == null || seer.Data == null || seer.Data.Disconnected) continue;
            var shown = seer == shownKiller ? suicider : shownKiller;
            if (seer.AmOwner)
            {
                // 見せ方だけの相手を、本当のキル役として数えない
                CustomRoleManager.CheckMurderInfos[shown.PlayerId] = new MurderInfo(suicider, suicider, shown, suicider);
                shown.MurderPlayer(suicider, MurderResultFlags.Succeeded);
                continue;
            }
            int clientId = seer.GetClientId();
            if (clientId < 0) continue;
            MessageWriter writer = AmongUsClient.Instance.StartRpcImmediately(shown.NetId, (byte)RpcCalls.MurderPlayer, SendOption.Reliable, clientId);
            writer.WriteNetObject(suicider);
            writer.Write((int)MurderResultFlags.Succeeded);
            AmongUsClient.Instance.FinishRpcImmediately(writer);
        }
    }
    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        if (!Player.IsAlive()) return;
        AdjustKillCooldown = false;
        ResetCooldown = false;
        flug = true;
        MyState.DeathReason = deathReasons[OptionAbilityDeathreason.GetValue()];
        Kill.Suicide(Player);
    }
    public bool OverrideKillButtonText(out string text) { text = GetString("Suicide"); return true; }
    public override string GetAbilityButtonText()
    {
        return GetString("Suicide");
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seen.PlayerId != seer.PlayerId || isForMeeting || !Player.IsAlive()) return "";

        if (isForHud) return GetString("MadSuicideLowerInfo");
        return $"<size=50%>{GetString("MadSuicideLowerInfo")}</size>";
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (flug && (target?.PlayerId ?? byte.MaxValue) == Player.PlayerId) return;
        flug = false;
    }
    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
    }
    bool flug;
}
