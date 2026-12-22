using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

/// <summary>
/// 迷者。クルーだが誰でもキルできる。ただしキルは決めた回数だけ。
/// キルを使い切った時、クルーを 1 人もキルしていなければ英雄に、1 人でもキルしていれば罪人になる。
/// 使い切る前にクルーが決めた人数死ぬと弔人になる。迷者のまま試合が終わると勝てない。
/// </summary>
public sealed class Stray : RoleBase, IKiller, IUsePetButton
{
    // 役職の元: TownOfHost_Pko
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Stray),
            player => new Stray(player),
            CustomRoles.Stray,
            // ペットで撃つ設定の時は、本人の画面でもクルーのまま
            () => ShootsWithPet ? RoleTypes.Crewmate : RoleTypes.Impostor,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 39200,
            SetupOptionItem,
            "str",
            "#ffffff",
            isDesyncImpostor: true,
            countType: CountTypes.None
        );
    public Stray(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.ForRecompute)
    {
        petKill = new(this);
        petKill.Restart(OptionKillCool.GetFloat());
        KillCount = OptionKillCount.GetInt();
        CanChangeHero = true;
    }
    static OptionItem OptionKillCool;
    static OptionItem OptionKillCount;
    // 英雄の設定
    public static OptionItem OptHeroNeedTaskCount;
    public static OptionItem OptHeroFlash;
    // 罪人の設定
    public static OptionItem OptionNeedToDead;
    public static OptionItem OptionDeathType;
    // 弔人の設定
    static OptionItem OptionMournerDeadCount;
    public static OptionItem OptionCanSeeRoleCount;
    public static OptionItem OptNeedTaskCount;
    int KillCount;
    bool CanChangeHero;
    readonly HashSet<byte> DeadCrewid = new();
    enum OptionName
    {
        SheriffShootWithPet,
        StrayKillLimit,
        HeroNeedTaskCount,
        HeroKillFlash,
        SinnerNeedToDeath,
        SinnerDeathType,
        MournerDeadCount,
        MournerNeedTaskCount,
        MournerSeeRoleCount
    }
    public enum DeathType
    {
        Kill,
        Vote
    }
    private static void SetupOptionItem()
    {
        OptionKillCool = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        ShootWithPet = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffShootWithPet, false, false);
        OptionKillCount = IntegerOptionItem.Create(RoleInfo, OptionName.StrayKillLimit, new(1, 14, 1), 2, false)
            .SetValueFormat(OptionFormat.Times);
        Options.OverrideTasksData.Create(RoleInfo);

        // 英雄
        OptHeroNeedTaskCount = IntegerOptionItem.Create(RoleInfo, OptionName.HeroNeedTaskCount, new(1, 255, 1), 5, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptHeroFlash = BooleanOptionItem.Create(RoleInfo, OptionName.HeroKillFlash, true, false);
        // 罪人
        OptionNeedToDead = BooleanOptionItem.Create(RoleInfo, OptionName.SinnerNeedToDeath, true, false);
        OptionDeathType = StringOptionItem.Create(RoleInfo, OptionName.SinnerDeathType, Enum.GetNames(typeof(DeathType)), 0, false, OptionNeedToDead);
        // 弔人
        OptionMournerDeadCount = IntegerOptionItem.Create(RoleInfo, OptionName.MournerDeadCount, new(1, 14, 1), 5, false)
            .SetValueFormat(OptionFormat.Players);
        OptNeedTaskCount = IntegerOptionItem.Create(RoleInfo, OptionName.MournerNeedTaskCount, new(1, 255, 1), 4, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionCanSeeRoleCount = IntegerOptionItem.Create(RoleInfo, OptionName.MournerSeeRoleCount, new(1, 14, 1), 2, false)
            .SetValueFormat(OptionFormat.Players);
    }
    // ---- ペットで撃つ (本人の画面でもクルーのまま) ----
    private static OptionItem ShootWithPet;
    public static bool ShootsWithPet => ShootWithPet?.GetBool() ?? false;
    readonly PetKill petKill;
    public void OnInitialKillCooldown(float seconds) => petKill.Restart(seconds);
    public override RoleTypes? CurrentSelfRole => ShootsWithPet ? RoleTypes.Crewmate : null;
    bool IUsePetButton.UsesPet => ShootsWithPet;
    string IUsePetButton.PetButtonText => TownOfHostL.Translator.GetString("KillButtonText");
    bool IUsePetButton.PetReplacesKillButton => true;
    void IUsePetButton.OnPet()
    {
        if (ShootsWithPet && CanUseKillButton()) petKill.TryShoot(OptionKillCool.GetFloat());
    }
    public override void AfterMeetingTasks()
    {
        if (ShootsWithPet) petKill.Restart(OptionKillCool.GetFloat());
    }

    public float CalculateKillCooldown() => OptionKillCool.GetFloat();
    public bool CanUseKillButton() => Player.IsAlive() && KillCount > 0;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInGame) return;
        if (ShootsWithPet) petKill.Tick();
        foreach (var p in Main.AllPlayerControls)
            if (p.Is(CustomRoleTypes.Crewmate) && !p.IsAlive()) DeadCrewid.Add(p.PlayerId);
        if (DeadCrewid.Count >= OptionMournerDeadCount.GetInt() && Player.IsAlive())
            Player.RpcChangeRole(CustomRoles.Mourner);
    }
    // 迷者のままだと勝てない
    public override void CheckWinner(GameOverReason reason)
    {
        CustomWinnerHolder.CantWinPlayerIds.Add(Player.PlayerId);
        CustomWinnerHolder.WinnerIds.Remove(Player.PlayerId);
    }
    public override int? UsesRemaining => KillCount;
    public override string GetProgressText(bool comms = false) => Utils.ColorString(Color.yellow, $"({KillCount})") + (ShootsWithPet && CanUseKillButton() ? petKill.CooldownText : "");

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (KillCount <= 0)
        {
            info.DoKill = false;
        }
    }
    // 守りで止められたキルは数えない
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (info.IsSuicide || KillCount <= 0) return;
        // クルーを 1 人でも斬ったら英雄にはなれない
        if (info.AttemptTarget.Is(CustomRoleTypes.Crewmate)) CanChangeHero = false;
        --KillCount;
        if (KillCount > 0) return;
        var next = CanChangeHero ? CustomRoles.Hero : CustomRoles.Sinner;
        // キルを済ませてから役職を替える
        _ = After(() =>
        {
            if (Player != null && Player.Is(CustomRoles.Stray)) Player.RpcChangeRole(next);
        }, 0.2f, "Stray.Change");
    }
}

