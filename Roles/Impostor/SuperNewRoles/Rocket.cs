using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Epic.OnlineServices.Presence;
using Epic.OnlineServices.RTC;
using Hazel;
using Il2CppSystem.Reflection;
using MS.Internal.Xml.XPath;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;
using static UnityEngine.GraphicsBuffer;

namespace TownOfHostL.Roles.Impostor;

public sealed class Rocket : PortedRole, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Rocket),
            player => new Rocket(player),
            CustomRoles.Rocket,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 26350,
            SetupOptionItem,
            "rkt"
        );

    public Rocket(PlayerControl player) : base(RoleInfo, player)
    {
        InitialGrabCooldown = OptionInitialGrabCooldown.GetFloat();
        SubsequentGrabCooldown = OptionSubsequentGrabCooldown.GetFloat();
        LaunchCooldown = OptionLaunchCooldown.GetFloat();

        GrabbedPlayers = new();
        launchPending = false;
        killCDOverride = InitialGrabCooldown;

        Holdings.Subscribe(CustomRoleManager.LowerOthers, GetLowerTextOthers);
    }

    static OptionItem OptionInitialGrabCooldown; static float InitialGrabCooldown;
    static OptionItem OptionSubsequentGrabCooldown; static float SubsequentGrabCooldown;
    static OptionItem OptionLaunchCooldown; static float LaunchCooldown;
    static OptionItem OptLaunchAtMeeting;

    enum OptionName
    {
        RocketInitialGrabCooldown,
        RocketSubsequentGrabCooldown,
        RocketLaunchCooldown,
        RocketLaunchAtMeeting
    }

    public readonly List<PlayerControl> GrabbedPlayers;
    public static readonly HashSet<byte> GrabbedPlayerIds = new();

    bool launchPending;
    float killCDOverride;
    readonly DragPacer dragPacer = new();

    static readonly Dictionary<byte, (string msg, float expireTime)> LaunchNotifications = new();

    static void SetupOptionItem()
    {
        OptionInitialGrabCooldown = FloatOptionItem.Create(RoleInfo, OptionName.RocketInitialGrabCooldown,
            new(2.5f, 60f, 2.5f), 15f, false).SetValueFormat(OptionFormat.Seconds);
        OptionSubsequentGrabCooldown = FloatOptionItem.Create(RoleInfo, OptionName.RocketSubsequentGrabCooldown,
            new(0f, 60f, 2.5f), 5f, false).SetValueFormat(OptionFormat.Seconds);
        OptionLaunchCooldown = FloatOptionItem.Create(RoleInfo, OptionName.RocketLaunchCooldown,
            new(0f, 60f, 2.5f), 10f, false).SetValueFormat(OptionFormat.Seconds);
        OptLaunchAtMeeting = BooleanOptionItem.Create(RoleInfo, OptionName.RocketLaunchAtMeeting, true, false);
    }

    public float CalculateKillCooldown() => killCDOverride;
    public bool CanUseSabotageButton() => true;
    public bool CanUseImpostorVentButton() => true;
    public override bool CanClickUseVentButton => true;
    public override bool CanUseAbilityButton() => GrabbedPlayers.Count > 0;

    bool IUsePhantomButton.IsPhantomRole => true;
    bool IUsePhantomButton.IsresetAfterKill => false;

    [Attributes.GameModuleInitializer]
    public static void Init() => GrabbedPlayerIds.Clear();
    Vector3 pos;
    public override void Add()
    {
        killCDOverride = InitialGrabCooldown;
        Main.AllPlayerKillCooldown[Player.PlayerId] = killCDOverride;
    }

    public override void ApplyGameOptions(IGameOptions opt)
        => AURoleOptions.PhantomCooldown = LaunchCooldown;

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        var target = info.AttemptTarget;
        if (target == null) { info.DoKill = false; return; }
        if (GrabbedPlayerIds.Contains(target.PlayerId))
        {
            info.DoKill = false;
            return;
        }

        info.DoKill = false;
        if (AmongUsClient.Instance.AmHost)
        {
            GrabPlayer(target);
        }
        else
        {
        }
    }

    void GrabPlayer(PlayerControl target)
    {
        if (GrabbedPlayerIds.Contains(target.PlayerId))
        {
            return;
        }
        GrabbedPlayers.Add(target);
        GrabbedPlayerIds.Add(target.PlayerId);

        Holdings.Freeze(target.PlayerId, "Rocket");
        target.MarkDirtySettings();

        killCDOverride = SubsequentGrabCooldown;
        Main.AllPlayerKillCooldown[Player.PlayerId] = killCDOverride;
        var grabState = PlayerState.GetByPlayerId(Player.PlayerId);
        if (grabState != null) grabState.Is10secKillButton = false;
        Player.SetKillCooldown(killCDOverride);

        Utils.NotifyRoles();
        Logger.Info($"{Player.Data.PlainName()} が {target.Data.PlainName()} を掴んだ", "Rocket");
    }

    void ReleasePlayer(PlayerControl target)
    {
        if (!GrabbedPlayers.Remove(target)) return;
        GrabbedPlayerIds.Remove(target.PlayerId);
        Holdings.RemoveSpeed(target.PlayerId, "Rocket");
        target.MarkDirtySettings();
    }

    void ReleaseAll()
    {
        foreach (var p in GrabbedPlayers.ToArray())
        {
            Holdings.RemoveSpeed(p.PlayerId, "Rocket");
            p.MarkDirtySettings();
        }
        GrabbedPlayers.Clear();
        GrabbedPlayerIds.Clear();
    }

    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        if (GrabbedPlayers.Count == 0)
        {
            AdjustKillCooldown = true;
            ResetCooldown = false;
            return;
        }

        AdjustKillCooldown = false;
        ResetCooldown = false;

        if (!Player.IsAlive()) return;
        if (AmongUsClient.Instance.AmHost)
        {
            ExecuteLaunch();
        }
        else
        {
        }
    }

    void ExecuteLaunch()
    {
        if (!Player.IsAlive()) return;

        LaunchAll(Player.GetTruePosition());

        killCDOverride = InitialGrabCooldown;
        Main.AllPlayerKillCooldown[Player.PlayerId] = killCDOverride;
        var launchState = PlayerState.GetByPlayerId(Player.PlayerId);
        if (launchState != null) launchState.Is10secKillButton = false;
        Player.SetKillCooldown(killCDOverride);

        After(() =>
        {
            if (!Player.IsAlive()) return;
            AURoleOptions.PhantomCooldown = LaunchCooldown;
            Player.RpcResetAbilityCooldown();
        }, 0.1f, "Rocket.ResetCD");

    }

    void LaunchAll(Vector2 launchPos)
    {
        if (!AmongUsClient.Instance.AmHost) return;

        var targets = GrabbedPlayers.ToArray();
        ReleaseAll();
        Utils.NotifyRoles();

        for (int i = 0; i < targets.Length; i++)
        {
            var target = targets[i];
            if (target == null || !target.IsAlive()) continue;

            float xOffset = (i - (targets.Length - 1) / 2f) * 0.4f;
            Vector2 spawnPos = launchPos + new Vector2(xOffset, 0f);

            PlayerState.GetByPlayerId(target.PlayerId).DeathReason = CustomDeathReason.Launch;
            TownOfHostL.Modules.ClientEffects.Death(target, Player, CustomDeathReason.Launch);
            target.RpcExileV3(CustomDeathReason.etc, keepExisting: true);
            PlayerState.GetByPlayerId(target.PlayerId).SetDead(CustomDeathReason.etc, keepExisting: true);

            Utils.AddGameLog("Rocket",
                string.Format(GetString("Rocket.LogLaunch"), Player.ColoredName(), target.ColoredName()));

            var capturedTarget = target;
            var capturedPos = spawnPos;
            int idx = i;

            NotifyLaunchToNearby(launchPos);
        }

        Utils.NotifyRoles();
    }

    void NotifyLaunchToNearby(Vector2 launchPos)
    {
        string msg = $"\n<color=#ff6600>{GetString("Rocket.Launched")}</color>";
        float expireTime = Time.realtimeSinceStartup + 2f;

        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc.PlayerId == Player.PlayerId) continue;
            pc.KillFlash();
            LaunchNotifications[pc.PlayerId] = (msg, expireTime);
        }

        Utils.NotifyRoles();
    }

    public string GetLowerTextOthers(PlayerControl seer, PlayerControl seen = null,
        bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seen != seer || isForMeeting) return "";

        if (LaunchNotifications.TryGetValue(seer.PlayerId, out var entry))
        {
            if (Time.realtimeSinceStartup < entry.expireTime)
                return entry.msg;
            LaunchNotifications.Remove(seer.PlayerId);
        }
        return "";
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (LaunchNotifications.Count > 0)
        {
            bool anyExpired = false;
            foreach (var key in LaunchNotifications.Keys.ToArray())
            {
                if (Time.realtimeSinceStartup >= LaunchNotifications[key].expireTime)
                {
                    LaunchNotifications.Remove(key);
                    anyExpired = true;
                }
            }
            if (anyExpired) Utils.NotifyRoles();
        }

        if (!AmongUsClient.Instance.AmHost) return;
        if (!GameStates.IsInTask) return;
        if (GrabbedPlayers.Count == 0) return;
        if (!Player.IsAlive()) { ReleaseAll(); return; }

        bool removed = false;
        foreach (var p in GrabbedPlayers.ToArray())
        {
            if (p == null || !p.IsAlive())
            {
                ReleasePlayer(p);
                removed = true;
            }
        }
        if (removed) { }

        foreach (var grabbed in GrabbedPlayers.ToArray())
        {
            if (grabbed == null || !grabbed.IsAlive()) continue;

            pos = Player.transform.position;
            if (Player.cosmetics.FlipX)
            {
                pos.x = pos.x + 1.25f;
            }
            else
            {
                pos.x = pos.x - 1.25f;
            }
            if (dragPacer.ShouldPull(grabbed, pos, GrabbedPlayers.Count)) grabbed.RpcSnapTo(pos);
        }
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (OptLaunchAtMeeting.GetBool()) return;

        if (GrabbedPlayers.Count > 0) launchPending = true;

        foreach (var p in GrabbedPlayers.ToArray())
        {
            Holdings.RemoveSpeed(p.PlayerId, "Rocket");
            p.MarkDirtySettings();
        }
    }
    public override void OnStartMeeting()
    {
        if (OptLaunchAtMeeting.GetBool()) return;
        launchPending = false;
        foreach (var p in GrabbedPlayers.ToArray())
        {
        }
        GrabbedPlayers.Clear();
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!Player.IsAlive()) { ReleaseAll(); return; }
        if (OptLaunchAtMeeting.GetBool())
        {
            if (Player.IsAlive())
            {
                if (AmongUsClient.Instance.AmHost)
                {
                    ExecuteLaunch();
                }
                else
                {
                }
            }

        }
        GrabbedPlayers.Clear();
        GrabbedPlayerIds.Clear();

        if (launchPending && GrabbedPlayers.Count > 0)
        {
            var pos = Player.GetTruePosition();
            After(() =>
            {
                LaunchAll(pos);
                killCDOverride = InitialGrabCooldown;
                Main.AllPlayerKillCooldown[Player.PlayerId] = killCDOverride;
                var afterMeetingState = PlayerState.GetByPlayerId(Player.PlayerId);
                if (afterMeetingState != null) afterMeetingState.Is10secKillButton = false;
                Player.SetKillCooldown(killCDOverride);
            }, 1.5f, "Rocket.LaunchAfterMeeting");
        }
        else
        {
            foreach (var p in GrabbedPlayers.ToArray())
            {
                Holdings.Freeze(p.PlayerId, "Rocket");
                p.MarkDirtySettings();
            }
        }
        launchPending = false;
        After(() =>
        {
            if (!Player.IsAlive()) return;
            AURoleOptions.PhantomCooldown = LaunchCooldown;
            Player.RpcResetAbilityCooldown();
        }, 0.3f, "Rocket.AfterMeeting.CD");
    }

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!Is(seer)) return "";
        if (GrabbedPlayers.Contains(seen)) return "<color=#ff6600>🚀</color>";
        return "";
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null,
        bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || seer.PlayerId != seen.PlayerId || !Player.IsAlive()) return "";
        if (isForMeeting) return "";
        string size = isForHud ? "" : "<size=60%>";
        string color = RoleInfo.RoleColorCode;
        int count = GrabbedPlayers.Count;
        if (count == 0)
            return $"{size}<color={color}>{GetString("Rocket.HowTo")}</color>";
        return $"{size}<color={color}>{string.Format(GetString("Rocket.Holding"), count)}</color>";
    }

    public override string GetProgressText(bool comms = false)
    {
        if (!Player.IsAlive()) return "";
        int count = GrabbedPlayers.Count;
        if (count == 0) return "";
        return $"<color=#ff6600>{string.Format(GetString("Rocket.Count"), count)}</color>";
    }

    public override string GetAbilityButtonText() =>
        GrabbedPlayers.Count > 0 ? GetString("Rocket.LaunchButton") : GetString("Rocket.GrabButton");

}
