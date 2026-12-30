using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Modules.SelfVoteManager;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Sender : PortedRole, ISelfVoter, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Sender),
            player => new Sender(player),
            CustomRoles.Sender,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 93500,
            SetupOptionItem,
            "snd",
            "#7FB3D5"
        );

    static OptionItem OptionUses;
    enum OptionName { SenderUses }

    static void SetupOptionItem()
    {
        OptionUses = IntegerOptionItem.Create(RoleInfo, OptionName.SenderUses, new(0, 999, 1), 5, false).SetValueFormat(OptionFormat.Times);
    }

    public Sender(PlayerControl player) : base(RoleInfo, player) { state = new(); }

    readonly SenderState state;

    GavelState IGavelUser.Gavel => new(state.Left(OptionUses.GetInt()) > 0, Left: state.Left(OptionUses.GetInt()));
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
        => state.CheckVote(Player, votedForId, voter, OptionUses.GetInt());

    public bool TryIntercept(string text) => state.TryIntercept(Player, text, OptionUses.GetInt());

    public override void OnStartMeeting() => state.Reset();

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(state.Left(OptionUses.GetInt()) > 0 ? RoleInfo.RoleColor : (UnityEngine.Color)StringHelper.CodeColor("#cccccc"), $"({state.Left(OptionUses.GetInt())})");

    public bool HasPending => state.HasPending;
    public void ClearPendingLocal() => state.HasPending = false;
}

public sealed class SenderState
{
    public int Used;
    byte pendingTarget = byte.MaxValue;

    public bool HasPending;

    public int Left(int max) => System.Math.Max(0, max - Used);
    public void Reset() { pendingTarget = byte.MaxValue; HasPending = false; }

    public bool CheckVote(PlayerControl me, byte votedForId, PlayerControl voter, int max)
    {
        if (!Canuseability() || voter.PlayerId != me.PlayerId || !me.IsAlive() || Left(max) <= 0) return true;
        if (!CheckSelfVoteMode(me, votedForId, out var status)) return true;
        if (status is VoteStatus.Self) Utils.SendMessage(GetString("SenderSelectMode"), me.PlayerId);
        if (status is VoteStatus.Skip) { pendingTarget = byte.MaxValue; HasPending = false; Utils.SendMessage(GetString("VoteSkillFin"), me.PlayerId); }
        if (status is VoteStatus.Vote)
        {
            var t = Utils.GetPlayerById(votedForId);
            if (t == null || !t.IsAlive() || t.PlayerId == me.PlayerId) Utils.SendMessage(GetString("SenderCantTarget"), me.PlayerId);
            else
            {
                pendingTarget = votedForId;
                HasPending = true;
                Utils.SendMessage(string.Format(GetString("SenderReady"), t.Data?.PlayerName), me.PlayerId);
            }
        }
        SetMode(me, status is VoteStatus.Self);
        return false;
    }

    public bool TryIntercept(PlayerControl me, string text, int max)
    {
        if (pendingTarget == byte.MaxValue || !GameStates.IsMeeting || !me.IsAlive() || string.IsNullOrWhiteSpace(text)) return false;
        if (text.TrimStart().StartsWith("/")) return false;
        var target = Utils.GetPlayerById(pendingTarget);
        pendingTarget = byte.MaxValue;
        HasPending = false;
        if (target == null || !target.IsAlive() || Left(max) <= 0) { return false; }
        Used++;
        Utils.SendMessage(text, target.PlayerId, Utils.ColorString(UnityEngine.Color.cyan, GetString("SenderFrom")));
        Utils.SendMessage(string.Format(GetString("SenderSent"), target.Data?.PlayerName, Left(max)), me.PlayerId);
        Logger.Info($"センダー: {me.Data?.PlainName()} → {target.Data?.PlainName()} に秘匿を送信", "Sender");
        return true;
    }

    static string GetString(string key) => Translator.GetString(key);
}
