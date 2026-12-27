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
        var cRolesString = deathReasons.Select(x => $"DeathReason.{x}".ToString()).ToArray();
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
            foreach (var seer in Main.AllPlayerControls)
            {
                if (seer == null) return;
                if (!GameStates.InGame) break;

                if (seer.AmOwner)
                {
                    if (target == seer) killer.MurderPlayer(killer, MurderResultFlags.Succeeded);
                    else target.MurderPlayer(killer, MurderResultFlags.Succeeded);
                }
                else
                {
                    var t = target;
                    if (target == seer) t = killer;//ターゲットとキラーを入れ替えてるだけ★
                    //ターゲット視点は自爆に見える
                    MessageWriter messageWriter = AmongUsClient.Instance.StartRpcImmediately(t.NetId, (byte)RpcCalls.MurderPlayer, SendOption.Reliable, seer.GetClientId());
                    messageWriter.WriteNetObject(killer);
                    messageWriter.Write((int)MurderResultFlags.Succeeded);
                    AmongUsClient.Instance.FinishRpcImmediately(messageWriter);
                }
            }
            flug = true;
            Player.SetRealKiller(Player);
            return;
        }
        Player.SetRealKiller(Player);
        Kill.Suicide(killer);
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