/// <summary>英雄。タスクを決めた数終えないとクルーとして勝てない。死ぬと全員に役職が見える (設定で全員にキルフラッシュ)。</summary>
public sealed class Hero : RoleBase
{
    // 役職の元: TownOfHost_Pko
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Hero),
            player => new Hero(player),
            CustomRoles.Hero,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 39300, // 並び順だけに使う (メニューには出さない)
            null,
            "her",
            "#ffd700",
            flags: RoleFlags.DontShowOption
        );
    public Hero(PlayerControl player) : base(RoleInfo, player, () => HasTask.ForRecompute) { }

    public override void CheckWinner(GameOverReason reason)
    {
        if (CustomWinnerHolder.WinnerTeam is not CustomWinner.Crewmate) return;
        if (MyTaskState.HasCompletedEnoughCountOfTasks(Stray.OptHeroNeedTaskCount.GetInt())) return;
        CustomWinnerHolder.CantWinPlayerIds.Add(Player.PlayerId);
        CustomWinnerHolder.WinnerIds.Remove(Player.PlayerId);
    }
    public override void OnMurderPlayerAsTarget(MurderInfo info)
    {
        if (Stray.OptHeroFlash.GetBool()) Utils.AllPlayerKillFlash();
    }
    // 死んだら全員に役職が見える
    public override bool ShowsRoleTo(PlayerControl seer, bool isMeeting) => !Player.IsAlive();
}

