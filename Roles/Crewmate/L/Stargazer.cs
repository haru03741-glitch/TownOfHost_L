using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

// 星読み: 会議中に自投票で星読みのモードに入り、2 人に続けて投票すると、2 人が同じ陣営 (同じ星) かどうかが分かる。
// 陣営はクルー / インポスター (マッドメイトを含む) / 第三陣営で分け、第三陣営は同じ役職どうしだけを同じとみなす。
// 1 回の会議で 1 度まで。選んでいる間の票は数えない。
public sealed class Stargazer : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Stargazer),
            player => new Stargazer(player),
            CustomRoles.Stargazer,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewL + 500,
            SetupOptionItem,
            "sgz",
            "#7d8be0"
        );

    public Stargazer(PlayerControl player)
    : base(RoleInfo, player)
    {
        usesLeft = OptionNumOfUse.GetInt();
    }

    private static OptionItem OptionNumOfUse;
    private enum OptionName
    {
        StargazerNumOfUse,
    }

    private int usesLeft;
    private byte first = byte.MaxValue;
    private int usedDay = -1;

    private static void SetupOptionItem()
    {
        OptionNumOfUse = IntegerOptionItem.Create(RoleInfo, OptionName.StargazerNumOfUse, new(1, 15, 1), 3, false)
            .SetValueFormat(OptionFormat.Times);
    }

    private bool CanUse => Player.IsAlive() && usesLeft > 0 && usedDay != MeetingStates.Day && SelfVoteManager.Canuseability();

    public override void OnStartMeeting() => first = byte.MaxValue;

    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !CanUse) return true;
        var pick = SelfVoteManager.SelfVotePick(Player, votedForId, "StargazerMode", "StargazerVote");
        if (pick == SelfVoteManager.PickResult.Cancel)
        {
            first = byte.MaxValue;
            return false;
        }
        if (pick == SelfVoteManager.PickResult.Pass) return true;

        var target = Utils.GetPlayerById(votedForId);
        if (target == null || !target.IsAlive())
        {
            SelfVoteManager.SetMode(Player, true);
            return false;
        }
        if (first == byte.MaxValue || first == votedForId)
        {
            first = votedForId;
            SelfVoteManager.SetMode(Player, true);
            Utils.SendMessage(string.Format(GetString("StargazerFirst"), target.ColoredName()), Player.PlayerId,
                Utils.ColorString(RoleInfo.RoleColor, GetString("Stargazer")));
            return false;
        }

        var a = Utils.GetPlayerById(first);
        first = byte.MaxValue;
        if (a == null || !a.IsAlive()) return false;
        usesLeft--;
        usedDay = MeetingStates.Day;
        var same = SameStar(a, target);
        Utils.SendMessage(string.Format(GetString(same ? "StargazerSame" : "StargazerDifferent"),
                a.ColoredName(), target.ColoredName()), Player.PlayerId,
            Utils.ColorString(RoleInfo.RoleColor, GetString("Stargazer")));
        Logger.Info($"{Player.GetNameWithRole()}: {a.GetNameWithRole()} と {target.GetNameWithRole()} は {(same ? "同じ" : "違う")} 星", nameof(Stargazer));
        Utils.NotifyRoles(SpecifySeer: Player, ForceLoop: false);
        return false;
    }

    private enum Star { Crew, Impostor, Neutral }
    private static Star StarOf(CustomRoles role)
    {
        if (role.IsImpostor() || role.IsMadmate()) return Star.Impostor;
        if (role.IsNeutral()) return Star.Neutral;
        return Star.Crew;
    }
    private static bool SameStar(PlayerControl a, PlayerControl b)
    {
        var ra = a.GetCustomRole();
        var rb = b.GetCustomRole();
        var sa = StarOf(ra);
        if (sa != StarOf(rb)) return false;
        // 第三陣営は勝ち方がばらばらなので、同じ役職どうしだけを同じ星とみなす
        return sa != Star.Neutral || ra == rb;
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
        return GetString("StargazerSuffix").Color(RoleInfo.RoleColor);
    }
}
