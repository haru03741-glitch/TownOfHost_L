using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Core.Win;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

// ヤンデレ (想い人・邪魔者・矢印の作りは ExtremeRoles のヤンデレのアイデア): 始まった時に、自分以外の誰か (ヤンデレ以外・ラバーズも選ぶ) が想い人になる。想い人の近くにいる人が邪魔者。
// 邪魔者がいる時だけキルできる (想い人はキルできない。想い人が死んだ後は誰でもキルできる・設定)。邪魔者へ白い矢印、想い人へ紫の矢印が出る。ベントを使える。数はインポスター。
// 勝利: 自分と想い人が生きていて、2 人以外が全員死ぬと想い人と勝つ。想い人が死んで自分が生きていれば、自分以外が全員死ぬと単独で勝つ。
public sealed class Yandere : RoleBase, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Yandere),
            player => new Yandere(player),
            CustomRoles.Yandere,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuL + 0,
            SetupOptionItem,
            "ydr",
            "#5c0095",
            isDesyncImpostor: true,
            countType: CountTypes.Impostor,
            winTakeOvers: [new(WinTakeOverStage.AfterSoloWins, 60, (ref GameOverReason reason, CustomWinner _) => CheckWin(ref reason))]
        );

    public Yandere(PlayerControl player)
    : base(RoleInfo, player)
    {
        killCooldown = OptionKillCooldown.GetFloat();
        canVent = OptionCanVent.GetBool();
        canSabotage = OptionCanSabotage.GetBool();
    }

    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionCanVent;
    private static OptionItem OptionCanSabotage;
    private static OptionItem OptionInterloperRange;
    private static OptionItem OptionKillAfterBelovedDeath;
    private enum OptionName
    {
        YandereInterloperRange,
        YandereKillAfterBelovedDeath,
    }

    private static float killCooldown;
    private static bool canVent;
    private static bool canSabotage;

    public PlayerControl Beloved { get; private set; }
    private readonly HashSet<byte> interlopers = new();

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(2.5f, 60f, 2.5f), 25f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
        OptionCanSabotage = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanUseSabotage, false, false);
        OptionInterloperRange = FloatOptionItem.Create(RoleInfo, OptionName.YandereInterloperRange, new(0.5f, 5f, 0.5f), 1.5f, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionKillAfterBelovedDeath = BooleanOptionItem.Create(RoleInfo, OptionName.YandereKillAfterBelovedDeath, true, false);
        SoloWinOption.Create(RoleInfo, defo: 60);
    }

    public override void Add()
    {
        var candidates = Main.AllPlayerControls.Where(pc => !Is(pc) && !pc.Is(CustomRoles.Yandere) && !pc.GetCustomRole().IsSpectator() && !pc.Is(CustomRoles.GM)).ToList();
        if (candidates.Count == 0) return;
        Beloved = candidates[IRandom.Instance.Next(candidates.Count)];
        TargetArrow.Add(Player.PlayerId, Beloved.PlayerId);
        Logger.Info($"{Player.GetNameWithRole()} の想い人は {Beloved.GetNameWithRole()}", nameof(Yandere));
    }

    public float CalculateKillCooldown() => killCooldown;
    // 想い人が死んだ (抜けた) 後は、邪魔者がいなくてもキルできる
    private bool FreeToKill => OptionKillAfterBelovedDeath.GetBool() && (Beloved == null || !Beloved.IsAlive());
    public bool CanUseKillButton() => Player.IsAlive() && (interlopers.Count > 0 || FreeToKill);
    public bool CanUseSabotageButton() => canSabotage;
    public bool CanUseImpostorVentButton() => canVent;
    public override void ApplyGameOptions(IGameOptions opt) => opt.SetVision(true);

    public override bool KnowsRoleOf(PlayerControl seen, bool isMeeting) => false;

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        var target = info.AttemptTarget;
        if (FreeToKill) return;
        // 想い人はキルできない。邪魔者がいない時もキルできない
        if (Beloved != null && target.PlayerId == Beloved.PlayerId || interlopers.Count == 0)
        {
            info.DoKill = false;
            Player.SetKillCooldown(1f);
        }
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || !GameStates.IsInTask) return;
        if (Beloved == null || !Beloved.IsAlive())
        {
            if (interlopers.Count > 0) { ClearInterlopers(); Utils.NotifyRoles(SpecifySeer: Player); }
            return;
        }
        var range = OptionInterloperRange.GetFloat();
        var now = Main.AllAlivePlayerControls
            .Where(pc => !Is(pc) && pc.PlayerId != Beloved.PlayerId
                         && Vector2.Distance(pc.transform.position, Beloved.transform.position) <= range)
            .Select(pc => pc.PlayerId).ToHashSet();
        if (now.SetEquals(interlopers)) return;
        foreach (var id in interlopers.Where(id => !now.Contains(id)).ToArray())
        {
            interlopers.Remove(id);
            TargetArrow.Remove(Player.PlayerId, id);
        }
        foreach (var id in now.Where(id => !interlopers.Contains(id)))
        {
            interlopers.Add(id);
            TargetArrow.Add(Player.PlayerId, id);
        }
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    private void ClearInterlopers()
    {
        foreach (var id in interlopers) TargetArrow.Remove(Player.PlayerId, id);
        interlopers.Clear();
    }

    public override void OnStartMeeting() => ClearInterlopers();

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!Is(seer) || Beloved == null) return "";
        if (seen.PlayerId == Beloved.PlayerId) return Utils.ColorString(RoleInfo.RoleColor, "♥");
        if (!isForMeeting && interlopers.Contains(seen.PlayerId)) return Utils.ColorString(Color.white, "!");
        return "";
    }

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen) || Beloved == null) return "";
        var text = "";
        if (Beloved.IsAlive()) text += Utils.ColorString(RoleInfo.RoleColor, TargetArrow.GetArrows(seer, Beloved.PlayerId));
        if (interlopers.Count > 0) text += Utils.ColorString(Color.white, TargetArrow.GetArrows(seer, interlopers.ToArray()));
        return text;
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || !Is(seen) || Beloved == null) return "";
        return Utils.ColorString(RoleInfo.RoleColor, string.Format(GetString("YandereBeloved"), Beloved.GetRealName()));
    }

    private static bool CheckWin(ref GameOverReason reason)
    {
        var handled = false;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.GetRoleClass() is not Yandere yandere) continue;
            if (!pc.IsAlive() || handled) { CustomWinnerHolder.WinnerIds.Remove(pc.PlayerId); CustomWinnerHolder.CantWinPlayerIds.Add(pc.PlayerId); continue; }
            var alive = Main.AllAlivePlayerControls.ToList();
            var beloved = yandere.Beloved;
            bool wins;
            if (beloved != null && beloved.IsAlive())
                wins = alive.Count == 2 && alive.Any(p => p.PlayerId == beloved.PlayerId);
            else
                // 残りがクルー側 1 人だけになると、数の判定 (ヤンデレはインポスターに数える) で試合が終わるので、そこで勝ちにする
                wins = alive.Count == 1 || (alive.Count == 2 && CustomWinnerHolder.WinnerTeam == CustomWinner.Impostor
                    && alive.All(p => p.PlayerId == pc.PlayerId || p.GetCountTypes() == CountTypes.Crew));
            if (!wins)
            {
                CustomWinnerHolder.WinnerIds.Remove(pc.PlayerId);
                CustomWinnerHolder.CantWinPlayerIds.Add(pc.PlayerId);
                continue;
            }
            if (!CustomWinnerHolder.ResetAndSetAndChWinner((CustomWinner)CustomRoles.Yandere, pc.PlayerId)) continue;
            handled = true;
            CustomWinnerHolder.NeutralWinnerIds.Add(pc.PlayerId);
            CustomWinnerHolder.CantWinPlayerIds.Remove(pc.PlayerId);
            if (beloved != null && beloved.IsAlive())
            {
                CustomWinnerHolder.WinnerIds.Add(beloved.PlayerId);
                CustomWinnerHolder.CantWinPlayerIds.Remove(beloved.PlayerId);
            }
            reason = GameOverReason.ImpostorsByKill;
        }
        return handled;
    }
}