/// <summary>罪人。タスクは無い。設定で、決めた死に方 (キル / 投票) で死なないとクルーが勝っても勝てない。</summary>
public sealed class Sinner : RoleBase
{
    // 役職の元: TownOfHost_Pko
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Sinner),
            player => new Sinner(player),
            CustomRoles.Sinner,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 39400, // 並び順だけに使う (メニューには出さない)
            null,
            "sin",
            "#4d0505",
            countType: CountTypes.None,
            flags: RoleFlags.DontShowOption
        );
    public Sinner(PlayerControl player) : base(RoleInfo, player, () => HasTask.False)
    {
        IsKilled = false;
        IsExiled = false;
    }
    bool IsExiled;
    bool IsKilled;

    public override void OnMurderPlayerAsTarget(MurderInfo info) => IsKilled = true;
    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (exiled != null && exiled.PlayerId == Player.PlayerId) IsExiled = true;
    }
    public override void CheckWinner(GameOverReason reason)
    {
        if (CustomWinnerHolder.WinnerTeam is not CustomWinner.Crewmate) return;
        if (!Stray.OptionNeedToDead.GetBool()) return;
        bool ok = Stray.OptionDeathType.GetValue() == (int)Stray.DeathType.Vote ? IsExiled : IsKilled;
        if (ok) return;
        CustomWinnerHolder.CantWinPlayerIds.Add(Player.PlayerId);
        CustomWinnerHolder.WinnerIds.Remove(Player.PlayerId);
    }
}

/// <summary>弔人。タスクを決めた数終えないとクルーとして勝てない。死体の通報があると、その死体の役職を決めた人数まで知れる。</summary>
public sealed class Mourner : RoleBase
{
    // 役職の元: TownOfHost_Pko
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Mourner),
            player => new Mourner(player),
            CustomRoles.Mourner,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 39500, // 並び順だけに使う (メニューには出さない)
            null,
            "Mou",
            "#5f7285",
            countType: CountTypes.None,
            flags: RoleFlags.DontShowOption
        );
    public Mourner(PlayerControl player) : base(RoleInfo, player, () => HasTask.ForRecompute)
    {
        SeeCount = Stray.OptionCanSeeRoleCount.GetInt();
    }
    int SeeCount;
    readonly List<byte> SeeRoleTargets = new();

    public override void CheckWinner(GameOverReason reason)
    {
        if (CustomWinnerHolder.WinnerTeam is not CustomWinner.Crewmate) return;
        if (MyTaskState.HasCompletedEnoughCountOfTasks(Stray.OptNeedTaskCount.GetInt())) return;
        CustomWinnerHolder.CantWinPlayerIds.Add(Player.PlayerId);
        CustomWinnerHolder.WinnerIds.Remove(Player.PlayerId);
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (target == null || SeeCount <= 0 || !Player.IsAlive()) return;
        --SeeCount;
        SeeRoleTargets.Add(target.PlayerId);
        var id = target.PlayerId;
        _ = new LateTask(() => UseAbility(id), 5f, "Mourner.Tell");
    }
    public override bool KnowsRoleOf(PlayerControl seen, bool isMeeting) => Player.IsAlive() && SeeRoleTargets.Contains(seen.PlayerId);
    private void UseAbility(byte targetId)
    {
        var target = Utils.GetPlayerById(targetId);
        if (target == null) return;
        var role = target.GetTellResults(Player);
        string roleText = $"<b>{Utils.ColorString(Utils.GetRoleColor(role), Utils.GetRoleName(role))}</b>";
        var text = string.Format(GetString("MournerTellResult"), target.ColoredName(), roleText, SeeCount);
        Utils.SendMessage(text, Player.PlayerId, Utils.ColorString(RoleInfo.RoleColor, GetString("MournerTellTitle")));
    }
    public override string GetProgressText(bool comms = false)
    {
        var canUse = Player.IsAlive() && SeeCount > 0;
        return Utils.ColorString(canUse ? Color.cyan : Color.gray, $"({SeeCount})");
    }
}
