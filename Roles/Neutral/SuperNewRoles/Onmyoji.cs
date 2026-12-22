using System.Collections.Generic;

using System.Linq;

using AmongUs.GameOptions;


using UnityEngine;



using TownOfHostL.Core.Win;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;

using TownOfHostL.Roles.Core.Interfaces;

using TownOfHostL.Roles.Crewmate;

using TownOfHostL.Patches;

using static TownOfHostL.Main;

using static TownOfHostL.Utils;

using static TownOfHostL.Translator;

using static TownOfHostL.Modules.SelfVoteManager;



namespace TownOfHostL.Roles.Neutral;



public sealed class Onmyoji : RoleBase, IKiller, ISelfVoter, IUsePetButton, IRoleChangePress

{
    public bool PressChangesRole => nominateMode && ShikigamiIds.Count < 1;
    public override bool NeedsSeenNames => Player.IsAlive();

    // 役職の元: SuperNewRoles (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =

        SimpleRoleInfo.Create(
            typeof(Onmyoji),
            player => new Onmyoji(player),
            CustomRoles.Onmyoji,
            () => (OptionCanUseVent?.GetBool() ?? true) ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 53300,
            SetupOptionItem,
            "oy",
            "#9b59b6",
            isDesyncImpostor: true,
            countType: CountTypes.None,
            winTakeOvers: [new(WinTakeOverStage.OnGameEnd, 200, (ref GameOverReason reason, CustomWinner _) => TryTakeOverCrewWin(ref reason))]
        );



    static OptionItem OptionWinTaskCount;

    static OptionItem OptionCanUseVent;

    static OptionItem OptionVentCooldown;

    static OptionItem OptionVentDuration;

    static OptionItem OptionImpostorVision;

    static OptionItem OptionCanCreateShikigami;

    static OptionItem OptionCreateShikigamiCooldown;

    static OptionItem OptionNeedTaskToWin;

    static OptionItem OptionCanHijackCrewWin;

    static OptionItem OptionDisableReport;

    static OptionItem OptionDisableEmergencyMeeting;

    static OptionItem OptionShikigamiShiftCooldown;

    static OptionItem OptionShikigamiSuicideCooldown;



    public List<byte> ShikigamiIds;

    bool hasCompletedTaskRequirement;

    bool nominateMode;
    private readonly RoleView.KillerMask killerMask = new();



    public byte NextShikigamiCandidate;

    float nearTimer;

    float createCooldownTimer;

    float spawnWaitTimer;

    bool SkCanApproach => spawnWaitTimer >= 3f;



    int lastCDDisplay = -1;



    enum OptionName

    {

        OnmyojiWinTaskCount,

        OnmyojiCanCreateShikigami,

        OnmyojiCreateShikigamiCooldown,

        OnmyojiNeedTaskToWin,

        OnmyojiCanHijackCrewWin,

        OnmyojiDisableReport,

        OnmyojiDisableEmergencyMeeting,

        OnmyojiShikigamiShiftCooldown,

        OnmyojiShikigamiSuicideCooldown,

    }



    public Onmyoji(PlayerControl player)

        : base(RoleInfo, player, () => HasTask.ForRecompute)

    {

        ShikigamiIds = new();

        hasCompletedTaskRequirement = !(OptionNeedTaskToWin?.GetBool() ?? false);

        nominateMode = false;

        NextShikigamiCandidate = byte.MaxValue;

        nearTimer = 0f;

        createCooldownTimer = 0f;

        spawnWaitTimer = -1f;

        lastCDDisplay = -1;


    }



    private static void SetupOptionItem()

    {

        SoloWinOption.Create(RoleInfo, defo: 15);

        OptionWinTaskCount = IntegerOptionItem.Create(RoleInfo, OptionName.OnmyojiWinTaskCount, new(1, 99, 1), 5, false)

            .SetValueFormat(OptionFormat.Times);

        OptionCanUseVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);

        OptionVentCooldown = FloatOptionItem.Create(RoleInfo, "OnmyojiVentCooldown", new(0f, 60f, 2.5f), 15f, false, OptionCanUseVent)

            .SetValueFormat(OptionFormat.Seconds);

        OptionVentDuration = FloatOptionItem.Create(RoleInfo, "OnmyojiVentDuration", new(0f, 60f, 2.5f), 10f, false, OptionCanUseVent)

            .SetValueFormat(OptionFormat.Seconds);

        OptionImpostorVision = BooleanOptionItem.Create(RoleInfo, GeneralOption.ImpostorVision, true, false);

        OptionCanCreateShikigami = BooleanOptionItem.Create(RoleInfo, OptionName.OnmyojiCanCreateShikigami, true, false);

