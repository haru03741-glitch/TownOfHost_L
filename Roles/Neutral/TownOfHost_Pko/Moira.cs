using System.Collections.Generic;
using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Neutral;

/// <summary>会議で自分に投票してから 2 人に投票すると、会議の後でその 2 人の役職が入れ替わる。使い切って生き残ると勝つ</summary>
public sealed class Moira : PortedRole, ISelfVoter
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Moira),
            player => new Moira(player),
            CustomRoles.Moira,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 994800,
            SetupOptionItem,
            "mor",
            "#c084fc",
            true,
            assignInfo: new RoleAssignInfo(CustomRoles.Moira, CustomRoleTypes.Neutral)
            {
                AssignCountRule = new(1, 1, 1)
            }
        );
    public Moira(PlayerControl player) : base(RoleInfo, player, () => HasTask.False) => swapsLeft = OptionMaxSwaps.GetInt();

    static OptionItem OptionMaxSwaps;
    static OptionItem OptionSwapVotes;
    static OptionItem OptionInstantWin;
    enum OptionName { MoiraMaxSwaps, MoiraSwapVotes, MoiraSokuji }
    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo);
        OptionMaxSwaps = IntegerOptionItem.Create(RoleInfo, OptionName.MoiraMaxSwaps, new(1, 10, 1), 3, false).SetValueFormat(OptionFormat.Times);
        OptionSwapVotes = BooleanOptionItem.Create(RoleInfo, OptionName.MoiraSwapVotes, false, false);
        OptionInstantWin = BooleanOptionItem.Create(RoleInfo, OptionName.MoiraSokuji, true, false);
    }

    const byte Nobody = byte.MaxValue;
    int swapsLeft;
    byte first = Nobody;
    byte second = Nobody;
    bool Decided => first != Nobody && second != Nobody;
    /// <summary>役職を入れ替えた人の、最初の役職</summary>
    readonly Dictionary<byte, CustomRoles> original = new();

    bool CanSwap => swapsLeft > 0 && Player.IsAlive() && !Decided;
    bool ISelfVoter.CanUseVoted() => CanSwap;
    bool ISelfVoter.IsCantUse() => !CanSwap;

    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !CanSwap || !SelfVoteManager.Canuseability()) return true;
        switch (SelfVoteManager.SelfVotePick(Player, votedForId, "Mode.Moira", "Vote.Moira"))
        {
            case SelfVoteManager.PickResult.Pass:
                return true;
            case SelfVoteManager.PickResult.Cancel:
                first = Nobody;
                return false;
        }
        if (Utils.GetPlayerById(votedForId) is not { } target || !target.IsAlive()) return false;
        if (first == Nobody)
        {
            first = votedForId;
            Tell(string.Format(GetString("MoiraFirst"), target.ColoredName()));
        }
        else if (votedForId != first)
        {
            second = votedForId;
            Tell(string.Format(GetString("MoiraDecided"), Utils.GetPlayerById(first).ColoredName(), target.ColoredName()));
            Utils.NotifyRoles(SpecifySeer: Player);
            return false;
        }
        // 2 人目を選ぶまで、自分に投票し直さなくてよい
        SelfVoteManager.SetMode(Player, true);
        return false;
    }
    void Tell(string text) => Utils.SendMessage(text, Player.PlayerId, Utils.ColorString(RoleInfo.RoleColor, $"【{GetString("Mode.Moira")}】"));

    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        var vote = base.ModifyVote(voterId, sourceVotedForId, isIntentional);
        if (!OptionSwapVotes.GetBool() || !Decided) return vote;
        if (sourceVotedForId == first) vote.votedForId = second;
        else if (sourceVotedForId == second) vote.votedForId = first;
        return vote;
    }

    public override void OnStartMeeting() => first = second = Nobody;
    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        byte exiledId = exiled ? exiled.PlayerId : Nobody;
        if (exiledId == Player.PlayerId)
        {
            Revert();
            return;
        }
        if (Decided && first != exiledId && second != exiledId) Swap(Utils.GetPlayerById(first), Utils.GetPlayerById(second));
        first = second = Nobody;
    }

    void Swap(PlayerControl one, PlayerControl two)
    {
        if (one == null || two == null || !one.IsAlive() || !two.IsAlive() || !Player.IsAlive()) return;
        var (roleOne, roleTwo) = (one.GetCustomRole(), two.GetCustomRole());
        original.TryAdd(one.PlayerId, roleOne);
        original.TryAdd(two.PlayerId, roleTwo);
        one.RpcChangeRole(roleTwo);
        two.RpcChangeRole(roleOne);
        swapsLeft--;
        SendRoleInfoNextMeeting(one.PlayerId);
        SendRoleInfoNextMeeting(two.PlayerId);
        Utils.AddGameLog("Moira", string.Format(GetString("MoiraLog"), Player.ColoredName(), one.ColoredName(), two.ColoredName()));
        Announce(string.Format(GetString("MoiraSwapAnnounce"), one.ColoredName(), two.ColoredName()));
        if (swapsLeft > 0) return;
        Announce(string.Format(GetString("MoiraRevealed"), Player.ColoredName()));
        if (OptionInstantWin.GetBool()) Win();
    }
    // モイラが追放されると、入れ替えた役職は全部もとに戻る
    void Revert()
    {
        first = second = Nobody;
        if (original.Count == 0) return;
        foreach (var (id, role) in original)
            if (Utils.GetPlayerById(id) is { } pc && !pc.Data.Disconnected) pc.RpcChangeRole(role);
        original.Clear();
        Announce(string.Format(GetString("MoiraExiledRevert"), Player.ColoredName()));
    }
    // 追放の演出の間はチャットが見えないので、会議が閉じてから流す
    static void Announce(string text)
        => _ = new LateTask(() => Utils.SendMessage(text, title: Utils.ColorString(RoleInfo.RoleColor, $"【{Translator.GetString("Mode.Moira")}】")), 1f, "Moira.Announce");

    void Win()
    {
        if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Moira, Player.PlayerId)) CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);
    }
    public override void CheckWinner(GameOverReason reason)
    {
        if (Player.IsAlive() && swapsLeft <= 0 && CustomWinnerHolder.WinnerTeam != CustomWinner.Moira) Win();
    }

    protected override void RoleNameAsSeen(PlayerControl seer, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
    {
        if (seer.PlayerId == Player.PlayerId || swapsLeft > 0) return;
        enabled = true;
        addon = false;
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || seen.PlayerId == Player.PlayerId) return "";
        return seen.PlayerId == first ? Utils.ColorString(RoleInfo.RoleColor, "①") : seen.PlayerId == second ? Utils.ColorString(RoleInfo.RoleColor, "②") : "";
    }
    public override string GetProgressText(bool comms = false) => Utils.ColorString(RoleInfo.RoleColor, $"({swapsLeft})");
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || !Is(seen) || !Player.IsAlive()) return "";
        var key = swapsLeft <= 0 ? "MoiraLowerUsedUp" : Decided ? "MoiraLowerDecided" : first != Nobody ? "MoiraLowerSecond" : "MoiraLowerStart";
        var text = Utils.ColorString(RoleInfo.RoleColor, GetString(key));
        return isForHud ? text : $"<size=60%>{text}</size>";
    }
}
