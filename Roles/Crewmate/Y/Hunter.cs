using System.Collections.Generic;
using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

using static TownOfHostL.Utils;
using TownOfHostL.Roles.Neutral;

namespace TownOfHostL.Roles.Crewmate;
public sealed class Hunter : RoleBase, IKiller, ISchrodingerCatOwner, IUsePetButton
{
    public static readonly SimpleRoleInfo RoleInfo =
         SimpleRoleInfo.Create(
            typeof(Hunter),
            player => new Hunter(player),
            CustomRoles.Hunter,
            // ペットで撃つ設定の時は、本人の画面でもクルーのまま
            () => ShootsWithPet ? RoleTypes.Crewmate : RoleTypes.Impostor,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewSheriff + 100,
            SetupOptionItem,
            "ハンター",
            "#f8cd46",
            true,
            introSound: () => GetIntroSound(RoleTypes.Crewmate),
            flags: RoleFlags.CrewKiller | RoleFlags.CountedAsKiller
        );
    public Hunter(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.False
    )
    {
        petKill = new(this);
        ShotLimit = ShotLimitOpt.GetInt();
        CurrentKillCooldown = KillCooldown.GetFloat();
        KnowTargetMadIsImpostor = OpKnowTargetMadIsImpostor.GetBool();
        isImpostor = 0;
    }

    private static OptionItem KillCooldown;
    private static OptionItem ShotLimitOpt;
    private static OptionItem CanKillAllAlive;
    private static OptionItem OptionIsInfoPoor;
    private static OptionItem OptionIsClumsy;
    public override bool IsInfoPoor => OptionIsInfoPoor.GetBool();
    public override bool IsClumsy => OptionIsClumsy.GetBool();
    private static OptionItem KnowTargetIsImpostor;
    private static OptionItem OpKnowTargetMadIsImpostor;
    private static bool KnowTargetMadIsImpostor;

    enum OptionName
    {
        SheriffShootWithPet,
        SheriffShotLimit,
        SheriffCanKillAllAlive,
        SheriffIsInfoPoor,
        SheriffIsClumsy,
        HunterKnowTargetIsImpostor,
        HunterKnowTargetMadIsImpostor,
    }
    public static Dictionary<CustomRoles, OptionItem> KillTargetOptions = new();
    public int ShotLimit = 0;
    public float CurrentKillCooldown = 30;
    int isImpostor = 0;
    public static readonly string[] KillOption =
    {
        "SheriffCanKillAll", "SheriffCanKillSeparately"
    };

    public SchrodingerCat.TeamType SchrodingerCatChangeTo => SchrodingerCat.TeamType.Crew;

    private static void SetupOptionItem()
    {
        KillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 2.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        ShootWithPet = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffShootWithPet, false, false);
        ShotLimitOpt = IntegerOptionItem.Create(RoleInfo, OptionName.SheriffShotLimit, new(1, 15, 1), 15, false)
            .SetValueFormat(OptionFormat.Times);
        CanKillAllAlive = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffCanKillAllAlive, true, false);
        OptionIsInfoPoor = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffIsInfoPoor, false, false);
        OptionIsClumsy = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffIsClumsy, false, false);
        KnowTargetIsImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.HunterKnowTargetIsImpostor, true, false);
        OpKnowTargetMadIsImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.HunterKnowTargetMadIsImpostor, true, false, KnowTargetIsImpostor);
        OverrideKilldistance.Create(RoleInfo);
        SaruWarningOption.AddTo(RoleInfo);
    }
    public override void Add()
    {
        var playerId = Player.PlayerId;
        CurrentKillCooldown = KillCooldown.GetFloat();
        isImpostor = 0;
        ShotLimit = ShotLimitOpt.GetInt();
        petKill.Restart(CurrentKillCooldown);
        Logger.Info($"{GetPlayerById(playerId)?.GetNameWithRole()} : 残り{ShotLimit}発", "Hunter");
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
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (Is(info.AttemptKiller) && !info.IsSuicide)
        {
            (var killer, var target) = info.AttemptTuple;
            ShotLimit--;

            switch(target.GetCustomRole().GetCustomRoleTypes())
            {
                case CustomRoleTypes.Impostor:
                    isImpostor = 1; break;
                case CustomRoleTypes.Madmate:
                    if(KnowTargetMadIsImpostor) isImpostor = 1;
                    else isImpostor = 0;
                    break;
                case CustomRoleTypes.Neutral:
                    isImpostor = 2; break;
                default:
                    isImpostor = 0; break;
            }

            NotifyRoles(SpecifySeer: killer);
            killer.ResetKillCooldown();
        }
    }
    public override int? UsesRemaining => ShotLimit;
    public override bool StealOneUse()
    {
        if (ShotLimit <= 0) return false;
        ShotLimit--;
        Logger.Info($"{Player.GetNameWithRole()} : 盗まれて残り{ShotLimit}発", "Hunter");
        return true;
    }
    public override string GetProgressText(bool comms = false) => ColorString(CanUseKillButton() ? Color.yellow : Color.gray, $"〈{ShotLimit}〉") + (ShootsWithPet && CanUseKillButton() ? petKill.CooldownText : "");

    public override string GetMark(PlayerControl seer, PlayerControl seen, bool isForMeeting = false)
    {
        //seenが省略の場合seer
        seen ??= seer;

        if (seen == seer && KnowTargetIsImpostor.GetBool())
        {
            if (isImpostor == 1)
                return ColorString(RoleInfo.RoleColor, "◎");
            if (isImpostor == 2)
                return ColorString(RoleInfo.RoleColor, "▽");
        }
        return string.Empty;
    }
    public override void OnStartMeeting()
    {
        isImpostor = 0;
    }
    public void OnSchrodingerCatKill(SchrodingerCat schrodingerCat)
    {
        if (SchrodingerCat.ConsumeBullet)
        {
            ShotLimit--;
        }
    }
}