        OptionCreateShikigamiCooldown = FloatOptionItem.Create(RoleInfo, OptionName.OnmyojiCreateShikigamiCooldown,

            new(0f, 60f, 2.5f), 20f, false, OptionCanCreateShikigami)

            .SetValueFormat(OptionFormat.Seconds);

        OptionNeedTaskToWin = BooleanOptionItem.Create(RoleInfo, OptionName.OnmyojiNeedTaskToWin, true, false);

        OptionCanHijackCrewWin = BooleanOptionItem.Create(RoleInfo, OptionName.OnmyojiCanHijackCrewWin, true, false);

        OptionDisableReport = BooleanOptionItem.Create(RoleInfo, OptionName.OnmyojiDisableReport, false, false);

        OptionDisableEmergencyMeeting = BooleanOptionItem.Create(RoleInfo, OptionName.OnmyojiDisableEmergencyMeeting, false, false);

        OptionShikigamiShiftCooldown = FloatOptionItem.Create(RoleInfo, OptionName.OnmyojiShikigamiShiftCooldown, new(0f, 60f, 2.5f), 20f, false)

            .SetValueFormat(OptionFormat.Seconds);

        OptionShikigamiSuicideCooldown = FloatOptionItem.Create(RoleInfo, OptionName.OnmyojiShikigamiSuicideCooldown, new(0f, 60f, 2.5f), 10f, false)

            .SetValueFormat(OptionFormat.Seconds);

        Options.OverrideTasksData.Create(RoleInfo);

