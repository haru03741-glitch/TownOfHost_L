using System.Linq;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using AmongUs.GameOptions;
using UnityEngine;

namespace TownOfHostL.Roles.Impostor;

/// <summary>キルした相手の陣営で、次のキルクールが短くなったり長くなったりする</summary>
public sealed class Predator : PortedRole, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Predator),
            player => new Predator(player),
            CustomRoles.Predator,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 993600,
            SetupOptionItem,
            "Pdr"
        );
    public Predator(PlayerControl player) : base(RoleInfo, player) => killCooldown = OptionKillCooldown.GetFloat();

    static OptionItem OptionKillCooldown;
    static OptionItem OptionShorter;
    static OptionItem OptionLonger;
    static OptionItem OptionShorterBy;
    static OptionItem OptionLongerBy;
    static readonly CustomRoleTypes[] PickTypes = { CustomRoleTypes.Crewmate, CustomRoleTypes.Neutral };
    static readonly string[] PickNames = { "TeamCrewmate", "Neutral" };
    float killCooldown;

    enum OptionName { PredatorGensyo, PredatorZouka, PredatorGensyoCool, PredatorZoukaCool }

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, OptionBaseCoolTime, 35f, false).SetValueFormat(OptionFormat.Seconds);
        OptionShorter = StringOptionItem.Create(RoleInfo, OptionName.PredatorGensyo, PickNames, 0, false);
        OptionLonger = StringOptionItem.Create(RoleInfo, OptionName.PredatorZouka, PickNames, 1, false);
        OptionShorterBy = FloatOptionItem.Create(RoleInfo, OptionName.PredatorGensyoCool, OptionBaseCoolTime, 10f, false).SetValueFormat(OptionFormat.Seconds);
        OptionLongerBy = FloatOptionItem.Create(RoleInfo, OptionName.PredatorZoukaCool, OptionBaseCoolTime, 10f, false).SetValueFormat(OptionFormat.Seconds);
    }
    public float CalculateKillCooldown() => killCooldown;
    public override void AfterMeetingTasks() => killCooldown = OptionKillCooldown.GetFloat();

    // マッドメイトはクルーとして数える
    static bool Matches(PlayerControl target, OptionItem option)
        => PickTypes[option.GetValue()] == (target.Is(CustomRoleTypes.Madmate) ? CustomRoleTypes.Crewmate : target.GetCustomRole().GetCustomRoleTypes());
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (!Is(info.AttemptKiller) || info.IsSuicide) return;
        var (killer, target) = info.AttemptTuple;
        float normal = OptionKillCooldown.GetFloat();
        killCooldown = Matches(target, OptionLonger) ? normal + OptionLongerBy.GetFloat()
            : Matches(target, OptionShorter) ? Mathf.Max(0f, normal - OptionShorterBy.GetFloat()) : normal;
        killer.ResetKillCooldown();
        killer.SyncSettings();
        killer.SetKillCooldown();
    }
}
