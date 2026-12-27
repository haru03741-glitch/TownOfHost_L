using System.Collections.Generic;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;

public sealed class PoisonTaster : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(PoisonTaster),
            player => new PoisonTaster(player),
            CustomRoles.PoisonTaster,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewL + 700,
            SetupOptionItem,
            "pt",
            "#7bc96f"
        );

    public PoisonTaster(PlayerControl player)
    : base(RoleInfo, player)
    { }

    private static OptionItem OptionDelay, OptionFreeze, OptionOnEat;
    private enum OptionName { PoisonTasterDelay, PoisonTasterFreeze, PoisonTasterOnEat }

    private static float Delay => OptionDelay?.GetFloat() ?? 10f;
    private static float FreezeTime => OptionFreeze?.GetFloat() ?? 10f;
    private static bool OnEat => OptionOnEat?.GetBool() ?? true;

    private static void SetupOptionItem()
    {
        OptionDelay = FloatOptionItem.Create(RoleInfo, OptionName.PoisonTasterDelay, new(0f, 60f, 1f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionFreeze = FloatOptionItem.Create(RoleInfo, OptionName.PoisonTasterFreeze, new(1f, 60f, 1f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionOnEat = BooleanOptionItem.Create(RoleInfo, OptionName.PoisonTasterOnEat, true, false);
    }

    private static readonly HashSet<(byte, byte)> poisoned = new();
    private static readonly Dictionary<byte, byte> waiting = new();
    private static readonly Dictionary<byte, float> frozenUntil = new();

    [GameModuleInitializer]
    public static void Init()
    {
        poisoned.Clear();
        waiting.Clear();
        frozenUntil.Clear();
    }

    public override void OnMurderPlayerAsTarget(MurderInfo info)
    {
        if (info.IsSuicide || info.IsMeeting) return;
        Poison(Player.PlayerId, info.AttemptKiller);
    }

    public static void OnEaten(byte bodyId, PlayerControl eater)
    {
        if (!AmongUsClient.Instance.AmHost || eater == null || !OnEat) return;
        if (PlayerState.GetByPlayerId(bodyId)?.GetNowMainRole() != CustomRoles.PoisonTaster) return;
        Poison(bodyId, eater);
    }

    private static void Poison(byte tasterId, PlayerControl target)
    {
        if (target == null || target.PlayerId == tasterId) return;
        if (!poisoned.Add((tasterId, target.PlayerId))) return;
        byte targetId = target.PlayerId;
        Logger.Info($"{Utils.GetPlayerById(tasterId)?.GetNameWithRole()} の毒を {target.GetNameWithRole()} が受けた ({Delay}秒後に回る)", "PoisonTaster");
        if (Delay <= 0f) Take(tasterId, targetId);
        else _ = new LateTask(() => Take(tasterId, targetId), Delay, "PoisonTaster Delay");
    }

    private static void Take(byte tasterId, byte targetId)
    {
        var target = Utils.GetPlayerById(targetId);
        if (target == null || !target.IsAlive() || GameStates.IsLobby) return;
        if (!GameStates.IsInTask || GameStates.IsMeeting || ExileController.Instance) { waiting[targetId] = tasterId; return; }

        string key = $"PoisonTaster{tasterId}";
        PlayerSpeed.Freeze(targetId, key); // 役職が外れても残す (相手に回った毒。下の FreezeTime 秒後に外す)
        ReportDeadBodyPatch.CannotReportList.Add(targetId);
        target.MarkDirtySettings();
        float until = Time.realtimeSinceStartup + FreezeTime;
        frozenUntil[targetId] = until;
        Utils.AddGameLog("PoisonTaster", $"{target.ColoredName()} に {Utils.GetPlayerById(tasterId)?.ColoredName()} の毒が回った");
        RPC.PlaySound(targetId, Sounds.KillSound);
        Bleed(targetId, until);

        _ = new LateTask(() =>
        {
            frozenUntil.Remove(targetId);
            PlayerSpeed.Remove(targetId, key);
            ReportDeadBodyPatch.CannotReportList.Remove(targetId);
            var pc = Utils.GetPlayerById(targetId);
            if (pc == null) return;
            pc.MarkDirtySettings();
            RPC.PlaySound(targetId, Sounds.TaskComplete);
        }, FreezeTime, "PoisonTaster Freeze");
    }

    private static void Bleed(byte targetId, float until, bool first = true)
    {
        var pc = Utils.GetPlayerById(targetId);
        if (pc == null || !pc.IsAlive() || !GameStates.IsInTask || GameStates.IsMeeting) return;
        if (!frozenUntil.TryGetValue(targetId, out var u) || u != until) return;
        DeathBurst.Bleed(pc.transform.position, first);
        if (Time.realtimeSinceStartup + 3f < until)
            _ = new LateTask(() => Bleed(targetId, until, false), 3f, "PoisonTaster Bleed");
    }

    public static void AfterMeeting()
    {
        if (waiting.Count == 0) return;
        foreach (var (targetId, tasterId) in new Dictionary<byte, byte>(waiting))
        {
            waiting.Remove(targetId);
            _ = new LateTask(() => Take(tasterId, targetId), 2f, "PoisonTaster AfterMeeting");
        }
    }
}