        PavlovDog.HideRoleOptions(CustomRoles.Shikigami);

    }



    public static float GetShikigamiShiftCooldown() => OptionShikigamiShiftCooldown?.GetFloat() ?? 20f;

    public static float GetShikigamiSuicideCooldown() => OptionShikigamiSuicideCooldown?.GetFloat() ?? 10f;



    public float CalculateKillCooldown() => OptionCreateShikigamiCooldown?.GetFloat() ?? 20f;



    public bool CanUseKillButton()

        => Player.IsAlive()

        && nominateMode

        && OptionCanCreateShikigami.GetBool()

        && ShikigamiIds.Count < 1;



    public bool CanUseSabotageButton() => false;

    public bool CanUseImpostorVentButton() => false;

    bool ISelfVoter.CanUseVoted()

        => TownOfHostL.Modules.SelfVoteManager.Canuseability() && Player.IsAlive()

        && OptionCanCreateShikigami.GetBool()

        && ShikigamiIds.Count < 1;



    public override void Add()

    {

        nominateMode = false;

        lastCDDisplay = -1;

        killerMask.Clear();


    }



    public override void OnDestroy()

    {

        NameColorManager.RemoveAll(Player.PlayerId);

        foreach (var id in ShikigamiIds)

            TargetArrow.Remove(Player.PlayerId, id);

    }



    string IUsePetButton.PetButtonText => TownOfHostL.Translator.GetString("PetButtonSwitchMode");
    void IUsePetButton.OnPet() => OnPetUsed();
    private void OnPetUsed()

    {

        if (!Player.IsAlive()) return;

        if (!OptionCanCreateShikigami.GetBool()) return;

        if (ShikigamiIds.Count >= 1) return;

        if (!killerMask.TryToggle()) return;

        nominateMode = !nominateMode;

        ApplyModeDesync(nominateMode);


        Utils.NotifyRoles(SpecifySeer: Player);

    }



    // 指名の押しはキルでないので、守りより前に振り分ける (押した相手の守りを使わせない)
    public bool OnCheckMurderBeforeGuards(MurderInfo info)

    {

        if (!Is(info.AttemptKiller) || info.IsSuicide) return true;




        if (!nominateMode || ShikigamiIds.Count >= 1) return false;



        (_, var target) = info.AttemptTuple;

        if (!IsValidShikigamiTarget(target)) return false;



        nominateMode = false;

        ApplyModeDesync(false);

        AddShikigami(target);

        Utils.NotifyRoles(SpecifySeer: Player);
        return false;

    }



    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)

    {

        if (!TownOfHostL.Modules.SelfVoteManager.Canuseability() || !Is(voter)) return true;

        if (!Player.IsAlive() || !OptionCanCreateShikigami.GetBool() || ShikigamiIds.Count >= 1) return true;



        if (CheckSelfVoteMode(Player, votedForId, out var status))

        {

            if (status is VoteStatus.Self)

            {

                NextShikigamiCandidate = byte.MaxValue;

                SendMessage(

                    $"<color=#9b59b6>{TownOfHostL.Translator.GetString("OnmyojiSelectTitle")}</color>\n{TownOfHostL.Translator.GetString("OnmyojiSelectBody")}",

                    Player.PlayerId);

                SetMode(Player, true);


                return false;

            }

            if (status is VoteStatus.Skip)

            {

                NextShikigamiCandidate = byte.MaxValue;

                SendMessage(GetString("VoteSkillFin"), Player.PlayerId);

                SetMode(Player, false);


                return false;

            }

            if (status is VoteStatus.Vote)

            {

                var target = GetPlayerById(votedForId);

                if (target == null || !target.IsAlive() || votedForId == Player.PlayerId)

                {

                    SendMessage($"<color=#9b59b6>{TownOfHostL.Translator.GetString("OnmyojiTargetInvalid")}</color>", Player.PlayerId);

                    SetMode(Player, false);

                    return false;

                }

                if (!IsValidShikigamiTarget(target))

                {

                    SendMessage($"<color=#9b59b6>{TownOfHostL.Translator.GetString("OnmyojiTargetKiller")}</color>", Player.PlayerId);

                    SetMode(Player, false);

                    return false;

                }

                NextShikigamiCandidate = votedForId;

                nearTimer = 0f;

                SendMessage(

                    $"<color=#9b59b6>{TownOfHostL.Translator.GetString("OnmyojiSetTitle")}</color>\n{string.Format(TownOfHostL.Translator.GetString("OnmyojiSetBody"), target.ColoredName())}",

                    Player.PlayerId);

                SetMode(Player, false);


                return false;

            }

        }

        return true;

    }



    public override bool CanClickUseVentButton => !nominateMode && (OptionCanUseVent?.GetBool() ?? true);

    public override bool OnEnterVent(PlayerPhysics physics, int ventId)

    {

        if (nominateMode) return false;

        return true;

    }



    public override RoleTypes? AfterMeetingRole

        => nominateMode

            ? RoleTypes.Impostor

            : ((OptionCanUseVent?.GetBool() ?? true) ? RoleTypes.Engineer : RoleTypes.Crewmate);



    public override void ApplyGameOptions(IGameOptions opt)

    {

        opt.SetVision(OptionImpostorVision.GetBool());

        if (OptionCanUseVent.GetBool())

        {

            AURoleOptions.EngineerCooldown = OptionVentCooldown.GetFloat();

            AURoleOptions.EngineerInVentMaxTime = OptionVentDuration.GetFloat();

        }

        if (OptionDisableEmergencyMeeting.GetBool())

            opt.SetInt(Int32OptionNames.NumEmergencyMeetings, 0);

    }



    public override void OnSpawn(bool initialState)

    {

        if (initialState)

        {

            ShikigamiIds.Clear();

            hasCompletedTaskRequirement = !(OptionNeedTaskToWin?.GetBool() ?? false);

            nominateMode = false;

            NextShikigamiCandidate = byte.MaxValue;

            nearTimer = 0f;

            createCooldownTimer = OptionCreateShikigamiCooldown.GetFloat();

            spawnWaitTimer = -1f;

            lastCDDisplay = -1;

            NameColorManager.RemoveAll(Player.PlayerId);

        }

        RefreshStarReadingTargets();

    }



    public override void OnStartMeeting()

    {

        if (nominateMode) { nominateMode = false; }

        NextShikigamiCandidate = byte.MaxValue;

        nearTimer = 0f;

        spawnWaitTimer = -1f;

        RefreshStarReadingTargets();

    }



    public override void AfterMeetingTasks()

    {

        spawnWaitTimer = 0f;

        createCooldownTimer = OptionCreateShikigamiCooldown.GetFloat();

        nearTimer = 0f;

        lastCDDisplay = -1;



        if (!AmongUsClient.Instance.AmHost) return;

        if (!Player.IsAlive()) return;



        // 暗転対策の身代わりを戻すまでは送らない (先に送ると、客の追放の締めの頭数が崩れて暗転しうる)
        AntiBlackout.RunAfterRevert(() =>
        {
            if (Player.GetRoleClass() == this) ApplyModeDesync(nominateMode);
        });

        Player.RpcResetAbilityCooldown();

        RefreshStarReadingTargets();



        foreach (var id in ShikigamiIds)

        {

            var sk = GetPlayerById(id);

            if (sk == null || !sk.IsAlive()) continue;

            TargetArrow.Add(Player.PlayerId, id);

        }

    }



    public override void OnFixedUpdate(PlayerControl player)

    {

        if (!AmongUsClient.Instance.AmHost) return;

        if (!GameStates.IsInTask) return;

        if (!Player.IsAlive()) return;



        if (createCooldownTimer > 0f)

            createCooldownTimer = Mathf.Max(0f, createCooldownTimer - Time.fixedDeltaTime);



        if (spawnWaitTimer >= 0f && spawnWaitTimer < 3f)

        {
            spawnWaitTimer = Mathf.Min(spawnWaitTimer + Time.fixedDeltaTime, 3f);
            // 待機が明けた時に、名前の下の案内を「待機中」から切り替える (作成の待ち時間が短い設定では、ほかに出し直す所が無い)
            if (spawnWaitTimer >= 3f) Utils.NotifyRoles(SpecifySeer: Player);
        }



        var now = Mathf.CeilToInt(createCooldownTimer);

        if (now != lastCDDisplay)

        {

            lastCDDisplay = now;



            if (nominateMode && now <= 0)

                Player.SetKillCooldown(0.5f, ForceProtect: true);



            if (player != PlayerControl.LocalPlayer)

                Utils.NotifyRoles(SpecifySeer: player);

        }



        if (OptionCanCreateShikigami.GetBool() && ShikigamiIds.Count < 1

            && NextShikigamiCandidate != byte.MaxValue && SkCanApproach && createCooldownTimer <= 0f)

        {

            var target = GetPlayerById(NextShikigamiCandidate);



            if (target == null || !target.IsAlive() || !IsValidShikigamiTarget(target))

            {

                NextShikigamiCandidate = byte.MaxValue;

                nearTimer = 0f;


            }

            else

            {

                float dist = Vector2.Distance(Player.GetTruePosition(), target.GetTruePosition());

                if (dist <= 1.5f)

                {

                    nearTimer += Time.fixedDeltaTime;

                    if (nearTimer >= 1.5f)

                    {

                        NextShikigamiCandidate = byte.MaxValue;

                        nearTimer = 0f;

                        AddShikigami(target);

                    }

                }

                else { nearTimer = 0f; }

            }

        }

    }



    private void ApplyModeDesync(bool toNominateMode)

    {

        // ホストが陰陽師の時も手元の役職を替える (本編のキルボタンはホストの本編の役職がインポスター系でないと押せない)
        if (!Player.IsAlive()) return;



        var baseRole = (OptionCanUseVent?.GetBool() ?? true) ? RoleTypes.Engineer : RoleTypes.Crewmate;



        // 指名モードの間は本人の画面で本人が Impostor になるので、本人の画面でキル系の役職に見える人を科学者に見せる
        // (仲間に見えるとキルのボタンで指名できない)
        if (toNominateMode) killerMask.Hide(Player, includeHost: true);
        RoleView.SendIfChanged(Player, Player, toNominateMode ? RoleTypes.Impostor : baseRole);
        if (!toNominateMode) killerMask.Restore(Player);



        if (toNominateMode)

        {

            Player.SetKillCooldown(Mathf.Max(createCooldownTimer, 0.1f), ForceProtect: true);

        }

        else

        {

            Player.MarkDirtySettings();

            _ = After(() =>

            {

                if (nominateMode) return;

                Player.RpcResetAbilityCooldown(sync: true);

            }, 0.1f, "Onmyoji.VentReset", LateTaskUntil.Death);

        }

    }



    bool IsValidShikigamiTarget(PlayerControl target)

    {

        if (target == null || !target.IsAlive()) return false;

        if (target.PlayerId == Player.PlayerId) return false;

        if (target.Is(CustomRoles.PavlovOwner)) return true;

        if (IsOnmyojiKillerTarget(target)) return false;

        return true;

    }



    void AddShikigami(PlayerControl target)

    {

        if (ShikigamiIds.Count >= 1) return;

        if (!IsValidShikigamiTarget(target)) return;

        if (Walkure.TryRejectRoleChange(Player, target, Walkure.RoleChangeSource.Jackal)) return;



        ShikigamiIds.Add(target.PlayerId);

        TargetArrow.Add(Player.PlayerId, target.PlayerId);






        target.RpcChangeRole(CustomRoles.Shikigami);

        _ = After(() =>

        {

            if (target.GetRoleClass() is Shikigami sk)

                sk.SetOwner(Player.PlayerId);

        }, 0.1f, "Onmyoji.SetOwner");



        NameColorManager.Add(Player.PlayerId, target.PlayerId, "#9b59b6");

        createCooldownTimer = OptionCreateShikigamiCooldown.GetFloat();




        _ = new LateTask(() => Utils.NotifyRoles(), 0.2f, "Onmyoji.Shikigami");

    }



    void RefreshStarReadingTargets()

    {

        NameColorManager.RemoveAll(Player.PlayerId);

        if (!Player.IsAlive()) return;



        foreach (var pc in AllPlayerControls)

        {

            if (pc == null || pc.PlayerId == Player.PlayerId || !pc.IsAlive()) continue;

            if (!IsStarReadingTarget(pc)) continue;

            NameColorManager.Add(Player.PlayerId, pc.PlayerId, Utils.GetRoleColorCode(pc.GetCustomRole()));

        }

        foreach (var id in ShikigamiIds)

            NameColorManager.Add(Player.PlayerId, id, "#9b59b6");

    }



    public override bool OnCompleteTask()

    {

        if (MyTaskState.HasCompletedEnoughCountOfTasks(OptionWinTaskCount.GetInt()))

            hasCompletedTaskRequirement = true;

        return true;

    }



    public override bool CancelReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target, ref DontReportReason reason)

    {

        if (reporter == null || reporter.PlayerId != Player.PlayerId) return false;

        // 緊急会議ボタンは別の設定で止める
        if (target == null || !OptionDisableReport.GetBool()) return false;

        reason = DontReportReason.CantUseButton;

        return true;

    }



    public override void OnPlayerLeft(byte playerId)

    {

        if (playerId == NextShikigamiCandidate)

        {

            NextShikigamiCandidate = byte.MaxValue;

            nearTimer = 0f;


        }

        ShikigamiIds.Remove(playerId);

        TargetArrow.Remove(Player.PlayerId, playerId);

    }



    bool CanWinNow()

    {

        if (!(OptionNeedTaskToWin?.GetBool() ?? false)) return true;

        return hasCompletedTaskRequirement

            || MyTaskState.HasCompletedEnoughCountOfTasks(OptionWinTaskCount?.GetInt() ?? 0);

    }



    private static bool TryTakeOverCrewWin(ref GameOverReason reason)

    {

        var currentWinner = CustomWinnerHolder.WinnerTeam;

        if (currentWinner is CustomWinner.Default or CustomWinner.Onmyoji) return false;

        if (currentWinner is CustomWinner.Crewmate && !(OptionCanHijackCrewWin?.GetBool() ?? true)) return false;



        foreach (var pc in AllPlayerControls)

        {

            if (pc == null || !pc.IsAlive()) continue;

            if (pc.GetRoleClass() is not Onmyoji onmyoji) continue;

            if (!onmyoji.CanWinNow()) continue;

            if (!CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Onmyoji, pc.PlayerId, true)) continue;



            CustomWinnerHolder.WinnerRoles.Add(CustomRoles.Onmyoji);

            CustomWinnerHolder.NeutralWinnerIds.Add(pc.PlayerId);

            CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);



            foreach (var id in onmyoji.ShikigamiIds)

            {

                var sk = GetPlayerById(id);

                if (sk == null || sk.Data?.Disconnected == true || !sk.Is(CustomRoles.Shikigami)) continue;

                CustomWinnerHolder.WinnerRoles.Add(CustomRoles.Shikigami);

                CustomWinnerHolder.NeutralWinnerIds.Add(id);

                CustomWinnerHolder.WinnerIds.Add(id);

            }



            reason = GameOverReason.CrewmatesByVote;

            return true;

        }

        return false;

    }



    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)

    {

        seen ??= seer;

        if (!Is(seer) || !Player.IsAlive()) return "";



        if (seer.PlayerId != seen.PlayerId)

        {

            if (!IsStarReadingTarget(seen)) return "";

            return $" <color={Utils.GetRoleColorCode(seen.GetCustomRole())}>★</color>";

        }

        if (isForMeeting) return "";



        var arrows = "";

        foreach (var id in ShikigamiIds)

        {

            var sk = GetPlayerById(id);

            if (sk == null || !sk.IsAlive()) continue;

            arrows += TargetArrow.GetArrows(seer, id);

        }

        return arrows != "" ? $"<color=#9b59b6>{arrows}</color>" : "";

    }



    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null,

        bool isForMeeting = false, bool isForHud = false)

    {

        seen ??= seer;

        if (seen.PlayerId != seer.PlayerId || !Player.IsAlive()) return "";

        if (!OptionCanCreateShikigami.GetBool() || ShikigamiIds.Count >= 1) return "";



        string size = isForHud ? "" : "<size=60%>";



        if (nominateMode)

            return $"{size}<color=#9b59b6>{TownOfHostL.Translator.GetString("OnmyojiNominateHint")}</color>";



        if (NextShikigamiCandidate != byte.MaxValue)

        {

            var target = GetPlayerById(NextShikigamiCandidate);

            string name = target != null ? target.GetRealName() : "???";

            if (!SkCanApproach)

                return $"{size}<color=#9b59b6>{string.Format(TownOfHostL.Translator.GetString("OnmyojiCandidateWaiting"), name)}</color>";

            if (createCooldownTimer > 0f)

                return $"{size}<color=#9b59b6>{string.Format(TownOfHostL.Translator.GetString("OnmyojiCandidateCooldown"), name, Mathf.CeilToInt(createCooldownTimer))}</color>";

            float prog = Mathf.Min(nearTimer, 1.5f);

            return $"{size}<color=#9b59b6>{string.Format(TownOfHostL.Translator.GetString("JackalHadouHoSkApproaching"), name, prog.ToString("F1"))}</color>";

        }



        if (isForMeeting)

            return $"{size}<color=#9b59b6>{TownOfHostL.Translator.GetString("OnmyojiSelfVoteHint")}</color>";



        if (HidesUsage(isForHud)) return "";
        return $"{size}<color=#9b59b6>{TownOfHostL.Translator.GetString("OnmyojiHint")}</color>";

    }



    public override string GetProgressText(bool comms = false)

    {

        var ready = CanWinNow() ? "#9b59b6" : "#5e5e5e";



        var progress = ColorString(

            ShikigamiIds.Count < 1 ? TownOfHostL.Platform.HtmlColor.TryParse(ready, out var c) ? c : Color.white : Color.gray,

            string.Format(TownOfHostL.Translator.GetString("OnmyojiShikigamiCount"), ShikigamiIds.Count));



        if (!GameStates.CalledMeeting && ShikigamiIds.Count < 1 && OptionCanCreateShikigami.GetBool())

        {

            progress += ColorString(Color.yellow,

                nominateMode

                    ? $" [{TownOfHostL.Translator.GetString("OnmyojiNominateTag")}]<color=#ffffff>({lastCDDisplay})</color>"

                    : $" [{TownOfHostL.Translator.GetString("OnmyojiTaskTag")}]<color=#ffffff>({lastCDDisplay})</color>");

        }



        return progress;

    }



    public override string GetAbilityButtonText() => GetString("OnmyojiAbilityButtonText");




    bool IsStarReadingTarget(PlayerControl target)

    {

        if (target == null || !target.IsAlive()) return false;

        if (target.Is(CustomRoles.PavlovOwner)) return false;

        return IsOnmyojiKillerTarget(target);

    }



    bool IsOnmyojiKillerTarget(PlayerControl target)

    {

        if (target == null) return false;

        if (target.Is(CustomRoleTypes.Impostor)) return true;

        if (target.Is(CustomRoles.StandMaster) && StandMaster.EnableKillAbility) return true;

        

        return target.GetCustomRole() is

            CustomRoles.CountKiller or CustomRoles.Strawdoll or

            CustomRoles.Jackal or CustomRoles.JackalHadouHo or CustomRoles.JackalMafia or CustomRoles.JackalAlien or

            CustomRoles.DoppelGanger or CustomRoles.GrimReaper or CustomRoles.Remotekiller or

            CustomRoles.Egoist or CustomRoles.Eater or CustomRoles.PavlovDog or

            CustomRoles.Sheriff or CustomRoles.SwitchSheriff or

            CustomRoles.WolfBoy or CustomRoles.JackalWolf or CustomRoles.JackalBusker or CustomRoles.Stand or CustomRoles.Ogre or CustomRoles.Dracula
            || target.GetCustomRole().IsNeutralKiller() || target.GetCustomRole().IsCountedNeutralKiller() || target.GetCustomRole().IsCountedCrewKiller();

    }

}



