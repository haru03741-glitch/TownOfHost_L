using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;

using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

// From: TownOfHost_hamo
public sealed class VillainWolf : PortedRole, IImpostor, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(VillainWolf),
            player => new VillainWolf(player),
            CustomRoles.VillainWolf,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 41000,
            SetupOptionItem,
            "vw",
            "#ff1919",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );

    public VillainWolf(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCooldownBefore = OptionKillCooldown.GetFloat();
        KillCooldownAfter = OptionAwakenedKillCooldown.GetFloat();
        AwakenTurns = OptionAwakenTurns.GetInt();
        AwakenKills = OptionAwakenKills.GetInt();
        GiveAttribute = OptionGiveAttributeOnAwaken.GetBool();
        AttributesToGive = OptionAttributeToGive.GetNowRoleValue().ToList();

        KillCount = 0;
        TurnCount = 0;
        Awakened = false;
        MarkedVictims = new();

        Instances[player.PlayerId] = this;
        Holdings.SubscribeShared(CustomRoleManager.MarkOthers, GetMarkOthers);
    }

    [GameModuleInitializer]
    public static void Init()
    {
        Instances.Clear();
    }

    private static readonly Dictionary<byte, VillainWolf> Instances = new();

    static OptionItem OptionAwakenTurns;
    static OptionItem OptionAwakenKills;
    static OptionItem OptionKillCooldown;
    static OptionItem OptionAwakenedKillCooldown;
    static OptionItem OptionGiveAttributeOnAwaken;
    static AssignOptionItem OptionAttributeToGive;

    enum OptionName
    {
        VillainWolfAwakenTurns,
        VillainWolfAwakenKills,
        VillainWolfAwakenedKillCooldown,
        VillainWolfGiveAttributeOnAwaken,
        VillainWolfAttributeToGive
    }

    private float KillCooldownBefore;
    private float KillCooldownAfter;
    private int AwakenTurns;
    private int AwakenKills;
    private bool GiveAttribute;
    private List<CustomRoles> AttributesToGive = new();

    private int KillCount;
    private int TurnCount;
    public bool Awakened { get; private set; }
    private List<byte> MarkedVictims;

    private static void SetupOptionItem()
    {
        OptionAwakenTurns = IntegerOptionItem.Create(RoleInfo, OptionName.VillainWolfAwakenTurns, new(1, 10, 1), 4, false)
            .SetValueFormat(OptionFormat.Times);
        OptionAwakenKills = IntegerOptionItem.Create(RoleInfo, OptionName.VillainWolfAwakenKills, new(1, 10, 1), 3, false)
            .SetValueFormat(OptionFormat.Times);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0.5f, 60f, 0.5f), 29.5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionAwakenedKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.VillainWolfAwakenedKillCooldown, new(0.5f, 60f, 0.5f), 22.5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionGiveAttributeOnAwaken = BooleanOptionItem.Create(RoleInfo, OptionName.VillainWolfGiveAttributeOnAwaken, true, false);
        OptionAttributeToGive = AssignOptionItem.Create(RoleInfo, OptionName.VillainWolfAttributeToGive, 0, false, OptionGiveAttributeOnAwaken, false, false, false, false, true, TownOfHostL.Roles.Crewmate.Fortuner.RemoveAddon);
    }

    public override void ApplyGameOptions(IGameOptions opt) { }

    public bool CanUseSabotageButton() => true;
    public float CalculateKillCooldown() => Awakened ? KillCooldownAfter : KillCooldownBefore;

    private enum RPC_type
    {
        SetAwakened,
        AddMarkedVictim,
        SetProgress
    }

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (Awakened) return;

        var target = info.AttemptTarget;
        if (!MarkedVictims.Contains(target.PlayerId))
        {
            MarkedVictims.Add(target.PlayerId);
        }

        KillCount++;
        CheckAwaken();
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (Awakened) return;

        TurnCount++;
        CheckAwaken();
    }

    private void CheckAwaken()
    {
        if (Awakened) return;
        if (TurnCount < AwakenTurns && KillCount < AwakenKills) return;

        Awakened = true;

        Player.ResetKillCooldown();
        Player.SetKillCooldown();

        if (GiveAttribute)
        {
            var state = PlayerState.GetByPlayerId(Player.PlayerId);
            foreach (var addon in AttributesToGive)
                if (addon != CustomRoles.NotAssigned && !Player.Is(addon)) state.SetSubRole(addon);
        }

        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} が覚醒した (turns={TurnCount}, kills={KillCount})", "VillainWolf");
    }

    public override void OnStartMeeting()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (Awakened) return;
        if (Player?.IsAlive() != true) return;

        Utils.SendMessage(GetString("VillainWolfAliveNotice"));
    }

    public static string GetMarkOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        foreach (var wolf in Instances.Values)
        {
            if (wolf.MarkedVictims.Contains(seen.PlayerId))
                return Utils.ColorString(RoleInfo.RoleColor, "☾");
        }
        return "";
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        if (isForMeeting) return "";
        seen ??= seer;
        if (!Is(seer) || !Is(seen)) return "";

        return Awakened
            ? Utils.ColorString(RoleInfo.RoleColor, GetString("VillainWolfAwakenedText"))
            : Utils.ColorString(RoleInfo.RoleColor, $"{GetString("VillainWolfBeforeAwakenText")} ({TurnCount}/{AwakenTurns} , {KillCount}/{AwakenKills})");
    }
}
