using AmongUs.GameOptions;
using System.Linq;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
namespace TownOfHostL.Roles.Neutral;

public sealed class Totocalcio : RoleBase, IKiller, ILateWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
         SimpleRoleInfo.Create(
            typeof(Totocalcio),
            player => new Totocalcio(player),
            CustomRoles.Totocalcio,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuY + 600,
            SetupOptionItem,
            "トトカルチョ",
            "#00ff00",
            true,
            flags: RoleFlags.DirectKill
        );
    public Totocalcio(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        InitialCoolDown = OptionInitialCoolDown.GetFloat();
        FinalCoolDown = OptionFinalCoolDown.GetFloat();
        BetChangeCount = OptionBetChangeCount.GetInt();

        AllPlayer = Main.AllPlayerControls.Count();
        if (AllPlayer > 3) Coolrate = (FinalCoolDown - InitialCoolDown) / (AllPlayer - 3);
        else Coolrate = (FinalCoolDown - InitialCoolDown) / AllPlayer;
    }
    // 1 人ごとに持つ。相手は切断で破棄されるので PlayerControl ではなく番号で持つ
    byte betTargetId = byte.MaxValue;
    int betTargetCount;

    private static OptionItem OptionInitialCoolDown;
    private static OptionItem OptionFinalCoolDown;
    private static OptionItem OptionBetChangeCount;
    enum OptionName
    {
        TotocalcioInitialCoolDown,
        TotocalcioBetChangeCount,
        TotocalcioFinalCoolDown,
    }
    private static float InitialCoolDown;
    private static float FinalCoolDown;
    private static int BetChangeCount;

    private static float Coolrate;
    private static int AllPlayer;

    private static void SetupOptionItem()
    {
        OptionInitialCoolDown = FloatOptionItem.Create(RoleInfo, OptionName.TotocalcioInitialCoolDown, new(0f, 180f, 2.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionBetChangeCount = IntegerOptionItem.Create(RoleInfo, OptionName.TotocalcioBetChangeCount, new(0, 10, 1), 0, false)
            .SetValueFormat(OptionFormat.Times);
        OptionFinalCoolDown = FloatOptionItem.Create(RoleInfo, OptionName.TotocalcioFinalCoolDown, new(0f, 180f, 2.5f), 60f, false)
            .SetValueFormat(OptionFormat.Seconds);
    }

    // 賭けた相手の追加勝利が出そろってから見る (追加勝利の段で見ると、並びが後ろの相手の勝ちを見落とす)
    public void CheckLateWin()
    {
        if (!BetTargetWon()) return;
        CustomWinnerHolder.WinnerIds.Add(Player.PlayerId);
        CustomWinnerHolder.AdditionalWinnerRoles.Add(CustomRoles.Totocalcio);
    }
    private bool BetTargetWon()
    {
        if (!Player.IsAlive()) return false;
        var betTarget = Utils.GetPlayerById(betTargetId);
        if (betTarget == null) return false;

        //トトカルチョ→トトカルチョの勝利連鎖は行わない
        if (betTarget.Is(CustomRoles.Totocalcio)) return false;

        return CustomWinnerHolder.WinnerIds.Contains(betTargetId) ||
               CustomWinnerHolder.WinnerRoles.Any(team => betTarget.Is(team));
    }
    public override bool NeedsSeenNames => true;

    public override void Add()
    {
        betTargetId = byte.MaxValue;
        betTargetCount = BetChangeCount + 1;
    }
    public float CalculateKillCooldown()
    {
        float plusCool = Coolrate * (AllPlayer - Main.AllAlivePlayerControls.Count());
        return CanUseKillButton() ? InitialCoolDown + plusCool : 300f;
    }
    public bool CanUseKillButton() => Player.IsAlive() && betTargetCount > 0;
    public bool CanUseImpostorVentButton() => false;
    public override void ApplyGameOptions(IGameOptions opt) => opt.SetVision(false);
    // 賭けの押しはキルでないので、守りより前に振り分ける (押した相手の守りを使わせない)
    public bool OnCheckMurderBeforeGuards(MurderInfo info)
    {
        (var killer, var target) = info.AttemptTuple;
        // ガード持ちに関わらず能力発動する直接キル役職

        var previous = betTargetId;
        betTargetId = target.PlayerId;
        betTargetCount--;
        killer.RpcProtectedMurderPlayer(target);
        Logger.Info($"{killer.GetNameWithRole()} : {target.GetRealName(Options.GetNameChangeModes() == NameChange.Crew)}に賭けた (前の賭け: {(previous == byte.MaxValue ? "なし" : previous)}, 残り {betTargetCount})", "Totocalcio");
        // 賭けを変えると前の賭けは取り消しになる。押したのが誰で、あと何回変えられるかを本人へ知らせる
        string name = target.GetRealName(Options.GetNameChangeModes() == NameChange.Crew);
        Utils.SendMessage(betTargetCount > 0
            ? string.Format(Translator.GetString("TotocalcioBetNotice"), name, betTargetCount)
            : string.Format(Translator.GetString("TotocalcioBetFinalNotice"), name), killer.PlayerId);

        Utils.NotifyRoles(SpecifySeer : killer);
        return false;
    }

    public bool OverrideKillButtonText(out string text)
    {
        text = Translator.GetString("TotocalcioButtonText");
        return true;
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen, bool isForMeeting = false)
    {
        //seenが省略の場合seer
        seen ??= seer;
        if (seen.PlayerId == betTargetId) return Utils.ColorString(RoleInfo.RoleColor, "▲");

        return string.Empty;
    }
}
