using System;
using System.Text;
using Hazel;
using AmongUs.GameOptions;
using HarmonyLib;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

public sealed class Scratcher : PortedRole, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Scratcher),
            player => new Scratcher(player),
            CustomRoles.Scratcher,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 54200,
            SetupOptionItem,
            "scr",
            "#d4af37",
            true
        );

    public Scratcher(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.ForRecompute)
    {
        Scratches = 0;
        Hits = 0;
        ScratchedThisMeeting = 0;
        Won = false;
        AddWin = false;
        GameEndTriggered = false;

        ScratchPerTask = OptionScratchPerTask.GetInt();
        MaxScratchPerMeeting = OptionMaxScratchPerMeeting.GetInt();
        WinHitCount = OptionWinHitCount.GetInt();
        HitProbability = OptionHitProbability.GetInt();
        WinAtMeetingEnd = OptionWinTiming.GetBool();
        IsAdditionalWin = OptionIsAdditionalWin.GetBool();
        CanWinAtDeath = OptionCanWinAtDeath.GetBool();
        AddWinToSoloWin = OptionAddWinToSoloWin.GetBool();
        SoloWinHitCount = OptionSoloWinHitCount.GetInt();
    }

    private int Scratches;
    private int Hits;
    private int ScratchedThisMeeting;
    private bool Won;
    private bool AddWin;
    private bool GameEndTriggered;

    private static OptionItem OptionScratchPerTask; private static int ScratchPerTask;
    private static OptionItem OptionMaxScratchPerMeeting; private static int MaxScratchPerMeeting;
    private static OptionItem OptionWinHitCount; private static int WinHitCount;
    private static OptionItem OptionHitProbability; private static int HitProbability;
    private static OptionItem OptionWinTiming; private static bool WinAtMeetingEnd;
    private static OptionItem OptionIsAdditionalWin; private static bool IsAdditionalWin;
    private static OptionItem OptionCanWinAtDeath; private static bool CanWinAtDeath;
    private static OptionItem OptionAddWinToSoloWin; private static bool AddWinToSoloWin;
    private static OptionItem OptionSoloWinHitCount; private static int SoloWinHitCount;

    enum OptionName
    {
        ScratcherScratchPerTask,
        ScratcherMaxScratchPerMeeting,
        ScratcherWinHitCount,
        ScratcherHitProbability,
        ScratcherWinTiming,
        ScratcherIsAdditionalWin,
        ScratcherCanWinAtDeath,
        ScratcherAddWinToSoloWin,
        ScratcherSoloWinHitCount,
    }

    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 1);

        OptionScratchPerTask = IntegerOptionItem.Create(RoleInfo, OptionName.ScratcherScratchPerTask,
            new(1, 100, 1), 2, false).SetValueFormat(OptionFormat.Pieces);
        OptionMaxScratchPerMeeting = IntegerOptionItem.Create(RoleInfo, OptionName.ScratcherMaxScratchPerMeeting,
            new(1, 100, 1), 3, false).SetValueFormat(OptionFormat.Pieces);
        OptionWinHitCount = IntegerOptionItem.Create(RoleInfo, OptionName.ScratcherWinHitCount,
            new(1, 100, 1), 1, false).SetValueFormat(OptionFormat.Pieces);
        OptionHitProbability = IntegerOptionItem.Create(RoleInfo, OptionName.ScratcherHitProbability,
            new(1, 100, 1), 20, false).SetValueFormat(OptionFormat.Percent);
        OptionWinTiming = BooleanOptionItem.Create(RoleInfo, OptionName.ScratcherWinTiming, false, false);
        OptionIsAdditionalWin = BooleanOptionItem.Create(RoleInfo, OptionName.ScratcherIsAdditionalWin, false, false);
        OptionCanWinAtDeath = BooleanOptionItem.Create(RoleInfo, OptionName.ScratcherCanWinAtDeath, false, false, OptionIsAdditionalWin);
        OptionAddWinToSoloWin = BooleanOptionItem.Create(RoleInfo, OptionName.ScratcherAddWinToSoloWin, false, false, OptionIsAdditionalWin);
        OptionSoloWinHitCount = IntegerOptionItem.Create(RoleInfo, OptionName.ScratcherSoloWinHitCount,
            new(1, 100, 1), 3, false, OptionAddWinToSoloWin).SetValueFormat(OptionFormat.Pieces);
        Options.OverrideTasksData.Create(RoleInfo);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(false);
    }

    public override bool OnCompleteTask()
    {
        if (!AmongUsClient.Instance.AmHost) return true;

        Scratches += ScratchPerTask;
        Logger.Info($"タスク完了: スクラッチ +{ScratchPerTask} (所持:{Scratches})", "Scratcher");
        Utils.AddGameLog("Scratcher",
            string.Format(GetString("ScratcherGetScratchLog"), ScratchPerTask, Scratches, Player.Data.ColoredName()));
        RPC.PlaySound(Player.PlayerId, Sounds.TaskComplete);
        Utils.NotifyRoles(SpecifySeer: Player);
        return true;
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        ScratchedThisMeeting = 0;
    }

    public override bool VotingResults(ref NetworkedPlayerInfo Exiled, ref bool IsTie,
        System.Collections.Generic.Dictionary<byte, int> vote, byte[] mostVotedPlayers, bool ClearAndExile)
    {
        if (Won && WinAtMeetingEnd)
            DoSoloWin();
        return false;
    }

    private bool CanScratch(out string errorMessage)
    {
        errorMessage = null;

        if (GameEndTriggered) return false;

        if (!Player.IsAlive())
        {
            errorMessage = GetString("ScratcherDead");
            return false;
        }

        if (!GameStates.IsMeeting)
        {
            errorMessage = GetString("ScratcherNotMeeting");
            return false;
        }

        if (Scratches <= 0)
        {
            errorMessage = GetString("ScratcherNoScratch");
            return false;
        }

        if (ScratchedThisMeeting >= MaxScratchPerMeeting)
        {
            errorMessage = string.Format(GetString("ScratcherMeetingLimit"), MaxScratchPerMeeting);
            return false;
        }

        return true;
    }

    private void ScratchOne()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!CanScratch(out var error))
        {
            if (error != null) Utils.SendMessage(error, Player.PlayerId);
            return;
        }

        var isHit = RollScratch();

        var sb = new StringBuilder();
        sb.Append(isHit
            ? string.Format(GetString("ScratcherHit"), Hits, GetCurrentWinTarget())
            : GetString("ScratcherMiss"));
        sb.Append('\n');
        sb.Append(string.Format(GetString("ScratcherRemain"),
            Scratches,
            Math.Max(0, MaxScratchPerMeeting - ScratchedThisMeeting)));

        Utils.SendMessage(sb.ToString(), Player.PlayerId);

        Utils.NotifyRoles(SpecifySeer: Player);

        CheckWinCondition();
    }

    private void ScratchAll()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!CanScratch(out var error))
        {
            if (error != null) Utils.SendMessage(error, Player.PlayerId);
            return;
        }

        var hitCount = 0;
        var totalCount = 0;

        while (Scratches > 0 && ScratchedThisMeeting < MaxScratchPerMeeting && !GameEndTriggered)
        {
            if (RollScratch()) hitCount++;
            totalCount++;
            CheckWinCondition();
        }

        var sb = new StringBuilder();
        sb.Append(string.Format(GetString("ScratcherHitAll"), totalCount, hitCount, Hits, GetCurrentWinTarget()));
        sb.Append('\n');
        sb.Append(string.Format(GetString("ScratcherRemain"),
            Scratches,
            Math.Max(0, MaxScratchPerMeeting - ScratchedThisMeeting)));

        Utils.SendMessage(sb.ToString(), Player.PlayerId);

        Utils.NotifyRoles(SpecifySeer: Player);
    }

    private bool RollScratch()
    {
        Scratches--;
        ScratchedThisMeeting++;

        var roll = IRandom.Instance.Next(100);
        var isHit = roll < HitProbability;
        if (isHit) Hits++;

        Logger.Info($"スクラッチ削り: {(isHit ? "当たり" : "ハズレ")} 当たり数:{Hits}/{GetCurrentWinTarget()} 残り:{Scratches}", "Scratcher");

        return isHit;
    }

    private void CheckWinCondition()
    {
        if (GameEndTriggered) return;
        if (Hits < WinHitCount) return;

        if (IsAdditionalWin)
        {
            if (!AddWin)
            {
                AddWin = true;
                Utils.SendMessage(GetString("ScratcherAchieveAdd"), Player.PlayerId);
            }

            if (AddWinToSoloWin && !Won && Hits >= GetSecondStageWinHitCount())
            {
                Won = true;
                if (WinAtMeetingEnd)
                    Utils.SendMessage(GetString("ScratcherAchieveSoon"), Player.PlayerId);
                else
                    DoSoloWin();
            }
        }
        else if (!Won)
        {
            Won = true;
            if (WinAtMeetingEnd)
                Utils.SendMessage(GetString("ScratcherAchieveSoon"), Player.PlayerId);
            else
                DoSoloWin();
        }
    }

    private static int GetSecondStageWinHitCount() => Math.Max(WinHitCount + 1, SoloWinHitCount);

    private int GetCurrentWinTarget()
        => (IsAdditionalWin && AddWinToSoloWin && AddWin) ? GetSecondStageWinHitCount() : WinHitCount;

    private void DoSoloWin()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (GameEndTriggered) return;
        GameEndTriggered = true;

        Logger.Info("スクラッチャー単独勝利", "Scratcher");

        if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Scratcher, Player.PlayerId, true))
        {
            CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);
        }

        Won = false;

        _ = new LateTask(() =>
        {
            GameManager.Instance.enabled = false;
            GameManager.Instance.RpcEndGame(GameOverReason.ImpostorsByKill, false);
        }, 0.5f, "Scratcher.EndGame", true);
    }

    bool IAdditionalWinner.CheckWin(ref CustomRoles winnerRole)
        => AddWin && !GameEndTriggered && (CanWinAtDeath || Player.IsAlive());

    public override string GetProgressText(bool comms = false)
        => $"<{RoleInfo.RoleColorCode}>({Hits}/{GetCurrentWinTarget()})♦{Scratches}</color>";

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (seen != seer) return "";
        return AddWin ? Utils.AdditionalAliveWinnerMark : "";
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null,
        bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seen != seer) return "";

        var lower = $"<size=80%><{RoleInfo.RoleColorCode}>{string.Format(GetString("ScratcherLower"), Scratches, Hits, GetCurrentWinTarget())}</color></size>";

        if (isForMeeting && Player.IsAlive() && Scratches > 0 && ScratchedThisMeeting < MaxScratchPerMeeting)
            lower += $"\n<size=70%><color={RoleInfo.RoleColorCode}>{GetString("Scratcher.HowTo")}</color></size>";

        return lower;
    }

    /// <summary>/sh で 1 枚、/sha でまとめて削る</summary>
    public static void Command(PlayerControl pc, bool all)
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInGame || pc == null) return;
        if (pc.GetRoleClass() is not Scratcher scratcher)
            Utils.SendMessage(string.Format(GetString("Scratcher.CommandOnly"), GetString("Scratcher")), pc.PlayerId, Utils.ColorString(Utils.GetRoleColor(CustomRoles.Scratcher), GetString("Scratcher")));
        else if (all) scratcher.ScratchAll();
        else scratcher.ScratchOne();
    }
}
