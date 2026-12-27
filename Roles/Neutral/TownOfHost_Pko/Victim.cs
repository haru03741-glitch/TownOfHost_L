using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Impostor;
using UnityEngine;

namespace TownOfHostL.Roles.Neutral;

public sealed class Victim : PortedRole, IKiller, IAdditionalWinner
{
    const float AbuserForcedKillGraceTime = 3f;

    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Victim),
            player => new Victim(player),
            CustomRoles.Victim,
            () => Abuser.CanVictimVentBeforeAwakening ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 78500,
            null,
            "vic",
            "#6f8fa8",
            false,
            tab: TabGroup.UnitRoles,
            countType: CountTypes.Crew,
            flags: RoleFlags.DontShowOption
        );

    enum VictimMode : byte
    {
        Dormant,
        Awakened,
        Crewmate
    }

    VictimMode mode;
    bool forcedKillArmed;
    bool performingForcedKill;
    float forcedKillTimer;
    byte abuserId;
    Abuser abuser;

    public bool IsAwakened => mode == VictimMode.Awakened;

    public override RoleTypes? AfterMeetingRole => mode switch
    {
        VictimMode.Awakened => RoleTypes.Impostor,
        VictimMode.Crewmate => RoleTypes.Crewmate,
        _ => Abuser.CanVictimVentBeforeAwakening ? RoleTypes.Engineer : RoleTypes.Crewmate
    };

    public Victim(PlayerControl player) : base(RoleInfo, player, () => HasTask.False)
    {
        Holdings.Subscribe(CustomRoleManager.InstantWinsOthers, CheckInstantWin);
        Holdings.Subscribe(CustomRoleManager.GameEndByCountHoldersOthers, HoldsGameEnd);
        mode = VictimMode.Dormant;
        abuserId = byte.MaxValue;
    }

    public override void Add()
    {
        MyState.SetCountType(CountTypes.Crew);
        BindAbuser();
    }

    public override void OnIntroEnd() => BindAbuser();

    internal void BindAbuser(Abuser role)
    {
        abuser = role;
        abuserId = role?.Player?.PlayerId ?? byte.MaxValue;
    }

    void BindAbuser()
    {
        abuser ??= CustomRoleManager.AllActiveRoles.Values.OfType<Abuser>().FirstOrDefault();
        if (abuser?.Player != null)
            abuserId = abuser.Player.PlayerId;
    }

    // 覚醒前でも、加虐者から押し付けられた自動キルの実行中だけは
    // 共通キル検証を通過できるようにする。
    public bool CanKill => mode == VictimMode.Awakened || performingForcedKill;
    public bool CanUseKillButton() => (mode == VictimMode.Awakened || performingForcedKill) && Player.IsAlive();
    public float CalculateKillCooldown() => Abuser.VictimKillCooldown?.GetFloat() ?? 30f;
    public bool CanUseImpostorVentButton() => mode switch
    {
        VictimMode.Dormant => Abuser.CanVictimVentBeforeAwakening,
        VictimMode.Awakened => Abuser.CanVictimVentAfterAwakening,
        _ => false
    };
    public bool CanUseSabotageButton() => mode == VictimMode.Awakened && Abuser.CanVictimSabotageAfterAwakening;
    public override void ApplyGameOptions(IGameOptions opt) => opt.SetVision(mode == VictimMode.Awakened);

    internal void ArmForcedKill()
    {
        if (!Player.IsAlive() || mode == VictimMode.Crewmate) return;
        forcedKillArmed = true;
        forcedKillTimer = 0f;
        Logger.Info($"{Player.Data.PlainName()}を強制キル待機状態にしました", "Abuser");
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    internal void Awaken()
    {
        if (mode != VictimMode.Dormant) return;
        mode = VictimMode.Awakened;
        MyState.SetCountType(CountTypes.Victim);
        SetAwakenedBaseRole();
        Player.SyncSettings();
        Player.SetKillCooldown(ForceProtect: true);
        Utils.NotifyRoles(ForceLoop: true);
    }

    void BecomeCrewmate()
    {
        if (mode == VictimMode.Crewmate) return;
        mode = VictimMode.Crewmate;
        forcedKillArmed = false;
        forcedKillTimer = 0f;
        MyState.SetCountType(CountTypes.Crew);
        if (AmongUsClient.Instance.AmHost)
            Player.RpcSetRoleDesync(RoleTypes.Crewmate, Player.GetClientId());
        Player.SyncSettings();
        Utils.NotifyRoles(ForceLoop: true);
    }

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (!performingForcedKill && mode != VictimMode.Awakened)
            info.DoKill = false;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !forcedKillArmed || !GameStates.IsInTask || GameStates.IsMeeting) return;
        if (!Player.IsAlive() || mode == VictimMode.Crewmate)
        {
            CancelForcedKill();
            return;
        }

        forcedKillTimer += Time.fixedDeltaTime;
        if (forcedKillTimer < (Abuser.ForcedKillDelay?.GetFloat() ?? 5f)) return;

        BindAbuser();
        var protectAbuser = forcedKillTimer < AbuserForcedKillGraceTime;
        var target = Main.AllAlivePlayerControls
            .Where(pc => pc != null
                && pc.PlayerId != Player.PlayerId
                && (!protectAbuser || pc.PlayerId != abuserId)
                && !pc.inVent)
            .OrderBy(pc => Vector2.Distance(Player.GetTruePosition(), pc.GetTruePosition()))
            .FirstOrDefault();
        if (target == null) return;

        var range = NormalGameOptionsV12.KillDistances[Mathf.Clamp(Main.NormalOptions.KillDistance, 0, 2)];
        if (Vector2.Distance(Player.GetTruePosition(), target.GetTruePosition()) > range) return;

        forcedKillArmed = false;
        forcedKillTimer = 0f;
        performingForcedKill = true;
        Logger.Info($"{Player.Data.PlainName()} => {target.Data.PlainName()} の強制キルを実行します", "Abuser");
        try
        {
            CustomRoleManager.OnCheckMurder(Player, target, Player, target, true, false);
        }
        finally
        {
            performingForcedKill = false;
        }
    }

    void CancelForcedKill()
    {
        if (!forcedKillArmed && forcedKillTimer <= 0f) return;
        forcedKillArmed = false;
        forcedKillTimer = 0f;
    }

    public override void OnStartMeeting() => CancelForcedKill();

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return;
        if (mode == VictimMode.Awakened)
            SetAwakenedBaseRole();
        else if (mode == VictimMode.Crewmate)
            Player.RpcSetRoleDesync(RoleTypes.Crewmate, Player.GetClientId());
    }

    void SetAwakenedBaseRole()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        Player.RpcSetRoleDesync(RoleTypes.Impostor, Player.GetClientId());
        foreach (var impostor in Main.AllPlayerControls.Where(pc => pc.PlayerId != Player.PlayerId && pc.Is(CustomRoleTypes.Impostor)))
            impostor.RpcSetRoleDesync(RoleTypes.Scientist, Player.GetClientId());
        Player.MarkDirtySettings();
    }

    public override void OnMurderPlayerAsTarget(MurderInfo info)
    {
        BindAbuser();
        abuser?.OnVictimKilledBy(info.AttemptKiller);
    }

    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        BindAbuser();
        if (exiled?.PlayerId == Player.PlayerId)
            abuser?.OnVictimExiled();
        else if (exiled?.PlayerId == abuserId)
            BecomeCrewmate();
    }

    public bool CheckWin(ref CustomRoles winnerRole)
    {
        if (mode == VictimMode.Crewmate && CustomWinnerHolder.WinnerTeam == CustomWinner.Crewmate)
            return true;

        return mode == VictimMode.Dormant
            && Abuser.CanVictimWinWithImpostors
            && CustomWinnerHolder.WinnerTeam == CustomWinner.Impostor;
    }

    private static IEnumerable<Victim> AwakenedVictims
        => CustomRoleManager.AllActiveRoles.Values.ToArray().OfType<Victim>().Where(v => v.mode == VictimMode.Awakened && v.Player.IsAlive());
    /// <summary>目覚めた被虐者は残り 2 人になった時に 1 人で勝つので、それまで人数での勝ち負けを止める</summary>
    private static bool HoldsGameEnd() => AwakenedVictims.Any(v => !v.CanWinNow());
    private static bool CheckInstantWin(TownOfHostL.Core.Win.GameEndCounts counts)
        => AwakenedVictims.Any(v => v.TryWinNow());

    private bool CanWinNow()
    {
        BindAbuser();
        if (abuserId == byte.MaxValue || Utils.GetPlayerById(abuserId)?.IsAlive() != false) return false;
        if (Main.AllAlivePlayerControls.Count() != 2) return false;
        if (Main.AllAlivePlayerControls.Any(pc => pc.PlayerId != Player.PlayerId && pc.Is(CustomRoleTypes.Impostor))) return false;
        if (Main.AllPlayerControls.Any(pc => pc.PlayerId != abuserId && pc.IsAlive() && pc.Is(CustomRoleTypes.Impostor))) return false;

        return true;
    }

    private bool TryWinNow()
    {
        if (!CanWinNow()) return false;
        if (!CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Victim, Player.PlayerId, hantrole: CustomRoles.Victim))
            return false;

        CustomWinnerHolder.WinnerIds.Add(Player.PlayerId);
        CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);
        return true;
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seer.PlayerId != Player.PlayerId || seen.PlayerId != Player.PlayerId) return "";
        var key = forcedKillArmed ? "VictimForcedKillArmed" : mode switch
        {
            VictimMode.Awakened => "VictimAwakened",
            VictimMode.Crewmate => "VictimCrewmateMode",
            _ => "VictimDormant"
        };
        var text = GetString(key);
        return isForHud ? text : $"<size=50%>{text}</size>";
    }

}
