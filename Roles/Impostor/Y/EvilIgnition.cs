using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using System.Linq;

namespace TownOfHostL.Roles.Impostor;
public sealed class EvilIgnition : RoleBase, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
         SimpleRoleInfo.Create(
            typeof(EvilIgnition),
            player => new EvilIgnition(player),
            CustomRoles.EvilIgnition,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpY + 1000,
            SetupOptionItem,
            "イビルイグニッション"
        );
    public EvilIgnition(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCooldown = OptionKillCooldown.GetFloat();
        IgnitionMaxCount = OptionIgnitionMaxCount.GetInt();
        FalseIgnition = OptionFalseIgnition.GetBool();
        IsCanBombTarget = OptionIsCanBombTarget.GetBool();
    }
    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionIgnitionMaxCount;
    private static OptionItem OptionFalseIgnition;
    private static OptionItem OptionIsCanBombTarget;
    enum OptionName
    {
        EvilFireIgnitionMaxCount,
        EvilFireFalseIgnition,
        EvilFireIsCanBombTarget,
    }
    private static float KillCooldown;
    private static int IgnitionMaxCount;
    private static bool FalseIgnition;//オフなら使用回数減る
    private static bool IsCanBombTarget;

    // 回数は 1 人ごと。爆破が起きたかは会議の表示に使う場の状態なので全体で 1 つ
    int ignitionCount;
    static bool OccurredBombed;

    [GameModuleInitializer]
    public static void Init()
    {
        OccurredBombed = false;
    }

    public static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 2.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionIgnitionMaxCount = IntegerOptionItem.Create(RoleInfo, OptionName.EvilFireIgnitionMaxCount, new(1, 15, 1), 3, false)
            .SetValueFormat(OptionFormat.Times);
        OptionFalseIgnition = BooleanOptionItem.Create(RoleInfo, OptionName.EvilFireFalseIgnition, false, false);
        OptionIsCanBombTarget = BooleanOptionItem.Create(RoleInfo, OptionName.EvilFireIsCanBombTarget, false, false);
    }
    public override void Add()
    {
        ignitionCount = IgnitionMaxCount;
        Player.AddDoubleTrigger();
    }

    public float CalculateKillCooldown() => KillCooldown;
    // 使い切った後もふつうのキルはできるので、0 はキルボタンに出さない
    public override int? UsesRemaining => ignitionCount > 0 ? ignitionCount : null;
    public override string GetProgressText(bool comms = false) => Utils.ColorString(ignitionCount > 0 ? Palette.ImpostorRed : Color.gray, $"[{ignitionCount}]");
    public static bool CanBombTarget()
    {
        if (Main.AllPlayerControls.Where(pc=> pc.Is(CustomRoles.EvilIgnition)).Any())
        {
            return IsCanBombTarget;
        }
        return false;
    }

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (!Is(info.AttemptKiller) || info.IsSuicide) return;
        if (ignitionCount <= 0) return;
        // 守りで止まるキルは 1 回押しにしない (遅れて走る特殊キルは守りを通らないので、相手が死んでしまう)
        if (!info.CanKill || info.CheckHasGuard()) return;

        (var killer, var target) = info.AttemptTuple;
        info.CanKill = killer.CheckDoubleTrigger(target, () => { IgnitionKill(killer, target); });
    }
    void IgnitionKill(PlayerControl killer, PlayerControl target)
    {
        if (!killer.IsAlive() || !target.IsAlive()) return;
        target.SetRealKiller(killer);
        Kill.Force(killer, target);
        Logger.Info($"{killer.GetNameWithRole()}：発火 発火先→{target.GetNameWithRole()} || 残り{ignitionCount}回", "EvilFire");

        //爆破処理はホストのみ
        if (AmongUsClient.Instance.AmHost)
        {
            (float d, PlayerControl pc) nearTarget = (2.5f, null);
            foreach (var fire in Main.AllAlivePlayerControls)
            {
                if (fire == killer || fire == target) continue;
                var pos = target.transform.position;
                var dis = Vector2.Distance(pos, fire.transform.position);

                if (dis < nearTarget.d)
                {
                    nearTarget = (dis, fire);
                }
            }
            if (nearTarget.pc == null)
            {
                if(!FalseIgnition) ignitionCount--;
            }
            else
            {
                ignitionCount--;
                OccurredBombed = true;
                Logger.Info($"{killer.GetNameWithRole()}：発火爆破 爆破先→{nearTarget.pc.GetNameWithRole()}", "EvilFire");

                PlayerState.GetByPlayerId(nearTarget.pc.PlayerId).DeathReason = CustomDeathReason.IgnitionBombed;
                nearTarget.pc.SetRealKiller(killer);
                Kill.Suicide(nearTarget.pc);
                killer.MarkDirtySettings();
            }
        }
    }
    public override void AfterMeetingTasks()
    {
        OccurredBombed = false;
    }

    public static (string, int) AddMeetingDisplay()
    {
        if (!CanBombTarget() || !OccurredBombed) return ("", 0);

        string text = "●Bombed!!\n".Color(Palette.ImpostorRed);
        return (text, 1);
    }
}