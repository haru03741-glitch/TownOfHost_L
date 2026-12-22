using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Neutral;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;
public sealed class SillySheriff : RoleBase, IKiller, ISchrodingerCatOwner, IUsePetButton
{
    public static readonly SimpleRoleInfo RoleInfo =
         SimpleRoleInfo.Create(
            typeof(SillySheriff),
            player => new SillySheriff(player),
            CustomRoles.SillySheriff,
            // ペットで撃つ設定の時は、本人の画面でもクルーのまま
            () => ShootsWithPet ? RoleTypes.Crewmate : RoleTypes.Impostor,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewSheriff + 200,
            SetupOptionItem,
            "バカシェリフ",
            "#f8cd46",
            true,
            introSound: () => GetIntroSound(RoleTypes.Crewmate),
            flags: RoleFlags.CrewKiller | RoleFlags.CountedAsKiller
        );
    public SillySheriff(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.False
    )
    {
        petKill = new(this);
        ShotLimit = ShotLimitOpt.GetInt();
        CurrentKillCooldown = KillCooldown.GetFloat();
        probability = Probability.GetInt();
        nowKillMotion = (KillMotionOption)OptionKillMotion.GetValue();
        nowSuicideMotion = (SuicideMotionOption)OptionSuicideMotion.GetValue();
    }

    private static OptionItem KillCooldown;
    private static OptionItem MisfireKillsTarget;
    private static OptionItem ShotLimitOpt;
    private static OptionItem OptionIsInfoPoor;
    private static OptionItem OptionIsClumsy;
    public override bool IsInfoPoor => OptionIsInfoPoor.GetBool();
    public override bool IsClumsy => OptionIsClumsy.GetBool();
    public static OptionItem Probability;
    public static OptionItem OptionKillMotion;
    public static OptionItem OptionSuicideMotion;
    private static OptionItem CanKillAllAlive;
    public static OptionItem CanKillNeutrals;
    enum OptionName
    {
        SheriffShootWithPet,
        SheriffMisfireKillsTarget,
        SheriffShotLimit,
        SheriffIsInfoPoor,
        SheriffIsClumsy,
        SillySheriffProbability,
        SillySheriffKillMotion,
        SillySheriffSuicideMotion,
        SheriffCanKillAllAlive,
        SheriffCanKillNeutrals,
        SheriffCanKill,
    }
    public static Dictionary<CustomRoles, OptionItem> KillTargetOptions = new();
    public static Dictionary<SchrodingerCat.TeamType, OptionItem> SchrodingerCatKillTargetOptions = new();
    public int ShotLimit = 0;
    public int probability = 0;
    public float CurrentKillCooldown = 30;
    public static readonly string[] KillOption =
    {
        "SheriffCanKillAll", "SheriffCanKillSeparately"
    };
    public enum KillMotionOption
    {
        Default,
        MotionNone
    };
    public enum SuicideMotionOption
    {
        Default,
        MotionKilled
    };
    KillMotionOption nowKillMotion;
    SuicideMotionOption nowSuicideMotion;
    public SchrodingerCat.TeamType SchrodingerCatChangeTo => SchrodingerCat.TeamType.Crew;

