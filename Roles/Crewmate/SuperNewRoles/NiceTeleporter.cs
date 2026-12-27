using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Modules;
using TownOfHostL.Patches;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Impostor;
using TownOfHostL.Roles.Neutral;
using UnityEngine;

namespace TownOfHostL.Roles.Crewmate;

public sealed class NiceTeleporter : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(NiceTeleporter),
            player => new NiceTeleporter(player),
            CustomRoles.NiceTeleporter,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 33600,
            SetupOptionItem,
            "ntp",
            "#4169e1"
        );

    public NiceTeleporter(PlayerControl player)
        : base(RoleInfo, player, () => HasTask.True)
    {
        Cooldown = OptionCooldown.GetFloat();
        WaitingTime = OptionWaitingTime.GetFloat();

        cooldownLeft = Cooldown;
        pendingTimer = -1f;
        destPlayerId = byte.MaxValue;
        wasOnCooldown = cooldownLeft > 0f;

        SetPetAction(OnPet);
        Holdings.Subscribe(CustomRoleManager.LowerOthers, GetLowerTextOthers);
    }

    static OptionItem OptionCooldown;
    static float Cooldown;
    static OptionItem OptionWaitingTime;
    static float WaitingTime;

    enum OptionName
    {
        NiceTeleporterCooldown,
        NiceTeleporterWaitingTime,
    }

    float cooldownLeft;
    float pendingTimer;
    byte destPlayerId;
    bool wasOnCooldown;

    static readonly Vector2 LIFT_POSITION = new(7.76f, 8.56f);

    static void SetupOptionItem()
    {
        OptionCooldown = FloatOptionItem.Create(RoleInfo, OptionName.NiceTeleporterCooldown,
            new(5f, 120f, 2.5f), 45f, false).SetValueFormat(OptionFormat.Seconds);
        OptionWaitingTime = FloatOptionItem.Create(RoleInfo, OptionName.NiceTeleporterWaitingTime,
            new(0f, 10f, 1f), 3f, false).SetValueFormat(OptionFormat.Seconds);
    }

    public override void OnSpawn(bool initialState = false)
    {
        Cooldown = OptionCooldown.GetFloat();
        cooldownLeft = Cooldown;
        pendingTimer = -1f;
        destPlayerId = byte.MaxValue;
        wasOnCooldown = cooldownLeft > 0f;
    }

    public override void OnDestroy()
    {
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = cooldownLeft > 0.5f ? cooldownLeft : 0.5f;
        AURoleOptions.EngineerInVentMaxTime = 0f;
    }

    public override bool CanClickUseVentButton => false;
    public override bool OnEnterVent(PlayerPhysics physics, int ventId) => false;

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

    void OnPet()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!Player.IsAlive()) return;
        if (cooldownLeft > 0f) return;
        if (pendingTimer >= 0f) return;

        var candidates = Main.AllAlivePlayerControls
            .Where(pc => pc.PlayerId != Player.PlayerId)
            .ToArray();
        if (candidates.Length == 0) return;

        var dest = candidates[IRandom.Instance.Next(candidates.Length)];
        destPlayerId = dest.PlayerId;
        pendingTimer = WaitingTime;
        cooldownLeft = Cooldown;
        wasOnCooldown = true;

        Player.MarkDirtySettings();
        Player.RpcResetAbilityCooldown(sync: true);

        Utils.NotifyRoles();

        Utils.AddGameLog("NiceTeleporter",
            string.Format(GetString("NiceTeleporter.LogStart"), Player.ColoredName(), dest.ColoredName()));

        if (WaitingTime <= 0f)
            ExecuteTeleport();
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!GameStates.IsInTask) return;

        if (cooldownLeft > 0f)
        {
            wasOnCooldown = true;
            float prev = cooldownLeft;
            cooldownLeft -= Time.fixedDeltaTime;
            if (cooldownLeft < 0f) cooldownLeft = 0f;

            if (Mathf.FloorToInt(prev) != Mathf.FloorToInt(cooldownLeft))
            {
                Player.MarkDirtySettings();
            }
        }
        else if (wasOnCooldown)
        {
            wasOnCooldown = false;
            cooldownLeft = 0f;

            After(() =>
            {
                if (!Player.IsAlive() || pendingTimer >= 0f) return;
                Player.MarkDirtySettings();
                Player.RpcResetAbilityCooldown(sync: true);
            }, Main.LagTime + 0.1f, "NiceTeleporter.CDExpire");
        }

        if (pendingTimer >= 0f)
        {
            float prev = pendingTimer;
            pendingTimer -= Time.fixedDeltaTime;
            if (Mathf.FloorToInt(prev) != Mathf.FloorToInt(pendingTimer))
                Utils.NotifyRoles();
            if (pendingTimer <= 0f)
                ExecuteTeleport();
        }
    }

    void ExecuteTeleport()
    {
        var destPlayer = Utils.GetPlayerById(destPlayerId);
        destPlayerId = byte.MaxValue;
        pendingTimer = -1f;

        if (destPlayer == null || !destPlayer.IsAlive() || !Player.IsAlive())
        { Utils.NotifyRoles(); return; }

        if (IsOnRestrictedMove(Player) || IsBeamingOrCharging(Player))
        { Utils.NotifyRoles(); return; }

        if (IsOnRestrictedMove(destPlayer) || IsBeamingOrCharging(destPlayer))
        { Utils.NotifyRoles(); return; }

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

        Utils.AddGameLog("NiceTeleporter",
            string.Format(GetString("NiceTeleporter.LogDone"), Player.ColoredName(), destPlayer.ColoredName()));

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
        cooldownLeft = Cooldown;
        wasOnCooldown = true;
        Player.MarkDirtySettings();
        Player.RpcResetAbilityCooldown(sync: true);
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
        return $"\n<color=#4169e1>{string.Format(GetString("NiceTeleporter.Notice"), destName, sec)}</color>";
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
            return $"{size}<color={color}>{string.Format(GetString("NiceTeleporter.Waiting"), destName, sec)}</color>";
        }
        if (cooldownLeft > 0f)
            return $"{size}<color=#888888>{GetString("NiceTeleporter.Cooldown")}</color>";
        return $"{size}<color={color}>{GetString("NiceTeleporter.HowTo")}</color>";
    }

    public override string GetProgressText(bool comms = false)
    {
        if (!Player.IsAlive()) return "";
        if (pendingTimer >= 0f)
            return $"<color=#4169e1>({Mathf.CeilToInt(pendingTimer)}s)</color>";
        return "";
    }

}
