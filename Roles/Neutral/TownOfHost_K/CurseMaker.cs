using TownOfHostL.Core.Win;
using System.Collections.Generic;
using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Madmate;
using Hazel;

namespace TownOfHostL.Roles.Neutral;

public sealed class CurseMaker : PortedRole, IKiller, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(CurseMaker),
            player => new CurseMaker(player),
            CustomRoles.CurseMaker,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 51000,
            SetupOptionItem,
            "Cm",
            "#554d59",
            true,
            introSound: () => GetIntroSound(RoleTypes.Phantom),
            winTakeOvers: [new(WinTakeOverStage.AfterSoloWins, 10, (ref GameOverReason reason, CustomWinner team) => CheckWin())]
        );
    public CurseMaker(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        distance = Distance.GetFloat();
        noroitime = NoroiTime.GetFloat();
        delTurn = OptionDelTurn.GetInt();
        KillCooldown = OptionKillCoolDown.GetFloat();
        shapcool = OptionShepeCooldown.GetFloat();

        CanWin = false;
        fall = false;

        TargetInfo = null;
    }
    static OptionItem Distance; static float distance;
    static OptionItem NoroiTime; static float noroitime;
    static OptionItem OptionDelTurn; static int delTurn;
    static OptionItem OptionKillCoolDown; static float KillCooldown;
    static OptionItem OptionShepeCooldown; static float shapcool;

    static Dictionary<byte, int> CursedPlayers = new();
    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void ResetGame() => CursedPlayers.Clear();
    public class TimerInfo
    {
        public byte TargetId;
        public float Timer;
        public TimerInfo(byte targetId, float timer)
        {
            TargetId = targetId;
            Timer = timer;
        }
    }
    public bool CanKill { get; private set; } = false;
    private TimerInfo TargetInfo;
    public bool CanWin;
    bool fall;
    public static HashSet<CurseMaker> curseMakers = new();
    enum OptionName
    {
        CueseMakerDelTurn,
        CueseMakerNoroiTime,
        CueseMakerDicstance
    }
    static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 15);
        OptionKillCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 10f, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionShepeCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0f, 180f, 0.5f), 30f, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionDelTurn = IntegerOptionItem.Create(RoleInfo, OptionName.CueseMakerDelTurn, new(1, 30, 1), 4, false);
        NoroiTime = FloatOptionItem.Create(RoleInfo, OptionName.CueseMakerNoroiTime, new(0f, 30f, 0.5f), 3f, false)
                .SetValueFormat(OptionFormat.Seconds);
        Distance = FloatOptionItem.Create(RoleInfo, OptionName.CueseMakerDicstance, new(1f, 30f, 0.25f), 1.75f, false);
        OverrideKilldistance.Create(RoleInfo);
    }
    public override void Add()
    {
        curseMakers.Add(this);
    }
    public override void OnDestroy()
    {
        curseMakers.Remove(this);
    }
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        fall = false;
        var (killer, target) = info.AttemptTuple;
        info.DoKill = false;

        if (target.GetRoleClass() is MadPsycho ms)
        {
            ms.Psycho(Player, 1);
            return;
        }
        if (CursedPlayers.ContainsKey(target.PlayerId) || TargetInfo != null) return;

        TargetInfo = new(target.PlayerId, 0f);
        Player.SetKillCooldown(target: target, delay: true);
        After(() => Utils.NotifyRoles(SpecifySeer: Player), 0.4f, "CueseMaker");
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;

        if (GameStates.IsInTask && TargetInfo != null)
        {
            var cu_target = Utils.GetPlayerById(TargetInfo.TargetId);
            var cu_time = TargetInfo.Timer;
            if (!cu_target.IsAlive())
            {
                fall = true;
                Player.SetKillCooldown();
                TargetInfo = null;
            }
            else if (noroitime <= cu_time)
            {
                fall = false;
                Player.SetKillCooldown();
                TargetInfo = null;
                CursedPlayers.Add(cu_target.PlayerId, 0);
                Utils.NotifyRoles();
            }
            else
            {
                float dis;
                dis = Vector2.Distance(Player.transform.position, cu_target.transform.position);
                if (dis <= distance)
                {
                    TargetInfo.Timer += Time.fixedDeltaTime;
                }
                else
                {
                    TargetInfo = null;
                    fall = true;
                    Player.SetKillCooldown();
                    Utils.NotifyRoles(SpecifySeer: Player);

                    Logger.Info($"Canceled: {Player.GetNameWithRole().RemoveHtmlTags()}", "CurseMaker");
                }
            }
        }
    }
    public override void OnReportDeadBody(PlayerControl a, NetworkedPlayerInfo target)
    {
        TargetInfo = null;
        CanWin = false;
        if (CursedPlayers.Count == 0) return;
        List<byte> DelList = new();
        foreach (var nr in CursedPlayers)
        {
            var np = Utils.GetPlayerById(nr.Key);
            if (!np) DelList.Add(nr.Key);
            if (!np.IsAlive()) DelList.Add(nr.Key);
            if (delTurn <= nr.Value + 1) DelList.Add(nr.Key);

            CursedPlayers[nr.Key] = nr.Value + 1;
        }
        DelList.ForEach(task => { CursedPlayers.Remove(task); });
    }
    public override string MeetingAddMessage()
    {
        if (CursedPlayers.Count == 0) return "";
        if (!Player.IsAlive()) return "";

        return string.Format(GetString("CurseMakerMeetingMeg"), CursedPlayers.Count);
    }
    public override bool NeedsSeenNames => true;
    public bool CanUseKillButton() => true;
    public bool CanUseImpostorVentButton() => false;
    public bool CanUseSabotageButton() => false;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = shapcool;
        opt.SetVision(false);
    }
    public float CalculateKillCooldown() => fall ? 0.00000000001f : KillCooldown;
    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        ResetCooldown = false;
        if (!Player.IsAlive()) return;
        if (CursedPlayers.Count == 0) return;
        AdjustKillCooldown = false;
        ResetCooldown = true;

        CursedPlayers.Add(Player.PlayerId, 0);
        var i = 0;
        foreach (var Cursedid in CursedPlayers)
        {
            i++;
            var target = Utils.GetPlayerById(Cursedid.Key);
            var state = PlayerState.GetByPlayerId(Cursedid.Key);
            CustomRoleManager.OnCheckMurder(Player, target, target, target, true, true, 10, CustomDeathReason.Spell);
        }

        CanWin = true;
        _ = new LateTask(() => CanWin = false, 2f, "ResetCanWin");
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (CursedPlayers.ContainsKey(seen.PlayerId))
            return "<color=#554d59>†</color>";
        if (seen.PlayerId == (TargetInfo?.TargetId ?? byte.MaxValue))
            return "<color=#554d59>◇</color>";
        return "";
    }
    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("WarlockCurseButtonText");
        return true;
    }
    public override string GetAbilityButtonText() => GetString("CurseMakerbooom");
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seen.PlayerId != seer.PlayerId || isForMeeting || !Player.IsAlive()) return "";

        if (isForHud) return GetString("CurseMakerLowerText");
        return $"<size=50%>{GetString("CurseMakerLowerText")}</size>";
    }
    public static bool CheckWin()
    {
        var won = false;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.GetRoleClass() is CurseMaker curseMaker)
            {
                if (curseMaker.CanWin)
                {
                    if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.CurseMaker, byte.MaxValue))
                    {
                        CustomWinnerHolder.WinnerIds.Add(curseMaker.Player.PlayerId);
                        CustomWinnerHolder.NeutralWinnerIds.Add(curseMaker.Player.PlayerId);
                        won = true;
                    }
                }
            }
        }
        return won;
    }

    enum RPC_Types
    {
        SetTarget,
        CursePlayer,
        Check
    }

}
