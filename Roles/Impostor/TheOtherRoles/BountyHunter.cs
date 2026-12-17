using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Neutral;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;
public sealed class BountyHunter : RoleBase, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(BountyHunter),
            player => new BountyHunter(player),
            CustomRoles.BountyHunter,
            () => RoleTypes.Shapeshifter,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpTOH + 100,
            SetupOptionItem,
            "バウンティハンター"
        );
    public BountyHunter(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        TargetChangeTime = OptionTargetChangeTime.GetFloat();
        SuccessKillCooldown = OptionSuccessKillCooldown.GetFloat();
        FailureKillCooldown = OptionFailureKillCooldown.GetFloat();
        ShowTargetArrow = OptionShowTargetArrow.GetBool();

        ChangeTimer = OptionTargetChangeTime.GetFloat();
    }

    private static OptionItem OptionTargetChangeTime;
    private static OptionItem OptionSuccessKillCooldown;
    private static OptionItem OptionFailureKillCooldown;
    private static OptionItem OptionShowTargetArrow;
    enum OptionName
    {
        BountyTargetChangeTime,
        BountySuccessKillCooldown,
        BountyFailureKillCooldown,
        BountyShowTargetArrow,
    }

    private static float TargetChangeTime;
    private static float SuccessKillCooldown;
    private static float FailureKillCooldown;
    private static bool ShowTargetArrow;

    public PlayerControl Target;
    public float ChangeTimer;

    private static void SetupOptionItem()
    {
        OptionTargetChangeTime = FloatOptionItem.Create(RoleInfo, OptionName.BountyTargetChangeTime, new(10f, 900f, 2.5f), 60f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionSuccessKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.BountySuccessKillCooldown, new(0f, 180f, 2.5f), 2.5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionFailureKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.BountyFailureKillCooldown, new(0f, 180f, 2.5f), 50f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionShowTargetArrow = BooleanOptionItem.Create(RoleInfo, OptionName.BountyShowTargetArrow, false, false);
    }
    public override void Add()
    {
        if (AmongUsClient.Instance.AmHost)
            ResetTarget();
    }
    //public static void SetKillCooldown(byte id, float amount) => Main.AllPlayerKillCooldown[id] = amount;
    public override void ApplyGameOptions(IGameOptions opt) => AURoleOptions.ShapeshifterCooldown = TargetChangeTime;

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (!info.IsSuicide)
        {
            (var killer, var target) = info.AttemptTuple;
            cooldownDecided = true;

            if (GetTarget() == target)
            {//ターゲットをキルした場合
                Logger.Info($"{killer?.Data?.PlayerName}:ターゲットをキル", "BountyHunter");
                Main.AllPlayerKillCooldown[killer.PlayerId] = SuccessKillCooldown;
                killer.SyncSettings();//キルクール処理を同期
            }
            else
            {
                Logger.Info($"{killer?.Data?.PlayerName}:ターゲット以外をキル", "BountyHunter");
                Main.AllPlayerKillCooldown[killer.PlayerId] = FailureKillCooldown;
                killer.SyncSettings();//キルクール処理を同期
            }
        }
        return;
    }
    // 守りでキルが止められた時は、当たり外れのクールを効かせず、ふつうのクールで数え直させる
    // (守りの演出で客のキルの待ちは当たり外れの値で数え始めている)
    bool cooldownDecided;
    public void OnCheckMurderDontKill(MurderInfo info)
    {
        if (!cooldownDecided) return;
        cooldownDecided = false;
        Player.SetKillCooldown();
    }
    // 守りでキルが止められた時は狙いを引き直さない (倒した時だけ次の狙いへ)
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        cooldownDecided = false;
        if (!AmongUsClient.Instance.AmHost || info.IsSuicide) return;
        if (GetTarget() == info.AttemptTarget) ResetTarget();
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (AmongUsClient.Instance.AmHost)
        {
            if (Player.IsAlive())
            {
                if (GetTarget() == null) return;
                var targetId = GetTarget().PlayerId;
                if (ChangeTimer >= TargetChangeTime)//時間経過でターゲットをリセットする処理
                {
                    ResetTarget();//ターゲットの選びなおし
                    Utils.NotifyRoles(SpecifySeer: Player);
                }
                if (ChangeTimer >= 0)
                    ChangeTimer += Time.fixedDeltaTime;

                //BountyHunterのターゲット更新
                if (PlayerState.GetByPlayerId(targetId).IsDead)
                {
                    ResetTarget();
                    Logger.Info($"{Player.GetNameWithRole()}のターゲットが無効だったため、ターゲットを更新しました", "BountyHunter");
                    Utils.NotifyRoles(SpecifySeer: Player);
                }
            }
        }
    }
    public PlayerControl GetTarget()
    {
        if (Target == null)
            Target = ResetTarget();

        return Target;
    }
    public PlayerControl ResetTarget()
    {
        if (!AmongUsClient.Instance.AmHost) return null;

        var playerId = Player.PlayerId;

        ChangeTimer = 0f;

        Logger.Info($"{Player.GetNameWithRole()}:ターゲットリセット", "BountyHunter");
        Player.RpcResetAbilityCooldown(); ;//タイマー（変身クールダウン）のリセットと

        var cTargets = new List<PlayerControl>(Main.AllAlivePlayerControls.Where(pc => !Player.IsTeammate(pc)));

        if (cTargets.Count >= 2)
            cTargets.RemoveAll(x => x == Target); //前回のターゲットは除外

        if (cTargets.Count <= 0)
        {
            Logger.Warn("ターゲットの指定に失敗しました:ターゲット候補が存在しません", "BountyHunter");
            return null;
        }

        var rand = IRandom.Instance;
        var target = cTargets[rand.Next(0, cTargets.Count)];
        var targetId = target.PlayerId;
        // 前のターゲットの矢印は外す (残すと、使わない矢印を試合の終わりまで回し続ける)
        if (ShowTargetArrow && Target != null) TargetArrow.Remove(playerId, Target.PlayerId);
        Target = target;
        if (ShowTargetArrow) TargetArrow.Add(playerId, targetId);
        Logger.Info($"{Player.GetNameWithRole()}のターゲットを{Target.GetNameWithRole()}に変更", "BountyHunter");

        return target;
    }
    public override string GetAbilityButtonText() => GetString("BountyHunterChangeButtonText");
    // 当たり外れのクールは次のキルまでの物。会議明けは本編と同じくふつうのクールで数え直させる
    public override void OnStartMeeting()
    {
        if (!Player.IsAlive()) return;
        Player.ResetKillCooldown();
        Player.SyncSettings();
    }
    public override void AfterMeetingTasks()
    {
        if (Player.IsAlive())
        {
            Player.RpcResetAbilityCooldown();
            ChangeTimer = 0f;
        }
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        if (!Player.IsAlive()) return "";
        //seenが省略の場合seer
        seen ??= seer;
        //seeおよびseenが自分である場合以外は関係なし
        if (!Is(seer) || !Is(seen)) return "";

        var target = GetTarget();
        if (target == null) return "";
        string name;
        if (Options.GetNameChangeModes() == NameChange.None) name = Main.AllPlayerNames[target.PlayerId];
        else name = Palette.GetColorName(target.Data.DefaultOutfit.ColorId);
        return $"{(isForHud ? GetString("BountyCurrentTarget") : "Target")}:{name}";
    }
    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        //seenが省略の場合seer
        seen ??= seer;
        //seeおよびseenが自分である場合以外は関係なし
        if (!Is(seer) || !Is(seen)) return "";

        if (!ShowTargetArrow || isForMeeting) return "";

        var target = GetTarget();
        if (target == null) return "";
        //seerがtarget自身でBountyHunterのとき、
        //矢印オプションがありミーティング以外で矢印表示
        return TargetArrow.GetArrows(Player, target.PlayerId);
    }
    public void OnSchrodingerCatKill(SchrodingerCat schrodingerCat)
    {
        if (GetTarget() == schrodingerCat.Player)
        {
            ResetTarget();  // ターゲットの選びなおし
        }
    }
}