    private static void SetupOptionItem()
    {
        KillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 2.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        ShootWithPet = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffShootWithPet, false, false);
        ShotLimitOpt = IntegerOptionItem.Create(RoleInfo, OptionName.SheriffShotLimit, new(1, 15, 1), 15, false)
            .SetValueFormat(OptionFormat.Times);
        OptionIsInfoPoor = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffIsInfoPoor, false, false);
        OptionIsClumsy = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffIsClumsy, false, false);
        Probability = IntegerOptionItem.Create(RoleInfo, OptionName.SillySheriffProbability, new(0, 100, 5), 30, false)
            .SetValueFormat(OptionFormat.Percent);
        OptionKillMotion = StringOptionItem.Create(RoleInfo, OptionName.SillySheriffKillMotion, EnumHelper.GetAllNames<KillMotionOption>(), 0, false);
        OptionSuicideMotion = StringOptionItem.Create(RoleInfo, OptionName.SillySheriffSuicideMotion, EnumHelper.GetAllNames<SuicideMotionOption>(), 0, false);
        MisfireKillsTarget = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffMisfireKillsTarget, false, false);
        CanKillAllAlive = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffCanKillAllAlive, true, false);
        SetUpKillTargetOption(CustomRoles.Madmate);
        CanKillNeutrals = StringOptionItem.Create(RoleInfo, OptionName.SheriffCanKillNeutrals, KillOption, 0, false);
        SetUpNeutralOptions();
    }
    public static void SetUpNeutralOptions()
    {
        foreach (var neutral in CustomRolesHelper.AllStandardRoles.Where(x => x.IsNeutral()).ToArray())
        {
            if (neutral is CustomRoles.SchrodingerCat) continue;
            SetUpKillTargetOption(neutral, true, CanKillNeutrals);
        }
        foreach (var catType in EnumHelper.GetAllValues<SchrodingerCat.TeamType>())
        {
            if ((byte)catType < 50)
            {
                continue;
            }
            SetUpSchrodingerCatKillTargetOption(catType, true, CanKillNeutrals);
        }
    }
    public static void SetUpKillTargetOption(CustomRoles role, bool defaultValue = true, OptionItem parent = null)
    {
        if (parent == null) parent = RoleInfo.RoleOption;
        var roleName = Utils.GetRoleName(role);
        Dictionary<string, string> replacementDic = new() { { "%role%", Utils.ColorString(Utils.GetRoleColor(role), roleName) } };
        KillTargetOptions[role] = BooleanOptionItem.Create(OptionName.SheriffCanKill + "%role%", defaultValue, RoleInfo.Tab, false).SetParent(parent).SetKeyName($"{OptionName.SheriffCanKill}.{role}");
        KillTargetOptions[role].ReplacementDictionary = replacementDic;
    }
    public static void SetUpSchrodingerCatKillTargetOption(SchrodingerCat.TeamType catType, bool defaultValue = true, OptionItem parent = null)
    {
        parent ??= RoleInfo.RoleOption;
        // (%team%陣営)
        var inTeam = GetString("In%team%", new Dictionary<string, string>() { ["%team%"] = GetRoleString(catType.ToString()) });
        // シュレディンガーの猫(%team%陣営)
        var catInTeam = Utils.ColorString(SchrodingerCat.GetCatColor(catType), Utils.GetRoleName(CustomRoles.SchrodingerCat) + inTeam);
        Dictionary<string, string> replacementDic = new() { ["%role%"] = catInTeam };
        SchrodingerCatKillTargetOptions[catType] = BooleanOptionItem.Create(OptionName.SheriffCanKill + "%role%", defaultValue, RoleInfo.Tab, false).SetParent(parent).SetKeyName($"{OptionName.SheriffCanKill}.SchrodingerCat.{catType}");
        SchrodingerCatKillTargetOptions[catType].ReplacementDictionary = replacementDic;
    }
    public override void Add()
    {
        var playerId = Player.PlayerId;
        CurrentKillCooldown = KillCooldown.GetFloat();
        ShotLimit = ShotLimitOpt.GetInt();
        petKill.Restart(CurrentKillCooldown);
        Logger.Info($"{Utils.GetPlayerById(playerId)?.GetNameWithRole()} : 残り{ShotLimit}発", "SillySheriff");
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
        if (ShootsWithPet && CanUseKillButton()) petKill.TryShoot(CurrentKillCooldown);
    }
    public override void AfterMeetingTasks()
    {
        if (ShootsWithPet) petKill.Restart(CurrentKillCooldown);
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (ShootsWithPet) petKill.Tick();
    }

    public float CalculateKillCooldown() => CanUseKillButton() ? CurrentKillCooldown : 0f;
    public bool CanUseKillButton()
        => Player.IsAlive()
        && (CanKillAllAlive.GetBool() || GameStates.AlreadyDied)
        && ShotLimit > 0;
    public bool CanUseImpostorVentButton() => false;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(false);
    }
    // 押しで誤爆するか (OnCheckMurderBeforeGuards で 1 度だけ決め、相手も殺す誤爆の時に OnCheckMurderAsKiller へ渡す)
    bool misfirePending;
    // 弾切れの押しと、相手を殺さない誤爆はキルでないので、守りより前に振り分ける (押した相手の守りを使わせない)
    public bool OnCheckMurderBeforeGuards(MurderInfo info)
    {
        misfirePending = false;
        if (!Is(info.AttemptKiller) || info.IsSuicide) return true;
        (var killer, var target) = info.AttemptTuple;

        if (ShotLimit <= 0) return false;

        int chance = IRandom.Instance.Next(1, 101);
        // chance は 1〜100。キルできる相手は probability% で、キルできない相手は (100 - probability)% で誤爆する
        if ((CanBeKilledBy(target) && chance <= probability) || (!CanBeKilledBy(target) && chance > probability))
        {
            // 相手も殺す誤爆はキルなので、守りを通す (本人の死は OnCheckMurderAsKiller で起こす)
            if (MisfireKillsTarget.GetBool())
            {
                misfirePending = true;
                return true;
            }
            ShotLimit--;
            Logger.Info($"{killer.GetNameWithRole()} : 残り{ShotLimit}発", "SillySheriff");
            Misfire(killer, target);
            return false;
        }
        return true;
    }
    void Misfire(PlayerControl killer, PlayerControl target)
    {
        //自殺処理
        PlayerState.GetByPlayerId(killer.PlayerId).DeathReason = CustomDeathReason.Misfire;
        switch (nowSuicideMotion)
        {
            case SuicideMotionOption.Default://自殺モーション起こさない＝自身が自爆
                Kill.Suicide(killer);
                break;
            case SuicideMotionOption.MotionKilled://相手に切られる
                Kill.Force(target, killer);
                break;
        }
    }
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (!Is(info.AttemptKiller) || info.IsSuicide || !info.CanKill) return;
        (var killer, var target) = info.AttemptTuple;

        ShotLimit--;
        Logger.Info($"{killer.GetNameWithRole()} : 残り{ShotLimit}発", "SillySheriff");
        if (misfirePending)
        {
            misfirePending = false;
            Misfire(killer, target);
        }

        switch (nowKillMotion)
        {
            case KillMotionOption.MotionNone://キルモーション起こさない＝相手が自爆
                Kill.Suicide(target);
                // 自身は全くキルしないことになるのでキルクールセットする (ペットで撃つ時はクールをホストで数え直している。
                // キルボタンの無い本人の画面へ守られた演出を送らない)
                if (!ShootsWithPet) killer.SetKillCooldown();

                info.CanKill = false;
                return;//通常のキルは起こさない
        }

        // ここまで到達は通常キル
    }
    public override int? UsesRemaining => ShotLimit;
    public override bool StealOneUse()
    {
        if (ShotLimit <= 0) return false;
        ShotLimit--;
        Logger.Info($"{Player.GetNameWithRole()} : 盗まれて残り{ShotLimit}発", "SillySheriff");
        return true;
    }
    public override string GetProgressText(bool comms = false) => Utils.ColorString(CanUseKillButton() ? Color.yellow : Color.gray, $"〈{ShotLimit}〉") + (ShootsWithPet && CanUseKillButton() ? petKill.CooldownText : "");
    public static bool CanBeKilledBy(PlayerControl player)
    {
        var cRole = player.GetCustomRole();

        if (player.GetRoleClass() is SchrodingerCat schrodingerCat)
        {
            if (schrodingerCat.Team == SchrodingerCat.TeamType.None)
            {
                Logger.Warn($"シェリフ({player.GetRealName()})にキルされたシュレディンガーの猫のロールが変化していません", nameof(Sheriff));
                return false;
            }
            return schrodingerCat.Team switch
            {
                SchrodingerCat.TeamType.Mad => KillTargetOptions.TryGetValue(CustomRoles.Madmate, out var option) && option.GetBool(),
                SchrodingerCat.TeamType.Crew => false,
                _ => CanKillNeutrals.GetValue() == 0 || (SchrodingerCatKillTargetOptions.TryGetValue(schrodingerCat.Team, out var option) && option.GetBool()),
            };
        }

        return cRole.GetCustomRoleTypes() switch
        {
            CustomRoleTypes.Impostor => true,
            CustomRoleTypes.Madmate => KillTargetOptions.TryGetValue(CustomRoles.Madmate, out var option) && option.GetBool(),
            CustomRoleTypes.Neutral => CanKillNeutrals.GetValue() == 0 || !KillTargetOptions.TryGetValue(cRole, out var option) || option.GetBool(),
            _ => false,
        };
    }
    public void OnSchrodingerCatKill(SchrodingerCat schrodingerCat)
    {
        if (SchrodingerCat.ConsumeBullet)
        {
            ShotLimit--;
        }
    }
}