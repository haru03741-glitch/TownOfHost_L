using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Roles.Crewmate;

/// <summary>TOH-K のサイキック: 誰かがキルされると、決めた確率でその場所からノイズメーカーの音が届く</summary>
public sealed class NoisePsychic : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(NoisePsychic),
            player => new NoisePsychic(player),
            CustomRoles.NoisePsychic,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 993000,
            SetupOptionItem,
            "Ps",
            "#a34fee"
        );
    public NoisePsychic(PlayerControl player) : base(RoleInfo, player)
        => Holdings.Subscribe(CustomRoleManager.BeforeMurderOthers, SoundDeath);

    static OptionItem OptionCallRate;
    static OptionItem OptionTaskAddRate;
    static OptionItem OptionAwakening;
    static OptionItem OptionTaskCount;
    bool awakened;

    enum OptionName { PsychicCallRate, PsychicTaskAddrate }

    private static void SetupOptionItem()
    {
        OptionCallRate = FloatOptionItem.Create(RoleInfo, OptionName.PsychicCallRate, new(0f, 100f, 1f), 50f, false).SetValueFormat(OptionFormat.Percent);
        OptionTaskAddRate = BooleanOptionItem.Create(RoleInfo, OptionName.PsychicTaskAddrate, false, false);
        OptionAwakening = BooleanOptionItem.Create(RoleInfo, GeneralOption.AbilityAwakening, false, false);
        OptionTaskCount = IntegerOptionItem.Create(RoleInfo, GeneralOption.cantaskcount, new(0, 255, 1), 5, false);
    }

    public override void Add() => awakened = !OptionAwakening.GetBool() || OptionTaskCount.GetInt() < 1;

    public override bool OnCompleteTask()
    {
        if (!awakened && MyTaskState.HasCompletedEnoughCountOfTasks(OptionTaskCount.GetInt()))
        {
            awakened = true;
            SendRoleInfoNextMeeting(Player.PlayerId);
        }
        return true;
    }
    public override CustomRoles Misidentify() => awakened ? CustomRoles.NotAssigned : CustomRoles.Crewmate;

    /// <summary>今の、音が届く確率 (%)</summary>
    float Chance()
    {
        int need = OptionTaskCount.GetInt();
        if (!MyTaskState.HasCompletedEnoughCountOfTasks(need)) return 0f;
        float rate = OptionCallRate.GetFloat();
        if (!OptionTaskAddRate.GetBool()) return rate;
        int rest = MyTaskState.AllTasksCount - need;
        return rest <= 0 ? rate : rate * Mathf.Clamp01((float)(MyTaskState.CompletedTasksCount - need) / rest);
    }

    static void SoundDeath(PlayerControl target)
    {
        foreach (var pc in Main.AllAlivePlayerControls)
            if (pc.GetRoleClass() is NoisePsychic { awakened: true } psychic && psychic.Chance() > IRandom.Instance.Next(100))
                target.SoundDeathTo(pc);
    }

    public override string GetProgressText(bool comms = false)
        => !awakened ? "" : comms ? "<color=#cccccc>(??)</color>" : $"<color={RoleInfo.RoleColorCode}>({Mathf.RoundToInt(Chance())}%)</color>";
}
