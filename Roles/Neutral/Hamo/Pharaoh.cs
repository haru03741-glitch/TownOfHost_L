using System.Collections.Generic;
using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;

public sealed class Pharaoh : PortedRole, IKiller, ISystemTypeUpdateHook, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Pharaoh),
            player => new Pharaoh(player),
            CustomRoles.Pharaoh,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 85600,
            SetupOptionItem,
            "pha",
            "#A68B2B",
            true,
            countType: CountTypes.OutOfGame
        );

    public Pharaoh(PlayerControl player) : base(RoleInfo, player)
    {
        count = OptionInitialCount.GetInt();
        Instances[player.PlayerId] = this;
        Holdings.SubscribeShared(CustomRoleManager.MarkOthers, GetMarkOthers);
    }

    static OptionItem OptionKillCooldown;
    static OptionItem OptionInitialCount;
    static OptionItem OptionMarkExpireMeetings;
    static OptionItem OptionMarkOnlyPharaoh;

    enum OptionName
    {
        PharaohKillCooldown,
        PharaohInitialCount,
        PharaohMarkExpireMeetings,
        PharaohMarkOnlyPharaoh,
    }

    static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.PharaohKillCooldown,
            new(0.5f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionInitialCount = IntegerOptionItem.Create(RoleInfo, OptionName.PharaohInitialCount,
            new(1, 99, 1), 4, false)
            .SetValueFormat(OptionFormat.Times);
        OptionMarkExpireMeetings = IntegerOptionItem.Create(RoleInfo, OptionName.PharaohMarkExpireMeetings,
            new(1, 99, 1), 2, false)
            .SetValueFormat(OptionFormat.Turns);
        OptionMarkOnlyPharaoh = BooleanOptionItem.Create(RoleInfo, OptionName.PharaohMarkOnlyPharaoh, true, false);
    }

    private int count;
    private readonly Dictionary<byte, int> markedPlayers = new();

    private static readonly Dictionary<byte, Pharaoh> Instances = new();

    [Attributes.GameModuleInitializer]
    public static void Init()
    {
        Instances.Clear();
    }

    bool IKiller.CanKill => true;
    public bool CanUseKillButton() => Player.IsAlive();
    public bool CanUseImpostorVentButton() => true;
    public bool CanUseSabotageButton() => false;
    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (info.AttemptTarget == null) return;
        if (!markedPlayers.ContainsKey(info.AttemptTarget.PlayerId))
        {
            info.CanKill = false;
            return;
        }
    }

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (info.AttemptTarget == null) return;
        if (markedPlayers.Remove(info.AttemptTarget.PlayerId))
        {
            count++;
            Utils.AddGameLog("Pharaoh",
                string.Format(GetString("Pharaoh.LogKill"), Player.ColoredName(), info.AttemptTarget.ColoredName(), count));
        }
    }

    public bool UpdateReactorSystem(ReactorSystemType reactorSystem, byte amount) => !Player.IsAlive();
    public bool UpdateHeliSabotageSystem(HeliSabotageSystem heliSabotageSystem, byte amount) => !Player.IsAlive();
    public bool UpdateLifeSuppSystem(LifeSuppSystemType lifeSuppSystem, byte amount) => !Player.IsAlive();
    public bool UpdateHudOverrideSystem(HudOverrideSystemType hudOverrideSystem, byte amount) => !Player.IsAlive();
    public bool UpdateHqHudSystem(HqHudSystemType hqHudSystemType, byte amount) => !Player.IsAlive();
    public bool UpdateSwitchSystem(SwitchSystem switchSystem, byte amount) => !Player.IsAlive();
    public bool UpdateDoorsSystem(DoorsSystemType doorsSystem, byte amount) => true;

    public override void OnStartMeeting()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!Player.IsAlive()) return;

        if (count <= 0)
        {
            Utils.AddGameLog("Pharaoh",
                string.Format(GetString("Pharaoh.LogDeath"), Player.ColoredName()));
            Kill.Suicide(Player);
        }
    }

    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!AmongUsClient.Instance.AmHost) return true;
        if (votedForId != Player.PlayerId) return true;
        if (voter == null || voter.PlayerId == Player.PlayerId) return true;
        if (!Player.IsAlive()) return true;

        if (count > 0)
        {
            count--;
        }

        markedPlayers[voter.PlayerId] = OptionMarkExpireMeetings.GetInt();

        Utils.AddGameLog("Pharaoh",
            string.Format(GetString("Pharaoh.LogMark"), voter.ColoredName(), count));

        return true;
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;

        var expired = new List<byte>();
        var keys = new List<byte>(markedPlayers.Keys);
        foreach (var id in keys)
        {
            markedPlayers[id]--;
            if (markedPlayers[id] <= 0)
                expired.Add(id);
        }
        foreach (var id in expired)
            markedPlayers.Remove(id);

        if (!Player.IsAlive()) return;
        if (count <= 0) return;

        var votersForMe = new List<byte>();
        foreach (var kv in MeetingVoteManager.LastVotes)
        {
            if (kv.Value == Player.PlayerId && kv.Key != Player.PlayerId)
                votersForMe.Add(kv.Key);
        }
        if (votersForMe.Count <= count) return;

        var pool = new List<byte>(votersForMe);
        var rng = new System.Random();
        int markCount = System.Math.Min(count, pool.Count);
        for (int i = 0; i < markCount; i++)
        {
            int idx = rng.Next(pool.Count);
            var id = pool[idx];
            pool.RemoveAt(idx);
            markedPlayers[id] = OptionMarkExpireMeetings.GetInt();
        }

        Utils.AddGameLog("Pharaoh",
            string.Format(GetString("Pharaoh.LogRandomMarks"), Player.ColoredName(), markCount));
    }

    public static string GetMarkOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        foreach (var pharaoh in Instances.Values)
        {
            if (!pharaoh.Player.IsAlive()) continue;
            if (OptionMarkOnlyPharaoh?.GetBool() == true && seer != null && seer.PlayerId != pharaoh.Player.PlayerId && seer.IsAlive()) continue;
            if (pharaoh.markedPlayers.ContainsKey(seen.PlayerId))
                return Utils.ColorString(RoleInfo.RoleColor, "☥");
        }
        return "";
    }

    public bool CheckWin(ref CustomRoles winnerRole)
    {
        if (Player?.IsAlive() != true) return false;

        winnerRole = CustomRoles.Pharaoh;
        return true;
    }
}
