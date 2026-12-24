using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

// 映画監督: キルボタンで 1 人目に「主役」、2 人目に「悪役」を選ぶ (キルはできない)。悪役が投票で追放された時に、主役が生きていれば勝ち。
// 主役か悪役が追放以外で死ぬと、決めた回数まで、空いた役を選び直せる。抜けた人の分は回数を使わない。
public sealed class MovieDirector : RoleBase, IKiller, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MovieDirector),
            player => new MovieDirector(player),
            CustomRoles.MovieDirector,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuL + 700,
            SetupOptionItem,
            "mdr",
            "#d8a24a",
            isDesyncImpostor: true,
            introSound: () => GetIntroSound(RoleTypes.Crewmate)
        );

    public MovieDirector(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.False)
    {
        recastsLeft = OptionRecasts.GetInt();
    }

    private static OptionItem OptionCooldown, OptionRecasts, OptionNeedSurvive, OptionAddWin, OptionLeadWins, OptionTellLead;
    private enum OptionName { MovieDirectorCooldown, MovieDirectorRecasts, MovieDirectorNeedSurvive, MovieDirectorAddWin, MovieDirectorLeadWins, MovieDirectorTellLead }

    private static void SetupOptionItem()
    {
        OptionCooldown = FloatOptionItem.Create(RoleInfo, OptionName.MovieDirectorCooldown, new(0f, 60f, 2.5f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionRecasts = IntegerOptionItem.Create(RoleInfo, OptionName.MovieDirectorRecasts, new(0, 15, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptionNeedSurvive = BooleanOptionItem.Create(RoleInfo, OptionName.MovieDirectorNeedSurvive, true, false);
        OptionAddWin = BooleanOptionItem.Create(RoleInfo, OptionName.MovieDirectorAddWin, false, false);
        OptionLeadWins = BooleanOptionItem.Create(RoleInfo, OptionName.MovieDirectorLeadWins, false, false);
        OptionTellLead = BooleanOptionItem.Create(RoleInfo, OptionName.MovieDirectorTellLead, false, false);
    }

    private const byte Nobody = byte.MaxValue;
    private byte lead = Nobody, villain = Nobody;
    private int recastsLeft;
    // 選び直しの回数が尽きた / 映画が完成した
    private bool failed, finished;

    private bool CanCast => Player.IsAlive() && !failed && !finished && (lead == Nobody || villain == Nobody);

    public float CalculateKillCooldown() => OptionCooldown.GetFloat();
    public bool CanUseKillButton() => CanCast;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;
    public override void ApplyGameOptions(IGameOptions opt) => opt.SetVision(false);
    public bool OverrideKillButtonText(out string text)
    {
        text = GetString(lead == Nobody ? "MovieDirectorLeadButton" : "MovieDirectorVillainButton");
        return true;
    }

    // キルボタンは役を決めるだけ
    public bool OnCheckMurderBeforeGuards(MurderInfo info)
    {
        var target = info.AttemptTarget;
        if (!CanCast || target.PlayerId == lead || target.PlayerId == villain) return false;
        var isLead = lead == Nobody;
        if (isLead) lead = target.PlayerId;
        else villain = target.PlayerId;
        Logger.Info($"{Player.GetNameWithRole()} が {target.GetNameWithRole()} を{(isLead ? "主役" : "悪役")}に選んだ", nameof(MovieDirector));
        Utils.AddGameLog(nameof(MovieDirector), string.Format(GetString(isLead ? "MovieDirectorLogLead" : "MovieDirectorLogVillain"), Player.ColoredName(), target.ColoredName()));
        if (isLead && OptionTellLead.GetBool())
            RoleHooks.MeetingStartMessages.Add((target.PlayerId, GetString("MovieDirectorTold"), Utils.ColorString(RoleInfo.RoleColor, GetString("MovieDirector"))));
        Player.SetKillCooldown();
        Utils.NotifyRoles(SpecifySeer: Player);
        return false;
    }

    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (!AmongUsClient.Instance.AmHost || finished || exiled == null || villain == Nobody || exiled.PlayerId != villain) return;
        if (OptionNeedSurvive.GetBool() && !Player.IsAlive()) return;
        if (lead == Nobody || !Utils.GetPlayerById(lead).IsAlive()) return;

        finished = true;
        Logger.Info($"{Player.GetNameWithRole()} の映画が完成した", nameof(MovieDirector));
        if (OptionAddWin.GetBool()) return;
        if (!DecidedWinner && CustomWinnerHolder.WinnerTeam != CustomWinner.Default) return;
        if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.MovieDirector, Player.PlayerId) && OptionLeadWins.GetBool())
            CustomWinnerHolder.WinnerIds.Add(lead);
    }

    /// <summary>追加勝利の設定の時と、ほかの勝者が先に決まっていた時は、その勝ちに乗る (単独で勝った時は、二重に数えない)</summary>
    public bool CheckWin(ref CustomRoles winnerRole) => finished && CustomWinnerHolder.WinnerTeam != CustomWinner.Default && !CustomWinnerHolder.WinnerIds.Contains(Player.PlayerId);

    public override void OnPlayerDead(PlayerControl player)
    {
        // 追放で死んだ人は、勝ちを決めた後 (会議明け) に見る
        if (player == null || player.PlayerId == CustomRoleManager.ExileWrapUpPlayerId) return;
        Lose(player.PlayerId, true);
    }
    public override void OnPlayerLeft(byte playerId) => Lose(playerId, false);
    public override void AfterMeetingTasks()
    {
        foreach (var id in new[] { lead, villain })
            if (id != Nobody && !Utils.GetPlayerById(id).IsAlive()) Lose(id, true);
    }

    private void Lose(byte id, bool useRecast)
    {
        if (finished || failed || id == Nobody || (id != lead && id != villain)) return;
        if (useRecast)
        {
            if (recastsLeft <= 0) failed = true;
            else recastsLeft--;
        }
        if (id == lead) lead = Nobody;
        else villain = Nobody;
        Logger.Info($"{Player.GetNameWithRole()} の配役が欠けた (選び直し 残り{recastsLeft}, 失敗: {failed})", nameof(MovieDirector));
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || !GameStates.IsInTask || GameStates.IsMeeting) return;
        // 役が埋まっていた間は消えていたキルボタンを、また使えるようにする
        if (CanCast) Player.SetKillCooldown();
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!Is(seer)) return "";
        if (seen.PlayerId == lead) return Utils.ColorString(RoleInfo.RoleColor, "★");
        if (seen.PlayerId == villain) return Utils.ColorString(Palette.ImpostorRed, "▼");
        return "";
    }

    public override string GetProgressText(bool comms = false)
    {
        if (finished) return Utils.ColorString(RoleInfo.RoleColor, "(✓)");
        if (failed) return Utils.ColorString(Color.gray, "(×)");
        return Utils.ColorString(RoleInfo.RoleColor, $"({(lead == Nobody ? "・" : "★")}{(villain == Nobody ? "・" : "▼")})");
    }
}