public sealed class Shikigami : RoleBase, IUsePhantomButton, IKillFlashSeeable, IUsePetButton

{

    // 役職の元: SuperNewRoles (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =

        SimpleRoleInfo.Create(
            typeof(Shikigami),
            player => new Shikigami(player),
            CustomRoles.Shikigami,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 54300,
            SetupOptionItem,
            "sk",
            "#9b59b6",
            isDesyncImpostor: true,
            countType: CountTypes.Crew
        );



    public byte OwnerId;

    bool isShifted;

    float suicideCooldownTimer;

    float unresolvedOwnerGraceTimer;

    readonly Dictionary<byte, Vector2> deadBodyPositions;





    public Shikigami(PlayerControl player)

        : base(RoleInfo, player, () => HasTask.False)

    {

        OwnerId = byte.MaxValue;

        isShifted = false;

        suicideCooldownTimer = Onmyoji.GetShikigamiSuicideCooldown();

        unresolvedOwnerGraceTimer = 1.5f;

        deadBodyPositions = new();

    }



    private static void SetupOptionItem() { PavlovDog.HideRoleOptions(CustomRoles.Shikigami); }



    public override void OnSpawn(bool initialState)

    {

        if (initialState)

        {

            isShifted = false;

            suicideCooldownTimer = Onmyoji.GetShikigamiSuicideCooldown();

            OwnerId = byte.MaxValue;

            unresolvedOwnerGraceTimer = 1.5f;

                        deadBodyPositions.Clear();

        }

        (this as IUsePhantomButton).Init(Player);

        IUsePhantomButton.IPPlayerKillCooldown[Player.PlayerId] = 0f;

        Player.RpcResetAbilityCooldown();

        if (OwnerId != byte.MaxValue) TargetArrow.Add(Player.PlayerId, OwnerId);

    }



