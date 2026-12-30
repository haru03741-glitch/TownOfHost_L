using System.Collections.Generic;

using AmongUs.GameOptions;
using Hazel;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Modules.SelfVoteManager;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Corexis : PortedRole, ISelfVoter, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Corexis),
            player => new Corexis(player),
            CustomRoles.Corexis,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 96100,
            SetupOptionItem,
            "Cor",
            "#06C755"
        );

    public Corexis(PlayerControl player) : base(RoleInfo, player)
    {
        abilityUseCount = OptionAbilityUseCount.GetInt();
        shareTurns = OptionShareTurns.GetInt();
        canKnowBeforeConnect = OptionCanKnowBeforeConnect.GetBool();
        canShareSamePlayerTwice = OptionCanShareSamePlayerTwice.GetBool();
        hasWill = OptionHasWill.GetBool();

        remainingUses = abilityUseCount;
        selectionState = SelectionState.None;
        firstTarget = byte.MaxValue;
        turnsSinceLastShare = int.MaxValue;
        pendingShares = new List<SharePair>();
        activeShares = new List<SharePair>();
        pastSharedPairs = new HashSet<(byte, byte)>();
    }

    static OptionItem OptionAbilityUseCount;
    static OptionItem OptionShareTurns;
    static OptionItem OptionCanKnowBeforeConnect;
    static OptionItem OptionCanShareSamePlayerTwice;
    static OptionItem OptionHasWill;

    enum OptionName
    {
        CorexisAbilityUseCount,
        CorexisShareTurns,
        CorexisCanKnowBeforeConnect,
        CorexisCanShareSamePlayerTwice,
        CorexisHasWill,
    }

    private enum SelectionState
    {
        None,
        WaitingFirstTarget,
        WaitingSecondTarget,
    }

    private readonly struct SharePair
    {
        public readonly byte PlayerA;
        public readonly byte PlayerB;
        public SharePair(byte a, byte b) { PlayerA = a; PlayerB = b; }
    }

    private readonly int abilityUseCount;
    private readonly int shareTurns;
    private readonly bool canKnowBeforeConnect;
    private readonly bool canShareSamePlayerTwice;
    private readonly bool hasWill;

    private int remainingUses;
    private SelectionState selectionState;
    private byte firstTarget;
    private int turnsSinceLastShare;
    private readonly List<SharePair> pendingShares;
    private readonly List<SharePair> activeShares;
    private readonly HashSet<(byte, byte)> pastSharedPairs;

    static void SetupOptionItem()
    {
        OptionAbilityUseCount = IntegerOptionItem.Create(RoleInfo, OptionName.CorexisAbilityUseCount,
            new(0, 99, 1), 3, false)
            .SetValueFormat(OptionFormat.Times);
        OptionShareTurns = IntegerOptionItem.Create(RoleInfo, OptionName.CorexisShareTurns,
            new(0, 99, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptionCanKnowBeforeConnect = BooleanOptionItem.Create(RoleInfo, OptionName.CorexisCanKnowBeforeConnect, false, false);
        OptionCanShareSamePlayerTwice = BooleanOptionItem.Create(RoleInfo, OptionName.CorexisCanShareSamePlayerTwice, false, false);
        OptionHasWill = BooleanOptionItem.Create(RoleInfo, OptionName.CorexisHasWill, true, false);
    }

    bool ISelfVoter.CanUseVoted() => Player.IsAlive() && remainingUses > 0 && turnsSinceLastShare >= shareTurns;

    GavelState IGavelUser.Gavel => new(((ISelfVoter)this).CanUseVoted(), Left: remainingUses);
    bool IGavelUser.OnGavel(PlayerControl target)
    {
        if (selectionState == SelectionState.None)
        {
            selectionState = SelectionState.WaitingFirstTarget;
            firstTarget = byte.MaxValue;
        }
        return GavelAbility.VoteFor(this, target.PlayerId);
    }
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !Canuseability()) return true;
        if (!Player.IsAlive() || remainingUses <= 0) return true;
        if (turnsSinceLastShare < shareTurns) return true;

        if (CheckSelfVoteMode(Player, votedForId, out var status))
        {
            if (status is VoteStatus.Self)
            {
                selectionState = SelectionState.WaitingFirstTarget;
                firstTarget = byte.MaxValue;
                Utils.SendMessage(GetString("Corexis.SelectFirstTarget"), Player.PlayerId);
                SetMode(Player, true);
                return false;
            }

            if (status is VoteStatus.Skip)
            {
                selectionState = SelectionState.None;
                firstTarget = byte.MaxValue;
                Utils.SendMessage(GetString("Corexis.Cancelled"), Player.PlayerId);
                SetMode(Player, false);
                return false;
            }

            if (status is VoteStatus.Vote)
            {
                if (votedForId == Player.PlayerId || votedForId >= 253)
                {
                    selectionState = SelectionState.None;
                    firstTarget = byte.MaxValue;
                    Utils.SendMessage(GetString("Corexis.InvalidTarget"), Player.PlayerId);
                    SetMode(Player, false);
                    return false;
                }

                if (selectionState == SelectionState.WaitingFirstTarget)
                {
                    firstTarget = votedForId;
                    selectionState = SelectionState.WaitingSecondTarget;
                    Utils.SendMessage(GetString("Corexis.SelectSecondTarget"), Player.PlayerId);
                    SetMode(Player, true);
                    return false;
                }

                if (selectionState == SelectionState.WaitingSecondTarget)
                {
                    var secondTarget = votedForId;
                    selectionState = SelectionState.None;

                    if (secondTarget == firstTarget && !canShareSamePlayerTwice)
                    {
                        Utils.SendMessage(GetString("Corexis.SameTargetError"), Player.PlayerId);
                        firstTarget = byte.MaxValue;
                        SetMode(Player, false);
                        return false;
                    }

                    var pair = MakePair(firstTarget, secondTarget);
                    if (!canShareSamePlayerTwice && pastSharedPairs.Contains(pair))
                    {
                        Utils.SendMessage(GetString("Corexis.AlreadySharedError"), Player.PlayerId);
                        firstTarget = byte.MaxValue;
                        SetMode(Player, false);
                        return false;
                    }

                    DoShare(firstTarget, secondTarget);
                    firstTarget = byte.MaxValue;
                    SetMode(Player, false);
                    return false;
                }
            }
        }

        return true;
    }

    private static (byte, byte) MakePair(byte a, byte b) => a < b ? (a, b) : (b, a);

    private void DoShare(byte a, byte b)
    {
        remainingUses--;
        turnsSinceLastShare = 0;
        pendingShares.Add(new SharePair(a, b));
        pastSharedPairs.Add(MakePair(a, b));

        Utils.SendMessage(GetString("Corexis.ShareRegistered"), Player.PlayerId);

        if (canKnowBeforeConnect)
        {
            var playerA = Utils.GetPlayerById(a);
            var playerB = Utils.GetPlayerById(b);
            if (playerA != null) Utils.SendMessage(GetString("Corexis.YouWereShared"), a);
            if (playerB != null) Utils.SendMessage(GetString("Corexis.YouWereShared"), b);
        }

        Utils.AddGameLog("Corexis",
            string.Format(GetString("Corexis.LogShare"), Player.ColoredName(), Utils.GetPlayerById(a).ColoredName(), Utils.GetPlayerById(b).ColoredName()));
    }

    public override void OnStartMeeting()
    {
        selectionState = SelectionState.None;
        firstTarget = byte.MaxValue;

        if (willTriggered && willTargets != null)
        {
            willTriggered = false;
            foreach (var id in willTargets)
            {
                var pc = Utils.GetPlayerById(id);
                if (pc == null || !pc.IsAlive()) continue;
                Utils.SendMessage(string.Format(GetString("Corexis.WillNotify"), Player.ColoredName()), id);
            }
        }

        if (turnsSinceLastShare < shareTurns)
        {
            turnsSinceLastShare++;
        }

        if (!Player.IsAlive() && pendingShares.Count > 0)
        {
            activeShares.AddRange(pendingShares);
            pendingShares.Clear();
        }

        if (turnsSinceLastShare >= shareTurns && pendingShares.Count > 0)
        {
            foreach (var pair in pendingShares)
            {
                NotifySharedLocations(pair);
                activeShares.Add(pair);
            }
            pendingShares.Clear();
        }
    }

    private void NotifySharedLocations(SharePair pair)
    {
        var playerA = Utils.GetPlayerById(pair.PlayerA);
        var playerB = Utils.GetPlayerById(pair.PlayerB);
        if (playerA == null || playerB == null) return;

        NotifyOneSide(playerA, playerB);
        NotifyOneSide(playerB, playerA);
    }

    private void NotifyOneSide(PlayerControl self, PlayerControl partner)
    {
        if (self == null || !self.IsAlive()) return;

        if (partner == null || !partner.IsAlive())
        {
            Utils.SendMessage(GetString("Corexis.PartnerNotInRoom"), self.PlayerId);
            return;
        }

        var psr = partner.GetPlainShipRoom();
        if (psr == null)
        {
            Utils.SendMessage(GetString("Corexis.PartnerNotInRoom"), self.PlayerId);
        }
        else
        {
            var roomName = GetString($"{psr.RoomId}");
            Utils.SendMessage(string.Format(GetString("Corexis.ShareNotify"), roomName), self.PlayerId);
        }
    }

    public override void OnPlayerDead(PlayerControl player)
    {
        if (!hasWill || !Is(player)) return;

        if (activeShares.Count == 0 && pendingShares.Count == 0) return;

        var targets = new HashSet<byte>();
        foreach (var pair in activeShares)
        {
            targets.Add(pair.PlayerA);
            targets.Add(pair.PlayerB);
        }
        foreach (var pair in pendingShares)
        {
            targets.Add(pair.PlayerA);
            targets.Add(pair.PlayerB);
        }
        willTargets = targets;
        willTriggered = true;
    }

    private HashSet<byte> willTargets;
    private bool willTriggered;

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || seer.PlayerId != seen.PlayerId || !Player.IsAlive()) return "";

        var prefix = isForHud ? "" : "<size=60%>";
        var c = RoleInfo.RoleColorCode;

        if (remainingUses <= 0)
            return $"{prefix}<color={c}>{GetString("Corexis.NoUses")}</color>";

        if (turnsSinceLastShare < shareTurns)
            return $"{prefix}<color={c}>{string.Format(GetString("Corexis.ShareIn"), shareTurns - turnsSinceLastShare)}</color>";

        return selectionState switch
        {
            SelectionState.WaitingFirstTarget => $"{prefix}<color={c}>{string.Format(GetString("Corexis.PickFirst"), remainingUses)}</color>",
            SelectionState.WaitingSecondTarget => $"{prefix}<color={c}>{string.Format(GetString("Corexis.PickSecond"), remainingUses)}</color>",
            _ => $"{prefix}<color={c}>{string.Format(GetString("Corexis.HowTo"), remainingUses)}</color>",
        };
    }

}
