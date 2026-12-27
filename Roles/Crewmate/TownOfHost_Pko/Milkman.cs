using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Patches;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Milkman : PortedRole, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Milkman),
            player => new Milkman(player),
            CustomRoles.Milkman,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 32900,
            SetupOptionItem,
            "mlk",
            "#f0f0e0",
            true,
            introSound: () => GetIntroSound(RoleTypes.Crewmate)
        );

    public Milkman(PlayerControl player)
        : base(RoleInfo, player, () => HasTask.True)
    {
        DeliveryCooldown = OptionDeliveryCooldown.GetFloat();
        MilkPerTask = OptionMilkPerTask.GetInt();

        deliveryMode = false;
        milkCount = 0;
        nowcool = DeliveryCooldown;
        LastCooltime = 0;
        pendingNotify = new();
        allDeliveredIds = new();
        rottenRecipients = new();
        diedThisRound = false;
    }

    static OptionItem OptionDeliveryCooldown;
    static float DeliveryCooldown;
    static OptionItem OptionMilkPerTask;
    static int MilkPerTask;
    static OptionItem OptionEnableRottenMilk;
    static OptionItem OptionRottenMilkChance;
    static OptionItem OptionRevealNameOnSurvive;

    enum OptionName
    {
        MilkmanDeliveryCooldown,
        MilkmanMilkPerTask,
        MilkmanEnableRottenMilk,
        MilkmanRottenMilkChance,
        MilkmanRevealNameOnSurvive,
    }

    static void SetupOptionItem()
    {
        OptionDeliveryCooldown = FloatOptionItem.Create(RoleInfo, OptionName.MilkmanDeliveryCooldown,
            new(0f, 180f, 0.5f), 30f, false).SetValueFormat(OptionFormat.Seconds);
        OptionMilkPerTask = IntegerOptionItem.Create(RoleInfo, OptionName.MilkmanMilkPerTask,
            new(1, 99, 1), 3, false).SetValueFormat(OptionFormat.Times);
        OptionEnableRottenMilk = BooleanOptionItem.Create(RoleInfo, OptionName.MilkmanEnableRottenMilk, false, false);
        OptionRottenMilkChance = IntegerOptionItem.Create(RoleInfo, OptionName.MilkmanRottenMilkChance,
            new(1, 100, 1), 5, false, OptionEnableRottenMilk).SetValueFormat(OptionFormat.Percent);
        OptionRevealNameOnSurvive = BooleanOptionItem.Create(RoleInfo, OptionName.MilkmanRevealNameOnSurvive, true, false);
    }

    bool deliveryMode;
    int milkCount;
    float nowcool;
    int LastCooltime;

    readonly HashSet<byte> pendingNotify;
    readonly HashSet<byte> allDeliveredIds;
    readonly HashSet<byte> rottenRecipients;
    bool diedThisRound;

    public float CalculateKillCooldown() => CanUseKillButton() ? DeliveryCooldown : 999f;
    public bool CanUseKillButton()
        => Player.IsAlive() && deliveryMode && milkCount > 0;
    public bool CanUseImpostorVentButton() => false;
    public bool CanUseSabotageButton() => false;

    public override bool CanClickUseVentButton => false;
    public override bool OnEnterVent(PlayerPhysics physics, int ventId) => false;

    public override void Add()
    {
        deliveryMode = false;
        milkCount = 0;
        nowcool = DeliveryCooldown;
        LastCooltime = 0;
        pendingNotify.Clear();
        allDeliveredIds.Clear();
        rottenRecipients.Clear();
        diedThisRound = false;

        SetPetAction(OnPetUsed);

        if (AmongUsClient.Instance.AmHost)
        {
            After(() =>
            {
                if (Player.IsAlive()) SwitchMode(false);
            }, 2f, "Milkman.InitEngineer");
        }
    }

    public override RoleTypes? AfterMeetingRole
        => deliveryMode ? RoleTypes.Impostor : RoleTypes.Engineer;

    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(false);
        if (!deliveryMode)
        {
            AURoleOptions.EngineerCooldown = Mathf.Max(nowcool, 0.1f);
            AURoleOptions.EngineerInVentMaxTime = 0f;
        }
    }

    private void OnPetUsed()
    {
        if (!Player.IsAlive()) return;
        SwitchMode(!deliveryMode);
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    private void SwitchMode(bool toDelivery)
    {
        deliveryMode = toDelivery;
        if (!Player.IsAlive()) return;

        foreach (var pc in Main.AllAlivePlayerControls)
        {
            var role = pc.GetCustomRole();
            if (role.IsImpostor())
                pc.RpcSetRoleDesync(
                    toDelivery ? RoleTypes.Scientist : role.GetRoleTypes(),
                    Player.GetClientId());
            if (Is(pc))
                pc.RpcSetRoleDesync(
                    toDelivery ? RoleTypes.Impostor : RoleTypes.Engineer,
                    Player.GetClientId());
        }

        if (toDelivery)
        {
            Player.SetKillCooldown(Mathf.Max(nowcool, 0.1f), delay: true);
        }
        else
        {
            Player.MarkDirtySettings();
            After(() =>
            {
                if (Player.IsAlive() && !deliveryMode)
                    Player.RpcResetAbilityCooldown(sync: true);
            }, 0.1f, "Milkman.TaskReset");
        }
    }

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (!Is(info.AttemptKiller) || info.IsSuicide) return;

        info.DoKill = false;
        if (!deliveryMode || milkCount <= 0) return;

        (_, var target) = info.AttemptTuple;

        if (allDeliveredIds.Contains(target.PlayerId))
        {
            Utils.SendMessage(
                $"<color={RoleInfo.RoleColorCode}>{string.Format(GetString("Milkman.AlreadyDelivered"), target.GetRealName())}</color>",
                Player.PlayerId);
            return;
        }

        milkCount--;
        allDeliveredIds.Add(target.PlayerId);

        bool isRotten = OptionEnableRottenMilk.GetBool()
            && IRandom.Instance.Next(1, 101) <= OptionRottenMilkChance.GetInt();

        if (isRotten)
            rottenRecipients.Add(target.PlayerId);
        else
            pendingNotify.Add(target.PlayerId);

        nowcool = DeliveryCooldown;
        Player.SetKillCooldown(DeliveryCooldown, delay: true);

        Utils.AddGameLog("Milkman",
            string.Format(GetString("Milkman.LogDeliver"), Player.ColoredName(), target.ColoredName(), (isRotten ? GetString("Milkman.Rotten") : "")));

        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override bool OnCompleteTask()
    {
        if (!AmongUsClient.Instance.AmHost) return true;

        milkCount += MilkPerTask;

        Utils.NotifyRoles(SpecifySeer: Player);
        return true;
    }

    public override void OnStartMeeting()
    {
        if (!AmongUsClient.Instance.AmHost) return;

        if (Player.IsAlive())
        {
            bool revealName = OptionRevealNameOnSurvive.GetBool();
            string myName = Player.GetRealName();

            foreach (var pid in pendingNotify.ToArray())
            {
                byte capturedPid = pid;
                _ = new LateTask(() =>
                {
                    var pc = Utils.GetPlayerById(capturedPid);
                    if (pc == null || !pc.IsAlive()) return;

                    string msg = revealName
                        ? string.Format(GetString("Milkman.AliveNamed"), myName)
                        : GetString("Milkman.Alive");
                    Utils.SendMessage(msg, capturedPid);
                }, 3f, $"Milkman.NotifySurvive.{pid}", true);
            }
            pendingNotify.Clear();
        }

        if (!Player.IsAlive() && diedThisRound && allDeliveredIds.Count > 0)
        {
            foreach (var pid in allDeliveredIds.ToArray())
            {
                byte capturedPid = pid;
                _ = new LateTask(() =>
                {
                    var pc = Utils.GetPlayerById(capturedPid);
                    if (pc == null || !pc.IsAlive() || pc.Data.Disconnected) return;
                    Utils.SendMessage(
                        GetString("Milkman.Dead"),
                        capturedPid);
                }, 3f, $"Milkman.NotifyDeath.{pid}", true);
            }
            diedThisRound = false;
        }

        if (deliveryMode)
        {
            deliveryMode = false;
        }
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;

        foreach (var pid in rottenRecipients.ToArray())
        {
            var pc = Utils.GetPlayerById(pid);
            if (pc == null || !pc.IsAlive()) continue;
            pc.SetRealKiller(Player);
            MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Poisoned, pid);
        }
        rottenRecipients.Clear();

        if (!Player.IsAlive() && !diedThisRound)
            diedThisRound = true;

        if (!Player.IsAlive()) return;

        SwitchMode(deliveryMode);
    }

    public override void OnMurderPlayerAsTarget(MurderInfo info)
    {
        if (info.IsSuicide) return;
        diedThisRound = true;

        if (!deliveryMode) return;
        if (!AmongUsClient.Instance.AmHost) return;

        deliveryMode = false;

        Player.RpcSetRoleDesync(RoleTypes.Engineer, Player.GetClientId());

        foreach (var pc in Main.AllAlivePlayerControls)
        {
            var role = pc.GetCustomRole();
            if (role.IsImpostor())
                pc.RpcSetRoleDesync(role.GetRoleTypes(), Player.GetClientId());
        }

        Logger.Info(
            $"[Milkman] {Player.Data?.PlainName()} が配達モードで死亡 → タスクモードに切替",
            "Milkman");
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (GameStates.CalledMeeting || GameStates.Intro) return;
        if (!player.IsAlive()) return;

        if (nowcool > 0) nowcool -= Time.fixedDeltaTime;
        else nowcool = 0;

        var now = (int)nowcool;
        if (now != LastCooltime)
        {
            if (now <= 0 && deliveryMode)
                player.SetKillCooldown(0.5f);
            LastCooltime = now;

            if (!deliveryMode)
                Player.MarkDirtySettings();

            if (player != PlayerControl.LocalPlayer)
                Utils.NotifyRoles(SpecifySeer: player);
        }
    }

    public override string GetProgressText(bool comms = false)
    {
        if (!Player.IsAlive()) return "";

        string mode = deliveryMode
            ? $"<color={RoleInfo.RoleColorCode}>{GetString("Milkman.ModeDeliver")}</color>"
            : $"<color=#aaaaaa>{GetString("Milkman.ModeTask")}</color>";

        if (!GameStates.CalledMeeting && !false)
            mode += $"<color=#ffffff>({LastCooltime})</color>";

        return $"<color={RoleInfo.RoleColorCode}>{string.Format(GetString("Milkman.Stock"), milkCount)}</color>{mode}";
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null,
        bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || seer.PlayerId != seen.PlayerId || !Player.IsAlive() || isForMeeting) return "";

        string size = isForHud ? "" : "<size=60%>";
        string color = RoleInfo.RoleColorCode;

        if (deliveryMode)
        {
            if (milkCount <= 0)
                return $"{size}<color=#888888>{GetString("Milkman.NoMilk")}</color>";
            return $"{size}<color={color}>{string.Format(GetString("Milkman.HowToDeliver"), milkCount)}</color>";
        }
        return $"{size}<color={color}>{string.Format(GetString("Milkman.HowToTask"), milkCount)}</color>";
    }

    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("Milkman.Button");
        return true;
    }
}