    public override void OnDestroy()

    {

        ClearDeadBodyArrows();

        if (OwnerId != byte.MaxValue) { TargetArrow.Remove(Player.PlayerId, OwnerId); NameColorManager.Remove(Player.PlayerId, OwnerId); }

    }



    public void SetOwner(byte ownerId)

    {

        if (OwnerId == ownerId) return;

        OwnerId = ownerId;

        unresolvedOwnerGraceTimer = 0f;

        TargetArrow.Add(Player.PlayerId, OwnerId);

        NameColorManager.Add(Player.PlayerId, OwnerId, "#9b59b6");


    }



    public override void ApplyGameOptions(IGameOptions opt)

    {

        AURoleOptions.PhantomCooldown = Onmyoji.GetShikigamiShiftCooldown();

    }



    public override void OnFixedUpdate(PlayerControl player)

    {

        if (OwnerId != byte.MaxValue) TargetArrow.Add(Player.PlayerId, OwnerId);

        if (!AmongUsClient.Instance.AmHost) return;

        if (!Player.IsAlive()) return;



        if (OwnerId == byte.MaxValue)

        {

            TryResolveOwnerFromOnmyoji();

            if (OwnerId == byte.MaxValue)

                unresolvedOwnerGraceTimer = Mathf.Max(0f, unresolvedOwnerGraceTimer - Time.fixedDeltaTime);

        }

        if (ShouldFollowOwnerDeath()) { FollowOwnerDeath(); return; }


        if (suicideCooldownTimer > 0f) suicideCooldownTimer = Mathf.Max(0f, suicideCooldownTimer - Time.fixedDeltaTime);

    }



