using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using System.Collections.Generic;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

class Penguin : RoleBase, IImpostor
{
    // 役職の元: SuperNewRoles (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Penguin),
            player => new Penguin(player),
            CustomRoles.Penguin,
            () => RoleTypes.Shapeshifter,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 6000,
            SetupOptionItem,
            "pe"
        );
    public Penguin(PlayerControl player)
        : base(RoleInfo, player)
    {
        AbductTimerLimit = OptionAbductTimerLimit.GetFloat();
        MeetingKill = OptionMeetingKill.GetBool();

        Holdings.Subscribe(CustomRoleManager.OnEnterVentOthers, OnEnterVentOthers);
    }
    public override void OnDestroy()
    {
        // 自分だけ外す (途中で 1 人だけ役職が替わった時に、残りのペンギンの連れ去りまで消さない)
        Penguins.Remove(this);
        // 連れ去っている途中に役職が替わった時に、相手の足止めを残さない
        if (AbductVictim != null)
        {
            PlayerState.GetByPlayerId(AbductVictim.PlayerId).CanUseMovingPlatform = true;
            Holdings.RemoveSpeed(AbductVictim.PlayerId, "PenguinVictim");
            if (GameStates.IsInTask) AbductVictim.MarkDirtySettings();
        }
        AbductVictim = null;
    }

    static OptionItem OptionAbductTimerLimit;
    static OptionItem OptionMeetingKill;

    enum OptionName
    {
        PenguinAbductTimerLimit,
        PenguinMeetingKill,
        PenguinShowIce,
    }
    private static OptionItem OptionShowIce;

    private PlayerControl AbductVictim;
    public PlayerControl DragVictim => AbductVictim;
    private float AbductTimer;
    private float AbductTimerLimit;
    private bool stopCount;
    private bool MeetingKill;
    static HashSet<Penguin> Penguins = new();

    //拉致中にキルしそうになった相手の能力を使わせないための処置
    public bool IsKiller => AbductVictim == null;
    public static void SetupOptionItem()
    {
        OptionAbductTimerLimit = FloatOptionItem.Create(RoleInfo, OptionName.PenguinAbductTimerLimit, new(5f, 100f, 1f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionMeetingKill = BooleanOptionItem.Create(RoleInfo, OptionName.PenguinMeetingKill, false, false);
        OptionShowIce = BooleanOptionItem.Create(RoleInfo, OptionName.PenguinShowIce, true, false);
    }
    public override void Add()
    {
        AbductTimer = 255f;
        stopCount = false;
        oldpos = Vector2.zero;
        movecount = 0;
        Penguins.Add(this);
    }
    public override void ApplyGameOptions(IGameOptions opt) => AURoleOptions.ShapeshifterCooldown = AbductVictim != null ? AbductTimer : 255f;
    void AddVictim(PlayerControl target)
    {
        PlayerState.GetByPlayerId(target.PlayerId).CanUseMovingPlatform = MyState.CanUseMovingPlatform = false;
        CheckMurderPatch.TimeSinceLastKill[Player.PlayerId] = 0f;
        AbductVictim = target;
        AbductTimer = AbductTimerLimit;
        if (OptionShowIce.GetBool()) TownOfHostL.Core.RoleFx.Ice(target.transform.position);
        Player.RpcResetAbilityCooldown(sync: true);
        movecount = 0;
        oldpos = Player.GetTruePosition();
        lastTpPos = new(float.MaxValue, float.MaxValue);
        nextTpAt = 0f;
        Holdings.Freeze(target.PlayerId, "PenguinVictim");
        target.MarkDirtySettings();
    }
    void RemoveVictim()
    {
        if (AbductVictim != null)
        {
            PlayerState.GetByPlayerId(AbductVictim.PlayerId).CanUseMovingPlatform = true;
            Holdings.RemoveSpeed(AbductVictim.PlayerId, "PenguinVictim");
            AbductVictim.MarkDirtySettings();
            AbductVictim = null;
        }
        MyState.CanUseMovingPlatform = true;
        AbductTimer = 255f;
        Player.RpcResetAbilityCooldown(sync: true);
        movecount = 0;
    }
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        var target = info.AttemptTarget;
        if (AbductVictim != null)
        {
            if (target != AbductVictim)
            {
                //拉致中は拉致相手しか切れない
                Kill.Force(Player, AbductVictim);
                Player.ResetKillCooldown();
                info.DoKill = false;
            }
            RemoveVictim();
        }
        else
        {
            if (info.CheckHasGuard())
            {
                info.IsGuard = false;
                return;
            }
            info.DoKill = false;
            AddVictim(target);
        }
    }
    public bool OverrideKillButtonText(out string text)
    {
        if (AbductVictim != null)
        {
            text = GetString("KillButtonText");
        }
        else
        {
            text = GetString("PenguinKillButtonText");
        }
        return true;
    }
    public override string GetAbilityButtonText()
    {
        return GetString("PenguinTimerText");
    }
    public override bool CanUseAbilityButton()
    {
        return AbductVictim != null;
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        stopCount = true;
        // 時間切れ状態で会議を迎えたらはしご中でも構わずキルする
        // 連れ去った相手が別の理由で先に死んでいたら、もう一度殺さず放すだけにする
        if (AbductVictim != null && AbductTimer <= 0f)
        {
            if (AbductVictim.IsAlive()) Kill.Force(Player, AbductVictim);
            // 下の会議でのキルでもう一度キルしない
            RemoveVictim();
        }
        if (MeetingKill)
        {
            if (!AmongUsClient.Instance.AmHost) return;
            if (AbductVictim == null) return;
            if (AbductVictim.IsAlive()) Kill.Force(Player, AbductVictim);
            RemoveVictim();
        }
    }
    // 連れ去っている途中に自分か相手が抜けると、OnFixedUpdate の見張りが止まり相手の足止めが残る。抜けた時に放す
    public override void OnPlayerLeft(byte playerId)
    {
        if (!AmongUsClient.Instance.AmHost || AbductVictim == null) return;
        if (playerId != Player.PlayerId && playerId != AbductVictim.PlayerId) return;
        try { RemoveVictim(); }
        catch (System.Exception ex)
        {
            // 途中で例外になっても、抜けた人を掴んだままにしない
            AbductVictim = null;
            Logger.Warn($"抜けた人の連れ去りを解けませんでした: {ex.Message}", "Penguin");
        }
    }
    public override void OnSpawn(bool initialState)
    {
        RestartAbduct();
    }
    public void RestartAbduct()
    {
        // 会議の始まりで止めた数えは、連れ去っていなくても会議明けに戻す (戻さないと次の連れ去りの制限時間が進まない)
        stopCount = false;
        if (AbductVictim != null)
            nextTpAt = 0f;
    }
    // 連れ回しの TP は 0.2 秒以上あけ、前に送った位置から 0.3 以上動いた時だけ送る (止まっている間も送り続けると SnapTo の予算が尽きる)
    const float TpInterval = 0.2f, TpMinMove = 0.3f;
    float nextTpAt;
    Vector2 lastTpPos = new(float.MaxValue, float.MaxValue);
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!GameStates.IsInTask) return;

        if (!stopCount)
            AbductTimer -= Time.fixedDeltaTime;

        if (AbductVictim != null)
        {
            if (!Player.IsAlive() || !AbductVictim.IsAlive())
            {
                RemoveVictim();
                return;
            }
            // ホストの追放の締めから暗転対策の戻しまでは死を送らない (本編の客の追放の締めの頭数の判定より先に届くと暗転しうる)。戻した後のフレームで進む
            if (AbductTimer <= 0f && !Player.MyPhysics.Animations.IsPlayingAnyLadderAnimation() && !AntiBlackout.InRevertWindow)
            {
                // 先にIsDeadをtrueにする(はしごチェイス封じ)。相手がはしごを降りるまで毎フレームここへ来るので、送るのは 1 回だけ
                if (!AbductVictim.Data.IsDead)
                {
                    AbductVictim.Data.IsDead = true;
                    AbductVictim.Data.MarkDirty();
                }
                // ペンギン自身がはしご上にいる場合，はしごを降りてからキルする
                if (!AbductVictim.MyPhysics.Animations.IsPlayingAnyLadderAnimation())
                {
                    var abductVictim = AbductVictim;
                    // 役職が外れると Player は空になるので、ペンギン本人を控える
                    var penguin = Player;
                    // 会議の始まりに連れ去りを決着させるので役職が外れても走らせる
                    _ = new LateTask(() =>
                    {
                        if (penguin == null || abductVictim == null || abductVictim.Data == null || abductVictim.Data.Disconnected) return;
                        var sId = abductVictim.NetTransform.lastSequenceId + 5;
                        abductVictim.NetTransform.SnapTo(penguin.transform.position, (ushort)sId);
                        penguin.MurderPlayer(abductVictim);

                        var sender = CustomRpcSender.Create("PenguinMurder");
                        {
                            sender.AutoStartRpc(abductVictim.NetTransform.NetId, (byte)RpcCalls.SnapTo);
                            {
                                NetHelpers.WriteVector2(penguin.transform.position, sender.stream);
                                sender.Write(abductVictim.NetTransform.lastSequenceId);
                            }
                            sender.EndRpc();
                            sender.AutoStartRpc(penguin.NetId, (byte)RpcCalls.MurderPlayer);
                            {
                                sender.WriteNetObject(abductVictim);
                                sender.Write((int)ExtendedPlayerControl.SucceededFlags);
                            }
                            sender.EndRpc();
                        }
                        sender.SendMessage();
                    }, 0.3f, "PenguinMurder");
                    RemoveVictim();
                }
            }
            // はしごの上にいるプレイヤーにはSnapToRPCが効かずホストだけ挙動が変わるため，一律でテレポートを行わない
            else if (!AbductVictim.MyPhysics.Animations.IsPlayingAnyLadderAnimation())
            {
                var position = (Vector2)Player.transform.position;
                if (Time.time >= nextTpAt && Vector2.Distance(position, lastTpPos) >= TpMinMove)
                {
                    nextTpAt = Time.time + TpInterval;
                    lastTpPos = position;
                    movecount += Vector2.Distance(position, oldpos);
                    oldpos = position;
                    if (Player.PlayerId != 0)
                    {
                        AbductVictim.RpcSnapTo(position);
                    }
                    else
                    {
                        _ = new LateTask(() =>
                        {
                            if (AbductVictim != null)
                            {
                                AbductVictim.RpcSnapTo(position);
                            }
                        }
                        , 0.25f, "");
                    }
                }
            }
        }
        else if (AbductTimer <= 100f)
        {
            AbductTimer = 255f;
            Player.RpcResetAbilityCooldown(sync: true);
        }
    }
    public override void OnMurderPlayerAsTarget(MurderInfo info)
    {
        if (AbductVictim != null)
        {
        }
    }
    public static bool OnEnterVentOthers(PlayerPhysics physics, int ventId)
    {
        var user = physics.myPlayer;
        foreach (var Penguin in Penguins)
        {
            if (Penguin.AbductVictim != null)
            {
                if (Penguin.AbductVictim.PlayerId == user.PlayerId)
                {
                    _ = new LateTask(() =>
                    {
                        if (user.inVent && user.IsAlive())
                            physics.RpcBootFromVent(ventId);
                    }, 0.8f, "PenginTargetnonvent");
                    return true;
                }
            }
        }
        return true;
    }
    Vector2 oldpos;
    float movecount;
}
