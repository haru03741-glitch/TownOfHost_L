using System.Collections.Generic;
using System.Linq;

using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Impostor;
using TownOfHostL.Roles.Madmate;
using TownOfHostL.Roles.Neutral;
using UnityEngine;
using static TownOfHostL.Modules.SelfVoteManager;

namespace TownOfHostL.Roles.Crewmate;

public sealed class AllArounder : PortedRole, ISystemTypeUpdateHook, IKillFlashSeeable, IMeetingTimeAlterable, IAdditionalWinner, ISelfVoter, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(AllArounder),
            player => new AllArounder(player),
            CustomRoles.AllArounder,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 30000,
            SetupOptionItem,
            "AA",
            "#599afb"
        );
    public AllArounder(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        RBait = RandomBait.GetInt();
        RInsender = RandomInsender.GetInt();
        RBakery = RandomBakery.GetInt();
        RDicator = RandomDicator.GetInt();
        RLighter = RandomLighter.GetInt();
        RMeetingSheriff = RandomMeetingSheriff.GetInt();
        RSabotageMaster = RandomSabotageMaster.GetInt();
        RSeer = RandomSeer.GetInt();
        RTimeManager = RandomTimeManager.GetInt();
        RTarapper = RandomTrapper.GetInt();
        RNone = RandomNone.GetInt();
        ROpportunist = RandomOpportunist.GetInt();
        RMadmate = RandomMadmate.GetInt();

        SkillLimit = OptionSkillLimit.GetInt();
        Experienced = new();
    }
    #region Kill
    public override void OnMurderPlayerAsTarget(MurderInfo info)
    {
        if (!CanUseAbility()) return;
        var (killer, target) = info.AttemptTuple;
        if (NowRole is NowMode.Bait or NowMode.Insender)
        {
            var tien = 0f;
            if (OptReportMaxDelay.GetFloat() > 0)
            {
                int ti = IRandom.Instance.Next(0, (int)OptReportMaxDelay.GetFloat() * 10);
                tien = ti * 0.1f;
                Logger.Info($"{tien}sの追加遅延発生!!", "AllArounder");
            }
            if (!info.IsSuicide && !info.IsFakeSuicide)
                _ = new LateTask(() => ReportDeadBodyPatch.ExReportDeadBody(NowRole is NowMode.Bait ? killer : target, target.Data, NowRole is NowMode.Bait), 0.15f + OptReportDelay.GetFloat() + tien, "AllArounder Self Report");
        }
        if (NowRole is NowMode.Trapper)
        {
            if (info.IsSuicide) return;

            var tmpSpeed = TownOfHostL.Modules.PlayerSpeed.Get(killer.PlayerId);
            Holdings.Freeze(killer.PlayerId, "AllArounder");
            killer.MarkDirtySettings();
            After(() =>
            {
                Holdings.RemoveSpeed(killer.PlayerId, "AllArounder");
                killer.MarkDirtySettings();
                RPC.PlaySound(killer.PlayerId, Sounds.TaskComplete);
            }, OptionBlockMoveTime.GetFloat(), "Trapper BlockMove");
        }
    }
    #endregion
    #region Meeting
    public override string MeetingAddMessage()
    {
        if (!CanUseAbility() || NowRole is not NowMode.Bakery) return "";
        if (Player.IsAlive())
        {
            string BakeryTitle = $"<size=90%><color=#8f6121>{GetString("Message.BakeryTitle")}</size></color>";
            return BakeryTitle + $"\n<size=70%>{GetString("Message.Bakery")}</size>\n";
        }
        return "";
    }
    public override void OnStartMeeting()
    {
        MeetingCount = 0;
    }
    public override void OnSpawn(bool initialState = false)
    {
        if (initialState || !Player.IsAlive()) return;
        if (CustomWinnerHolder.WinnerTeam is not CustomWinner.Default) return;

        After(() =>
        {
            SetRole();
            Player.MarkDirtySettings();
            Utils.NotifyRoles(SpecifySeer: Player);
        }, 3, "AllArounderSet");
    }
    #endregion
    #region Vote
    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional)
    {
        var (votedForId, numVotes, doVote) = base.ModifyVote(voterId, sourceVotedForId, isIntentional);
        var baseVote = (votedForId, numVotes, doVote);
        if (!isIntentional || !CanUseAbility() || !SelfVoteManager.Canuseability() || voterId != Player.PlayerId || sourceVotedForId == Player.PlayerId || sourceVotedForId >= 253 || !Player.IsAlive())
        {
            return baseVote;
        }
        if (NowRole is NowMode.Dictator && !GavelAbility.Active(Player))
        {
            Dictate(sourceVotedForId);
            return (votedForId, numVotes, false);
        }
        return baseVote;
    }
    private void Dictate(byte id)
    {
        MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Suicide, Player.PlayerId);
        Utils.GetPlayerById(id).SetRealKiller(Player);
        MeetingVoteManager.Instance.ClearAndExile(Player.PlayerId, id);
        Utils.AddGameLog($"Dictator", string.Format(GetString("Dictator.log"), Player.ColoredName()));
    }
    #endregion

    #region Name

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting && Player.IsAlive() && seer.PlayerId == seen.PlayerId && CanUseAbility() && SelfVoteManager.Canuseability())
        {
            if (NowRole is NowMode.Dictator)
            {
                var mes = $"<color={RoleInfo.RoleColorCode}>{GetString("NomalVoteRoleInfoMeg")}</color>";
                return isForHud ? mes : $"<size=40%>{mes}</size>";
            }
            if (NowRole is NowMode.MeetingSheriff)
            {
                var mes = $"<color={RoleInfo.RoleColorCode}>{GetString("SelfVoteRoleInfoMeg")}</color>";
                return isForHud ? mes : $"<size=40%>{mes}</size>";
            }
        }
        return "";
    }

    public override string GetProgressText(bool comms = false)
    {
        var text = Utils.GetRoleColorAndName((CustomRoles)NowRole);

        if (comms)
        {
            text = text.RemoveColorTags();
            text = Utils.ColorString(StringHelper.CodeColor("#758593"), text);
        }
        return $" <size=40%>{text}</size>";
    }
    protected override void RoleNameAsSeer(PlayerControl seen, ref bool enabled, ref UnityEngine.Color roleColor, ref string roleText, ref bool addon)
    {
        roleText = $"<size=60%>{roleText}</size>";
    }
    #endregion
    #region RoleOpt
    public override void ApplyGameOptions(IGameOptions opt)
    {
        var vision = Player.Is(CustomRoles.AddLight) ? Main.DefaultImpostorVision : Main.DefaultCrewmateVision;

        if (NowRole is not NowMode.Lighter || !CanUseAbility())
        {
            opt.SetFloat(FloatOptionNames.CrewLightMod, vision);
            return;
        }

        {
            float wariai = (float)MyTaskState.CompletedTasksCount / (float)MyTaskState.AllTasksCount;
            wariai += 0.35f;

            wariai = Mathf.Clamp(wariai, 0.35f, 1.35f);
            opt.SetFloat(FloatOptionNames.CrewLightMod, vision * wariai);
        }
    }
    #endregion
    #region Task
    public override bool OnCompleteTask()
    {
        if (!CanUseAbility() || NowRole is NowMode.Lighter)
        {
            Player.MarkDirtySettings();
            return true;
        }
        if (!CanUseAbility() || NowRole is not NowMode.TimeManager) return true;

        TMTask++;
        return true;
    }
    #endregion
    #region MeetingTimer
    public bool RevertOnDie => true;

    public int CalculateMeetingTimeDelta()
    {
        if (!CanUseAbility()) return 0;
        var sec = OptionIncreaseMeetingTime.GetInt() * TMTask;
        return sec;
    }

    #endregion
    #region Sheriff
    bool ISelfVoter.CanUseVoted() => OptionSheriffShotLimit.GetInt() > NowCount && CanUseAbility() && NowRole is NowMode.MeetingSheriff && (MeetingCount < Option1MeetingMaximum.GetInt() || Option1MeetingMaximum.GetInt() == 0)
    && Canuseability() && CanUseAbility();

    GavelState IGavelUser.Gavel => new(CanUseAbility() && (NowRole is NowMode.Dictator || ((ISelfVoter)this).CanUseVoted()), AbilitycanuseTaskCount.GetInt(), NowRole is NowMode.MeetingSheriff ? OptionSheriffShotLimit.GetInt() - NowCount : int.MaxValue);
    bool IGavelUser.OnGavel(PlayerControl target)
    {
        if (NowRole is not NowMode.Dictator) return GavelAbility.VoteFor(this, target.PlayerId);
        Dictate(target.PlayerId);
        return false;
    }
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Canuseability()) return true;
        if (OptionSheriffShotLimit.GetInt() > NowCount && Is(voter) && CanUseAbility() && NowRole is NowMode.MeetingSheriff && (MeetingCount < Option1MeetingMaximum.GetInt() || Option1MeetingMaximum.GetInt() == 0))
        {
            if (CheckSelfVoteMode(Player, votedForId, out var status))
            {
                if (status is VoteStatus.Self)
                    Utils.SendMessage(string.Format(GetString("SkillMode"), GetString("Mode.MeetingSheriff"), GetString("Vote.MeetingSheriff")) + GetString("VoteSkillMode"), Player.PlayerId);
                if (status is VoteStatus.Skip)
                    Utils.SendMessage(GetString("VoteSkillFin"), Player.PlayerId);
                if (status is VoteStatus.Vote)
                    Sheriff(votedForId);
                SetMode(Player, status is VoteStatus.Self);
                return false;
            }
        }
        return true;
    }
    public void Sheriff(byte votedForId)
    {
        PlayerState state;
        var target = Utils.GetPlayerById(votedForId);
        if (!target.IsAlive()) return;
        if (target.GetRoleClass() is MadPsycho ms)
        {
            ms.Psycho(Player, 1, true);
            return;
        }
        if (!AmongUsClient.Instance.AmHost) return;
        var meetingHud = MeetingHud.Instance;
        var hudManager = DestroyableSingleton<HudManager>.Instance.KillOverlay;
        NowCount++;
        MeetingCount++;

        var AlienTairo = false;
        var targetroleclass = target.GetRoleClass();
        if ((targetroleclass as Alien)?.CheckSheriffKill(target) == true) AlienTairo = true;
        if ((targetroleclass as JackalAlien)?.CheckSheriffKill(target) == true) AlienTairo = true;
        if ((targetroleclass as AlienHijack)?.CheckSheriffKill(target) == true) AlienTairo = true;

        if ((CanBeKilledBy(target.GetCustomRole()) && !AlienTairo) || (target.IsLovers() && OptionMeetingSheriffCanKillLovers.GetBool()) || (target.Is(CustomRoles.Amanojaku) && OptionMeetingSheriffCanKillNeutrals.GetBool()))
        {
            state = PlayerState.GetByPlayerId(target.PlayerId);
            target.RpcExileV3(CustomDeathReason.etc, keepExisting: true);
            state.DeathReason = CustomDeathReason.Kill;
            state.SetDead(CustomDeathReason.etc, keepExisting: true);

            Utils.AddGameLog($"MeetingSheriff", $"{target.ColoredName()}(<b>{RoleText.GetRoleNameText(target.PlayerId, showSubRole: false)}</b>) [{Utils.GetVitalText(target.PlayerId, true)}]");

            Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()}がシェリフ成功({target.GetNameWithRole().RemoveHtmlTags()}) 残り{OptionSheriffShotLimit.GetInt() - NowCount}", "AllArounder");
            Utils.SendMessage(target.ColoredName() + GetString("Meetingkill"), title: GetString("MSKillTitle"));
            foreach (var go in Main.AllPlayerControls.Where(pc => pc != null && !pc.IsAlive()))
            {
                Utils.SendMessage(string.Format(GetString("MMeetingKill"), Player.ColoredName(), target.ColoredName()), go.PlayerId, GetString("RMSKillTitle"));
            }

            MeetingVoteManager.ResetVoteManager(target.PlayerId);
            if (target != PlayerControl.LocalPlayer) Player.RpcMeetingKill(target);
            return;
        }
        Player.RpcExileV3(CustomDeathReason.etc, keepExisting: true);
        MyState.DeathReason = target.Is(CustomRoles.Tairou) && Tairou.TairoDeathReason ? CustomDeathReason.Counter :
                            target.Is(CustomRoles.Alien) && Alien.TairoDeathReason ? CustomDeathReason.Counter :
                            (target.Is(CustomRoles.JackalAlien) && JackalAlien.TairoDeathReason ? CustomDeathReason.Counter :
                            (target.Is(CustomRoles.AlienHijack) && Alien.TairoDeathReason ? CustomDeathReason.Counter : CustomDeathReason.Misfire));
        MyState.SetDead(CustomDeathReason.etc, keepExisting: true);

        Utils.AddGameLog($"MeetingSheriff", $"{Player.ColoredName()}(<b>{RoleText.GetRoleNameText(Player.PlayerId, showSubRole: false)}</b>) [{Utils.GetVitalText(Player.PlayerId, true)}]");

        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()}がシェリフ失敗({target.GetNameWithRole().RemoveHtmlTags()}) 残り{OptionSheriffShotLimit.GetInt() - NowCount}", "AllArounder");
        Utils.SendMessage(Player.ColoredName() + GetString("Meetingkill"), title: GetString("MSKillTitle"));
        foreach (var go in Main.AllPlayerControls.Where(pc => pc != null && !pc.IsAlive()))
        {
            Utils.SendMessage(string.Format(GetString("MMeetingKillfall"), Player.ColoredName(), target.ColoredName()), go.PlayerId, GetString("RMSKillTitle"));
        }

        MeetingVoteManager.ResetVoteManager(Player.PlayerId);
        if (Player != PlayerControl.LocalPlayer) Player.RpcMeetingKill(Player);
    }
    bool CanBeKilledBy(CustomRoles role)
    {
        if (role == CustomRoles.SKMadmate) return OptionMeetingSheriffCanKillMadMate.GetBool();
        if (role == CustomRoles.Jackaldoll) return OptionMeetingSheriffCanKillNeutrals.GetBool();

        return role.GetCustomRoleTypes() switch
        {
            CustomRoleTypes.Impostor => role is not CustomRoles.Tairou,
            CustomRoleTypes.Madmate => OptionMeetingSheriffCanKillMadMate.GetBool(),
            CustomRoleTypes.Neutral => OptionMeetingSheriffCanKillNeutrals.GetBool(),
            CustomRoleTypes.Crewmate => role is CustomRoles.WolfBoy && WolfBoy.SeenAsImpostor,
            _ => false
        };
    }
    #endregion
    #region Sabotage

    bool ISystemTypeUpdateHook.UpdateReactorSystem(ReactorSystemType reactorSystem, byte amount)
    {
        if (!IsSkillAvailable()) return true;
        if (amount.HasAnyBit(ReactorSystemType.AddUserOp))
        {
            ShipStatus.Instance.UpdateSystem((MapNames)Main.NormalOptions.MapId == MapNames.Polus ? SystemTypes.Laboratory : SystemTypes.Reactor, Player, ReactorSystemType.ClearCountdown);
            UsedSkillCount++;
        }
        return true;
    }
    bool ISystemTypeUpdateHook.UpdateHeliSabotageSystem(HeliSabotageSystem heliSabotageSystem, byte amount)
    {
        if (!IsSkillAvailable()) return true;
        var tags = (HeliSabotageSystem.Tags)(amount & HeliSabotageSystem.TagMask);
        if (tags == HeliSabotageSystem.Tags.ActiveBit)
        {
            fixedSabotage = false;
        }
        if (!fixedSabotage && tags == HeliSabotageSystem.Tags.FixBit)
        {
            fixedSabotage = true;
            var consoleId = amount & HeliSabotageSystem.IdMask;
            var otherConsoleId = (consoleId + 1) % 2;
            ShipStatus.Instance.UpdateSystem(SystemTypes.HeliSabotage, Player, (byte)(otherConsoleId | (int)HeliSabotageSystem.Tags.FixBit));
            UsedSkillCount++;
        }
        return true;
    }
    bool ISystemTypeUpdateHook.UpdateLifeSuppSystem(LifeSuppSystemType lifeSuppSystem, byte amount)
    {
        if (!IsSkillAvailable()) return true;
        if (amount.HasAnyBit(LifeSuppSystemType.AddUserOp))
        {
            ShipStatus.Instance.UpdateSystem(SystemTypes.LifeSupp, Player, LifeSuppSystemType.ClearCountdown);
            UsedSkillCount++;
        }
        return true;
    }
    bool ISystemTypeUpdateHook.UpdateHqHudSystem(HqHudSystemType hqHudSystemType, byte amount)
    {
        if (!IsSkillAvailable()) return true;
        var tags = (HqHudSystemType.Tags)(amount & HqHudSystemType.TagMask);
        if (tags == HqHudSystemType.Tags.ActiveBit)
        {
            fixedSabotage = false;
        }
        if (!fixedSabotage && tags == HqHudSystemType.Tags.FixBit)
        {
            fixedSabotage = true;
            var consoleId = amount & HqHudSystemType.IdMask;
            var otherConsoleId = (consoleId + 1) % 2;
            ShipStatus.Instance.UpdateSystem(SystemTypes.Comms, Player, (byte)(otherConsoleId | (int)HqHudSystemType.Tags.FixBit));
            UsedSkillCount++;
        }
        return true;
    }
    bool ISystemTypeUpdateHook.UpdateSwitchSystem(SwitchSystem switchSystem, byte amount)
    {
        if (!IsSkillAvailable()) return true;
        if (amount.HasBit(SwitchSystem.DamageSystem)) return true;

        var fixbit = 1 << amount;
        switchSystem.ActualSwitches = (byte)(switchSystem.ExpectedSwitches ^ fixbit);
        UsedSkillCount++;
        return true;
    }
    private bool IsSkillAvailable() => (SkillLimit <= 0 || UsedSkillCount < SkillLimit) && NowRole == NowMode.SabotageMaster;
    #endregion
    #region Seer
    public bool? CheckKillFlash(MurderInfo info)
    {
        var canseekillflash = CanUseAbility() && NowRole is NowMode.Seer;

        if (canseekillflash)
        {
            var tien = 0f;
            if (OptionSeerMaxdelay.GetFloat() > 0)
            {
                int ti = IRandom.Instance.Next(0, (int)OptionSeerMaxdelay.GetFloat() * 10);
                tien = ti * 0.1f;
                Logger.Info($"{Player?.Data?.PlainName()} => {tien}sの追加遅延発生!!", "AllArounder");
            }
            After(() =>
            {
                if (GameStates.CalledMeeting || !Player.IsAlive())
                {
                    Logger.Info($"{info?.AppearanceTarget?.Data?.PlainName() ?? "???"}のフラッシュを受け取ろうとしたけどなんかし防いだぜ", "AllArounder");
                    return;
                }
                Player.KillFlash();
            }, tien + OptionSeerMindelay.GetFloat(), "SeerDelayKillFlash");
            return null;
        }
        return false;
    }

    #endregion
    #region Win
    public bool CheckWin(ref CustomRoles winnerRole)
    {
        if (NowRole is NowMode.Madmate)
        {
            if (CustomWinnerHolder.WinnerTeam is CustomWinner.Impostor)
            {
                return true;
            }
            else if (CustomWinnerHolder.WinnerTeam is CustomWinner.Crewmate)
            {
                CustomWinnerHolder.WinnerIds.Remove(Player.PlayerId);
                return false;
            }
        }
        if (NowRole is NowMode.Opportunist)
        {
            if (Player.IsAlive())
            {
                return true;
            }
            CustomWinnerHolder.WinnerIds.Remove(Player.PlayerId);
            return false;
        }

        return false;
    }
    public override void CheckWinner(GameOverReason reason)
    {
    }
    #endregion
    #region Add/Set
    public override void Add()
    {
        SetRole();
        MeetingCount = 0;
        NowCount = 0;
        UsedSkillCount = 0;
    }
    void SetRole()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return;

        var Max = RBait + RInsender + RBakery + RDicator + RLighter + RMeetingSheriff
        + RSabotageMaster + RSeer + RTimeManager + RTarapper + ROpportunist + RMadmate + RNone;

        var chance = IRandom.Instance.Next(1, Max);

        if (chance <= RBait)
        {
            Logger.Info($"{Player.Data.PlainName()}はベイト", "AllArounder");
            NowRole = NowMode.Bait;
        }
        else if (chance <= RBait + RInsender)
        {
            Logger.Info($"{Player.Data.PlainName()}はインセンダー", "AllArounder");
            NowRole = NowMode.Insender;
        }
        else if (chance <= RBait + RInsender + RBakery)
        {
            Logger.Info($"{Player.Data.PlainName()}はパン屋", "AllArounder");
            NowRole = NowMode.Bakery;
        }
        else if (chance <= RBait + RInsender + RBakery + RDicator)
        {
            Logger.Info($"{Player.Data.PlainName()}はディク", "AllArounder");
            NowRole = NowMode.Dictator;
        }
        else if (chance <= RBait + RInsender + RBakery + RDicator + RLighter)
        {
            Logger.Info($"{Player.Data.PlainName()}はライター", "AllArounder");
            NowRole = NowMode.Lighter;
        }
        else if (chance <= RBait + RInsender + RBakery + RDicator + RLighter + RMeetingSheriff)
        {
            Logger.Info($"{Player.Data.PlainName()}はミーシェ", "AllArounder");
            NowRole = NowMode.MeetingSheriff;
        }
        else if (chance <= RBait + RInsender + RBakery + RDicator + RLighter + RMeetingSheriff
        + RSabotageMaster)
        {
            Logger.Info($"{Player.Data.PlainName()}はサボマス", "AllArounder");
            NowRole = NowMode.SabotageMaster;
        }
        else if (chance <= RBait + RInsender + RBakery + RDicator + RLighter + RMeetingSheriff
        + RSabotageMaster + RSeer)
        {
            Logger.Info($"{Player.Data.PlainName()}はシーア", "AllArounder");
            NowRole = NowMode.Seer;
        }
        else if (chance <= RBait + RInsender + RBakery + RDicator + RLighter + RMeetingSheriff
        + RSabotageMaster + RSeer + RTimeManager)
        {
            Logger.Info($"{Player.Data.PlainName()}はタイマネ！", "AllArounder");
            NowRole = NowMode.TimeManager;
        }
        else if (chance <= RBait + RInsender + RBakery + RDicator + RLighter + RMeetingSheriff
        + RSabotageMaster + RSeer + RTimeManager + RTarapper)
        {
            Logger.Info($"{Player.Data.PlainName()}はトラッパー！", "AllArounder");
            NowRole = NowMode.Trapper;
        }
        else if (chance <= RBait + RInsender + RBakery + RDicator + RLighter + RMeetingSheriff
        + RSabotageMaster + RSeer + RTimeManager + RTarapper + ROpportunist)
        {
            Logger.Info($"{Player.Data.PlainName()}はオポチュニスト", "AllArounder");
            NowRole = NowMode.Opportunist;
        }
        else if (chance <= RBait + RInsender + RBakery + RDicator + RLighter + RMeetingSheriff
        + RSabotageMaster + RSeer + RTimeManager + RTarapper + ROpportunist + RMadmate)
        {
            Logger.Info($"{Player.Data.PlainName()}はマッドメイト！", "AllArounder");
            NowRole = NowMode.Madmate;
        }
        else
        {
            Logger.Info($"{Player.Data.PlainName()}はむーしょく！", "AllArounder");
            NowRole = NowMode.None;
        }

        if (Experienced.Contains(NowRole) is false) Experienced.Add(NowRole);
        hasTasks = () => (NowRole is NowMode.Madmate or NowMode.Opportunist) ? HasTask.ForRecompute : HasTask.True;
    }

    public bool CanUseAbility()
    {
        if (NowRole is NowMode.SabotageMaster) return MyTaskState.HasCompletedEnoughCountOfTasks(AbilitycanuseTaskCount.GetInt());
        return MyTaskState.HasCompletedEnoughCountOfTasks(AbilitycanuseTaskCount.GetInt()) && !Utils.IsActive(SystemTypes.Comms);
    }

    #endregion
    public enum NowMode
    {
        None = CustomRoles.Crewmate,
        Bait = CustomRoles.Bait,
        Bakery = CustomRoles.Bakery,
        Dictator = CustomRoles.Dictator,
        Insender = CustomRoles.InSender,
        Lighter = CustomRoles.Lighter,
        MeetingSheriff = CustomRoles.MeetingSheriff,
        SabotageMaster = CustomRoles.SabotageMaster,
        Seer = CustomRoles.Seer,
        TimeManager = CustomRoles.TimeManager,
        Trapper = CustomRoles.Trapper,
        Opportunist = CustomRoles.Opportunist,
        Madmate = CustomRoles.Madmate
    }
    #region Option
    static OptionItem RandomNone; int RNone;
    static OptionItem RandomBait; int RBait;
    static OptionItem RandomInsender; int RInsender;
    static OptionItem OptReportDelay; static OptionItem OptReportMaxDelay;
    public static OptionItem RandomBakery; int RBakery;
    static OptionItem RandomDicator; int RDicator;
    static OptionItem RandomLighter; int RLighter;
    static OptionItem RandomMeetingSheriff; int RMeetingSheriff;
    static OptionItem OptionSheriffShotLimit; static OptionItem Option1MeetingMaximum; static OptionItem OptionMeetingSheriffCanKillMadMate; static OptionItem OptionMeetingSheriffCanKillNeutrals; static OptionItem OptionMeetingSheriffCanKillLovers;
    static OptionItem RandomSabotageMaster; int RSabotageMaster;
    static OptionItem OptionSkillLimit;
    static OptionItem RandomSeer; int RSeer;
    static OptionItem OptionSeerMindelay;
    static OptionItem OptionSeerMaxdelay;
    static OptionItem RandomTimeManager; int RTimeManager;
    static OptionItem OptionIncreaseMeetingTime;
    static OptionItem RandomTrapper; int RTarapper;
    static OptionItem OptionBlockMoveTime;
    static OptionItem RandomOpportunist; int ROpportunist;
    static OptionItem RandomMadmate; int RMadmate;
    static OptionItem AbilitycanuseTaskCount;

    public NowMode NowRole;
    int MeetingCount; int NowCount;
    private bool fixedSabotage;
    private int SkillLimit;
    public int UsedSkillCount;
    int TMTask;
    List<NowMode> Experienced;
    enum OptionName
    {
        AllArounderRandomBait, BaitReportDelay, BaitMaxDelay,
        AllArounderRandomInsender,
        AllArounderRandomBakery,
        AllArounderRandomDicator,
        AllArounderRandomLighter,
        AllArounderRandomMeetingSheriff, SheriffShotLimit, MeetingSheriffCanKillMadMate, MeetingSheriffCanKillNeutrals, SheriffCanKillLovers,
        AllArounderRandomsabotageMaster, SabotageMasterSkillLimit,
        AllArounderRandomSeer, SeerMindelay, SeerMaxdelay,
        AllArounderRandomTimeManager, TimeManagerIncreaseMeetingTime,
        AllArounderRandomTrapper, TrapperBlockMoveTime,
        AllArounderRandomMadmate,
        AllArounderRandomOpportunist,
        AllArounderRandomNone
    }
    private static void SetupOptionItem()
    {
        Options.OverrideTasksData.Create(RoleInfo, RoleInfo.RoleName, tasks: (false, 2, 3, 5));
        AbilitycanuseTaskCount = IntegerOptionItem.Create(RoleInfo, GeneralOption.TaskTrigger, new(0, 255, 1), 4, false);
        RandomBait = IntegerOptionItem.Create(RoleInfo, OptionName.AllArounderRandomBait, new(0, 100, 5), 100, false).SetValueFormat(OptionFormat.Percent);
        RandomInsender = IntegerOptionItem.Create(RoleInfo, OptionName.AllArounderRandomInsender, new(0, 100, 5), 100, false).SetValueFormat(OptionFormat.Percent);
        {
            OptReportDelay = FloatOptionItem.Create(RoleInfo, OptionName.BaitReportDelay, new(0f, 180f, 0.5f), 3f, false).SetValueFormat(OptionFormat.Seconds)
            .SetEnabled(() => RandomBait.GetBool() || RandomInsender.GetBool());
            OptReportMaxDelay = FloatOptionItem.Create(RoleInfo, OptionName.BaitMaxDelay, new(0f, 180f, 0.5f), 3f, false).SetValueFormat(OptionFormat.Seconds)
            .SetEnabled(() => RandomBait.GetBool() || RandomInsender.GetBool());
        }
        RandomBakery = IntegerOptionItem.Create(RoleInfo, OptionName.AllArounderRandomBakery, new(0, 100, 5), 100, false).SetValueFormat(OptionFormat.Percent);
        RandomDicator = IntegerOptionItem.Create(RoleInfo, OptionName.AllArounderRandomDicator, new(0, 100, 5), 100, false).SetValueFormat(OptionFormat.Percent);
        RandomLighter = IntegerOptionItem.Create(RoleInfo, OptionName.AllArounderRandomLighter, new(0, 100, 5), 100, false).SetValueFormat(OptionFormat.Percent);
        RandomMeetingSheriff = IntegerOptionItem.Create(RoleInfo, OptionName.AllArounderRandomMeetingSheriff, new(0, 100, 5), 100, false).SetValueFormat(OptionFormat.Percent);
        {
            OptionSheriffShotLimit = IntegerOptionItem.Create(RoleInfo, OptionName.SheriffShotLimit, new(1, 15, 1), 1, false, RandomMeetingSheriff)
                .SetValueFormat(OptionFormat.Times);
            OptionMeetingSheriffCanKillMadMate = BooleanOptionItem.Create(RoleInfo, OptionName.MeetingSheriffCanKillMadMate, true, false, RandomMeetingSheriff);
            OptionMeetingSheriffCanKillNeutrals = BooleanOptionItem.Create(RoleInfo, OptionName.MeetingSheriffCanKillNeutrals, true, false, RandomMeetingSheriff);
            OptionMeetingSheriffCanKillLovers = BooleanOptionItem.Create(RoleInfo, OptionName.SheriffCanKillLovers, true, false, RandomMeetingSheriff);
            Option1MeetingMaximum = IntegerOptionItem.Create(RoleInfo, GeneralOption.MeetingMaxTime, new(0, 99, 1), 0, false, RandomMeetingSheriff)
                .SetValueFormat(OptionFormat.Times).SetZeroNotation(OptionZeroNotation.Infinity);
        }
        RandomSabotageMaster = IntegerOptionItem.Create(RoleInfo, OptionName.AllArounderRandomsabotageMaster, new(0, 100, 5), 100, false).SetValueFormat(OptionFormat.Percent);
        {
            OptionSkillLimit = IntegerOptionItem.Create(RoleInfo, OptionName.SabotageMasterSkillLimit, new(0, 99, 1), 1, false, RandomSabotageMaster)
            .SetValueFormat(OptionFormat.Times).SetZeroNotation(OptionZeroNotation.Infinity);
        }
        RandomSeer = IntegerOptionItem.Create(RoleInfo, OptionName.AllArounderRandomSeer, new(0, 100, 5), 100, false).SetValueFormat(OptionFormat.Percent);
        {
            OptionSeerMindelay = FloatOptionItem.Create(RoleInfo, OptionName.SeerMindelay, new(0, 60, 0.5f), 3f, false, RandomSeer).SetValueFormat(OptionFormat.Seconds);
            OptionSeerMaxdelay = FloatOptionItem.Create(RoleInfo, OptionName.SeerMaxdelay, new(0, 60, 0.5f), 3f, false, RandomSeer).SetValueFormat(OptionFormat.Seconds);
        }
        RandomTimeManager = IntegerOptionItem.Create(RoleInfo, OptionName.AllArounderRandomTimeManager, new(0, 100, 5), 100, false).SetValueFormat(OptionFormat.Percent);
        {
            OptionIncreaseMeetingTime = IntegerOptionItem.Create(RoleInfo, OptionName.TimeManagerIncreaseMeetingTime, new(5, 30, 1), 15, false, RandomTimeManager)
                .SetValueFormat(OptionFormat.Seconds);
        }
        RandomTrapper = IntegerOptionItem.Create(RoleInfo, OptionName.AllArounderRandomTrapper, new(0, 100, 5), 100, false).SetValueFormat(OptionFormat.Percent);
        {
            OptionBlockMoveTime = FloatOptionItem.Create(RoleInfo, OptionName.TrapperBlockMoveTime, new(1f, 180f, 1f), 5f, false, RandomTrapper)
            .SetValueFormat(OptionFormat.Seconds);
        }
        RandomOpportunist = IntegerOptionItem.Create(RoleInfo, OptionName.AllArounderRandomOpportunist, new(0, 100, 5), 100, false).SetValueFormat(OptionFormat.Percent);
        RandomMadmate = IntegerOptionItem.Create(RoleInfo, OptionName.AllArounderRandomMadmate, new(0, 100, 5), 100, false).SetValueFormat(OptionFormat.Percent);
        RandomNone = IntegerOptionItem.Create(RoleInfo, OptionName.AllArounderRandomNone, new(0, 100, 5), 100, false).SetValueFormat(OptionFormat.Percent);
    }
    #endregion

    #region CustomRPC

    #endregion
}
