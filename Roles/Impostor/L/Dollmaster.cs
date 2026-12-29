using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

// 選んだ人を自分の操作で歩かせる案は SuperNewRoles のリモコン (RemoteController) から。コードは移していない。
public sealed class Dollmaster : RoleBase, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Dollmaster),
            player => new Dollmaster(player),
            CustomRoles.Dollmaster,
            () => RoleTypes.Shapeshifter,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpL + 300,
            SetupOptionItem,
            "dlm"
        );

    public Dollmaster(PlayerControl player)
    : base(RoleInfo, player)
    {
        cooldown = OptionCooldown.GetFloat();
        duration = OptionDuration.GetFloat();
        canMakeKill = OptionCanMakeKill.GetBool();
        canMakeReport = OptionCanMakeReport.GetBool();
    }

    private static OptionItem OptionCooldown;
    private static OptionItem OptionDuration;
    private static OptionItem OptionCanMakeKill;
    private static OptionItem OptionCanMakeReport;
    private static float cooldown;
    private static float duration;
    private static bool canMakeKill;
    private static bool canMakeReport;

    private enum OptionName
    {
        DollmasterDuration,
        DollmasterCanMakeKill,
        DollmasterCanMakeReport,
    }

    private const float ActCooldown = 1f;

    private const float StepInterval = 0.25f;
    private const float ResendDistance = 0.3f;
    private const float JumpDistance = 2f;
    private const float SnapGrace = 0.6f;
    private const float GhostLead = 0.25f;
    private const float DriftDistance = 1.5f;
    private const float DriftHold = 0.5f;
    private const float ResyncInterval = 1.5f;
    private const float GhostSlack = 5f;
    private const float VentReleaseDelay = 2f;
    private const float VentResnapDelay = 1f;
    private const string SpeedKey = nameof(Dollmaster);

    private PlayerControl puppet;
    private byte puppetId;
    private Vector2 masterOrigin, puppetOrigin, lastMasterPos, lastTarget;
    private Vector2 home;
    private float endAt, nextStepAt, graceUntil, driftSince, nextResyncAt, firstSnapAt;
    private bool ventReleasePending;
    private int shownSeconds;
    private float failNoticeUntil;
    private string failNoticeKey;

    private static void SetupOptionItem()
    {
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(5f, 180f, 2.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionDuration = FloatOptionItem.Create(RoleInfo, OptionName.DollmasterDuration, new(2f, 20f, 1f), 6f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCanMakeKill = BooleanOptionItem.Create(RoleInfo, OptionName.DollmasterCanMakeKill, true, false);
        OptionCanMakeReport = BooleanOptionItem.Create(RoleInfo, OptionName.DollmasterCanMakeReport, true, false);
    }

    private bool CanAct => canMakeKill || canMakeReport;

    public override void Add() => Holdings.Subscribe(CustomRoleManager.LowerOthers, GetLowerTextOthers);

    public override void OnDestroy()
    {
        Release(send: GameStates.IsInTask && !GameEndChecker.EndingStarted);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.ShapeshifterCooldown = puppet != null && CanAct ? ActCooldown : cooldown;
        AURoleOptions.ShapeshifterDuration = 1f;
    }

    public override string GetAbilityButtonText() => GetString(puppet != null && CanAct ? "DollmasterActButtonText" : "DollmasterButtonText");

    public override bool OnCheckShapeshift(PlayerControl target, ref bool animate)
    {
        animate = false;
        if (!Player.IsAlive() || Is(target) || !target.IsAlive()) return false;
        if (puppet != null)
        {
            if (CanAct) Act(target);
            return false;
        }
        if ((PlayerWalker.IsWalking(target.PlayerId) ? "walking" : PlayerWalker.BlockReason(target)) is { } reason)
        {
            Logger.Info($"{Player.GetNameWithRole()} → {target.GetNameWithRole()}: 操れない ({reason})", nameof(Dollmaster));
            Fail("DollmasterFailed", reason);
            return false;
        }

        home = Player.transform.position;
        if (!TempGhost.Begin(Player, duration + GhostSlack, hideFromSelf: true, onInterrupt: OnInterrupted))
        {
            Fail("DollmasterFailed", "cannot hide");
            return false;
        }
        puppet = target;
        puppetId = target.PlayerId;
        Holdings.Freeze(puppetId, SpeedKey);
        target.MarkDirtySettings();
        endAt = Time.time + duration;
        nextStepAt = 0f;
        nextResyncAt = 0f;
        shownSeconds = -1;
        ventReleasePending = false;
        Logger.Info($"{Player.GetNameWithRole()} → {target.GetNameWithRole()}: {duration} 秒操る", nameof(Dollmaster));
        firstSnapAt = Time.time + GhostLead;
        graceUntil = firstSnapAt + SnapGrace;
        Player.RpcResetAbilityCooldown(sync: CanAct);
        Utils.NotifyRoles(SpecifySeer: target);
        return false;
    }

    private bool SnapOntoPuppet(bool force)
    {
        if (!Player.RpcSnapTo(puppet.transform.position, force)) return false;
        graceUntil = Time.time + SnapGrace;
        driftSince = 0f;
        return true;
    }

    private void OnInterrupted()
    {
        if (puppet == null) return;
        Logger.Info($"{Player.GetNameWithRole()}: 自分の行動を押したので操るのをやめる", nameof(Dollmaster));
        Release(send: true);
    }

    public override bool OnEnterVent(PlayerPhysics physics, int ventId)
    {
        if (puppet == null) return true;
        if (!ventReleasePending)
        {
            ventReleasePending = true;
            Logger.Info($"{Player.GetNameWithRole()}: ベントを押したので操るのをやめる", nameof(Dollmaster));
            physics.RpcBootFromVent(ventId);
            var target = puppet;
            // 人形を放す後始末なので役職が外れても走らせる
            _ = new LateTask(() =>
            {
                if (puppet != target) return;
                var back = home;
                Release(send: true);
                // 位置を戻す後始末なので役職が外れても走らせる
                _ = new LateTask(() =>
                {
                    if (Player != null && Player.IsAlive() && GameStates.IsInTask && puppet == null) Player.RpcSnapTo(back, force: true);
                }, VentResnapDelay, "Dollmaster.VentResnap");
            }, VentReleaseDelay, "Dollmaster.VentRelease");
        }
        return false;
    }

    public override bool OnInvokeSabotage(SystemTypes systemType)
    {
        if (puppet == null) return true;
        OnInterrupted();
        return false;
    }

    private void Fail(string key, string reason)
    {
        Logger.Info($"{Player.GetNameWithRole()}: できない ({reason})", nameof(Dollmaster));
        var showing = failNoticeUntil > 0f;
        failNoticeUntil = Time.time + 3f;
        failNoticeKey = key;
        if (!showing) Utils.NotifyRoles(SpecifySeer: Player);
    }

    private void Act(PlayerControl chosen)
    {
        if (!GameManager.Instance || puppet.inVent || puppet.onLadder || puppet.inMovingPlat) { Fail("DollmasterActFailed", "puppet moving"); return; }
        if (chosen == puppet)
        {
            if (!canMakeReport) { Fail("DollmasterActFailed", "report off"); return; }
            var from = puppet.GetTruePosition();
            float range = puppet.MaxReportDistance;
            var body = Object.FindObjectsOfType<DeadBody>()
                .Where(b => b != null && !b.Reported && DeadBodyState.IsPresent(b) && Vector2.Distance(from, b.TruePosition) <= range)
                .OrderBy(b => Vector2.Distance(from, b.TruePosition))
                .FirstOrDefault();
            var info = body == null ? null : GameData.Instance.GetPlayerById(body.ParentId);
            if (info == null) { Fail("DollmasterNoBody", "no body"); return; }
            var reporter = puppet;
            Logger.Info($"{Player.GetNameWithRole()} → {reporter.GetNameWithRole()} に {info.PlayerName} の死体を通報させる", nameof(Dollmaster));
            Release(send: true);
            reporter.ReportDeadBody(info);
            return;
        }

        if (!canMakeKill) { Fail("DollmasterActFailed", "kill off"); return; }
        if (Player.IsTeammate(chosen)) { Fail("DollmasterActFailed", "impostor"); return; }
        float killRange = GameManager.Instance.LogicOptions.GetKillDistance();
        float dist = Vector2.Distance(puppet.GetTruePosition(), chosen.GetTruePosition());
        if (dist > killRange || chosen.inVent || !chosen.BodyCanMove())
        {
            Fail("DollmasterTooFar", $"dist={dist:0.00} range={killRange:0.00} inVent={chosen.inVent} canMove={chosen.BodyCanMove()}");
            return;
        }
        var killer = puppet;
        Logger.Info($"{Player.GetNameWithRole()} → {killer.GetNameWithRole()} に {chosen.GetNameWithRole()} をキルさせる", nameof(Dollmaster));
        Release(send: true);
        if (Kill.Attempt(killer, chosen, realKiller: Player))
            RPC.PlaySound(Player.PlayerId, Sounds.KillSound);
        Utils.MarkEveryoneDirtySettings();
        Utils.NotifyRoles();
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (failNoticeUntil > 0f && Time.time >= failNoticeUntil)
        {
            failNoticeUntil = 0f;
            Utils.NotifyRoles(SpecifySeer: Player);
        }
        if (puppet == null) return;
        PlayerWalker.Tick(puppet);
        if (ventReleasePending) return;

        if (Time.time >= endAt || !Player.IsAlive() || !puppet.IsAlive() || puppet.Data == null || puppet.Data.Disconnected
            || !TempGhost.IsGhost(Player))
        {
            Release(send: true);
            return;
        }

        int seconds = Mathf.CeilToInt(endAt - Time.time);
        if (seconds != shownSeconds)
        {
            shownSeconds = seconds;
            Utils.NotifyRoles(SpecifySeer: Player);
        }

        if (firstSnapAt > 0f && Time.time >= firstSnapAt)
        {
            firstSnapAt = 0f;
            SnapOntoPuppet(force: true);
        }
        if (graceUntil > 0f)
        {
            if (Time.time < graceUntil) return;
            graceUntil = 0f;
            masterOrigin = lastMasterPos = Player.GetTruePosition();
            puppetOrigin = lastTarget = puppet.GetTruePosition();
            nextStepAt = 0f;
        }

        if (Time.time < nextStepAt) return;
        nextStepAt = Time.time + StepInterval;

        var masterPos = Player.GetTruePosition();
        if ((masterPos - puppet.GetTruePosition()).sqrMagnitude > DriftDistance * DriftDistance)
        {
            if (driftSince == 0f) driftSince = Time.time;
            else if (Time.time - driftSince >= DriftHold && Time.time >= nextResyncAt && SnapOntoPuppet(force: false))
            {
                nextResyncAt = Time.time + ResyncInterval;
                Logger.Info($"{Player.GetNameWithRole()}: 相手から離れたので重ね直す", nameof(Dollmaster));
                return;
            }
        }
        else driftSince = 0f;
        if ((masterPos - lastMasterPos).sqrMagnitude > JumpDistance * JumpDistance)
            masterOrigin += masterPos - lastMasterPos;
        lastMasterPos = masterPos;

        var target = puppetOrigin + (masterPos - masterOrigin);
        if ((target - lastTarget).sqrMagnitude < ResendDistance * ResendDistance) return;
        if (PlayerWalker.WalkTo(puppet, target)) lastTarget = target;
    }

    public override void OnPlayerLeft(byte playerId)
    {
        if (!AmongUsClient.Instance.AmHost || puppet == null) return;
        if (playerId != Player.PlayerId && playerId != puppetId) return;
        try { Release(send: playerId == puppetId); }
        catch (System.Exception ex) { Logger.Exception(ex, nameof(Dollmaster)); }
    }

    public override void OnStartMeeting()
    {
        failNoticeUntil = 0f;
        Release(send: false);
    }

    private void Release(bool send)
    {
        if (puppet == null) return;
        if (!GameStates.IsInTask || GameEndChecker.EndingStarted || AmongUsClient.Instance.IsGameOver) send = false;
        var target = puppet;
        puppet = null;
        graceUntil = 0f;
        firstSnapAt = 0f;
        ventReleasePending = false;
        if (send) PlayerWalker.Stop(target);
        else PlayerWalker.Forget(target);
        Holdings.RemoveSpeed(puppetId, SpeedKey);
        if (target != null && target.Data != null && !target.Data.Disconnected) target.MarkDirtySettings();
        if (send && Player != null && Player.IsAlive())
        {
            Player.RpcSnapTo(home, force: true);
            TempGhost.End(Player);
        }
        else if (!send && !MeetingHud.Instance && !MeetingStates.MeetingCalled) TempGhost.Forget(Player);
        // 押し直しのための短い待ち時間を元に戻し、ここから待ち時間を数える
        if (send && CanAct && Player != null && Player.IsAlive())
            Player.RpcResetAbilityCooldown(sync: true);
        Logger.Info($"{(Player != null ? Player.GetNameWithRole() : "?")} → {(target != null ? target.GetNameWithRole() : puppetId.ToString())}: 操るのをやめた", nameof(Dollmaster));
        if (send)
        {
            Utils.NotifyRoles(SpecifySeer: Player);
            Utils.NotifyRoles(SpecifySeer: target);
        }
    }

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (isForMeeting || puppet == null || seer != Player || seen != puppet) return "";
        return Utils.ColorString(RoleInfo.RoleColor, "◈");
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || seer != Player || seen != Player) return "";
        if (puppet != null) return Utils.ColorString(RoleInfo.RoleColor, string.Format(GetString("DollmasterControlling"), Mathf.Max(0, shownSeconds)));
        if (failNoticeUntil > 0f) return Utils.ColorString(RoleInfo.RoleColor, GetString(failNoticeKey ?? "DollmasterFailed"));
        return "";
    }

    private string GetLowerTextOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || puppet == null || seer != puppet || seen != puppet) return "";
        return Utils.ColorString(RoleInfo.RoleColor, GetString("DollmasterControlled"));
    }
}
