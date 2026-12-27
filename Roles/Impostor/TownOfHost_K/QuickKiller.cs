using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

public sealed class QuickKiller : PortedRole, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(QuickKiller),
            player => new QuickKiller(player),
            CustomRoles.QuickKiller,
            () => RoleTypes.Shapeshifter,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 6400,
            SetupOptionItem,
            "qk"
        );
    public QuickKiller(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        timer = null;
    }
    static OptionItem OptionKillCoolDown;
    static OptionItem OptionAbiltyCanUsePlayercount;
    static OptionItem OptionQuickKillTimer;

    //クイック可能の時間。null → 未キル
    float? timer;
    enum OptionName
    {
        QuickKillerCanuseplayercount,
        QuickKillerTimer
    }
    public override void ApplyGameOptions(IGameOptions opt) => AURoleOptions.ShapeshifterCooldown = timer.HasValue ? OptionQuickKillTimer.GetFloat() + Main.LagTime : 200;
    public override bool OnCheckShapeshift(PlayerControl target, ref bool shouldAnimate)
    {
        shouldAnimate = false;
        return false;
    }
    private static void SetupOptionItem()
    {
        OptionKillCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, OptionBaseCoolTime, 20f, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionQuickKillTimer = FloatOptionItem.Create(RoleInfo, OptionName.QuickKillerTimer, new(0.1f, 10f, 0.1f), 3f, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionAbiltyCanUsePlayercount = IntegerOptionItem.Create(RoleInfo, OptionName.QuickKillerCanuseplayercount, new(0, 15, 1), 6, false)
            .SetValueFormat(OptionFormat.Players).SetZeroNotation(OptionZeroNotation.Off);
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !player.IsAlive() || timer == null) return;
        if (GameStates.IsMeeting) return;

        timer -= Time.fixedDeltaTime;

        if (timer < 0)
        {
            timer = null;
            player.ResetKillCooldown();
            player.SetKillCooldown(ForceProtect: true);
            player.RpcResetAbilityCooldown();
            quickmodekillcount = 0;
        }
    }
    void IKiller.OnMurderPlayerAsKiller(MurderInfo info)
    {
        //必要人数未満だったらさいなら
        if (OptionAbiltyCanUsePlayercount.GetInt() > Utils.AllAlivePlayersCount) return;
        var (killer, target) = info.AttemptTuple;
        if (!info.IsCanKilling || info.IsFakeSuicide || info.IsSuicide) return;

        //タイマー進行中なら止める
        Main.AllPlayerKillCooldown[killer.PlayerId] = 0.0001f;

        if (timer.HasValue)
        {
            quickmodekillcount++;
            killer.SyncSettings();
            return;
        }
        quickmodekillcount = 0;
        timer = OptionQuickKillTimer.GetFloat();
        killer.SyncSettings();
        killer.RpcResetAbilityCooldown();
    }
    public float CalculateKillCooldown() => OptionKillCoolDown.GetFloat();
    public override void OnStartMeeting() => timer = null;
    public override string GetAbilityButtonText() => GetString("QuickKiller_Timer");
    public override bool CanUseAbilityButton() => timer is not null;
    int quickmodekillcount;
}
