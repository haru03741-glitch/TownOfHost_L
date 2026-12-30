using System.Collections.Generic;
using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Madmate;
using Hazel;
using static TownOfHostL.Modules.SelfVoteManager;

namespace TownOfHostL.Roles.Impostor;

public sealed class EvilTeller : PortedRole, IImpostor, IUsePhantomButton, ISelfVoter, IGavelInMeeting
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(EvilTeller),
            player => new EvilTeller(player),
            CustomRoles.EvilTeller,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 4500,
            SetUpOptionItem,
            "Et"
        );
    public EvilTeller(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        TargetInfo = null;
        seentarget.Clear();
        nowuse = false;
        fall = false;
        usekillcool = optusekillcoool.GetBool();
        cooldown = optcooldown.GetFloat();
        killcooldown = optkillcooldown.GetFloat();
        telltime = opttelltime.GetFloat();
        distance = optDistance.GetFloat();
        tellroleteam = opttellroleteam.GetBool();
        tellrole = opttellrole.GetBool();
        maxtellcount = optCanTellCount.GetInt();
        meetingMode = optMeetingMode.GetBool();
        needKills = optNeedKills.GetInt();
        kills = 0;
    }
    static OptionItem optcooldown;
    static OptionItem optkillcooldown;
    static OptionItem opttelltime;
    static OptionItem optDistance;
    static OptionItem opttellroleteam;
    static OptionItem opttellrole;
    static OptionItem optusekillcoool;
    static OptionItem optCanTellCount;
    static OptionItem optMeetingMode;
    static OptionItem optNeedKills;
    static bool meetingMode;
    static int needKills;
    int kills;
    static float cooldown;
    static float killcooldown;
    static float telltime;
    static float distance;
    static bool tellroleteam;
    static bool tellrole;
    static bool usekillcool;
    static int maxtellcount;
    bool nowuse;
    bool fall;
    Dictionary<byte, CustomRoles> seentarget = new();
    enum OptionName { EvilTellerTellTime, EvilTellerDistance, EvilTellertellrole, EvilTellerCanTellCount, EvilTellerNeedKills }

    private TimerInfo TargetInfo;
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
    static void SetUpOptionItem()
    {
        optkillcooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, OptionBaseCoolTime, 30f, false).SetValueFormat(OptionFormat.Seconds);
        optcooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, OptionBaseCoolTime, 30f, false).SetValueFormat(OptionFormat.Seconds);
        optCanTellCount = IntegerOptionItem.Create(RoleInfo, OptionName.EvilTellerCanTellCount, new(1, 99, 1), 3, false);
        opttelltime = FloatOptionItem.Create(RoleInfo, OptionName.EvilTellerTellTime, new(0, 100, 0.5f), 5, false).SetValueFormat(OptionFormat.Seconds);
        optDistance = FloatOptionItem.Create(RoleInfo, OptionName.EvilTellerDistance, new(1f, 30f, 0.25f), 1.75f, false);
        opttellroleteam = BooleanOptionItem.Create(RoleInfo, "TellRole", false, false);
        opttellrole = BooleanOptionItem.Create(RoleInfo, OptionName.EvilTellertellrole, false, false);
        optusekillcoool = BooleanOptionItem.Create(RoleInfo, "OptionSetKillcooldown", false, false);
        optMeetingMode = BooleanOptionItem.Create(RoleInfo, "EvilTellerMeetingMode", true, false);
        optNeedKills = IntegerOptionItem.Create(RoleInfo, OptionName.EvilTellerNeedKills, new(0, 14, 1), 1, false, optMeetingMode)
            .SetValueFormat(OptionFormat.Times);
    }
    public float CalculateKillCooldown() => killcooldown;
    public override void ApplyGameOptions(IGameOptions opt) => AURoleOptions.PhantomCooldown = maxtellcount <= seentarget.Count ? 200f : (fall ? 1 : (nowuse ? telltime : cooldown));
    bool IUsePhantomButton.IsPhantomRole => !meetingMode && maxtellcount > seentarget.Count;
    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        if (meetingMode) return;
        if (maxtellcount <= seentarget.Count) return;
        ResetCooldown = false;
        var target = Player.GetKillTarget(true);
        if (target == null) { ResetCooldown = false; return; }
        if (target.IsTeammate(Player)) { ResetCooldown = false; return; }
        if (target.GetRoleClass() is MadPsycho ms)
        {
            ms.Psycho(Player, 1);
            return;
        }
        if (seentarget.ContainsKey(target.PlayerId) || TargetInfo != null) { ResetCooldown = false; return; }

        TargetInfo = new(target.PlayerId, 0f);
        nowuse = true;
        ResetCooldown = false;

        After(() =>
        {
            Player.RpcResetAbilityCooldown(sync: true);
            Utils.NotifyRoles(SpecifySeer: Player);
        }, 0.2f, "");
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (isForMeeting) return "";
        if (!seer.IsAlive()) return "";

        if (seen.PlayerId == (TargetInfo?.TargetId ?? byte.MaxValue)) return "<color=#ff1919>◆</color>";
        return "";
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target) { fall = false; TargetInfo = null; nowuse = false; }
    protected override void RoleNameAsSeer(PlayerControl seen, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
    {
        if (!seen) return;
        if (!Player.IsAlive()) return;

        if (seentarget.TryGetValue(seen.PlayerId, out var role))
        {
            enabled = true;
            addon = false;
            if (tellrole) role = seen.GetCustomRole();
            if (!tellroleteam)
            {
                switch (seen.GetCustomRole().GetCustomRoleTypes())
                {
                    case CustomRoleTypes.Crewmate:
                    case CustomRoleTypes.Madmate:
                        roleColor = Palette.CrewmateBlue;
                        roleText = GetString("Crewmate");
                        break;
                    case CustomRoleTypes.Impostor:
                        roleColor = Palette.ImpostorRed;
                        roleText = GetString("Impostor");
                        break;
                    case CustomRoleTypes.Neutral:
                        roleColor = StringHelper.CodeColor("#cccccc");
                        roleText = GetString("Neutral");
                        break;
                }
            }
            roleText = GetString($"{role.Key()}");
            roleColor = Utils.GetRoleColor(role);
        }
    }
    public override string GetProgressText(bool comms = false)
    {
        if (meetingMode)
        {
            var left = MeetingTellLimit - seentarget.Count;
            return left <= 0 ? $"<color=#cccccc>({maxtellcount - seentarget.Count})</color>" : $"<color=#ff1919>({left})</color>";
        }
        return maxtellcount <= seentarget.Count ? $"<color=#cccccc>({maxtellcount - seentarget.Count})</color>" : $"<color=#ff1919>({maxtellcount - seentarget.Count})</color>";
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;

        if (maxtellcount <= seentarget.Count) return;

        if (GameStates.IsInTask && TargetInfo != null)
        {
            var et_target = Utils.GetPlayerById(TargetInfo.TargetId);
            var et_time = TargetInfo.Timer;
            if (!et_target.IsAlive())
            {
                nowuse = false;
                fall = true;
                TargetInfo = null;
            }
            else if (telltime <= et_time)
            {
                nowuse = false;
                fall = false;
                TargetInfo = null;
                Player.RpcResetAbilityCooldown(sync: true);
                if (usekillcool && !fall) Player.SetKillCooldown();
                seentarget.TryAdd(et_target.PlayerId, et_target.GetCustomRole());

                Utils.NotifyRoles(SpecifySeer: Player, ForceLoop: true);
            }
            else
            {
                float dis;
                dis = Vector2.Distance(Player.transform.position, et_target.transform.position);
                if (dis <= distance)
                {
                    TargetInfo.Timer += Time.fixedDeltaTime;
                }
                else
                {
                    nowuse = false;
                    TargetInfo = null;
                    fall = true;
                    Utils.NotifyRoles(SpecifySeer: Player);

                    Logger.Info($"Canceled: {Player.GetNameWithRole().RemoveHtmlTags()}", "CurseMaker");
                }
            }
        }
    }
    int MeetingTellLimit => needKills <= 0 ? maxtellcount : System.Math.Min(maxtellcount, kills / needKills);
    bool CanMeetingTell() => meetingMode && Player.IsAlive() && seentarget.Count < MeetingTellLimit;
    bool ISelfVoter.CanUseVoted() => Canuseability() && CanMeetingTell();
    void IKiller.OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (info.IsSuicide || !Is(info.AttemptKiller)) return;
        kills++;
    }
    GavelState IGavelUser.Gavel => new(((ISelfVoter)this).CanUseVoted(), Left: maxtellcount - seentarget.Count);
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !Canuseability() || !CanMeetingTell()) return true;
        if (CheckSelfVoteMode(Player, votedForId, out var status))
        {
            if (status is VoteStatus.Self)
                Utils.SendMessage(string.Format(GetString("SkillMode"), GetString("Mode.Divied"), GetString("Vote.Divied")) + GetString("VoteSkillMode"), Player.PlayerId);
            if (status is VoteStatus.Skip)
                Utils.SendMessage(GetString("VoteSkillFin"), Player.PlayerId);
            if (status is VoteStatus.Vote)
                MeetingTell(votedForId);
            SetMode(Player, status is VoteStatus.Self);
            return false;
        }
        return true;
    }
    void MeetingTell(byte targetId)
    {
        var target = Utils.GetPlayerById(targetId);
        if (target == null || !target.IsAlive() || target == Player) return;
        if (target.IsTeammate(Player) || seentarget.ContainsKey(targetId)) return;
        if (target.GetRoleClass() is MadPsycho ms)
        {
            ms.Psycho(Player, 1, true);
            return;
        }
        var role = target.GetCustomRole();
        seentarget.TryAdd(targetId, role);
        var shown = tellrole || tellroleteam
            ? "<b>" + GetString($"{role.Key()}").Color(Utils.GetRoleColor(role)) + "</b>"
            : GetString($"{role.GetCustomRoleTypes()}");
        Utils.SendMessage(string.Format(GetString("Skill.Teller"), target.ColoredName(), shown) + GetString("Skill.Tellerfin") + "\n\n"
            + string.Format(GetString("RemainingCount"), MeetingTellLimit - seentarget.Count), Player.PlayerId);
        Utils.NotifyRoles(SpecifySeer: Player);
    }
    public override string GetAbilityButtonText() => GetString("EvliTellerAbility");
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (meetingMode)
        {
            if (seen.PlayerId != seer.PlayerId || !isForMeeting || !CanMeetingTell()) return "";
            var mes = GetString("SelfVoteRoleInfoMeg");
            return isForHud ? mes : $"<size=40%>{mes}</size>";
        }
        if (seen.PlayerId != seer.PlayerId || isForMeeting || maxtellcount <= seentarget.Count || !Player.IsAlive()) return "";

        if (isForHud) return GetString("PhantomButtonKilltargetLowertext");
        return $"<size=50%>{GetString("PhantomButtonKilltargetLowertext")}</size>";
    }

    enum RPC_Types
    {
        SetTargetInfo,
        AddTarget,
        SetKills
    }
}