    public bool CheckKillFlash(MurderInfo info)

    {

        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return false;

        var dead = info.AppearanceTarget;

        if (dead == null) return false;

        var pos = dead.GetTruePosition();
        AddDeadBodyArrow(dead.PlayerId, pos);

        // ヴァイパーの死体は溶け切ると客の画面から消えるので、その頃に矢印を外す (同じ人の新しい死体の矢印は外さない)
        if (info.AppearanceKiller != null && info.AppearanceKiller.Is(RoleTypes.Viper))
        {
            byte id = dead.PlayerId;
            var seer = Player;
            // 死体の矢印を外す後始末なので役職が外れても走らせる
            _ = new LateTask(() =>
            {
                if (!deadBodyPositions.TryGetValue(id, out var now) || now != pos) return;
                RemoveDeadBodyArrow(id);
                if (seer != null) Utils.NotifyRoles(SpecifySeer: seer);
            }, TownOfHostL.Modules.DissolveKill.ViperSeconds + TownOfHostL.Modules.DissolveKill.KillSettle, "OnmyojiViperBodyArrow", true);
        }

        return false;

    }



    string IUsePetButton.PetButtonText => TownOfHostL.Translator.GetString("PetButtonSuicide");
    void IUsePetButton.OnPet() => OnPet();
    void OnPet()

