using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Modules.SelfVoteManager;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Guardian : RoleBase, ISelfVoter, IGavelUser
{
    // 役職の元: TownOfHost-hamo
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Guardian),
            player => new Guardian(player),
            CustomRoles.Guardian,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 39400,
            SetupOptionItem,
            "grd",
            "#67E9FF"
        );

    public Guardian(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
    }

    static OptionItem OptionGuardDurationMeetings;
    static OptionItem OptionMaxSimultaneousGuards;
    static OptionItem OptionMaxLifetimeGuards;
    static OptionItem OptionRequiredTaskCount;
    static OptionItem OptionGuessShield;
    enum OptionName
    {
        GuardianGuardDurationMeetings,
        GuardianMaxSimultaneousGuards,
        GuardianMaxLifetimeGuards,
        GuardianRequiredTaskCount,
        GuardianGuessShield,
    }

    static void SetupOptionItem()
    {
        OptionGuardDurationMeetings = IntegerOptionItem.Create(RoleInfo, OptionName.GuardianGuardDurationMeetings,
            new(1, 10, 1), 2, false)
            .SetValueFormat(OptionFormat.Times);
        OptionMaxSimultaneousGuards = IntegerOptionItem.Create(RoleInfo, OptionName.GuardianMaxSimultaneousGuards,
            new(1, 14, 1), 1, false)
            .SetValueFormat(OptionFormat.Players);
        OptionMaxLifetimeGuards = IntegerOptionItem.Create(RoleInfo, OptionName.GuardianMaxLifetimeGuards,
            new(1, 14, 1), 3, false)
            .SetValueFormat(OptionFormat.Players);
        OptionRequiredTaskCount = IntegerOptionItem.Create(RoleInfo, OptionName.GuardianRequiredTaskCount,
            new(0, 8, 1), 3, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionGuessShield = StringOptionItem.Create(RoleInfo, OptionName.GuardianGuessShield, GuessShield.Selections, 0, false);
    }

    public static GuessShield.Mode GuessShieldFor(PlayerControl target)
    {
        if (target == null || OptionGuessShield == null) return GuessShield.Mode.None;
        foreach (var role in CustomRoleManager.AllActiveRoles.Values)
            if (role is Guardian g && g.Player.IsAlive() && g.guardedTargets.ContainsKey(target.PlayerId))
                return (GuessShield.Mode)OptionGuessShield.GetValue();
        return GuessShield.Mode.None;
    }

    private bool isGuardMode;
    private readonly Dictionary<byte, int> guardedTargets = new();
    private int countedDay = -1;
    private readonly HashSet<byte> lifetimeGuardedTargets = new();

    bool ISelfVoter.CanUseVoted() => Canuseability() && Player.IsAlive();

    private bool HasEnoughTasks()
        => OptionRequiredTaskCount.GetInt() <= 0
        || MyTaskState.HasCompletedEnoughCountOfTasks(OptionRequiredTaskCount.GetInt());

    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Canuseability()) return true;
        if (!Is(voter)) return true;

        if (CheckSelfVoteMode(Player, votedForId, out var status))
        {
            if (status is VoteStatus.Self)
            {
                isGuardMode = !isGuardMode;
                Utils.SendMessage(
                    string.Format(GetString("SkillMode"), GetString("Mode.Guardian"), GetString("Vote.Guardian"))
                    + GetString("VoteSkillMode"),
                    Player.PlayerId);
            }
            if (status is VoteStatus.Skip)
                Utils.SendMessage(GetString("VoteSkillFin"), Player.PlayerId);

            if (status is VoteStatus.Vote)
            {
                TryGuard(votedForId);
            }

            SetMode(Player, status is VoteStatus.Self);
            return false;
        }

        return true;
    }

    private void TryGuard(byte targetId)
    {
        if (targetId == Player.PlayerId)
        {
            Utils.SendMessage(GetString("Guardian.CannotGuardSelf"), Player.PlayerId);
            return;
        }

        var target = Utils.GetPlayerById(targetId);
        if (target == null || !target.IsAlive())
        {
            Utils.SendMessage(GetString("VoteSkillFin"), Player.PlayerId);
            return;
        }

        if (guardedTargets.ContainsKey(targetId))
        {
            Utils.SendMessage(GetString("Guardian.AlreadyGuarding"), Player.PlayerId);
            return;
        }

        foreach (var id in guardedTargets.Keys.ToList())
            if (Utils.GetPlayerById(id) is not PlayerControl guarded || !guarded.IsAlive()) guardedTargets.Remove(id);
        if (guardedTargets.Count >= OptionMaxSimultaneousGuards.GetInt())
        {
            Utils.SendMessage(GetString("Guardian.SimultaneousLimitReached"), Player.PlayerId);
            return;
        }

        if (!lifetimeGuardedTargets.Contains(targetId)
            && lifetimeGuardedTargets.Count >= OptionMaxLifetimeGuards.GetInt())
        {
            Utils.SendMessage(GetString("Guardian.LifetimeLimitReached"), Player.PlayerId);
            return;
        }

        if (!HasEnoughTasks())
        {
            Utils.SendMessage(GetString("Guardian.NotEnoughTasks"), Player.PlayerId);
            return;
        }

        guardedTargets[targetId] = OptionGuardDurationMeetings.GetInt() + 1;
        lifetimeGuardedTargets.Add(targetId);

        Utils.SendMessage(
            string.Format(GetString("Guardian.StartGuarding"), target.ColoredName()),
            Player.PlayerId);
        Utils.SendMessage(GetString("Guardian.YouAreGuarded"), targetId);

        Utils.AddGameLog("Guardian",
            $"{Player.ColoredName()}が{target.ColoredName()}を守護し始めた");
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;

        if (!MeetingStates.OncePerDay(ref countedDay)) return;
        var expired = new List<byte>();
        var keys = guardedTargets.Keys.ToList();
        foreach (var id in keys)
        {
            guardedTargets[id]--;
            if (guardedTargets[id] <= 0)
                expired.Add(id);
        }
        foreach (var id in expired)
        {
            guardedTargets.Remove(id);
            var p = Utils.GetPlayerById(id);
            if (p != null)
                Utils.SendMessage(GetString("Guardian.GuardExpired"), id);
        }

        isGuardMode = false;
    }

    public override bool OnCheckMurderAsTarget(MurderInfo info) => true;

    public bool IsGuarding(byte targetId) => guardedTargets.ContainsKey(targetId);

    public void Sacrifice(PlayerControl target)
    {
        if (target == null) return;
        guardedTargets.Remove(target.PlayerId);

        Utils.SendMessage(string.Format(GetString("Guardian.SacrificeAnnounce"),
            Player.ColoredName(),
            target.ColoredName()));

        Utils.AddGameLog("Guardian",
            $"{Player.ColoredName()}が{target.ColoredName()}の身代わりになって死亡した");

        if (Player.IsAlive())
            Kill.Suicide(Player);
    }

    public static Guardian FindGuardianFor(byte targetId)
    {
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (!pc.Is(CustomRoles.Guardian)) continue;
            if (pc.GetRoleClass() is Guardian g && g.IsGuarding(targetId))
                return g;
        }
        return null;
    }
}
