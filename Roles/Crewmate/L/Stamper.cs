using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

// 印判師: 会議中に自投票で印判のモードに入り、1 人に投票して印を押す (1 試合に決めた回数まで。印は試合の終わりまで残る)。
// 印の付いた人がタスク中にキルすると、次の会議の始めに、印判師にだけ「印の付いた〇〇がキルした」と出る (何人キルしたかも)。
// 印の付いた人が誰もキルしていなければ、そのことも出る。印を押されたことは、押された人には分からない。
public sealed class Stamper : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Stamper),
            player => new Stamper(player),
            CustomRoles.Stamper,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewL + 1100,
            SetupOptionItem,
            "stp",
            "#d0453a"
        );

    public Stamper(PlayerControl player)
    : base(RoleInfo, player)
    {
        usesLeft = OptionNumOfUse.GetInt();
        Holdings.SubscribeShared(CustomRoleManager.OnMurderPlayerOthers, OnMurderOthers);
    }

    private static OptionItem OptionNumOfUse;
    private enum OptionName { StamperNumOfUse }

    private static void SetupOptionItem()
    {
        OptionNumOfUse = IntegerOptionItem.Create(RoleInfo, OptionName.StamperNumOfUse, new(1, 15, 1), 2, false)
            .SetValueFormat(OptionFormat.Times);
    }

    // 印判師 (の PlayerId) → 印を押した人 → 前の会議からのキルの数
    private static readonly Dictionary<byte, Dictionary<byte, int>> stamps = new();
    [Attributes.GameModuleInitializer]
    public static void Init() => stamps.Clear();

    private int usesLeft;
    private int usedDay = -1;
    private Dictionary<byte, int> Mine => stamps.TryGetValue(Player.PlayerId, out var d) ? d : stamps[Player.PlayerId] = new();

    private bool CanUse => Player.IsAlive() && usesLeft > 0 && usedDay != MeetingStates.Day && SelfVoteManager.Canuseability();

    private static void OnMurderOthers(MurderInfo info)
    {
        if (info.IsSuicide || info.IsMeeting) return;
        var killer = info.AttemptKiller;
        foreach (var d in stamps.Values)
            if (d.TryGetValue(killer.PlayerId, out var n)) d[killer.PlayerId] = n + 1;
    }

    public override void OnStartMeeting()
    {
        var mine = Mine;
        if (!Player.IsAlive() || mine.Count == 0) return;
        var lines = new List<string>();
        foreach (var (id, n) in mine.ToArray())
        {
            if (n <= 0) continue;
            lines.Add(string.Format(GetString("StamperKilled"), Utils.GetPlayerById(id)?.ColoredName() ?? "?", n));
            mine[id] = 0;
        }
        var text = lines.Count > 0 ? string.Join("\n", lines) : GetString("StamperNone");
        Logger.Info($"{Player.GetNameWithRole()}: {text}", nameof(Stamper));
        _ = After(() => Utils.SendMessage(text, Player.PlayerId, Utils.ColorString(RoleInfo.RoleColor, GetString("Stamper"))), 3f, "Stamper Result");
    }

    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !CanUse) return true;
        var pick = SelfVoteManager.SelfVotePick(Player, votedForId, "StamperMode", "StamperVote");
        if (pick == SelfVoteManager.PickResult.Cancel) return false;
        if (pick == SelfVoteManager.PickResult.Pass) return true;
        var target = Utils.GetPlayerById(votedForId);
        if (target == null || !target.IsAlive() || target.PlayerId == Player.PlayerId || Mine.ContainsKey(target.PlayerId))
        {
            SelfVoteManager.SetMode(Player, true);
            return false;
        }
        usesLeft--;
        usedDay = MeetingStates.Day;
        Mine[target.PlayerId] = 0;
        Utils.SendMessage(string.Format(GetString("StamperStamped"), target.ColoredName()), Player.PlayerId,
            Utils.ColorString(RoleInfo.RoleColor, GetString("Stamper")));
        Logger.Info($"{Player.GetNameWithRole()}: {target.GetNameWithRole()} に印を押した", nameof(Stamper));
        Utils.NotifyRoles(SpecifySeer: Player, ForceLoop: false);
        return false;
    }

    // 印を押した人の名前の横に、自分にだけ印を出す
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!Is(seer) || seen.PlayerId == seer.PlayerId || !Mine.ContainsKey(seen.PlayerId)) return "";
        return Utils.ColorString(RoleInfo.RoleColor, "㊞");
    }

    public override int? UsesRemaining => usesLeft;
    public override bool StealOneUse()
    {
        if (usesLeft <= 0) return false;
        usesLeft--;
        return true;
    }
    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(usesLeft > 0 ? RoleInfo.RoleColor : UnityEngine.Color.gray, $"({usesLeft})");

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || !Is(seen) || !CanUse) return "";
        return GetString("StamperSuffix").Color(RoleInfo.RoleColor);
    }
}
