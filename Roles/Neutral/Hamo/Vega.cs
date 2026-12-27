using System;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;

public sealed class Vega : PortedRole, IKiller, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Vega),
            player => new Vega(player),
            CustomRoles.Vega,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 78000,
            SetupOptionItems,
            "vg",
            "#f1d9d9",
            true,
            tab: TabGroup.UnitRoles,
            countType: CountTypes.MilkyWay,
            assignInfo: new RoleAssignInfo(CustomRoles.Vega, CustomRoleTypes.Neutral)
            {
                AssignCountRule = new(1, 1, 1),
                AssignUnitRoles = [CustomRoles.Vega, CustomRoles.Altair]
            },
            killingFaction: new(CountTypes.MilkyWay, CustomWinner.MilkyWay, 130, winnerRoles: [CustomRoles.Vega, CustomRoles.Altair])
        );
    public Vega(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.False
    )
    {
        KillCooldown = OptionKillCooldown.GetFloat();
        RendezvousCooldown = OptionRendezvousCooldown.GetFloat();
        HasImpostorVision = OptionHasImpostorVision.GetBool();
        VegaCanUseVent = OptionVegaCanUseVent.GetBool();
        AltairCanUseVent = OptionAltairCanUseVent.GetBool();
        BuffThreshold = OptionBuffThreshold.GetInt();
        KillCooldownThreshold = OptionKillCooldownThreshold.GetInt();
        KillCooldownAmount = OptionKillCooldownAmount.GetFloat();
        MinimumKillCooldown = OptionMinimumKillCooldown.GetFloat();
        RevealKillableFactions = OptionRevealKillableFactions.GetBool();
        RKFThreshold = OptionRKFThreshold.GetInt();
        FactionBasedStarColor = OptionFactionBasedStarColor.GetBool();
        AddWin = OptionAddWin.GetBool();

        RendezvousCount = 0;
        Rendezvoused = false;
        CanSeeKiller = false;
        SetAltair();
    }

    public static OptionItem OptionKillCooldown;
    private static OptionItem OptionRendezvousCooldown;
    public static OptionItem OptionHasImpostorVision;
    private static OptionItem OptionVegaCanUseVent;
    private static OptionItem OptionAltairCanUseVent;
    private static OptionItem OptionBuffThreshold;
    private static OptionItem OptionKillCooldownThreshold;
    private static OptionItem OptionKillCooldownAmount;
    private static OptionItem OptionMinimumKillCooldown;
    private static OptionItem OptionRevealKillableFactions;
    private static OptionItem OptionRKFThreshold;
    private static OptionItem OptionFactionBasedStarColor;
    private static OptionItem OptionAddWin;

    public static float KillCooldown;
    private static float RendezvousCooldown;
    public static bool HasImpostorVision;
    private static bool VegaCanUseVent;
    public static bool AltairCanUseVent;
    private static int BuffThreshold;
    private static int KillCooldownThreshold;
    private static float KillCooldownAmount;
    private static float MinimumKillCooldown;
    private static bool RevealKillableFactions;
    private static int RKFThreshold;
    public static bool FactionBasedStarColor;
    public static bool AddWin;
    private int RendezvousCount;
    private bool Rendezvoused;
    public bool CanSeeKiller;
    private PlayerControl Altair;

    public static readonly string TeamColor = "#f0e7a8";
    public static string TeamText => $"<color={TeamColor}>{GetString(CountTypes.MilkyWay.ToString())}</color>";

    enum OptionName
    {
        VegaRendezvousCooldown,
        VegaCanUseVent,
        VegaAltairCanUseVent,
        VegaBuffThreshold,
        VegaKillCooldownThreshold,
        VegaKillCooldownAmount,
        VegaMinimumKillCooldown,
        VegaRevealKillableFactions,
        VegaRKFThreshold,
        VegaFactionBasedStarColor,
        VegaAddWin
    }

    private static void SetupOptionItems()
    {
        SoloWinOption.Create(RoleInfo, defo: 0);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 30f, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionRendezvousCooldown = FloatOptionItem.Create(RoleInfo, OptionName.VegaRendezvousCooldown, new(0f, 180f, 0.5f), 15, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionHasImpostorVision = BooleanOptionItem.Create(RoleInfo, GeneralOption.ImpostorVision, true, false);
        OptionVegaCanUseVent = BooleanOptionItem.Create(RoleInfo, OptionName.VegaCanUseVent, true, false);
        OptionAltairCanUseVent = BooleanOptionItem.Create(RoleInfo, OptionName.VegaAltairCanUseVent, true, false);
        OptionBuffThreshold = IntegerOptionItem.Create(RoleInfo, OptionName.VegaBuffThreshold, new(1, 99, 1), 3, false)
                .SetValueFormat(OptionFormat.Times);
        OptionKillCooldownThreshold = IntegerOptionItem.Create(RoleInfo, OptionName.VegaKillCooldownThreshold, new(1, 99, 1), 6, false)
                .SetValueFormat(OptionFormat.Times);
        OptionKillCooldownAmount = FloatOptionItem.Create(RoleInfo, OptionName.VegaKillCooldownAmount, new(1f, 180f, 0.5f), 5f, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionMinimumKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.VegaMinimumKillCooldown, new(0.5f, 180f, 0.5f), 5f, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionRevealKillableFactions = BooleanOptionItem.Create(RoleInfo, OptionName.VegaRevealKillableFactions, false, false);
        OptionRKFThreshold = IntegerOptionItem.Create(RoleInfo, OptionName.VegaRKFThreshold, new(1, 99, 1), 8, false, OptionRevealKillableFactions)
                .SetValueFormat(OptionFormat.Times);
        OptionFactionBasedStarColor = BooleanOptionItem.Create(RoleInfo, OptionName.VegaFactionBasedStarColor, true, false, OptionRevealKillableFactions);
        OptionAddWin = BooleanOptionItem.Create(RoleInfo, OptionName.VegaAddWin, true, false);
    }

    public float CalculateKillCooldown() => RendezvousCooldown;
    public bool CanUseImpostorVentButton() => VegaCanUseVent;
    public bool CanUseSabotageButton() => false;
    public bool CanUseKillButton() => !Rendezvoused;
    public bool CanKill { get; private set; } = false;

    public override void ApplyGameOptions(IGameOptions opt) => opt.SetVision(HasImpostorVision);

    public override void OnIntroEnd() => SetAltair();
    public override void AfterMeetingTasks()
    {
        CheckAlive();
    }
    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner) => CheckAlive(exiled?.Object);

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        if (!Is(seer) || Altair == null) return "";
        return seen == Altair ? $"<color={TeamColor}>☆</color>" : "";
    }
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        info.DoKill = false;

        //なにしようとしてるの?だめだよ?
        if (info.AttemptTarget != Altair) return;

        //既にそのターンにしているならブロック
        if (Rendezvoused) return;
        RpcRendezvous();
        Player.SetKillCooldown(255, target: info.AttemptTarget, delay: true);
    }

    private void Rendezvous()
    {
        RendezvousCount++;
        Rendezvoused = true;

        if (BuffThreshold <= RendezvousCount)
        {
            //バフを与えましょう
            GiveBuff();
        }
        if (KillCooldownThreshold <= RendezvousCount)
        {
            //キルクールを下げてあげましょう
            KillCooldown -= KillCooldownAmount;
            if (MinimumKillCooldown > KillCooldown)
            {
                KillCooldown = MinimumKillCooldown;
            }
        }
        if (RKFThreshold <= RendezvousCount)
        {
            //見えるようにしてあげましょう
            if (RevealKillableFactions && !CanSeeKiller)
            {
                CanSeeKiller = true;
                Utils.NotifyRoles(SpecifySeer: Altair);
            }
        }

        if (AmongUsClient.Instance.AmHost)
        {
            Player.RpcProtectedMurderPlayer();
            Altair.RpcProtectedMurderPlayer();
        }
    }

    private PlayerControl SetAltair()
    {
        foreach (var state in PlayerState.AllPlayerStates)
        {
            if (state.Value.GetNowMainRole() == CustomRoles.Altair)
            {
                Altair = Utils.GetPlayerById(state.Key);
                if (Altair.GetRoleClass() is Altair altairClass)
                {
                    altairClass.SetVega(this);
                }
                Logger.Warn($"SET=> {state.Key}", "Vega");
                return Altair;
            }
        }
        Logger.Warn("Altairが見つかりませんでした", "Vega");
        return null;
    }

    private void GiveBuff()
    {
        //ホスト以外は処理しない
        if (!AmongUsClient.Instance.AmHost) return;
        if (Altair == null && SetAltair() == null) return;
        if (!Altair.IsAlive()) return;

        var addon = Altair.GivableAddons().Where(CheckAddon).OrderBy(x => Guid.NewGuid()).FirstOrDefault(CustomRoles.NotAssigned);

        if (addon == CustomRoles.NotAssigned) return;
        Altair.RpcChangeRole(addon);
        After(() => Utils.NotifyRoles(SpecifySeer: Player), 0.15f);
    }

    public static bool CheckAddon(CustomRoles role)
        => role.IsBuffAddon();

    public void RpcRendezvous()
    {
        Rendezvous();
    }

    public void CheckAlive(PlayerControl target = null)
    {
        Rendezvoused = false;

        //既に死亡しているなら処理しない
        if (!Player.IsAlive()) return;

        //ホストのみ処理
        if (AmongUsClient.Instance.AmHost)
        {
            //死亡or切断済みor役職が変化している
            if (Altair == null || target == Altair || !Altair.IsAlive() || Altair.GetCustomRole() != CustomRoles.Altair)
            {
                MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.FollowingSuicide, Player.PlayerId);
            }
        }
    }

    public bool CheckWin(ref CustomRoles winnerRole)
    {
        if (Altair == null || !AddWin) return false;

        return Check(Altair.PlayerId, CustomRoles.Altair);

        bool Check(byte playerId, CustomRoles role)
            => CustomWinnerHolder.WinnerIds.Contains(playerId) || CustomWinnerHolder.WinnerRoles.Contains(role);
    }
}
