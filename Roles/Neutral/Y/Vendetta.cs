using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;

public sealed class Vendetta : RoleBase, IKiller, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
         SimpleRoleInfo.Create(
            typeof(Vendetta),
            player => new Vendetta(player),
            CustomRoles.Vendetta,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuY + 1200,
            SetupOptionItem,
            "ヴェンデッタ",
            "#e68ae6",
            true,
            assignInfo: new RoleAssignInfo(CustomRoles.Vendetta, CustomRoleTypes.Neutral)
            {
                AssignCountRule = new(1, 1, 1)
            },
            flags: RoleFlags.FixedCount | RoleFlags.NeutralKiller
        );
    public Vendetta(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        killCooldown = OptionKillCooldown.GetFloat();
        HasImpostorVision = OptionHasImpostorVision.GetBool();
        SelfKillRequired = OptionSelfKillRequired.GetBool();
    }

    enum OptionName
    {
        VendettaSelfKillRequired
    }

    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionHasImpostorVision;
    private static OptionItem OptionSelfKillRequired;
    private static float killCooldown;
    private static bool HasImpostorVision;
    private static bool SelfKillRequired;

    PlayerControl Target = null;
    private bool isChooseTarget = false;
    /// <summary>対象を選ぶ会議か (まだ選んでいない・能力を使える会議。初手強制会議で能力を使えない時は次の会議)</summary>
    bool ChoosingNow => !isChooseTarget && !FirstTurnMeeting.CantAbilityNow;
    // この会議が対象を選ぶ会議だった
    bool hadChance;
    public override void OnStartMeeting() => hadChance = Player.IsAlive() && ChoosingNow && TownOfHostL.Modules.SelfVoteManager.Canuseability();
    private bool killedThisTurn = false;
    private bool selfKill = false;

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 2.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionHasImpostorVision = BooleanOptionItem.Create(RoleInfo, GeneralOption.ImpostorVision, false, false);
        OptionSelfKillRequired = BooleanOptionItem.Create(RoleInfo, OptionName.VendettaSelfKillRequired, false, false);
    }

    public override bool NeedsSeenNames => true;

    public override void Add()
    {
        isChooseTarget = false;
        killedThisTurn = false;
        selfKill = false;
    }

    public float CalculateKillCooldown() => !isChooseTarget ? killCooldown : (killedThisTurn ? 0f : killCooldown);
    public bool CanUseKillButton() => isChooseTarget && Player.IsAlive();
    public bool CanUseImpostorVentButton() => false;
    public override void ApplyGameOptions(IGameOptions opt) => opt.SetVision(HasImpostorVision);

    public bool CheckWin(ref CustomRoles winnerRole)
    {
        if (SelfKillRequired && !selfKill)
        {
            Logger.Info($"Didn't kill target. {Player.name} is loser.", "Vendetta");
            return false;
        }

        return isChooseTarget && Player.IsAlive() && !Target.IsAlive();
    }

    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        // 既定値
        var (votedForId, numVotes, doVote) = base.ModifyVote(voterId, sourceVotedForId, isIntentional);
        if (ChoosingNow && voterId == Player.PlayerId && Player.IsAlive())
        {
            if (sourceVotedForId != Player.PlayerId && sourceVotedForId < 253)
            {
                numVotes = 0;//投票を見えなくする
                var VotedForPC = Utils.GetPlayerById(sourceVotedForId);
                Target = VotedForPC;
                isChooseTarget = true;
                Player.ResetKillCooldown();
                Player.SyncSettings();
                Utils.NotifyRoles();
            }
            else
            {
                MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Suicide, Player.PlayerId);
            }
        }
        return (votedForId, numVotes, doVote);
    }

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        if (!ChoosingNow || !isForMeeting || !Player.IsAlive())
        {
            return string.Empty;
        }

        //seenが省略の場合seer
        seen ??= seer;
        //seeおよびseenが自分である場合以外は関係なし
        if (!Is(seer) || !Is(seen)) return "";

        return Translator.GetString("VendettaVote").Color(RoleInfo.RoleColor);
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen, bool _ = false)
    {
        //seenが省略の場合seer
        seen ??= seer;

        if (seer == Player && seen == Target)
        {
            return Utils.ColorString(RoleInfo.RoleColor, "χ");
        }

        return string.Empty;
    }

    public override void AfterMeetingTasks()
    {
        killedThisTurn = false;

        if (!Player.IsAlive()) return;
        // 最初の会議で対象を選ばなかった (投票しなかった) ら自滅する
        if (!isChooseTarget)
        {
            // 選ぶ会議の前 (能力を使えない初手強制会議の後) は待つ
            if (!hadChance) return;
            Main.AfterMeetingDeathPlayers.TryAdd(Player.PlayerId, CustomDeathReason.Suicide);
            Logger.Info($"Didn't select target. {Player.name} is suicide.", "Vendetta");
            return;
        }
        Player.SetKillCooldown(killCooldown);
    }

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        (var killer, var target) = info.AttemptTuple;

        if (killedThisTurn)
        {
            info.DoKill = false;
            Logger.Info($"{killer.GetNameWithRole()} : 既にこのターンにキルしています", "Vendetta");
            return;
        }

        // 通常キル
    }

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        killedThisTurn = true;

        (var killer, var target) = info.AttemptTuple;

        if (target == Target)
        {
            selfKill = true;
        }

        killer.ResetKillCooldown();
    }
}