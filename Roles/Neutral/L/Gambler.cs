using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

// ギャンブラー: 会議で自分に投票して賭けのモードにし、続けて誰かに投票すると「その人が追放される」に賭ける (設定でスキップにも賭けられる)。
// 当たるとチップが増え、決めた数まで貯めると勝つ (単独勝利か、生き残って勝った陣営に相乗り)。外れの罰は設定で決める。
public sealed class Gambler : RoleBase, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Gambler),
            player => new Gambler(player),
            CustomRoles.Gambler,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuL + 400,
            SetupOptionItem,
            "gbl",
            "#d4a017"
        );

    public Gambler(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.False)
    {
        chips = OptionStartChips.GetInt();
    }

    private static OptionItem OptionGoal;
    private static OptionItem OptionStartChips;
    private static OptionItem OptionWinPay;
    private static OptionItem OptionCanBetSkip;
    private static OptionItem OptionSkipPay;
    private static OptionItem OptionPenalty;
    private static OptionItem OptionLoss;
    private static OptionItem OptionMissesToDie;
    private static OptionItem OptionNoBetLoss;
    private static OptionItem OptionWinMode;
    private static OptionItem OptionLooksCrew;
    private static OptionItem OptionSlot;

    private enum OptionName
    {
        GamblerGoal,
        GamblerStartChips,
        GamblerWinPay,
        GamblerCanBetSkip,
        GamblerSkipPay,
        GamblerPenalty,
        GamblerLoss,
        GamblerMissesToDie,
        GamblerNoBetLoss,
        GamblerWinMode,
        GamblerLooksCrew,
        GamblerSlot,
    }

    private static readonly string[] Penalties = { "GamblerPenalty.None", "GamblerPenalty.Lose", "GamblerPenalty.Die", "GamblerPenalty.LoseAndDie" };
    private const int PenaltyNone = 0, PenaltyLose = 1, PenaltyDie = 2, PenaltyLoseAndDie = 3;
    private static readonly string[] WinModes = { "GamblerWinMode.Solo", "GamblerWinMode.Share" };
    private const int WinSolo = 0;

    private static void SetupOptionItem()
    {
        OptionGoal = IntegerOptionItem.Create(RoleInfo, OptionName.GamblerGoal, new(1, 30, 1), 6, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionStartChips = IntegerOptionItem.Create(RoleInfo, OptionName.GamblerStartChips, new(0, 20, 1), 1, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionWinPay = IntegerOptionItem.Create(RoleInfo, OptionName.GamblerWinPay, new(1, 10, 1), 2, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionCanBetSkip = BooleanOptionItem.Create(RoleInfo, OptionName.GamblerCanBetSkip, true, false);
        OptionSkipPay = IntegerOptionItem.Create(RoleInfo, OptionName.GamblerSkipPay, new(1, 10, 1), 1, false, OptionCanBetSkip)
            .SetValueFormat(OptionFormat.Pieces);
        OptionPenalty = StringOptionItem.Create(RoleInfo, OptionName.GamblerPenalty, Penalties, PenaltyLose, false);
        OptionLoss = IntegerOptionItem.Create(RoleInfo, OptionName.GamblerLoss, new(1, 10, 1), 1, false, OptionPenalty)
            .SetValueFormat(OptionFormat.Pieces);
        OptionMissesToDie = IntegerOptionItem.Create(RoleInfo, OptionName.GamblerMissesToDie, new(1, 10, 1), 3, false, OptionPenalty)
            .SetValueFormat(OptionFormat.Times);
        // 0 = 賭けなくても減らない
        OptionNoBetLoss = IntegerOptionItem.Create(RoleInfo, OptionName.GamblerNoBetLoss, new(0, 5, 1), 0, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionWinMode = StringOptionItem.Create(RoleInfo, OptionName.GamblerWinMode, WinModes, WinSolo, false);
        OptionLooksCrew = BooleanOptionItem.Create(RoleInfo, OptionName.GamblerLooksCrew, true, false);
        // 会議の後に、自分の名前の下でスロットを回して賭けの結果を見せる。チップの数も名前の下に出す
        OptionSlot = BooleanOptionItem.Create(RoleInfo, OptionName.GamblerSlot, true, false);
        SoloWinOption.Create(RoleInfo, defo: 30);
    }

    private int chips;
    private int misses;
    private bool betPlaced;
    private bool betSkip;
    private byte betTarget = byte.MaxValue;
    private bool resolved = true;

    private string Title => Utils.ColorString(RoleInfo.RoleColor, GetString("Gambler"));

    public override CustomRoles TellResults(PlayerControl player)
        => OptionLooksCrew.GetBool() ? CustomRoles.Crewmate : CustomRoles.NotAssigned;

    public override void OnStartMeeting()
    {
        betPlaced = false;
        betSkip = false;
        betTarget = byte.MaxValue;
        resolved = false;
    }

    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !Player.IsAlive() || betPlaced || !SelfVoteManager.Canuseability()) return true;
        if (!SelfVoteManager.CheckSelfVoteMode(Player, votedForId, out var status)) return true;
        switch (status)
        {
            case SelfVoteManager.VoteStatus.Self:
                Utils.SendMessage(string.Format(GetString("SkillMode"), GetString("Mode.Gambler"), GetString(OptionCanBetSkip.GetBool() ? "Vote.GamblerWithSkip" : "Vote.Gambler")) + GetString("VoteSkillMode"), Player.PlayerId);
                SelfVoteManager.SetMode(Player, true);
                return false;
            case SelfVoteManager.VoteStatus.Skip:
                SelfVoteManager.SetMode(Player, false);
                if (!OptionCanBetSkip.GetBool())
                {
                    Utils.SendMessage(GetString("VoteSkillFin"), Player.PlayerId);
                    return false;
                }
                betPlaced = betSkip = true;
                Utils.SendMessage(GetString("GamblerBetSkip"), Player.PlayerId, Title);
                Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} は誰も追放されないに賭けた", nameof(Gambler));
                return false;
            default:
                SelfVoteManager.SetMode(Player, false);
                var target = Utils.GetPlayerById(votedForId);
                if (target == null || !target.IsAlive()) return false;
                betPlaced = true;
                betTarget = target.PlayerId;
                Utils.SendMessage(string.Format(GetString("GamblerBetOn"), target.GetRealName()), Player.PlayerId, Title);
                Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} は {target.GetNameWithRole().RemoveHtmlTags()} の追放に賭けた", nameof(Gambler));
                return false;
        }
    }

    // 会議の画面が消えた時と追放の演出の後の 2 回呼ばれるので、1 回目で決める (追放された人は LastExiledId で分かる)
    public override void AfterMeetingTasks()
    {
        if (resolved || !AmongUsClient.Instance.AmHost) return;
        resolved = true;
        var exiledId = MeetingVoteManager.LastExiledId;
        if (!Player.IsAlive() || exiledId == Player.PlayerId) return;

        if (!betPlaced)
        {
            var loss = OptionNoBetLoss.GetInt();
            if (loss <= 0) return;
            chips = Mathf.Max(0, chips - loss);
            Utils.SendMessage(string.Format(GetString("GamblerNoBet"), loss, chips, OptionGoal.GetInt()), Player.PlayerId, Title);
            Utils.NotifyRoles(SpecifySeer: Player);
            return;
        }

        bool hit = betSkip ? exiledId == byte.MaxValue : exiledId == betTarget;
        if (hit)
        {
            var pay = betSkip ? OptionSkipPay.GetInt() : OptionWinPay.GetInt();
            chips += pay;
            Utils.SendMessage(string.Format(GetString("GamblerHit"), pay, chips, OptionGoal.GetInt()), Player.PlayerId, Title);
            Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} の賭けが当たった (チップ {chips})", nameof(Gambler));
            StartSlot(betSkip ? SlotSkipHit : SlotHit, string.Format(GetString("GamblerSlotHit"), pay));
            if (chips >= OptionGoal.GetInt() && OptionWinMode.GetValue() == WinSolo) WinNow();
            return;
        }

        misses++;
        var penalty = OptionPenalty.GetValue();
        if (penalty is PenaltyLose or PenaltyLoseAndDie) chips = Mathf.Max(0, chips - OptionLoss.GetInt());
        bool die = penalty is PenaltyDie or PenaltyLoseAndDie && misses >= OptionMissesToDie.GetInt();
        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} の賭けが外れた (外れ {misses}・チップ {chips}・死ぬ {die})", nameof(Gambler));
        StartSlot(die ? SlotBust : SlotMiss(), GetString(die ? "GamblerSlotBust" : "GamblerSlotMiss"));
        if (die)
        {
            MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Misfire, Player.PlayerId);
            Utils.SendMessage(GetString("GamblerBusted"), Player.PlayerId, Title);
            return;
        }
        var left = penalty is PenaltyDie or PenaltyLoseAndDie ? OptionMissesToDie.GetInt() - misses : -1;
        Utils.SendMessage(string.Format(GetString("GamblerMiss"), chips, OptionGoal.GetInt())
            + (left > 0 ? "\n" + string.Format(GetString("GamblerMissLeft"), left) : ""), Player.PlayerId, Title);
    }

    // ---------------------------------------------------------------- スロット (名前の下)
    private static readonly string[] Reel = { "7", "★", "◆", "●", "$" };
    private static readonly string[] SlotHit = { "7", "7", "7" };
    private static readonly string[] SlotSkipHit = { "★", "★", "★" };
    private static readonly string[] SlotBust = { "×", "×", "×" };
    private static string[] SlotMiss()
    {
        var a = IRandom.Instance.Next(Reel.Length);
        var b = (a + 1 + IRandom.Instance.Next(Reel.Length - 1)) % Reel.Length;
        return new[] { Reel[a], Reel[b], Reel[IRandom.Instance.Next(Reel.Length)] };
    }
    private const float SlotFrameGap = 0.4f;
    private const int SlotSpinFrames = 5;
    private const float SlotShowFor = 4f;
    private string[] slotFinal;
    private string slotMessage = "";
    private int slotFrame = -1;
    private float slotNextAt;
    private string slotShown = "";

    private void StartSlot(string[] final, string message)
    {
        if (!OptionSlot.GetBool()) return;
        slotFinal = final;
        slotMessage = message;
        slotFrame = 0;
        slotNextAt = 0f;
    }

    public override void OnFixedUpdate(PlayerControl _)
    {
        if (slotFrame < 0 || !AmongUsClient.Instance.AmHost || Time.time < slotNextAt) return;
        if (GameStates.IsMeeting || !Player.IsAlive()) { slotFrame = -1; slotShown = ""; return; }
        if (slotFrame < SlotSpinFrames)
        {
            // 回っている間は、左のリールから順に止まっていく
            var stopped = slotFrame * 3 / SlotSpinFrames;
            var reels = new string[3];
            for (var i = 0; i < 3; i++) reels[i] = i < stopped ? slotFinal[i] : Reel[IRandom.Instance.Next(Reel.Length)];
            slotShown = $"[ {string.Join(" | ", reels)} ]";
            slotNextAt = Time.time + SlotFrameGap;
        }
        else if (slotFrame == SlotSpinFrames)
        {
            slotShown = $"[ {string.Join(" | ", slotFinal)} ]  {slotMessage}";
            slotNextAt = Time.time + SlotShowFor;
        }
        else
        {
            slotFrame = -1;
            slotShown = "";
            Utils.NotifyRoles(SpecifySeer: Player);
            return;
        }
        slotFrame++;
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen) || !Player.IsAlive() || !OptionSlot.GetBool()) return "";
        string text;
        if (slotShown.Length > 0) text = slotShown;
        else
        {
            // チップの数を ● で (多い時は数で)
            var goal = OptionGoal.GetInt();
            text = goal <= 10
                ? "$ " + new string('●', Mathf.Min(chips, goal)) + $"<color=#555>{new string('○', Mathf.Max(0, goal - chips))}</color>"
                : $"$ {chips}/{goal}";
        }
        return isForHud ? $"<color={RoleInfo.RoleColorCode}>{text}</color>" : $"<size=60%><color={RoleInfo.RoleColorCode}>{text}</color></size>";
    }

    private void WinNow()
    {
        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} がチップを貯めきって勝った", nameof(Gambler));
        if (CustomWinnerHolder.ResetAndSetAndChWinner((CustomWinner)CustomRoles.Gambler, Player.PlayerId))
        {
            CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);
            CustomWinnerHolder.CantWinPlayerIds.Remove(Player.PlayerId);
        }
    }

    /// <summary>相乗りの形: 生きていて、チップを貯めきっていれば勝った陣営と一緒に勝つ</summary>
    public bool CheckWin(ref CustomRoles winnerRole)
        => OptionWinMode.GetValue() != WinSolo && Player.IsAlive() && chips >= OptionGoal.GetInt();

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(RoleInfo.RoleColor, $"({chips}/{OptionGoal.GetInt()})");

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || !Is(seen) || betPlaced || !Player.IsAlive()) return "";
        return GetString("GamblerVote").Color(RoleInfo.RoleColor);
    }

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || betSkip || seen.PlayerId != betTarget) return "";
        return Utils.ColorString(RoleInfo.RoleColor, "$");
    }
}
