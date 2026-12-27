using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Impostor;

/// <summary>最初にキルした相手をソウルスレイブにする。スレイブがタスクを進めるとキルクールが短くなる</summary>
public sealed class Soulbinder : PortedRole, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Soulbinder),
            player => new Soulbinder(player),
            CustomRoles.Soulbinder,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 993900,
            SetupOptionItem,
            "slb"
        );
    public Soulbinder(PlayerControl player) : base(RoleInfo, player) => killCooldown = OptionKillCooldown.GetFloat();

    static OptionItem OptionKillCooldown;
    static OptionItem OptionMinKillCooldown;
    static OptionItem OptionDecrease;
    public static OptionItem OptionSlaveCooldown;
    static OptionItem OptionArrowTime;

    float killCooldown;
    byte slaveId = byte.MaxValue;
    string arrow = "";

    enum OptionName { HateKillerMinimumKillCool, SoulbinderDecreaseKillCool, SoulbinderSlaveAngelCool, SoulSlaveArrowtime }

    static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 2.5f), 35f, false).SetValueFormat(OptionFormat.Seconds);
        OptionMinKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.HateKillerMinimumKillCool, new(0f, 180f, 2.5f), 20f, false).SetValueFormat(OptionFormat.Seconds);
        ObjectOptionitem.Create(RoleInfo, "SoulSlave", true, null);
        OptionDecrease = FloatOptionItem.Create(RoleInfo, OptionName.SoulbinderDecreaseKillCool, new(0.5f, 180f, 0.5f), 1f, false).SetValueFormat(OptionFormat.Seconds);
        OptionSlaveCooldown = FloatOptionItem.Create(RoleInfo, OptionName.SoulbinderSlaveAngelCool, new(0.5f, 180f, 0.5f), 35f, false).SetValueFormat(OptionFormat.Seconds);
        OptionArrowTime = FloatOptionItem.Create(RoleInfo, OptionName.SoulSlaveArrowtime, new(0.5f, 180f, 0.5f), 7f, false).SetValueFormat(OptionFormat.Seconds);
        Options.OverrideTasksData.Create(RoleInfo, CustomRoles.SoulSlave, tasks: (true, 1, 1, 1));
    }
    public float CalculateKillCooldown() => killCooldown;

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (!AmongUsClient.Instance.AmHost || !Is(info.AttemptKiller) || info.IsSuicide || slaveId != byte.MaxValue) return;
        var target = info.AttemptTarget;
        slaveId = target.PlayerId;
        After(() => Enslave(target), 0.3f, "Soulbinder.Enslave");
    }
    void Enslave(PlayerControl target)
    {
        if (target == null || target.Data == null || target.Data.Disconnected || target.IsAlive()) return;
        GhostAbility.Make(target, CustomRoles.SoulSlave);
        if (target.GetRoleClass() is not SoulSlave slave) return;
        slave.OwnerId = Player.PlayerId;
        target.GiveNewTasks();
        SendRoleInfoNextMeeting(target.PlayerId);
        Utils.AddGameLog("Soulbinder", string.Format(GetString("SoulbinderLog"), Player.ColoredName(), target.ColoredName()));
    }

    /// <summary>スレイブがタスクを 1 つ終えた</summary>
    public void OnSlaveTask()
    {
        killCooldown = Mathf.Max(Mathf.Min(OptionMinKillCooldown.GetFloat(), killCooldown), killCooldown - OptionDecrease.GetFloat());
        if (!Player.IsAlive()) return;
        Player.ResetKillCooldown();
        Player.MarkDirtySettings();
        Utils.NotifyRoles(SpecifySeer: Player);
    }
    /// <summary>スレイブが守護のボタンで指した相手の向きを、しばらく矢印で出す (向きは指した時のまま)</summary>
    public void Point(PlayerControl target)
    {
        if (arrow != "" || !Player.IsAlive()) return;
        Vector2 way = target.GetTruePosition() - Player.GetTruePosition();
        arrow = way.magnitude < 1f ? "・" : "→↗↑↖←↙↓↘"[(Mathf.RoundToInt(Mathf.Atan2(way.y, way.x) * Mathf.Rad2Deg / 45f) + 8) % 8].ToString();
        Utils.NotifyRoles(SpecifySeer: Player);
        After(() =>
        {
            arrow = "";
            Utils.NotifyRoles(SpecifySeer: Player);
        }, OptionArrowTime.GetFloat(), "Soulbinder.Arrow");
    }
    public override void AfterMeetingTasks() => arrow = "";

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        return isForMeeting || arrow == "" || !Is(seer) || !Is(seen) ? "" : Utils.ColorString(RoleInfo.RoleColor, arrow);
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        return Is(seer) && seen.PlayerId == slaveId ? Utils.ColorString(RoleInfo.RoleColor, "▲") : "";
    }
    public override string GetProgressText(bool comms = false) => slaveId == byte.MaxValue ? "" : Utils.ColorString(RoleInfo.RoleColor, $"({killCooldown:0.#}s)");
}

/// <summary>ソウルバインダーに縛られた幽霊</summary>
public sealed class SoulSlave : PortedRole, IGhostAbilityUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(SoulSlave),
            player => new SoulSlave(player),
            CustomRoles.SoulSlave,
            () => RoleTypes.GuardianAngel,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 995000,
            null,
            "sls",
            countType: CountTypes.OutOfGame,
            assignInfo: new RoleAssignInfo(CustomRoles.SoulSlave, CustomRoleTypes.Madmate)
            {
                IsInitiallyAssignableCallBack = () => false
            }
        );
    public SoulSlave(PlayerControl player) : base(RoleInfo, player, () => HasTask.ForRecompute) { }

    public byte OwnerId = byte.MaxValue;
    Soulbinder Owner => Utils.GetPlayerById(OwnerId)?.GetRoleClass() as Soulbinder;

    public override void ApplyGameOptions(IGameOptions opt) => AURoleOptions.GuardianAngelCooldown = Soulbinder.OptionSlaveCooldown.GetFloat();
    public override bool OnCompleteTask()
    {
        if (AmongUsClient.Instance.AmHost) Owner?.OnSlaveTask();
        return true;
    }
    void IGhostAbilityUser.UseGhostAbility(PlayerControl target)
    {
        Player.RpcResetAbilityCooldown();
        if (target != null) Owner?.Point(target);
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        return Is(seer) && seen.PlayerId == OwnerId ? Utils.ColorString(RoleInfo.RoleColor, "★") : "";
    }
}
