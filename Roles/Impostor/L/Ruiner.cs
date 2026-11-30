using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

// ルイーナー: 決めた数キルすると、会議で自分に投票して「ルーイン」できる (会議をすぐ終わらせる)。
// 決めた数のキルにつき 1 回 (使うまではキルを数えない)。使うと次のターンのキルクールが長くなる。
public sealed class Ruiner : RoleBase, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Ruiner),
            player => new Ruiner(player),
            CustomRoles.Ruiner,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpL + 700,
            SetupOptionItem,
            "rui"
        );

    public Ruiner(PlayerControl player)
    : base(RoleInfo, player)
    {
        killsNeeded = OptionKillsNeeded.GetInt();
        waitTime = OptionWaitTime.GetFloat();
        countTeammate = OptionCountTeammateKills.GetBool();
        voidVotes = OptionVoidVotes.GetBool();
        announce = OptionAnnounce.GetBool();
        nextKillCooldown = OptionNextKillCooldown.GetFloat();
        Holdings.Subscribe(CustomRoleManager.OnMurderPlayerOthers, OnMurderOthers);
    }

    private static OptionItem OptionKillsNeeded;
    private static OptionItem OptionWaitTime;
    private static OptionItem OptionCountTeammateKills;
    private static OptionItem OptionVoidVotes;
    private static OptionItem OptionAnnounce;
    private static OptionItem OptionNextKillCooldown;
    private enum OptionName
    {
        RuinerKillsNeeded,
        RuinerWaitTime,
        RuinerCountTeammateKills,
        RuinerVoidVotes,
        RuinerAnnounce,
        RuinerNextKillCooldown,
    }

    private static int killsNeeded;
    private static float waitTime;
    private static bool countTeammate;
    private static bool voidVotes;
    private static bool announce;
    private static float nextKillCooldown;

    private int kills;
    private bool charged;
    private float meetingStartedAt;
    private bool usedThisMeeting;

    private static void SetupOptionItem()
    {
        OptionKillsNeeded = IntegerOptionItem.Create(RoleInfo, OptionName.RuinerKillsNeeded, new(1, 5, 1), 3, false)
            .SetValueFormat(OptionFormat.Times);
        OptionWaitTime = FloatOptionItem.Create(RoleInfo, OptionName.RuinerWaitTime, new(0f, 180f, 10f), 60f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCountTeammateKills = BooleanOptionItem.Create(RoleInfo, OptionName.RuinerCountTeammateKills, false, false);
        OptionVoidVotes = BooleanOptionItem.Create(RoleInfo, OptionName.RuinerVoidVotes, true, false);
        OptionAnnounce = BooleanOptionItem.Create(RoleInfo, OptionName.RuinerAnnounce, false, false);
        OptionNextKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.RuinerNextKillCooldown, new(20f, 60f, 0.5f), 40f, false)
            .SetValueFormat(OptionFormat.Seconds);
    }

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (info.IsSuicide) return;
        AddKill();
    }

    private void OnMurderOthers(MurderInfo info)
    {
        if (!countTeammate || info.IsSuicide || !Player.IsAlive()) return;
        var killer = info.AttemptKiller;
        if (killer == null || Is(killer) || !killer.Is(CustomRoleTypes.Impostor)) return;
        AddKill();
    }

    // 使うまではキルを数えない
    private void AddKill()
    {
        if (charged) return;
        if (++kills < killsNeeded) return;
        kills = 0;
        charged = true;
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override void OnStartMeeting()
    {
        meetingStartedAt = Time.time;
        usedThisMeeting = false;
    }

    private bool CanRuin => Player.IsAlive() && charged && !usedThisMeeting && Time.time - meetingStartedAt >= waitTime && SelfVoteManager.Canuseability();

    public override bool CheckVoteAsVoter(PlayerControl votedFor)
    {
        if (!AmongUsClient.Instance.AmHost || votedFor == null || !Is(votedFor)) return true;
        if (!charged || !Player.IsAlive()) return true;
        if (!CanRuin)
        {
            var left = Mathf.CeilToInt(waitTime - (Time.time - meetingStartedAt));
            if (left > 0) Utils.SendMessage(string.Format(GetString("RuinerWait"), left), Player.PlayerId);
            return true;
        }
        charged = false;
        usedThisMeeting = true;
        Logger.Info($"{Player.GetNameWithRole()} がルーインを使った", nameof(Ruiner));
        if (announce) Utils.SendMessage(string.Format(GetString("RuinerAnnounce"), Player.GetRealName()), title: Utils.ColorString(RoleInfo.RoleColor, GetString("Ruiner")));
        else Utils.SendMessage(GetString("RuinerAnnounceAnon"), title: Utils.ColorString(RoleInfo.RoleColor, GetString("Ruiner")));
        _ = After(() =>
        {
            var vm = MeetingVoteManager.Instance;
            if (vm == null || !GameStates.IsMeeting) return;
            if (voidVotes) vm.ClearAndEndMeeting();
            else vm.EndMeeting(false);
        }, 0.5f, "Ruiner Ruin");
        return false;
    }

    // 会議明けの処理は追放の演出より前にも呼ばれ、そこで入れたキルクールは演出の後に客の画面で 10 秒に戻る。湧いた後に入れる
    public override void OnSpawn(bool initialState = false)
    {
        if (!usedThisMeeting) return;
        usedThisMeeting = false;
        _ = After(() => { if (Player.IsAlive() && GameStates.IsInTask) Player.SetKillCooldown(nextKillCooldown); }, 2f, "Ruiner KillCooldown");
    }

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(charged ? RoleInfo.RoleColor : Color.gray, charged ? "(◆)" : $"({kills}/{killsNeeded})");

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || !Is(seen) || !charged || !Player.IsAlive()) return "";
        return GetString("RuinerVote").Color(RoleInfo.RoleColor);
    }
}