    {

        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return;

        if (suicideCooldownTimer > 0f) { SendMessage($"<color=#9b59b6>{string.Format(TownOfHostL.Translator.GetString("ShikigamiSuicideCooldown"), Mathf.CeilToInt(suicideCooldownTimer))}</color>", Player.PlayerId); return; }

        suicideCooldownTimer = Onmyoji.GetShikigamiSuicideCooldown();

        var state = PlayerState.GetByPlayerId(Player.PlayerId);

        if (state != null) state.DeathReason = CustomDeathReason.Suicide;

        Player.SetRealKiller(Player);

        Kill.Suicide(Player);

    }






    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)

    {

        AdjustKillCooldown = false;
        ResetCooldown = false;

        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return;

        if (OwnerId == byte.MaxValue) TryResolveOwnerFromOnmyoji();

        if (OwnerId == byte.MaxValue) { SendMessage($"<color=#9b59b6>{TownOfHostL.Translator.GetString("ShikigamiOwnerMissing")}</color>", Player.PlayerId); return; }

        var owner = GetPlayerById(OwnerId);

        if (owner == null) { SendMessage($"<color=#9b59b6>{TownOfHostL.Translator.GetString("ShikigamiOwnerMissing")}</color>", Player.PlayerId); return; }

        isShifted = !isShifted;

        if (isShifted) Player.RpcShapeshift(owner, false); else Player.RpcShapeshift(Player, false);

        ResetCooldown = true;


        Utils.NotifyRoles(SpecifySeer: Player);

    }



    public bool UseOneclickButton => true;

    public bool IsPhantomRole => true;

    public bool IsresetAfterKill => false;



    public override void OnStartMeeting() => ClearDeadBodyArrows();

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target) => ClearDeadBodyArrows();

    public override void AfterMeetingTasks() { if (OwnerId != byte.MaxValue) TargetArrow.Add(Player.PlayerId, OwnerId); }



    public override void OnPlayerLeft(byte playerId)

    {

        if (playerId == OwnerId) { TargetArrow.Remove(Player.PlayerId, OwnerId); NameColorManager.Remove(Player.PlayerId, OwnerId); OwnerId = byte.MaxValue; }

        RemoveDeadBodyArrow(playerId);

    }



    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)

    {

        seen ??= seer;

        if (!Is(seer) || isForMeeting || !Player.IsAlive() || seer.PlayerId != seen.PlayerId) return "";

        var result = "";

        if (OwnerId != byte.MaxValue) { var owner = GetPlayerById(OwnerId); if (owner != null && owner.IsAlive()) result += $"<color=#9b59b6>{TargetArrow.GetArrows(seer, OwnerId)}</color>"; }

        if (deadBodyPositions.Count > 0) { var arrows = ""; foreach (var pos in deadBodyPositions.Values) arrows += GetArrow.GetArrows(seer, pos); if (arrows != "") result += $"<color=#8B4513>{arrows}</color>"; }

        return result;

    }



    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)

    {

        seen ??= seer;

        if (isForMeeting || seer.PlayerId != seen.PlayerId || !Is(seer) || !Player.IsAlive()) return "";

        var cd = Mathf.CeilToInt(Mathf.Max(0f, suicideCooldownTimer));

        return isForHud ? "" : $"<size=60%>{string.Format(TownOfHostL.Translator.GetString("ShikigamiPetSuicide"), cd)}</size>";

    }



    void AddDeadBodyArrow(byte id, Vector2 pos)

    {

        if (deadBodyPositions.TryGetValue(id, out var old)) GetArrow.Remove(Player.PlayerId, old);

        deadBodyPositions[id] = pos; GetArrow.Add(Player.PlayerId, pos);


    }



    void RemoveDeadBodyArrow(byte id)

    {

        if (!deadBodyPositions.TryGetValue(id, out var pos)) return;

        GetArrow.Remove(Player.PlayerId, pos); deadBodyPositions.Remove(id);


    }



    void ClearDeadBodyArrows()

    {

        foreach (var pos in deadBodyPositions.Values) GetArrow.Remove(Player.PlayerId, pos);

        deadBodyPositions.Clear();

    }



    public override string GetAbilityButtonText() => GetString("ShikigamiTransformButtonText");






    bool ShouldFollowOwnerDeath()

    {

        if (OwnerId == byte.MaxValue) return unresolvedOwnerGraceTimer <= 0f && !HasOnmyojiLink();

        var owner = GetPlayerById(OwnerId);

        return owner == null || !owner.IsAlive() || !owner.Is(CustomRoles.Onmyoji);

    }



    void FollowOwnerDeath()

    {

        if (!Player.IsAlive()) return;

        var state = PlayerState.GetByPlayerId(Player.PlayerId);

        if (state != null) state.DeathReason = CustomDeathReason.FollowingSuicide;

        var owner = OwnerId == byte.MaxValue ? null : GetPlayerById(OwnerId);

        Player.SetRealKiller(owner ?? Player);

        Kill.Suicide(Player);

    }



    bool HasOnmyojiLink() { foreach (var pc in AllPlayerControls) { if (pc?.GetRoleClass() is Onmyoji o && o.ShikigamiIds.Contains(Player.PlayerId)) return true; } return false; }



    void TryResolveOwnerFromOnmyoji() { foreach (var pc in AllPlayerControls) { if (pc?.GetRoleClass() is Onmyoji o && o.ShikigamiIds.Contains(Player.PlayerId)) { SetOwner(pc.PlayerId); return; } } }

}