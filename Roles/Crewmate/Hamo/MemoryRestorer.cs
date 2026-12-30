using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Neutral;
using static TownOfHostL.Modules.SelfVoteManager;

namespace TownOfHostL.Roles.Crewmate;

public sealed class MemoryRestorer : PortedRole, ISelfVoter, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MemoryRestorer),
            player => new MemoryRestorer(player),
            CustomRoles.MemoryRestorer,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 87400,
            SetupOptionItem,
            "mr",
            "#0000CD"
        );

    static OptionItem OptionUses;
    static OptionItem OptionNeedTasks;
    static OptionItem OptionTaskCount;
    static OptionItem OptionPerMeeting;
    enum OptionName { MemoryRestorerUses, MemoryRestorerNeedTasks, MemoryRestorerTaskCount, MemoryRestorerPerMeeting }

    static void SetupOptionItem()
    {
        OptionUses = IntegerOptionItem.Create(RoleInfo, OptionName.MemoryRestorerUses, new(1, 99, 1), 1, false).SetValueFormat(OptionFormat.Times);
        OptionNeedTasks = BooleanOptionItem.Create(RoleInfo, OptionName.MemoryRestorerNeedTasks, false, false);
        OptionTaskCount = IntegerOptionItem.Create(RoleInfo, OptionName.MemoryRestorerTaskCount, new(1, 255, 1), 5, false, OptionNeedTasks).SetValueFormat(OptionFormat.Pieces);
        OptionPerMeeting = IntegerOptionItem.Create(RoleInfo, OptionName.MemoryRestorerPerMeeting, new(1, 99, 1), 1, false).SetValueFormat(OptionFormat.Times);
    }

    public MemoryRestorer(PlayerControl player) : base(RoleInfo, player)
    {
        used = 0;
        usedThisMeeting = 0;
    }

    int used;
    int usedThisMeeting;

    public static bool IsTarget(PlayerControl pc)
    {
        if (pc == null || !pc.IsAlive()) return false;
        if (pc.GetCustomRole() is CustomRoles.Amnesiac or CustomRoles.PonkotuTeller or CustomRoles.SchrodingerCat or CustomRoles.BakeCat) return true;
        return pc.Is(CustomRoles.Amnesia);
    }

    bool CanUse => used < OptionUses.GetInt() && usedThisMeeting < OptionPerMeeting.GetInt()
        && (!OptionNeedTasks.GetBool() || (MyTaskState?.CompletedTasksCount ?? 0) >= OptionTaskCount.GetInt());

    public override void OnStartMeeting() => usedThisMeeting = 0;

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (seer.PlayerId != Player.PlayerId || seen.PlayerId == seer.PlayerId || !IsTarget(seen)) return "";
        return Utils.ColorString(RoleInfo.RoleColor, "◎");
    }

    GavelState IGavelUser.Gavel => new(CanUse, OptionNeedTasks.GetBool() ? OptionTaskCount.GetInt() : 0, OptionUses.GetInt() - used, usedThisMeeting >= OptionPerMeeting.GetInt());
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Canuseability() || voter.PlayerId != Player.PlayerId || !Player.IsAlive() || !CanUse) return true;
        if (CheckSelfVoteMode(Player, votedForId, out var status))
        {
            if (status is VoteStatus.Self)
                Utils.SendMessage(GetString("MemoryRestorerSelectMode"), Player.PlayerId);
            if (status is VoteStatus.Skip)
                Utils.SendMessage(GetString("VoteSkillFin"), Player.PlayerId);
            if (status is VoteStatus.Vote) Restore(votedForId);
            SetMode(Player, status is VoteStatus.Self);
            return false;
        }
        return true;
    }

    void Restore(byte targetId)
    {
        var target = Utils.GetPlayerById(targetId);
        if (!IsTarget(target)) { Utils.SendMessage(GetString("MemoryRestorerNotTarget"), Player.PlayerId); return; }
        used++;
        usedThisMeeting++;
        Utils.SendMessage(string.Format(GetString("MemoryRestorerResult"), target.Data?.PlayerName, RoleText.GetRoleNameText(target.PlayerId, showSubRole: false)), Player.PlayerId);

        switch (target.GetRoleClass())
        {
            case SchrodingerCat cat when cat.Team == SchrodingerCat.TeamType.None: cat.SetTeam(SchrodingerCat.TeamType.Crew); break;
            case BakeCat bake when bake.Team == SchrodingerCat.TeamType.None: bake.RpcSetTeam(SchrodingerCat.TeamType.Crew); break;
        }
        Utils.SendMessage(GetString("MemoryRestorerAwakened") + "\n" + string.Format(GetString("MemoryRestorerYourRole"), RoleText.GetRoleNameText(target.PlayerId, showSubRole: false)), target.PlayerId);
        Utils.NotifyRoles();
    }

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(CanUse ? RoleInfo.RoleColor : (UnityEngine.Color)StringHelper.CodeColor("#cccccc"), $"({OptionUses.GetInt() - used})");

}
