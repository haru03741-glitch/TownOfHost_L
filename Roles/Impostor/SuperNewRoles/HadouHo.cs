using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using HarmonyLib;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;
using UnityEngine;

namespace TownOfHostL.Roles.Impostor;

public sealed class HadouHo : RoleBase, IImpostor, IUsePhantomButton
{
    // 役職の元: SuperNewRoles (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(HadouHo),
            player => new HadouHo(player),
            CustomRoles.HadouHo,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 4900,
            SetUpOptionItem,
            "hh"
        );

    public HadouHo(PlayerControl player)
        : base(RoleInfo, player)
    {
        KillCooldown = OptionKillCoolDown.GetFloat();
        Cooldown = OptionCoolDown.GetFloat();
        ChargeTime = OptionChargeTime.GetFloat();
        BeamTime = OptionBeamTime.GetFloat();
        SelfDestructOnMiss = OptionSelfDestructOnMiss.GetBool();
        KillImpostor = OptionKillImpostor.GetBool();
        IsCharging = false;
        chargeTimer = 0f;
        ShowBeamMark = false;
        HasHit = false;
        IsDead = false;
        IsFiring = false;
        _prevCharging = false;
        _prevBeamMark = false;
        Holdings.Subscribe(CustomRoleManager.LowerOthers, GetLowerTextOthers);
    }

    public bool IsCharging;
    float chargeTimer;
    public bool ShowBeamMark;
    bool HasHit;
    bool BeamFacingLeft;
    bool IsDead;
    bool IsFiring = false;
    bool spawnCooldownStarted = false;
    bool _prevCharging;
    bool _prevBeamMark;
    HadouHoBeam beam;
    static OptionItem OptionCoolDown;
    static float Cooldown;
    public static float CooldownValue => Cooldown;
    static OptionItem OptionKillCoolDown;
    static float KillCooldown;
    static OptionItem OptionChargeTime;
    static float ChargeTime;
    static OptionItem OptionBeamTime;
    static float BeamTime;
    static OptionItem OptionSelfDestructOnMiss;
    static bool SelfDestructOnMiss;
    static OptionItem OptionKillImpostor;
    static OptionItem OptionBeamWarning;
    static bool KillImpostor;

    enum OptionName { HadouHoChargeTime, HadouHoSelfDestruct, HadouHoKillImpostor, HadouHoBeamTime, HadouHoBeamWarning }

    static void SetUpOptionItem()
    {
        OptionKillCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0, 180, 0.5f), 30f, false).SetValueFormat(OptionFormat.Seconds);
        OptionCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0, 180, 0.5f), 30f, false).SetValueFormat(OptionFormat.Seconds);
        OptionChargeTime = FloatOptionItem.Create(RoleInfo, OptionName.HadouHoChargeTime, new(0.5f, 10f, 0.5f), 3f, false).SetValueFormat(OptionFormat.Seconds);
        OptionBeamTime = FloatOptionItem.Create(RoleInfo, OptionName.HadouHoBeamTime, new(0.5f, 10f, 0.5f), 3f, false).SetValueFormat(OptionFormat.Seconds);
        OptionSelfDestructOnMiss = BooleanOptionItem.Create(RoleInfo, OptionName.HadouHoSelfDestruct, false, false);
        OptionKillImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.HadouHoKillImpostor, false, false);
        OptionBeamWarning = BooleanOptionItem.Create(RoleInfo, OptionName.HadouHoBeamWarning, false, false);
    }

    public override void Add()
    {
        spawnCooldownStarted = false;
        // MOD を入れている人とホストは ClientEffects の演出でためとビームを見るので、CNO を隠す
        beam = new HadouHoBeam(Player, drawnByClientEffects: true);
    }

    public override void OnDestroy()
    {
        Holdings.RemoveSpeed(Player.PlayerId, nameof(HadouHo));
        beam?.End();

        if (IsCharging || ShowBeamMark || IsFiring)
        {
            // 溜めの途中で役職が外れても、MOD を入れた人の画面に溜めの演出を残さない
            if (IsCharging) TownOfHostL.Modules.ClientEffects.ChargeStop(Player);
            Holdings.RemoveSpeed(Player.PlayerId, nameof(HadouHo));
            Player.MarkDirtySettings();
            if (AmongUsClient.Instance.AmHost)
            {
                Player.SyncSettings();
            }
            IsCharging = false;
            ShowBeamMark = false;
            IsFiring = false;
            beam?.End();
        }
    }

    public override void ApplyGameOptions(IGameOptions opt) => AURoleOptions.PhantomCooldown = Cooldown;
    public float CalculateKillCooldown() => KillCooldown;

    public override bool OnEnterVent(PlayerPhysics physics, int ventId)
    {
        if (IsCharging || ShowBeamMark) return false;
        return true;
    }
    bool IUsePhantomButton.IsPhantomRole => true;

    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = false;
        ResetCooldown = false;
        if (IsFiring || ShowBeamMark || !Player.IsAlive() || IsCharging) return;

        // 背中側に壁がある時は、その場で壁へ向き直ってもホストに届かないので、動いて向きを決めてからためる
        // 壁が無くても、遅れて届く振り向きの動きを待ってからためる (すぐ向きを決めると逆へ撃つことがあった)
        if (beam?.Busy == true) return;
        if (beam != null)
        {
            if (beam.WaitForDirection(StartCharge)) Utils.NotifyRoles(SpecifySeer: Player);
            return;
        }
        StartCharge();
    }

    void StartCharge()
    {
        if (!Player.IsAlive() || MeetingHud.Instance != null) return;
        IsFiring = true;
        IsCharging = true;
        chargeTimer = 0f;
        // CNO は後に作った物から先に出るので、いちばん先に見せたい砲台を後に作る
        beam?.BeginCharge(OptionBeamWarning.GetBool() ? HadouHoBeam.SmallWarningSize : 0);
        TownOfHostL.Modules.ClientEffects.Charge(Player, ChargeTime, new Color(0.33f, 0.8f, 1f), TownOfHostL.Core.ChargeAura.Style.Cannon, beam?.FacingLeft ?? Player.cosmetics.FlipX,
            aura: TownOfHostL.Modules.ArtStyles.HadouHo == TownOfHostL.Modules.ArtStyles.HadouHoStyle.Cannon);
        Holdings.Freeze(Player.PlayerId, nameof(HadouHo));
        Player.MarkDirtySettings();
        Utils.AllPlayerKillFlash();
        Main.AllPlayerKillCooldown[Player.PlayerId] = 60f;
        Player.SetKillCooldown(60f, ForceProtect: true);
        // 設定は 1 回送れば足りる(続けて 3 回送っていて、何人も同時に押すと通信が多すぎてキックされていた)
        _ = After(() => Player.SyncSettings(), 0.1f, "HadouHoKillTimer");
        Utils.NotifyRoles(ForceLoop: true);
        _prevCharging = true;
        _prevBeamMark = false;
    }

    /// <summary>撃つたび・状態を戻すたびに進める。会議で戻した後に、前の発射の後処理 (当たらなかった時の自爆など) を走らせない</summary>
    int fireGeneration;

    private void ResetState()
    {
        // 撃っている途中の後処理 (LateTask) を捨てる
        fireGeneration++;
        TownOfHostL.Modules.ClientEffects.ChargeStop(Player);
        IsCharging = false;
        ShowBeamMark = false;
        IsFiring = false;
        chargeTimer = 0f;
        HasHit = false;
        hitQueue.Clear();
        _prevCharging = false;
        _prevBeamMark = false;
        Holdings.RemoveSpeed(Player.PlayerId, nameof(HadouHo));
        Player.MarkDirtySettings();
        beam?.End();
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;

        if (!spawnCooldownStarted && Player.IsAlive() && !GameStates.Intro && GameStates.IsInTask && !GameStates.IsMeeting)
        {
            spawnCooldownStarted = true;
            Player.RpcResetAbilityCooldown(sync: true);
        }

        if (MeetingHud.Instance != null)
        {
            if (IsCharging || ShowBeamMark || IsFiring)
            {
                ResetState();
                Utils.NotifyRoles();
            }
            return;
        }

        if (!Player.IsAlive() && (IsCharging || ShowBeamMark))
        {
            ResetState();
            Utils.NotifyRoles();
            return;
        }

        bool changed = (IsCharging != _prevCharging) || (ShowBeamMark != _prevBeamMark);
        if (changed)
        {
            _prevCharging = IsCharging;
            _prevBeamMark = ShowBeamMark;
            Utils.NotifyRoles(ForceLoop: true);
        }

        if (!IsCharging && !ShowBeamMark) beam?.TrackDirection();
        beam?.Tick();
        KillNextHit();
        if (ShowBeamMark && Player.IsAlive()) ApplyBeamHit();
        if (IsCharging)
        {
            chargeTimer += Time.fixedDeltaTime;
            beam?.Charging(ChargeTime - chargeTimer);
            // ★が客の画面に出るまで (会議明けの待ちなど) は撃たない。見えないビームで倒さないため
            if (chargeTimer >= ChargeTime && (beam?.Ready ?? true)) FireBeam();
        }
    }

    void FireBeam()
    {
        if (IsDead || !Player.IsAlive()) return;
        BeamFacingLeft = beam?.FacingLeft ?? Player.cosmetics.FlipX;
        TownOfHostL.Modules.ClientEffects.ChargeStop(Player);
        var beamFrom = Player.GetTruePosition() + (BeamFacingLeft ? Vector2.left : Vector2.right) * 0.5f;
        // ほかの見た目を選んでいる時は、MOD を入れている人にも CNO のビームを見せる
        if (TownOfHostL.Modules.ArtStyles.HadouHo == TownOfHostL.Modules.ArtStyles.HadouHoStyle.Cannon)
            TownOfHostL.Modules.ClientEffects.Beam(Player, beamFrom, BeamFacingLeft ? 180f : 0f, TownOfHostL.Modules.ClientEffects.MapReach(beamFrom, BeamFacingLeft ? Vector2.left : Vector2.right), 2.2f, BeamTime);
        TownOfHostL.Modules.ClientEffects.Sound(TownOfHostL.Modules.ClientEffects.SoundKind.HadouHoFire);
        beam?.Fire(HadouHoBeam.DefaultColor, HadouHoBeam.NormalSize);
        Utils.AllPlayerKillFlash();
        IsCharging = false; chargeTimer = 0f; HasHit = false; ShowBeamMark = true;
        beamJudged.Clear();
        _prevCharging = false;
        _prevBeamMark = true;
        Utils.NotifyRoles(ForceLoop: true);
        ApplyBeamHit();

        var generation = ++fireGeneration;
        // 片付けの間に役職が外れると Player は空になるので、番号を控えておく
        var firerId = Player.PlayerId;
        // 撃ち終わりの片付けなので役職が外れても走らせる
        _ = new LateTask(() =>
        {
            if (generation != fireGeneration) return;
            if (IsDead || !Player.IsAlive())
            {
                ShowBeamMark = false; _prevBeamMark = false;
                beam?.End(); IsFiring = false;
                Holdings.RemoveSpeed(firerId, nameof(HadouHo));
                if (Player) Player.MarkDirtySettings();
                Utils.NotifyRoles(); return;
            }

            ShowBeamMark = false; _prevBeamMark = false;
            beam?.End();
            Utils.NotifyRoles(ForceLoop: true);

            if (!HasHit && SelfDestructOnMiss)
            {
                Holdings.RemoveSpeed(Player.PlayerId, nameof(HadouHo)); Player.MarkDirtySettings();
                PlayerState.GetByPlayerId(Player.PlayerId).DeathReason = CustomDeathReason.Suicide;
                Kill.Suicide(Player); IsFiring = false; return;
            }
            Holdings.RemoveSpeed(Player.PlayerId, nameof(HadouHo)); Player.MarkDirtySettings();
            // 撃ち終わりの片付けなので役職が外れても走らせる
            _ = new LateTask(() =>
            {
                if (!Player.IsAlive()) { IsFiring = false; return; }
                Main.AllPlayerKillCooldown[Player.PlayerId] = KillCooldown;
                Player.SetKillCooldown(KillCooldown, ForceProtect: true);
                Player.RpcResetAbilityCooldown(sync: true);
                Utils.NotifyRoles();
                _ = new LateTask(() => { IsFiring = false; }, 0.3f, "HadouHoResetFiring", true);
            }, 0.2f, "HadouHoResetKillCool");
        }, BeamTime);
    }

    // 1 発のビームでキルの判定を通した相手。ビームの間は毎フレーム当たりを見るので、守りに止められた相手へ判定 (守りの回数・演出) を重ねない
    readonly HashSet<byte> beamJudged = new();
    void ApplyBeamHit()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return;
        bool facingLeft = BeamFacingLeft;
        var myPos = Player.GetTruePosition();
        Vector2 dir = facingLeft ? Vector2.left : Vector2.right;
        // ループ中にOnCheckMurderで対象が死亡すると、AllAlivePlayerControlsの中身が
        // その場で変化してしまう(シェリフのキルモード解除RPC等、死亡時の副作用が絡む場合に
        // 顕著)。開始前にスナップショットを取り、ループ中の死亡は都度チェックすることで
        // 以降の対象判定がおかしくなるのを防ぐ。
        foreach (var target in Main.AllAlivePlayerControls.ToArray())
        {
            if (!Player.IsAlive()) break;
            if (target.PlayerId == Player.PlayerId) continue;
            if (!target.IsAlive()) continue;
            // サドンデスは自分以外がみな敵なので、仲間に当てない設定は見ない
            if (!KillImpostor && !SuddenDeath.Active && target.GetCustomRole().IsImpostor()) continue;
            var toTarget = target.GetTruePosition() - myPos;
            float dot = Vector2.Dot(toTarget, dir);
            if (dot <= 0) continue;
            var proj = dir * dot;
            var perp = toTarget - proj;
            if (perp.magnitude > 1.3f) continue;
            HasHit = true;
            // キルできない状態 (ベントの中・はしご・動く床) の相手は判定済みにせず、次のフレームで見直す
            if (target.inVent || target.MyPhysics.Animations.IsPlayingEnterVentAnimation() || target.MyPhysics.Animations.IsPlayingAnyLadderAnimation() || target.inMovingPlat) continue;
            if (!beamJudged.Add(target.PlayerId)) continue;
            // 当たった人は順に倒す (下の KillNextHit)。ビームを抜けても当たったことは変わらない
            hitQueue.Enqueue(target.PlayerId);
        }
        KillNextHit();
    }

    // ビームに当たって、まだ倒していない人。1 人ずつ間を空けて倒す。
    // 同じフレームで何人も倒すと、キルのたびの送信 (死・幽霊の役職・暗転対策の役職・全員の名前) が 1 秒に重なり、
    // 公式サーバーに送りすぎ (Hacking) でホストが部屋から切られた (2026-12-14 のログ: 0.03 秒で 3 人・0.8 秒後に 4 人目を倒した直後に切断)
    readonly Queue<byte> hitQueue = new();
    float nextHitKillAt;
    // 0.3 秒では 4 人で 1 秒に重なり、ほかのキル (シェリフなど) と合わさると送りすぎになる (2026-12-15 のログ)。少し広く空ける
    const float HitKillInterval = 0.6f;

    void KillNextHit()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!Player.IsAlive() || MeetingHud.Instance != null) { hitQueue.Clear(); return; }
        if (hitQueue.Count == 0 || Time.time < nextHitKillAt) return;
        // 1 周見て、倒せる人を 1 人だけ倒す
        for (var n = hitQueue.Count; n > 0; n--)
        {
            var target = Utils.GetPlayerById(hitQueue.Dequeue());
            if (target == null || !target.IsAlive() || target.Data == null || target.Data.Disconnected) continue;
            // 当たった後でキルできない状態 (ベントの中・はしご・動く床) になった人は、後ろへ回して待つ
            if (target.inVent || target.MyPhysics.Animations.IsPlayingEnterVentAnimation() || target.MyPhysics.Animations.IsPlayingAnyLadderAnimation() || target.inMovingPlat)
            {
                hitQueue.Enqueue(target.PlayerId);
                continue;
            }
            nextHitKillAt = Time.time + HitKillInterval;
            if (!SuddenDeath.Active && target.GetCustomRole().IsImpostor() && !target.GetCustomRole().IsLoneImpostor())
            {
                // インポスター同士のキルはキルの判定で無効になるので、仲間に当てる設定の時は判定を通さずに死なせる
                PlayerState.GetByPlayerId(target.PlayerId).DeathReason = CustomDeathReason.Evaporation;
                target.SetRealKiller(Player);
                Kill.Suicide(target);
            }
            else CustomRoleManager.OnCheckMurder(Player, target, target, target, true, deathReason: CustomDeathReason.Evaporation);
            return;
        }
    }
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        ResetState();
        Player.SyncSettings();
        Utils.NotifyRoles(ForceLoop: true);
    }

    public override void OnStartMeeting()
    {
        ResetState();
        Player.SyncSettings();
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return;
        AURoleOptions.PhantomCooldown = Cooldown;
        Player.RpcResetAbilityCooldown();
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seen.PlayerId != seer.PlayerId || isForMeeting || !Player.IsAlive()) return "";
        if (beam?.Pending == true) return $"{(isForHud ? "" : "<size=60%>")}<color=#ff0000>{TownOfHostL.Translator.GetString("HadouHoAiming")}</color>";
        if (!IsCharging && HidesUsage(isForHud)) return "";
        if (!IsCharging) return $"{(isForHud ? "" : "<size=60%>")}<color=#ff0000>{TownOfHostL.Translator.GetString("HadouHoPhantomHint")}</color>";
        return $"{(isForHud ? "" : "<size=100%>")}<color=#ff0000>{string.Format(TownOfHostL.Translator.GetString("HadouHoCharging"), Mathf.Max(0f, ChargeTime - chargeTimer).ToString("F1"))}</color>";
    }

    public string GetLowerTextOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seen != seer || isForMeeting || !Player.IsAlive() || beam?.Shown == true) return "";
        if (IsCharging && seer.PlayerId != Player.PlayerId) return $"\n<size=100%><color=#ff0000>{string.Format(TownOfHostL.Translator.GetString("HadouHoCharging"), (int)Mathf.Max(0f, ChargeTime - chargeTimer))}</color></size>";
        if (ShowBeamMark && seer.PlayerId != Player.PlayerId) return $"\n<size=100%><color=#ff0000>{TownOfHostL.Translator.GetString("HadouHoBeaming")}</color></size>";
        return "";
    }

    public override string GetAbilityButtonText() => TownOfHostL.Translator.GetString("HadouHoFire");

    public void cancelbeam()
    {
        if (IsDead || !Player.IsAlive())
        {
            ShowBeamMark = false; _prevBeamMark = false;
            beam?.End(); IsFiring = false;
            Holdings.RemoveSpeed(Player.PlayerId, nameof(HadouHo));
            Player.MarkDirtySettings();
            Utils.NotifyRoles(); return;
        }
        IsCharging = false;
        _prevCharging = false;
        _prevBeamMark = false;
        ShowBeamMark = false; _prevBeamMark = false;
        beam?.End();
        Utils.NotifyRoles(ForceLoop: true);
        Holdings.RemoveSpeed(Player.PlayerId, nameof(HadouHo)); Player.MarkDirtySettings();
        var charge = OptionChargeTime.GetFloat() - chargeTimer;
        var waittime = OptionBeamTime.GetFloat() + charge;
        _ = new LateTask(() =>
        {
            IsFiring = false;
        }, waittime);
    }
    [HarmonyPatch(typeof(PlayerPhysics), nameof(PlayerPhysics.ClimbLadder))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    class LadderPatch
    {
        public static void Postfix(PlayerPhysics __instance, Ladder source, byte climbLadderSid)
        {
            if (__instance.myPlayer.GetRoleClass() is HadouHo { ShowBeamMark: true } hadouho)
            {
                hadouho.cancelbeam();
            }
            else if (__instance.myPlayer.GetRoleClass() is HadouHo { IsCharging: true } hadouhou)
            {
                hadouhou.cancelbeam();
            }
        }
    }
}