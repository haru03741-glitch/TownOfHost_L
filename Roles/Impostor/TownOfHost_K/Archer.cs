using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using System.Collections.Generic;
using System.Linq;
using Hazel;
using TownOfHostL.Modules;

namespace TownOfHostL.Roles.Impostor;

public sealed class Archer : PortedRole, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Archer),
            player => new Archer(player),
            CustomRoles.Archer,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 2400,
            SetUpOptionItem,
            "arc",
            introSound: () => GetIntroSound(RoleTypes.Shapeshifter)
        );
    public Archer(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        Cooldown = OptionCoolDown.GetFloat();
        Arrowtime = OptionArrowTime.GetInt() is 0 ? null : OptionArrowTime.GetInt();
        IsMyArrow = OptionMyArrow.GetBool();
        LostArrowtimer = OptionLostArrowtimer.GetFloat();
        IsCanUseKill = OptionCanNomalKill.GetBool();
        IsFriendlyFire = OptionFriendlyFire.GetBool();
        ArrowSpeedValue = OptionArrowSpeed.GetValue() + 2;//0.25 * Value

        ArrowPosition = Vector2.zero;
        PlayerPosition = Vector2.zero;
        ArrowLastPos = Vector2.zero;
        IsUseing = false;
        IsSetting = false;
        timer = 0;
        Teleporttimer = 0;
        movevalue = 0;
    }
    Vector2 ArrowPosition; Vector2 ArrowLastPos; Vector2 PlayerPosition;
    bool IsUseing; float timer; float Teleporttimer;
    bool IsSetting; float PlayerSpeed;

    static OptionItem OptionCoolDown; static float Cooldown;//クールダウン
    static OptionItem OptionLostArrowtimer; static float LostArrowtimer;//矢が止まるまでの時間
    static OptionItem OptionArrowTime; int? Arrowtime;//発射可能回数∞ならnull
    static OptionItem OptionMyArrow; static bool IsMyArrow;//自身が矢として飛ぶか
    static OptionItem OptionCanNomalKill; static bool IsCanUseKill;//矢が残ってる時にキルが行えるか
    static OptionItem OptionFriendlyFire; static bool IsFriendlyFire;
    static OptionItem OptionArrowSpeed; static int ArrowSpeedValue;//矢の速さ

    enum OptionName
    {
        ArcherArrowTime, ArcherMyArrow, ArcherCanNomalKill, ArcherLostArrowtimer, SniperFriendlyFire, ArcherArrowSpeed
    }
    public override void Add() => PlayerSpeed = TownOfHostL.Modules.PlayerSpeed.Get(Player.PlayerId);
    static void SetUpOptionItem()
    {
        OptionCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, OptionBaseCoolTime, 35, false).SetValueFormat(OptionFormat.Seconds);
        OptionLostArrowtimer = FloatOptionItem.Create(RoleInfo, OptionName.ArcherLostArrowtimer, new(0.5f, 10, 0.1f), 3f, false).SetValueFormat(OptionFormat.Seconds);
        OptionArrowTime = IntegerOptionItem.Create(RoleInfo, OptionName.ArcherArrowTime, new(0, 99, 1), 3, false).SetZeroNotation(OptionZeroNotation.Infinity);
        OptionArrowSpeed = FloatOptionItem.Create(RoleInfo, OptionName.ArcherArrowSpeed, new(0.5f, 10, 0.25f), 1f, false);
        OptionMyArrow = BooleanOptionItem.Create(RoleInfo, OptionName.ArcherMyArrow, false, false);
        OptionCanNomalKill = BooleanOptionItem.Create(RoleInfo, OptionName.ArcherCanNomalKill, false, false);
        OptionFriendlyFire = BooleanOptionItem.Create(RoleInfo, OptionName.SniperFriendlyFire, true, false);
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = Cooldown;
    }
    bool IKiller.CanUseKillButton() => IsCanUseKill || Arrowtime is 0;
    bool IUsePhantomButton.IsPhantomRole => Arrowtime is not 0;
    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        ResetCooldown = true;

        if (IsUseing || !Player.IsAlive()) return;
        if (IsSetting)
        {
            ResetCooldown = true;
            IsSetting = false;
            timer = 0;

            var dir = (Player.GetTruePosition() - PlayerPosition).normalized;
            ArrowPosition = dir;

            while (ArrowPosition.x + ArrowPosition.y > 0.4f || ArrowPosition.x + ArrowPosition.y < -0.4f
            || ArrowPosition.x > 0.15f || ArrowPosition.x < -0.15f
            || ArrowPosition.y > 0.15f || ArrowPosition.y < -0.15f)
            {
                ArrowPosition *= 0.9f;
            }
            ArrowPosition *= -1;
            ArrowLastPos = PlayerPosition + new Vector2(0, 0.3f);
            IsUseing = true;
            if (IsMyArrow)
            {
                Holdings.Freeze(Player.PlayerId, "Archer");
                Player.MarkDirtySettings();
            }
            Utils.NotifyRoles();
            Player.SetKillCooldown(ForceProtect: true);
            return;
        }
        if (Arrowtime is 0) return;

        ResetCooldown = false;
        IsSetting = true;
        PlayerPosition = Player.GetTruePosition();
        if (Arrowtime.HasValue)
        {
            Arrowtime--;
        }
        Utils.NotifyRoles();
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (AmongUsClient.Instance.AmHost is false || (!IsUseing && !IsSetting) || !Player.IsAlive()) return;

        if (IsSetting)
        {
            timer += Time.fixedDeltaTime;

            if (timer > 5f)
            {
                IsSetting = false;
                timer = 0;

                var dir = (Player.GetTruePosition() - PlayerPosition).normalized;
                ArrowPosition = dir;

                while (ArrowPosition.x + ArrowPosition.y > 0.4f || ArrowPosition.x + ArrowPosition.y < -0.4f
                || ArrowPosition.x > 0.15f || ArrowPosition.x < -0.15f
                || ArrowPosition.y > 0.15f || ArrowPosition.y < -0.15f)
                {
                    ArrowPosition *= 0.9f;
                }
                ArrowPosition *= -1;
                ArrowLastPos = PlayerPosition;
                IsUseing = true;
                if (IsMyArrow)
                {
                    Holdings.Freeze(player.PlayerId, "Archer");
                    Player.MarkDirtySettings();
                }
                Utils.NotifyRoles();
                Player.SetKillCooldown(ForceProtect: true);
            }
            return;
        }
        if (IsUseing)
        {
            timer += Time.fixedDeltaTime;
            Teleporttimer += Time.fixedDeltaTime;
            if (timer <= LostArrowtimer)
            {
                for (var i = 0; i <= ArrowSpeedValue; i++)
                {
                    if (CheckTargetAndTeleport(i) is false) break;
                }
            }
            else
            {
                Reset();
                Utils.NotifyRoles();
            }
        }
    }
    bool IsShipRoom(int i = 0, bool IsTp = false)
    {
        var nextpos = ArrowLastPos + ArrowPosition;
        var last = PlayerPosition;
        var vector = nextpos - last;
        float dis = vector.magnitude;
        if (IsTp) dis = Mathf.Clamp(dis + 2f, 0.01f, 99);
        if (PhysicsHelpers.AnyNonTriggersBetween(last, vector.normalized, dis, Constants.ShipAndAllObjectsMask)) return false;
        if (PhysicsHelpers.AnyNonTriggersBetween(last, vector.normalized, dis, Constants.ShadowMask)) return false;

        return true;
    }
    bool CheckTargetAndTeleport(int i = 0)
    {
        ArrowLastPos = ArrowLastPos + (ArrowPosition * 0.25f);
        if (IsShipRoom(i) is false)
        {
            Reset();
            Utils.NotifyRoles();
            return false;
        }
        if (IsMyArrow)
        {
            if (Teleporttimer > 0.1 && IsShipRoom(i, true))
            {
                Player.RpcSnapTo(ArrowLastPos + new Vector2(0, 0.1f));
                Teleporttimer = 0;
                movevalue += Vector2.Distance(ArrowLastPos, Player.GetTruePosition());
            }
        }
        {
            Dictionary<byte, float> distances = new();
            foreach (var target in Main.AllAlivePlayerControls)
            {
                if (target.PlayerId == Player.PlayerId) continue;
                if (!IsFriendlyFire && target.IsTeammate(Player) && !SuddenDeath.Active) continue;
                if (!IsFriendlyFire && SuddenDeath.TeamMode && SuddenDeath.SameTeam(target.PlayerId, Player.PlayerId)) continue;
                float Distance = Vector2.Distance(ArrowLastPos, target.transform.position);
                if (Distance <= 0.6f)
                {
                    distances.Add(target.PlayerId, Distance);
                }
            }
            if (distances.Count <= 0) return true;
            var nearplayerId = distances.OrderBy(x => x.Value).First().Key;
            var nearplayer = Utils.GetPlayerById(nearplayerId);
            if (CustomRoleManager.OnCheckMurder(Player, nearplayer, nearplayer, nearplayer, true, true, Killpower: 1, deathReason: CustomDeathReason.Hit))
            {
                if (Player.IsModClient()) RPC.PlaySound(Player.PlayerId, Sounds.KillSound);
                else Player.KillFlash();
                spflug = true;
                _ = new LateTask(() => spflug = false, 3f, "", true);
            }
            if (IsMyArrow && IsShipRoom(i, true))
                Player.RpcSnapTo(ArrowLastPos + new Vector2(0, 0.1f));
            Reset();
            if (IsMyArrow)
            {
                Holdings.RemoveSpeed(Player.PlayerId, "Archer");
                Player.MarkDirtySettings();
            }
            Utils.NotifyRoles();
            Player.RpcResetAbilityCooldown();
        }
        return true;
    }
    void Reset()
    {
        ArrowPosition = Vector2.zero;
        PlayerPosition = Vector2.zero;
        IsUseing = false;
        IsSetting = false;
        timer = 0;
        Teleporttimer = 0;
        Holdings.RemoveSpeed(Player.PlayerId, "Archer");
        Player.MarkDirtySettings();
    }

    public override string GetProgressText(bool comms = false) => Arrowtime is null ? "" : $"<#{(Arrowtime is 0 ? "ff1919" : "cccccc")}> ({Arrowtime.Value})";

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Player.IsAlive() || isForMeeting || Arrowtime is 0) return "";

        if (IsUseing) return $"{(isForHud ? "" : "<size=60%>")}<#ff1919>{GetString("ArcherLower_ArrowActive")}";
        return $"{(isForHud ? "" : "<size=60%>")}<#ff1919>{(IsSetting ? GetString("ArcherLower_SetBow") : GetString("ArcherLower_Phantom"))}</color>";
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        Holdings.RemoveSpeed(Player.PlayerId, "Archer");
        Reset();
    }
    public override string GetAbilityButtonText() => GetString("Archer_AbilityButton");
    public override void CheckWinner(GameOverReason reason)
    {
    }
    float movevalue;
    bool spflug;
}
