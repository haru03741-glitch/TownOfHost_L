using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

// イビルチェイナー: キルボタンが光っている (キルクールが明けている) 時にファントムのボタンで、一番近いクルーを鎖で繋ぐ (名前の横に赤い■)。
// 繋いだ人がキルされると、他の繋いだ人も死ぬ (死因 道連れ)。道連れの中にトラッパーがいれば自分が動けなくなり、ベイトがいれば自分が通報する。
// 繋げる相手がいない・最大まで繋いだ時はクールを使わない。仲間のインポスター (マッド・猫以外) は繋げない。
public sealed class EvilChainer : RoleBase, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(EvilChainer),
            player => new EvilChainer(player),
            CustomRoles.EvilChainer,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpL + 600,
            SetupOptionItem,
            "ech"
        );

    public EvilChainer(PlayerControl player)
    : base(RoleInfo, player)
    {
        killCooldown = OptionKillCooldown.GetFloat();
        cooldown = OptionCooldown.GetFloat();
        maxChain = OptionMaxChain.GetInt();
        useResetsKillCooldown = OptionUseResetsKillCooldown.GetBool();
        killResetsCooldown = OptionKillChainedResetsCooldown.GetBool();
        chainTurns = OptionChainTurns.GetInt();
        teammateSees = OptionTeammateSees.GetBool();
        triggerByOthers = OptionTriggerByOthers.GetBool();
        onlyTeammateKills = OptionOnlyTeammateKills.GetBool();

        Holdings.Subscribe(CustomRoleManager.MarkOthers, GetMarkOthers);
        Holdings.Subscribe(CustomRoleManager.OnMurderPlayerOthers, OnMurderOthers);
    }

    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionCooldown;
    private static OptionItem OptionMaxChain;
    private static OptionItem OptionUseResetsKillCooldown;
    private static OptionItem OptionKillChainedResetsCooldown;
    private static OptionItem OptionChainTurns;
    private static OptionItem OptionTeammateSees;
    private static OptionItem OptionTriggerByOthers;
    private static OptionItem OptionOnlyTeammateKills;
    private enum OptionName
    {
        EvilChainerMaxChain,
        EvilChainerUseResetsKillCooldown,
        EvilChainerKillChainedResetsCooldown,
        EvilChainerChainTurns,
        EvilChainerTeammateSees,
        EvilChainerTriggerByOthers,
        EvilChainerOnlyTeammateKills,
    }

    private static float killCooldown;
    private static float cooldown;
    private static int maxChain;
    private static bool useResetsKillCooldown;
    private static bool killResetsCooldown;
    private static int chainTurns;
    private static bool teammateSees;
    private static bool triggerByOthers;
    private static bool onlyTeammateKills;

    // 繋いだ人と、繋いだ会議の数 (外れるターンを数える)
    private readonly Dictionary<byte, int> chained = new();
    private float killReadyAt;
    private bool chaining;
    private int countedDay = -1;

    private const float ChainRange = 2.5f;

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionMaxChain = IntegerOptionItem.Create(RoleInfo, OptionName.EvilChainerMaxChain, new(1, 14, 1), 3, false)
            .SetValueFormat(OptionFormat.Players);
        OptionUseResetsKillCooldown = BooleanOptionItem.Create(RoleInfo, OptionName.EvilChainerUseResetsKillCooldown, false, false);
        OptionKillChainedResetsCooldown = BooleanOptionItem.Create(RoleInfo, OptionName.EvilChainerKillChainedResetsCooldown, true, false);
        // 0 は外れない (∞)
        OptionChainTurns = IntegerOptionItem.Create(RoleInfo, OptionName.EvilChainerChainTurns, new(0, 99, 1), 4, false)
            .SetValueFormat(OptionFormat.Turns).SetZeroNotation(OptionZeroNotation.Infinity);
        OptionTeammateSees = BooleanOptionItem.Create(RoleInfo, OptionName.EvilChainerTeammateSees, true, false);
        OptionTriggerByOthers = BooleanOptionItem.Create(RoleInfo, OptionName.EvilChainerTriggerByOthers, true, false);
        OptionOnlyTeammateKills = BooleanOptionItem.Create(RoleInfo, OptionName.EvilChainerOnlyTeammateKills, true, false)
            .SetParent(OptionTriggerByOthers);
    }

    public override void Add() => killReadyAt = Time.time + 10f;

    public float CalculateKillCooldown() => killCooldown;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = cooldown;
        AURoleOptions.PhantomDuration = 1f;
    }
    public override string GetAbilityButtonText() => GetString("EvilChainerButtonText");

    private bool KillButtonLit => Time.time >= killReadyAt;

    private static bool CanChain(PlayerControl pc)
        => pc != null && pc.IsAlive() && !pc.Is(CustomRoleTypes.Impostor);

    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = false;
        if (!KillButtonLit || chained.Count >= maxChain)
        {
            ResetCooldown = false;
            return;
        }
        var target = Main.AllAlivePlayerControls
            .Where(pc => !Is(pc) && CanChain(pc) && !chained.ContainsKey(pc.PlayerId))
            .Select(pc => (pc, d: Vector2.Distance(Player.transform.position, pc.transform.position)))
            .Where(x => x.d <= ChainRange)
            .OrderBy(x => x.d)
            .Select(x => x.pc)
            .FirstOrDefault();
        if (target == null)
        {
            ResetCooldown = false;
            return;
        }
        chained[target.PlayerId] = 0;
        Logger.Info($"{Player.GetNameWithRole()} が {target.GetNameWithRole()} を鎖で繋いだ", nameof(EvilChainer));
        // 最大まで繋いだらクールは使わない
        ResetCooldown = chained.Count < maxChain;
        if (useResetsKillCooldown)
        {
            Player.SetKillCooldown();
            killReadyAt = Time.time + killCooldown;
        }
        Utils.NotifyRoles();
    }

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (info.IsSuicide) return;
        killReadyAt = Time.time + killCooldown;
    }

    private void OnMurderOthers(MurderInfo info)
    {
        if (!AmongUsClient.Instance.AmHost || chaining || info.IsSuicide || info.IsMeeting || !Player.IsAlive()) return;
        var (killer, target) = info.AttemptTuple;
        if (killer == null || target == null || !chained.ContainsKey(target.PlayerId)) return;
        if (!Is(killer))
        {
            if (!triggerByOthers) return;
            if (onlyTeammateKills && !killer.Is(CustomRoleTypes.Impostor)) return;
        }
        chained.Remove(target.PlayerId);
        if (Is(killer) && killResetsCooldown) Player.RpcResetAbilityCooldown();

        chaining = true;
        try
        {
            var victims = chained.Keys.Select(Utils.GetPlayerById).Where(pc => pc != null && pc.IsAlive()).ToList();
            chained.Clear();
            var trapped = target.Is(CustomRoles.Trapper);
            PlayerControl bait = IsBait(target) ? target : null;
            foreach (var pc in victims)
            {
                var state = PlayerState.GetByPlayerId(pc.PlayerId);
                state.DeathReason = CustomDeathReason.Revenge;
                pc.SetRealKiller(Player);
                if (!Kill.Force(Player, pc)) continue;
                if (pc.Is(CustomRoles.Trapper)) trapped = true;
                if (bait == null && IsBait(pc)) bait = pc;
            }
            if (trapped) Trap();
            if (bait != null)
            {
                var body = bait;
                _ = After(() =>
                {
                    if (Player.IsAlive() && GameStates.IsInTask && body.Data != null) Player.CmdReportDeadBody(body.Data);
                }, 0.3f, "EvilChainer Bait Report");
            }
        }
        finally { chaining = false; }
        Utils.NotifyRoles();
    }

    private static bool IsBait(PlayerControl pc) => pc.Is(CustomRoles.Bait) || pc.Is(CustomRoles.AddBait);

    // 繋いだ中のトラッパーの罠: トラッパーの足止めの時間だけ動けない
    private void Trap()
    {
        var time = TownOfHostL.Roles.Crewmate.Trapper.TrapTime;

        var key = $"EvilChainerTrap{Player.PlayerId}";
        Holdings.Freeze(Player.PlayerId, key);
        Player.MarkDirtySettings();
        _ = After(() =>
        {
            Holdings.RemoveSpeed(Player.PlayerId, key);
            Player.MarkDirtySettings();
        }, time, "EvilChainer Trap");
    }

    public override void AfterMeetingTasks()
    {
        killReadyAt = Time.time + killCooldown;
        // 会議 1 回につき 2 度呼ばれるので、ターンは 1 回だけ数える
        var newDay = MeetingStates.OncePerDay(ref countedDay);
        foreach (var id in chained.Keys.ToArray())
        {
            var pc = Utils.GetPlayerById(id);
            if (pc == null || !pc.IsAlive()) { chained.Remove(id); continue; }
            if (!newDay) continue;
            chained[id]++;
            if (chainTurns > 0 && chained[id] >= chainTurns) chained.Remove(id);
        }
    }

    private string GetMarkOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting)
    {
        seen ??= seer;
        if (!chained.ContainsKey(seen.PlayerId)) return "";
        if (!Is(seer) && !(teammateSees && seer.Is(CustomRoleTypes.Impostor) && Player.IsAlive())) return "";
        return Utils.ColorString(Palette.ImpostorRed, "■");
    }

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(chained.Count < maxChain ? RoleInfo.RoleColor : Color.gray, $"({chained.Count}/{maxChain})");
}
