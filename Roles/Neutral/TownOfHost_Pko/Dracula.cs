using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

/// <summary>
/// ドラキュラ。キルボタンで「吸血」する。決めた秒数吸血しないと死ぬ。
/// 吸血された人は決めた確率で死に (吸われるたびに確率が上がる)、決めた確率で眷属になる。
/// 眷属は元の勝ち方を失い、ドラキュラの勝ちで勝つ。ドラキュラが死ぬと眷属も死ぬ。眷属は吸血できない。
/// ドラキュラと眷属で生存者の半数以上になり、ほかが無害なら勝つ。
/// </summary>
public sealed class Dracula : RoleBase, ILNKiller, IUsePhantomButton
{
    // 役職の元: TownOfHost_Pko
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Dracula),
            player => new Dracula(player),
            CustomRoles.Dracula,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 56500,
            SetupOptionItem,
            "drc",
            "#4d4398",
            isDesyncImpostor: true,
            countType: CountTypes.Dracula,
            killingFaction: new(CountTypes.Dracula, (CustomWinner)CustomRoles.Dracula, 500,
                winnerRoles: [CustomRoles.Dracula],
                canWin: () => Main.AllAlivePlayerControls.Any(p => p.Is(CustomRoles.Dracula)),
                addWinners: AddKenzokuWinners)
        );
    public Dracula(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.False)
    {
        CanVent = OptionCanVent.GetBool();
        SuicideTimer = -9f;
        atooi = false;
        Kenzokus.Clear();
        targetDieChanceBonus.Clear();
        Holdings.Subscribe(CustomRoleManager.MarkOthers, GetKenzokuMark);
    }
    [Attributes.GameModuleInitializer]
    public static void Init()
    {
        staticKenzokuid.Clear();
    }
    public static OptionItem OptionKillCooldown;
    public static OptionItem OptionCanVent;
    public static OptionItem OptionSuicideTimer;
    public static OptionItem OptionHasImpostorVision;
    public static OptionItem OptionKenzokucount;
    public static OptionItem OptionKenzokuChance;
    public static OptionItem OptionDieChance;
    public static OptionItem OptionDieChanceBonus;

    enum OptionName
    {
        SerialKillerLimit,
        DraculaKenzokucount,
        DraculaKenzokuChance,
        DraculaDieChance,
        DraculaDieChanceBonus
    }

    public static bool CanVent;
    float SuicideTimer;
    bool atooi;
    // 眷属 (印と後追いに使う)
    readonly List<byte> Kenzokus = new(14);
    public static readonly List<byte> staticKenzokuid = new(14);
    // 会議で自分が眷属だと知らされた人
    readonly HashSet<byte> toldKenzokus = new();
    readonly List<byte> tellNow = new();
    // 吸われた人ごとの、死ぬ確率の上乗せ (ホストだけ)
    readonly Dictionary<byte, int> targetDieChanceBonus = new(14);

    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 1);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 20f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OverrideKilldistance.Create(RoleInfo);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
        OptionHasImpostorVision = BooleanOptionItem.Create(RoleInfo, GeneralOption.ImpostorVision, true, false);
        OptionSuicideTimer = FloatOptionItem.Create(RoleInfo, OptionName.SerialKillerLimit, new(0.5f, 999f, 0.5f), 60f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionDieChance = IntegerOptionItem.Create(RoleInfo, OptionName.DraculaDieChance, new(0, 100, 5), 10, false)
            .SetValueFormat(OptionFormat.Percent);
        OptionDieChanceBonus = IntegerOptionItem.Create(RoleInfo, OptionName.DraculaDieChanceBonus, new(0, 100, 1), 5, false)
            .SetValueFormat(OptionFormat.Percent);
        OptionKenzokuChance = IntegerOptionItem.Create(RoleInfo, OptionName.DraculaKenzokuChance, new(0, 100, 1), 5, false)
            .SetValueFormat(OptionFormat.Percent);
        OptionKenzokucount = IntegerOptionItem.Create(RoleInfo, OptionName.DraculaKenzokucount, new(0, 14, 1), 1, false)
            .SetValueFormat(OptionFormat.Players).SetZeroNotation(OptionZeroNotation.Off);
        RoleAddAddons.Create(RoleInfo);
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(OptionHasImpostorVision.GetBool());
        AURoleOptions.PhantomCooldown = OptionSuicideTimer.GetFloat();
    }
    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => CanVent;
    bool IUsePhantomButton.IsPhantomRole => true;
    bool IUsePhantomButton.IsresetAfterKill => false;
    // ファントムのボタンは自殺までの残りを見せるだけ
    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true; // false だと、押した時にキルクールが 10 秒に戻る
        ResetCooldown = false;
    }
    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("VampireBiteButtonText");
        return true;
    }
    public override string GetAbilityButtonText() => GetString("SerialKillerSuicideButtonText");

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        // ドラキュラが死んだら眷属も後を追う
        if (!Player.IsAlive())
        {
            if (atooi) return;
            atooi = true;
            foreach (var targetId in Kenzokus.ToArray())
            {
                var target = Utils.GetPlayerById(targetId);
                if (target == null || !target.IsAlive()) continue;
                PlayerState.GetByPlayerId(target.PlayerId).DeathReason = CustomDeathReason.FollowingSuicide;
                target.SetRealKiller(Player);
                if (GameStates.IsMeeting) target.RpcExileV3(CustomDeathReason.FollowingSuicide);
                else Kill.Suicide(target);
            }
            Kenzokus.Clear();
            return;
        }
        if (GameStates.Intro || !GameStates.IsInTask || ExileController.Instance) return;

        if (SuicideTimer >= OptionSuicideTimer.GetFloat())
        {
            MyState.DeathReason = CustomDeathReason.Suicide;
            Kill.Suicide(Player);
        }
        else SuicideTimer += Time.fixedDeltaTime;
    }

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        // キルボタンは吸血 (そのままは殺さない)
        info.DoKill = false;
        var target = info.AppearanceTarget;
        if (target.Is(CustomRoles.Dracula)) return;
        if (Kenzokus.Contains(target.PlayerId))
        {
            Logger.Info($"{target.GetNameWithRole()} は眷属なので吸えない", "Dracula");
            return;
        }
        int diechance = IRandom.Instance.Next(0, 100);
        int kenzokuchance = IRandom.Instance.Next(0, 100);

        SuicideTimer = 0f;
        Player.RpcResetAbilityCooldown();
        Player.SetKillCooldown(OptionKillCooldown.GetFloat());

        if (diechance < OptionDieChance.GetInt() + targetDieChanceBonus.GetValueOrDefault(target.PlayerId, 0) && Player.IsAlive())
        {
            targetDieChanceBonus.Remove(target.PlayerId);
            Kill.Attempt(Player, target, realKiller: Player, deathReason: CustomDeathReason.Bite);
            return;
        }

        targetDieChanceBonus[target.PlayerId] = Mathf.Min(100, targetDieChanceBonus.GetValueOrDefault(target.PlayerId, 0) + OptionDieChanceBonus.GetInt());

        if (kenzokuchance < OptionKenzokuChance.GetInt() && Kenzokus.Count < OptionKenzokucount.GetInt())
        {
            Kenzokus.Add(target.PlayerId);
            staticKenzokuid.Add(target.PlayerId);
            // 眷属はドラキュラの数として数える (元の陣営の人数から抜ける)
            PlayerState.GetByPlayerId(target.PlayerId).SetCountType(CountTypes.Dracula);
            Logger.Info($"{target.GetNameWithRole()} を眷属にした", "Dracula");
            Utils.NotifyRoles();
        }
    }

    /// <summary>ドラキュラが勝った時、生きている眷属も勝たせる</summary>
    static void AddKenzokuWinners()
    {
        foreach (var id in staticKenzokuid)
        {
            CustomWinnerHolder.WinnerIds.Add(id);
            CustomWinnerHolder.CantWinPlayerIds.Remove(id);
        }
    }
    // 眷属は元の勝ち方を失う (ドラキュラが死んで後を追った眷属も。Kenzokus はその時に空になるので、試合を通した一覧で見る)
    public override void CheckWinner(GameOverReason reason)
    {
        if (CustomWinnerHolder.WinnerTeam == (CustomWinner)CustomRoles.Dracula) return;
        foreach (var id in staticKenzokuid)
        {
            CustomWinnerHolder.WinnerIds.Remove(id);
            CustomWinnerHolder.CantWinPlayerIds.Add(id);
        }
    }

    public override void AfterMeetingTasks()
    {
        if (Player.IsAlive()) SuicideTimer = 0f;
    }
    public override void OnSpawn(bool initialState = false)
    {
        SuicideTimer = 0f;
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        return Kenzokus.Contains(seen.PlayerId) ? Utils.ColorString(RoleInfo.RoleColor, "▲") : "";
    }

    // 眷属になったことは、次の会議で本人にだけ知らせる (吸われた場では知らせない)。
    // 印は会議用の名前を送る前に決め、チャットは会議が始まってから送る
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return;
        foreach (var id in Kenzokus)
            if (Utils.GetPlayerById(id)?.IsAlive() == true && toldKenzokus.Add(id)) tellNow.Add(id);
    }
    public override void OnStartMeeting()
    {
        var ids = tellNow.ToArray();
        tellNow.Clear();
        foreach (var id in ids)
        {
            _ = After(() => Utils.SendMessage(GetString("DraculaKenzokuNotice"), id, Utils.ColorString(RoleInfo.RoleColor, GetString("Dracula"))), 4f, "Dracula Kenzoku Notice");
        }
    }
    string GetKenzokuMark(PlayerControl seer, PlayerControl seen, bool isForMeeting)
    {
        seen ??= seer;
        return seer == seen && toldKenzokus.Contains(seer.PlayerId) && Kenzokus.Contains(seer.PlayerId)
            ? Utils.ColorString(RoleInfo.RoleColor, "▲") : "";
    }

}
