using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

// アンチテーゼ: 対立こそ力となる。自分に入った票の合計 (自分への投票も数える) で強くなる (それぞれ一度だけ)。
// 強化: 自分の票が増える・属性 (ガーディング) が付く・キルの能力が解ける。ペットのボタンでキルのモードに切り替える。
// キルの能力が無い間はキルできない。誤爆は無い。占いの結果は、キルのモードの間はインポスター、それ以外はクルーメイト。
public sealed class Antithesis : RoleBase, IKiller, IUsePetButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Antithesis),
            player => new Antithesis(player),
            CustomRoles.Antithesis,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewL + 200,
            SetupOptionItem,
            "ant",
            "#c0c0c0",
            isDesyncImpostor: true
        );

    public Antithesis(PlayerControl player)
    : base(RoleInfo, player)
    {
        killsLeft = OptionKillCount.GetInt();
    }

    private static OptionItem OptionVoteBonus;
    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionKillCount;
    private static OptionItem OptionVotesForVote;
    private static OptionItem OptionVotesForAddon;
    private static OptionItem OptionVotesForKill;
    private enum OptionName
    {
        AntithesisVoteBonus,
        AntithesisKillCooldown,
        AntithesisKillCount,
        AntithesisVotesForVote,
        AntithesisVotesForAddon,
        AntithesisVotesForKill,
    }

    private int totalVotes;
    private bool voteUp;
    private bool addonGiven;
    private bool killUnlocked;
    private bool killMode;
    private int killsLeft;

    private static void SetupOptionItem()
    {
        OptionVoteBonus = IntegerOptionItem.Create(RoleInfo, OptionName.AntithesisVoteBonus, new(0, 15, 1), 1, false)
            .SetValueFormat(OptionFormat.Votes);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.AntithesisKillCooldown, new(0f, 180f, 1f), 40f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionKillCount = IntegerOptionItem.Create(RoleInfo, OptionName.AntithesisKillCount, new(0, 15, 1), 2, false)
            .SetValueFormat(OptionFormat.Times);
        OptionVotesForVote = IntegerOptionItem.Create(RoleInfo, OptionName.AntithesisVotesForVote, new(0, 99, 1), 8, false)
            .SetValueFormat(OptionFormat.Votes);
        OptionVotesForAddon = IntegerOptionItem.Create(RoleInfo, OptionName.AntithesisVotesForAddon, new(0, 99, 1), 6, false)
            .SetValueFormat(OptionFormat.Votes);
        OptionVotesForKill = IntegerOptionItem.Create(RoleInfo, OptionName.AntithesisVotesForKill, new(0, 99, 1), 12, false)
            .SetValueFormat(OptionFormat.Votes);
    }

    public bool CanKill => killUnlocked && killsLeft > 0;
    public bool CanUseKillButton() => killMode && CanKill && Player.IsAlive();
    // タスクはクルーの勝ちに数えるので、キルできる形態のまま死んでも本人の幽霊はクルーにしてタスクを続けさせる
    bool IKiller.GhostDoesTasks => true;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;
    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();
    public override CustomRoles TellResults(PlayerControl player) => killMode ? CustomRoles.Impostor : CustomRoles.Crewmate;
    public override RoleTypes? AfterMeetingRole => killMode && CanKill ? RoleTypes.Impostor : RoleTypes.Crewmate;

    bool IUsePetButton.UsesPet => true;
    string IUsePetButton.PetButtonText => TownOfHostL.Translator.GetString("PetButtonSwitchMode");
    public override bool UsesOnPetButton => false;
    void IUsePetButton.OnPet()
    {
        if (!Player.IsAlive() || !CanKill)
        {
            if (!killMode) return;
            killMode = false;
            Utils.NotifyRoles(SpecifySeer: Player);
            return;
        }
        killMode = !killMode;
        RoleView.SendIfChanged(Player, Player, killMode ? RoleTypes.Impostor : RoleTypes.Crewmate);
        if (killMode) Player.SetKillCooldown();
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (info.IsSuicide) return;
        killsLeft--;
        if (killsLeft <= 0)
        {
            killMode = false;
            if (GameStates.IsInTask) RoleView.SendIfChanged(Player, Player, RoleTypes.Crewmate);
        }
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        var (votedForId, numVotes, doVote) = base.ModifyVote(voterId, sourceVotedForId, isIntentional);
        if (voterId == Player.PlayerId && voteUp) numVotes = (numVotes ?? 1) + OptionVoteBonus.GetInt();
        return (votedForId, numVotes, doVote);
    }

    // 会議の結果で自分に入った票を数える
    public override bool VotingResults(ref NetworkedPlayerInfo exiled, ref bool isTie, System.Collections.Generic.Dictionary<byte, int> vote, byte[] mostVotedPlayers, bool clearAndExile)
    {
        if (!Player.IsAlive() || !vote.TryGetValue(Player.PlayerId, out var n) || n <= 0) return false;
        totalVotes += n;
        Logger.Info($"{Player.GetNameWithRole()} に {n} 票 (合計 {totalVotes})", nameof(Antithesis));
        if (!voteUp && totalVotes >= OptionVotesForVote.GetInt()) voteUp = true;
        if (!addonGiven && totalVotes >= OptionVotesForAddon.GetInt())
        {
            addonGiven = true;
            if (!Player.Is(CustomRoles.Guarding)) Player.RpcSetCustomRole(CustomRoles.Guarding);
        }
        if (!killUnlocked && totalVotes >= OptionVotesForKill.GetInt())
        {
            killUnlocked = true;
        }
        return false;
    }

    // 撫でで切り替えるキルの回数。押すのはキルボタン
    public override int? UsesRemaining => killUnlocked ? killsLeft : null;
    public override bool UsesOnKillButton => true;
    public override string GetProgressText(bool comms = false)
    {
        var text = $"({totalVotes})";
        if (killUnlocked) text += $"[{killsLeft}]";
        return Utils.ColorString(killMode ? Palette.ImpostorRed : RoleInfo.RoleColor, text);
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen) || !CanKill) return "";
        return Utils.ColorString(killMode ? Palette.ImpostorRed : Color.gray, GetString(killMode ? "AntithesisKillMode" : "AntithesisNormalMode"));
    }
}
