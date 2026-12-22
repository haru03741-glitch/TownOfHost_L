using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Neutral;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;
public sealed class Sheriff : RoleBase, IKiller, ISchrodingerCatOwner, IUsePetButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Sheriff),
            player => new Sheriff(player),
            CustomRoles.Sheriff,
            // タスクを必要とする設定の時はタスクモード (クルー) で始まり、ペットで撃つ設定の時はずっとクルー
            () => RequiresTasks || ShootsWithPet ? RoleTypes.Crewmate : RoleTypes.Impostor,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewSheriff + 0,
            SetupOptionItem,
            "シェリフ",
            "#f8cd46",
            isDesyncImpostor: true,
            introSound: () => GetIntroSound(RoleTypes.Crewmate),
            flags: RoleFlags.CrewKiller | RoleFlags.CountedAsKiller
        );
    public Sheriff(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => RequiresTasks && !AppointedPlayerIds.Contains(player.PlayerId) ? HasTask.True : HasTask.False
    )
    {
        ShotLimit = ShotLimitOpt.GetInt();
        CurrentKillCooldown = KillCooldown.GetFloat();
        taskMode = true;
        nowcool = CurrentKillCooldown;
        lastCooltime = (int)nowcool;
    }

    private static OptionItem KillCooldown;
    private static OptionItem ShotLimitOpt;
    private static OptionItem OptionIsInfoPoor;
    private static OptionItem OptionIsClumsy;
    public override bool IsInfoPoor => OptionIsInfoPoor.GetBool();
    public override bool IsClumsy => OptionIsClumsy.GetBool();
    private static OptionItem CanKillAllAlive;
    private static OptionItem OptionMisfireKillsTarget;
    private static OptionItem OptionCanKillLovers;
    public static OptionItem CanKillNeutrals;
    // TownOfHost-hamo のシェリフと同じ: タスクを必要とする時は、ペットを撫でてタスクモードとキルモードを切り替える
    private static OptionItem StartInTaskMode;
    public static bool RequiresTasks => (StartInTaskMode?.GetBool() ?? false) && !ShootsWithPet;
    // キルボタンの代わりにペットで、キルの距離の中の一番近い人を撃つ。本人の画面でもクルーのまま (インポスターの役職を送らない)
    private static OptionItem ShootWithPet;
    public static bool ShootsWithPet => ShootWithPet?.GetBool() ?? false;
    enum OptionName
    {
        SheriffStartInTaskMode,
        SheriffMisfireKillsTarget,
        SheriffCanKillLovers,
        SheriffShootWithPet,
        SheriffShotLimit,
        SheriffIsInfoPoor,
        SheriffIsClumsy,
        SheriffCanKillAllAlive,
        SheriffCanKillNeutrals,
        SheriffCanKill,
    }
    public static Dictionary<CustomRoles, OptionItem> KillTargetOptions = new();
    public static Dictionary<SchrodingerCat.TeamType, OptionItem> SchrodingerCatKillTargetOptions = new();
    public int ShotLimit = 0;
    public float CurrentKillCooldown = 30;
    // タスクモード (本人の画面でクルー・タスクができる) か、キルモード (本人の画面でインポスター・キルできる) か
    bool taskMode;
    // キルのクール。タスクモードの間も減る。キルモードへ切り替えた時に、残りを本人のキルボタンへ入れる
    float nowcool;
    int lastCooltime;
    readonly RoleView.KillerMask killerMask = new();
    public static readonly string[] KillOption =
    {
        "SheriffCanKillAll", "SheriffCanKillSeparately"
    };

    public SchrodingerCat.TeamType SchrodingerCatChangeTo => SchrodingerCat.TeamType.Crew;

    private static void SetupOptionItem()
    {
        KillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        ShotLimitOpt = IntegerOptionItem.Create(RoleInfo, OptionName.SheriffShotLimit, new(1, 15, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptionIsInfoPoor = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffIsInfoPoor, false, false);
        OptionIsClumsy = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffIsClumsy, false, false);
        CanKillAllAlive = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffCanKillAllAlive, true, false);
        ShootWithPet = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffShootWithPet, false, false);
        StartInTaskMode = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffStartInTaskMode, true, false);
        Options.OverrideTasksData.Create(RoleInfo, StartInTaskMode);
        OptionMisfireKillsTarget = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffMisfireKillsTarget, false, false);
        OptionCanKillLovers = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffCanKillLovers, false, false);
        SaruWarningOption.AddTo(RoleInfo);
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
    /// <summary>村長に任命された人。弾数・キルクール・全員生存でのキル・誤射の扱いは村長の設定に従う</summary>
    public static readonly HashSet<byte> AppointedPlayerIds = new();
    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void InitAppointed() => AppointedPlayerIds.Clear();
    private bool IsAppointed => AppointedPlayerIds.Contains(Player.PlayerId);
    public override void Add()
    {
        var playerId = Player.PlayerId;
        CurrentKillCooldown = IsAppointed ? VillageChief.SheriffKillCooldown.GetFloat() : KillCooldown.GetFloat();
        ShotLimit = IsAppointed ? VillageChief.SheriffShotLimit.GetInt() : ShotLimitOpt.GetInt();
        // 任命されたシェリフはタスクを持たず、ずっとキルモード
        taskMode = EffectiveRequiresTasks;
        nowcool = CurrentKillCooldown;
        lastCooltime = (int)nowcool;
        killerMask.Clear();
        Logger.Info($"{Utils.GetPlayerById(playerId)?.GetNameWithRole()} : 残り{ShotLimit}発", "Sheriff");
    }
    bool EffectiveRequiresTasks => RequiresTasks && !IsAppointed;
    bool InTaskMode => EffectiveRequiresTasks && taskMode;

    public override RoleTypes? CurrentSelfRole => RequiresTasks ? (InTaskMode ? RoleTypes.Crewmate : RoleTypes.Impostor) : ShootsWithPet ? RoleTypes.Crewmate : null;
    // キルのクールをホストで数える (本人の画面にキルボタンが無い間)
    bool CountsCooldown => EffectiveRequiresTasks || ShootsWithPet;
    // 会議の始めにタスクモードへ戻している
    public override RoleTypes? AfterMeetingRole => CurrentSelfRole;
    bool IKiller.GhostDoesTasks => EffectiveRequiresTasks;
    public override bool CanTask() => EffectiveRequiresTasks && (taskMode || !Player.IsAlive()) && base.CanTask();

    public float CalculateKillCooldown() => CanUseKillButton() ? CurrentKillCooldown : 0f;
    public bool CanUseKillButton()
        => CanShoot()
        && !InTaskMode;
    bool CanShoot()
        => Player.IsAlive()
        && ((IsAppointed ? VillageChief.SheriffCanKillAllAlive.GetBool() : CanKillAllAlive.GetBool()) || GameStates.AlreadyDied)
        && ShotLimit > 0;
    public bool CanUseImpostorVentButton() => false;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(false);
    }

    // ---- ペットでモードを切り替える・撃つ ----
    bool IUsePetButton.UsesPet => EffectiveRequiresTasks || ShootsWithPet;
    string IUsePetButton.PetButtonText => TownOfHostL.Translator.GetString(EffectiveRequiresTasks ? "PetButtonSwitchMode" : "KillButtonText");
    bool IUsePetButton.PetReplacesKillButton => !EffectiveRequiresTasks;
    public override bool UsesOnPetButton => !EffectiveRequiresTasks && ShootsWithPet;
    void IUsePetButton.OnPet()
    {
        if (!EffectiveRequiresTasks)
        {
            if (ShootsWithPet) ShootByPet();
            return;
        }
        if (!Player.IsAlive() || ShotLimit <= 0) return;
        if (!killerMask.TryToggle()) return;
        SwitchMode(!taskMode);
        Logger.Info($"{Player.GetNameWithRole()} : {(taskMode ? "タスクモード" : "キルモード")}へ切り替え", "Sheriff");
    }

    void SwitchMode(bool toTaskMode)
    {
        taskMode = toTaskMode;
        if (!Player.IsAlive()) return;
        // キルモードの間は本人の画面で本人がインポスターになるので、本人の画面でキル系の役職に見える人を科学者に見せる
        if (!toTaskMode) killerMask.Hide(Player, includeHost: true);
        RoleView.SendIfChanged(Player, Player, toTaskMode ? RoleTypes.Crewmate : RoleTypes.Impostor);
        if (toTaskMode) killerMask.Restore(Player);
        Player.ResetKillCooldown();
        Player.MarkDirtySettings();
        if (!toTaskMode)
        {
            // 役職が客に届いてから、残りのクールをキルボタンへ入れる
            _ = After(() =>
            {
                if (!taskMode && Player.IsAlive()) Player.SetKillCooldown(Mathf.Max(nowcool, 0.1f), ForceProtect: true);
            }, 0.15f, "Sheriff.ModeCooldown", LateTaskUntil.Death);
        }
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    // キルボタンと同じ判定へ回す。弾・クール・相手の守り・誤射は、キルボタンで撃った時と同じに扱う
    void ShootByPet()
    {
        if (!Player.IsAlive() || !CanShoot() || nowcool > 0f) return;
        var target = PetKill.FindTarget(Player);
        if (target == null) return;
        Logger.Info($"{Player.GetNameWithRole()} : ペットで {target.GetNameWithRole()} を撃つ", "Sheriff");
        CustomRoleManager.OnCheckMurder(Player, target);
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !CountsCooldown) return;
        if (!Player.IsAlive() || !GameStates.IsInTask || GameStates.IsMeeting || GameStates.Intro) return;
        nowcool = System.Math.Max(0f, nowcool - Time.fixedDeltaTime);
        int now = (int)System.Math.Ceiling(nowcool);
        if (now == lastCooltime) return;
        lastCooltime = now;
        if (!Player.AmOwner) Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override void OnStartMeeting()
    {
        if (EffectiveRequiresTasks) taskMode = true;
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost || !CountsCooldown || !Player.IsAlive()) return;
        nowcool = CurrentKillCooldown;
        lastCooltime = (int)nowcool;
        if (!EffectiveRequiresTasks) return;
        // 暗転対策の身代わりを戻すまでは送らない (先に送ると、客の追放の締めの頭数が崩れて暗転しうる)
        AntiBlackout.RunAfterRevert(() =>
        {
            if (Player.GetRoleClass() == this) SwitchMode(true);
        });
    }

    public void OnInitialKillCooldown(float seconds)
    {
        nowcool = seconds;
        lastCooltime = (int)nowcool;
    }

    // キルを撃った後 (当てても外しても) はタスクモードへ戻り、クールを始め直す
    void AfterShot()
    {
        if (!CountsCooldown) return;
        nowcool = CurrentKillCooldown;
        lastCooltime = (int)nowcool;
        if (!EffectiveRequiresTasks) return;
        taskMode = true;
        // キルの処理を終えてから役職を送り直す
        _ = After(() => { if (taskMode) SwitchMode(true); }, 0.3f, "Sheriff.BackToTaskMode", LateTaskUntil.Death | LateTaskUntil.Meeting);
    }
    // 弾切れの押しと、相手を殺さない誤射はキルでないので、守りより前に振り分ける (押した相手の守りを使わせない)
    public bool OnCheckMurderBeforeGuards(MurderInfo info)
    {
        if (!Is(info.AttemptKiller) || info.IsSuicide) return true;
        (var killer, var target) = info.AttemptTuple;

        if (ShotLimit <= 0) return false;
        // タスクモードの間と、クールが残っている間は撃てない (キルモードへ切り替えた直後に客のボタンが早く押せた時)
        if (InTaskMode || (CountsCooldown && nowcool > 0f)) return false;
        // 相手も殺す誤射はキルなので、守りを通す (本人の死は OnCheckMurderAsKiller で起こす)
        if (CanBeKilledBy(target) || MisfireKillsTarget()) return true;

        ShotLimit--;
        Logger.Info($"{killer.GetNameWithRole()} : 残り{ShotLimit}発", "Sheriff");
        PlayerState.GetByPlayerId(killer.PlayerId).DeathReason = CustomDeathReason.Misfire;
        Kill.Suicide(killer);
        AfterShot();
        return false;
    }
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (!Is(info.AttemptKiller) || info.IsSuicide || !info.CanKill) return;
        (var killer, var target) = info.AttemptTuple;

        ShotLimit--;
        Logger.Info($"{killer.GetNameWithRole()} : 残り{ShotLimit}発", "Sheriff");
        if (!CanBeKilledBy(target))
        {
            // 村長の設定で、任命されたシェリフの誤射は相手も道連れにする (ここへ来るのは相手を殺す誤射だけ)
            PlayerState.GetByPlayerId(killer.PlayerId).DeathReason = CustomDeathReason.Misfire;
            Kill.Suicide(killer);
            AfterShot();
            return;
        }
        killer.ResetKillCooldown();
        AfterShot();
    }
    // 村長の設定で、任命されたシェリフの誤射は相手も道連れにする
    bool MisfireKillsTarget() => (IsAppointed ? VillageChief.SheriffMisfireKillsTarget : OptionMisfireKillsTarget).GetBool();
    public override int? UsesRemaining => ShotLimit;
    public override bool StealOneUse()
    {
        if (ShotLimit <= 0) return false;
        ShotLimit--;
        Logger.Info($"{Player.GetNameWithRole()} : 盗まれて残り{ShotLimit}発", "Sheriff");
        return true;
    }
    public override string GetProgressText(bool comms = false)
    {
        var text = Utils.ColorString(CanShoot() ? Color.yellow : Color.gray, $"〈{ShotLimit}〉");
        if (!CountsCooldown || !Player.IsAlive() || GameStates.IsMeeting) return text;
        if (!EffectiveRequiresTasks) return CanShoot() ? text + $"<color=#ffffff>({lastCooltime})</color>" : text;
        string mode = GetString(taskMode ? "SheriffTaskModeMark" : "SheriffKillModeMark");
        return text + Utils.ColorString(Color.yellow, $" {mode}") + $"<color=#ffffff>({lastCooltime})</color>";
    }
    public static bool CanBeKilledBy(PlayerControl player)
    {
        var cRole = player.GetCustomRole();
        if (OptionCanKillLovers.GetBool() && player.Is(CustomRoles.Lovers)) return true;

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