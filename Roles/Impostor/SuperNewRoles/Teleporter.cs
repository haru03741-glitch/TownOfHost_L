using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Modules;
using TownOfHostL.Patches;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Impostor;
using TownOfHostL.Roles.Neutral;
using UnityEngine;

namespace TownOfHostL.Roles.Impostor;

public sealed class Teleporter : PortedRole, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Teleporter),
            player => new Teleporter(player),
            CustomRoles.Teleporter,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 75000,
            SetupOptionItem,
            "etp"
        );

    public Teleporter(PlayerControl player)
        : base(RoleInfo, player)
    {
        AbilityCooldown = OptionAbilityCooldown.GetFloat();
        WaitingTime = OptionWaitingTime.GetFloat();

        pendingTimer = -1f;
        destPlayerId = byte.MaxValue;

        Holdings.Subscribe(CustomRoleManager.LowerOthers, GetLowerTextOthers);
    }

    static OptionItem OptionAbilityCooldown;
    static float AbilityCooldown;
    static OptionItem OptionWaitingTime;
    static float WaitingTime;

    enum OptionName
    {
        TeleporterAbilityCooldown,
        TeleporterWaitingTime,
    }

    float pendingTimer;
    float petReadyAt;
    byte destPlayerId;

    static readonly Vector2 LIFT_POSITION = new(7.76f, 8.56f);

    static void SetupOptionItem()
    {
        OptionAbilityCooldown = FloatOptionItem.Create(RoleInfo, OptionName.TeleporterAbilityCooldown,
            new(5f, 120f, 2.5f), 45f, false).SetValueFormat(OptionFormat.Seconds);
        OptionWaitingTime = FloatOptionItem.Create(RoleInfo, OptionName.TeleporterWaitingTime,
            new(0f, 10f, 1f), 3f, false).SetValueFormat(OptionFormat.Seconds);
    }

    public float CalculateKillCooldown() => Options.DefaultKillCooldown;
    public bool CanUseSabotageButton() => true;
    public bool CanUseImpostorVentButton() => true;

    bool IUsePhantomButton.IsPhantomRole => true;
    bool IUsePhantomButton.IsresetAfterKill => false;

    public override void Add()
    {
        SetPetAction(OnPetUsed);
        petReadyAt = Time.time + AbilityCooldown;
    }

    public override void OnDestroy()
    {
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = AbilityCooldown;
    }

    static bool IsOnRestrictedMove(PlayerControl pc)
    {
        if (pc == null) return false;
        if (pc.MyPhysics.Animations.IsPlayingAnyLadderAnimation()) return true;
        if (pc.onLadder) return true;
        if (pc.inMovingPlat) return true;
        if (pc.inVent) return true;
        if (pc.walkingToVent) return true;
        if (pc.MyPhysics.Animations.IsPlayingEnterVentAnimation()) return true;

        if ((MapNames)Main.NormalOptions.MapId == MapNames.Airship &&
            Vector2.Distance(pc.GetTruePosition(), LIFT_POSITION) <= 1.9f) return true;
        return false;
    }

    static bool IsBeamingOrCharging(PlayerControl pc)
    {
        if (pc?.GetRoleClass() is HadouHo hh)
            return hh.IsCharging || hh.ShowBeamMark;
        if (pc?.GetRoleClass() is JackalHadouHo jhh)
            return jhh.IsCharging || jhh.IsSuperCharging || jhh.ShowBeamMark;
        if (pc?.GetRoleClass() is SheriffHadouHo shh)
            return shh.IsCharging || shh.ShowBeamMark;
        return false;
    }

    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        ResetCooldown = true;

        if (!TryStartTeleport())
            ResetCooldown = false;
    }

    private void OnPetUsed()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (UnityEngine.Time.time < petReadyAt) return; // クールタイム中
        TryStartTeleport();
    }

    private bool TryStartTeleport()
    {
        if (!AmongUsClient.Instance.AmHost) return false;
        if (!Player.IsAlive()) return false;
        if (pendingTimer >= 0f) return false;

        var candidates = Main.AllAlivePlayerControls
            .Where(pc => pc.PlayerId != Player.PlayerId)
            .ToArray();
        if (candidates.Length == 0) return false;

        var dest = candidates[IRandom.Instance.Next(candidates.Length)];
        destPlayerId = dest.PlayerId;
        pendingTimer = WaitingTime;
        petReadyAt = UnityEngine.Time.time + AbilityCooldown;
        Player.RpcResetAbilityCooldown(sync: true);
        Utils.NotifyRoles();

        Utils.AddGameLog("Teleporter",
            string.Format(GetString("Teleporter.LogStart"), Player.ColoredName(), dest.ColoredName()));

        if (WaitingTime <= 0f)
            ExecuteTeleport();

        return true;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!GameStates.IsInTask) return;
        if (pendingTimer < 0f) return;

        float prev = pendingTimer;
        pendingTimer -= Time.fixedDeltaTime;
        if (Mathf.FloorToInt(prev) != Mathf.FloorToInt(pendingTimer))
            Utils.NotifyRoles();
        if (pendingTimer <= 0f)
            ExecuteTeleport();
    }

    void ExecuteTeleport()
    {
        var destPlayer = Utils.GetPlayerById(destPlayerId);
        destPlayerId = byte.MaxValue;
        pendingTimer = -1f;

        if (destPlayer == null || !destPlayer.IsAlive() || !Player.IsAlive())
        {
            { } Utils.NotifyRoles(); return;
        }

        if (IsOnRestrictedMove(Player) || IsBeamingOrCharging(Player))
        {
            { } Utils.NotifyRoles(); return;
        }

        if (IsOnRestrictedMove(destPlayer) || IsBeamingOrCharging(destPlayer))
        {
            { } Utils.NotifyRoles(); return;
        }

        var dest = (Vector2)destPlayer.transform.position;

        Player.RpcSnapTo(dest);

        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc.PlayerId == Player.PlayerId) continue;
            if (pc.PlayerId == destPlayer.PlayerId) continue;
            if (IsOnRestrictedMove(pc)) continue;
            if (IsBeamingOrCharging(pc)) continue;
            pc.RpcSnapTo(dest);
        }

        Utils.AddGameLog("Teleporter",
            string.Format(GetString("Teleporter.LogDone"), Player.ColoredName(), destPlayer.ColoredName()));

        Utils.NotifyRoles();
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        pendingTimer = -1f;
        destPlayerId = byte.MaxValue;
    }

    public override void OnStartMeeting()
    {
        pendingTimer = -1f;
        destPlayerId = byte.MaxValue;
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;

        Main.AllPlayerKillCooldown[Player.PlayerId] = Options.DefaultKillCooldown;

        After(() =>
        {
            if (!Player.IsAlive()) return;
            AURoleOptions.PhantomCooldown = AbilityCooldown;
            Player.RpcResetAbilityCooldown();
            petReadyAt = UnityEngine.Time.time + AbilityCooldown; // 会議の後もボタンと同じだけ待つ
        }, 0.3f, "Teleporter.AfterMeeting.CD");
    }

    public string GetLowerTextOthers(PlayerControl seer, PlayerControl seen = null,
        bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seen != seer) return "";
        if (Is(seer)) return "";
        if (isForMeeting) return "";
        if (!Player.IsAlive()) return "";
        if (pendingTimer < 0f) return "";

        var dest = Utils.GetPlayerById(destPlayerId);
        string destName = dest != null ? dest.ColoredName() : "???";
        int sec = Mathf.CeilToInt(pendingTimer);
        return $"\n<color=#ff4500>{string.Format(GetString("Teleporter.Notice"), destName, sec)}</color>";
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null,
        bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || seer.PlayerId != seen.PlayerId || !Player.IsAlive()) return "";
        if (isForMeeting) return "";

        string size = isForHud ? "" : "<size=60%>";
        string color = RoleInfo.RoleColorCode;

        if (pendingTimer >= 0f)
        {
            var dest = Utils.GetPlayerById(destPlayerId);
            string destName = dest != null ? dest.ColoredName() : "???";
            int sec = Mathf.CeilToInt(pendingTimer);
            return $"{size}<color={color}>{string.Format(GetString("Teleporter.Waiting"), destName, sec)}</color>";
        }
        return $"{size}<color={color}>{GetString("Teleporter.HowTo")}</color>";
    }

    public override string GetProgressText(bool comms = false)
    {
        if (!Player.IsAlive()) return "";
        if (pendingTimer >= 0f)
            return $"<color=#ff4500>({Mathf.CeilToInt(pendingTimer)}s)</color>";
        return "";
    }

}
