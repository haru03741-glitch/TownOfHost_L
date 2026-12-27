using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using Hazel;
using System.Linq;
using System;

/// <Memo>
/// 転がる設定ONの時、転がりながらひき殺しも考えた。

namespace TownOfHostL.Roles.Impostor;

public sealed class ProBowler : PortedRole, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(ProBowler),
            player => new ProBowler(player),
            CustomRoles.ProBowler,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 6100,
            SetupOptionItem,
            "Pb"

        );
    public ProBowler(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCooldown = OptionKillCoolDown.GetFloat();
        Bowling = OptionBowling.GetBool();
        AbilityCooldown = OptionAbilityCoolDown.GetFloat();
        MaxUseCount = OptionMaxUseCount.GetInt();
        DeaathreasonIsFall = OptionDeathReasonIsFall.GetBool();

        targetpos = new Vector2(999f, 999f);
        NowKilling = false;
        Rollscount = 0;
        NowUseCount = 0;
        Bowl = null;
        Bowltarget = null;
    }
    static OptionItem OptionKillCoolDown; static float KillCooldown;
    static OptionItem OptionAbilityCoolDown; static float AbilityCooldown;
    static OptionItem OptionMaxUseCount; static int MaxUseCount;
    static OptionItem OptionBowling; static bool Bowling;
    static OptionItem OptionDeathReasonIsFall; static bool DeaathreasonIsFall;
    enum OptionName
    {
        ProBowlerMaxUseCount,
        ProBowlerBowling,
        ProBowlerDeathReasonIsFall
    }
    bool NowKilling;
    Vector2? Bowl;
    int NowUseCount;
    PlayerControl Bowltarget;
    Vector2 BowlTp;
    Vector2 targetpos;
    int Rollscount;

    private static void SetupOptionItem()
    {
        OptionKillCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, OptionBaseCoolTime, 20f, false).SetValueFormat(OptionFormat.Seconds);
        OptionAbilityCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, OptionBaseCoolTime, 25f, false).SetValueFormat(OptionFormat.Seconds);
        OptionMaxUseCount = IntegerOptionItem.Create(RoleInfo, OptionName.ProBowlerMaxUseCount, new(1, 99, 1), 4, false);
        OptionBowling = BooleanOptionItem.Create(RoleInfo, OptionName.ProBowlerBowling, true, false);
        OptionDeathReasonIsFall = BooleanOptionItem.Create(RoleInfo, OptionName.ProBowlerDeathReasonIsFall, false, false);
    }
    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        ResetCooldown = true;
        if (Bowl is not null) return;
        NowUseCount++;
        Bowl = Player.GetTruePosition();
        Utils.NotifyRoles(SpecifySeer: Player);
        var dummyshapetarget = Main.AllPlayerControls.Where(pc => pc.PlayerId != Player.PlayerId).OrderBy(x => Guid.NewGuid()).FirstOrDefault(PlayerControl.LocalPlayer);
        Player.RpcShapeshift(dummyshapetarget, true);
        After(() => Player.RpcShapeshift(Player, false), 1.5f + Main.LagTime, "");
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = MaxUseCount <= NowUseCount ? 200 : AbilityCooldown;
    }
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;

        // キル中ではない、　キルができる状態でBowlがnullじゃない
        if (!NowKilling && info.IsCanKilling && Bowl != null)
        {
            NowKilling = true;
            info.DoKill = false;
            killer.SetKillCooldown();
            Rollscount = 0;
            Bowltarget = target;
            if (Bowling)
            {
                var tagepos = target.transform.position;
                BowlTp = new Vector2((Bowl.Value.x - tagepos.x) * 0.1f, (Bowl.Value.y - tagepos.y) * 0.1f);
                Bowl = null;
                targetpos = tagepos;
                return;
            }
            target.RpcSnapTo(Bowl.Value);
            Bowl = null;
            _ = new LateTask(() =>
            {
                NowKilling = false;
                target.SetRealKiller(killer);
                if (DeaathreasonIsFall)
                    PlayerState.GetByPlayerId(target.PlayerId).DeathReason = CustomDeathReason.Fall;
                Kill.Suicide(target);
                RPC.PlaySound(killer.PlayerId, Sounds.KillSound);
            }, Main.LagTime, "ProBowlerKill");
        }
    }
    float timer;
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !Bowling || !Bowltarget.IsAlive() || GameStates.CalledMeeting) return;

        timer += Time.fixedDeltaTime;

        if (timer > 0.1)
        {
            timer = 0;
            Rollscount++;

            Bowltarget.RpcSnapTo(new Vector2(targetpos.x + BowlTp.x * Rollscount, targetpos.y + BowlTp.y * Rollscount));

            if (10 <= Rollscount)
            {
                NowKilling = false;

                if (Bowltarget.IsAlive())
                {
                    Kill.Suicide(Bowltarget);
                    Bowltarget.SetRealKiller(Player);
                    if (DeaathreasonIsFall)
                        PlayerState.GetByPlayerId(Bowltarget.PlayerId).DeathReason = CustomDeathReason.Fall;
                }
            }
        }
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (Bowltarget.IsAlive())
        {
            if (DeaathreasonIsFall)
                PlayerState.GetByPlayerId(Bowltarget.PlayerId).DeathReason = CustomDeathReason.Fall;
            Kill.Suicide(Bowltarget);
            Bowltarget.SetRealKiller(Player);
        }
    }
    public override void OnStartMeeting()
    {
        timer = 0;
        Rollscount = 0;
        NowKilling = false;
        Bowl = null;
    }
    public float CalculateKillCooldown() => KillCooldown;
    public override string GetProgressText(bool comms = false)
        => $"<color=#{(MaxUseCount <= NowUseCount ? "cccccc" : "ff1919")}>({MaxUseCount - NowUseCount})</color>";

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting) return "";

        if (seen.PlayerId == seer.PlayerId && seer.IsAlive() && MaxUseCount > NowUseCount)
        {
            return Bowl == null ? GetString("ProBowlerInfoTextSet") : GetString("ProBowlerInfoTextKill");
        }

        return "";
    }
    public override string GetAbilityButtonText() => GetString("ProBowler_Ability");

    public override void CheckWinner(GameOverReason reason)
    {
    }
}
