using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

// 公証人: タスクを決めた数 (最初は全部) 終えると目覚める。目覚めた後、会議中に自投票で公証のモードに入り、1 人に投票して「公証」する。
// 公証された人が単独勝利や乗っ取りで勝とうとすると、その勝ちは無効になる。
//  ・クルーかインポスターの勝ちを上書きした時: もとの陣営の勝ちに戻す
//  ・役職がその場で勝った時 (追放されて勝つなど): 勝ちを取り消して、試合を続ける
// 公証は試合の終わりまで残る (公証人が死んでも残る)。ほかの陣営の勝ちに乗るだけの勝ち (追加勝利) は止めない。
public sealed class Notary : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Notary),
            player => new Notary(player),
            CustomRoles.Notary,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewL + 1300,
            SetupOptionItem,
            "nt",
            "#8f7ad9"
        );

    public Notary(PlayerControl player)
    : base(RoleInfo, player)
    {
        usesLeft = OptionUses.GetInt();
    }

    private static OptionItem OptionTasks, OptionUses, OptionAnnounce, OptionKnowNeutral;
    private enum OptionName { NotaryTasks, NotaryUses, NotaryAnnounce, NotaryKnowNeutral }

    private static void SetupOptionItem()
    {
        // 0 = 全部
        OptionTasks = IntegerOptionItem.Create(RoleInfo, OptionName.NotaryTasks, new(0, 20, 1), 0, false)
            .SetValueFormat(OptionFormat.Pieces)
            .SetZeroNotation(OptionZeroNotation.Hyphen);
        OptionUses = IntegerOptionItem.Create(RoleInfo, OptionName.NotaryUses, new(1, 5, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptionAnnounce = BooleanOptionItem.Create(RoleInfo, OptionName.NotaryAnnounce, true, false);
        OptionKnowNeutral = BooleanOptionItem.Create(RoleInfo, OptionName.NotaryKnowNeutral, false, false);
    }

    // 公証された人 (試合の終わりまで残る)
    private static readonly HashSet<byte> notarized = new();
    private static readonly HashSet<byte> announced = new();
    private static readonly Dictionary<byte, float> cancelledAt = new();
    [Attributes.GameModuleInitializer]
    public static void Init()
    {
        notarized.Clear();
        announced.Clear();
        cancelledAt.Clear();
    }

    private int usesLeft;
    private int usedDay = -1;

    private bool Awake => OptionTasks.GetInt() == 0 ? IsTaskFinished : MyTaskState.CompletedTasksCount >= OptionTasks.GetInt();
    private bool CanUse => Player.IsAlive() && Awake && usesLeft > 0 && usedDay != MeetingStates.Day && SelfVoteManager.Canuseability();

    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !CanUse) return true;
        var pick = SelfVoteManager.SelfVotePick(Player, votedForId, "NotaryMode", "NotaryVote");
        if (pick == SelfVoteManager.PickResult.Cancel) return false;
        if (pick == SelfVoteManager.PickResult.Pass) return true;
        var target = Utils.GetPlayerById(votedForId);
        if (target == null || !target.IsAlive() || target.PlayerId == Player.PlayerId || notarized.Contains(target.PlayerId))
        {
            SelfVoteManager.SetMode(Player, true);
            return false;
        }
        usesLeft--;
        usedDay = MeetingStates.Day;
        notarized.Add(target.PlayerId);
        var text = string.Format(GetString("NotaryDone"), target.ColoredName());
        if (OptionKnowNeutral.GetBool())
            text += "\n" + GetString(target.GetCustomRole().IsNeutral() ? "NotaryIsNeutral" : "NotaryNotNeutral");
        Utils.SendMessage(text, Player.PlayerId, Utils.ColorString(RoleInfo.RoleColor, GetString("Notary")));
        Logger.Info($"{Player.GetNameWithRole()}: {target.GetNameWithRole()} を公証した", nameof(Notary));
        Utils.NotifyRoles(SpecifySeer: Player, ForceLoop: false);
        return false;
    }

    /// <summary>今の勝ち (クルー・インポスター以外) が、公証された人の勝ちか</summary>
    private static bool IsNotarizedWin(out PlayerControl who)
    {
        who = null;
        if (notarized.Count == 0) return false;
        var team = CustomWinnerHolder.WinnerTeam;
        if (team is CustomWinner.Crewmate or CustomWinner.Impostor or CustomWinner.Default or CustomWinner.Draw or CustomWinner.None) return false;
        foreach (var id in notarized)
        {
            var pc = Utils.GetPlayerById(id);
            if (pc == null) continue;
            if (CustomWinnerHolder.WinnerIds.Contains(id) || pc.Is((CustomRoles)team)
                || CustomWinnerHolder.WinnerRoles.Any(r => r is not (CustomRoles.Crewmate or CustomRoles.Impostor) && pc.Is(r)))
            {
                who = pc;
                return true;
            }
        }
        return false;
    }

    // direct: 試合を続ける時 (チャットで知らせる)。続けない時 (もとの陣営の勝ちに戻す) は試合の記録にだけ残す
    private static void Announce(PlayerControl who, bool direct)
    {
        Logger.Info($"{who.GetNameWithRole()} の勝ち ({CustomWinnerHolder.WinnerTeam}) を公証で無効にした", nameof(Notary));
        if (!announced.Add(who.PlayerId)) return;
        var text = string.Format(GetString("NotaryCanceled"), who.ColoredName());
        Utils.AddGameLog("Notary", text);
        if (!direct || !OptionAnnounce.GetBool()) return;
        // すぐまた同じ勝ちがそろって試合が終わった時は、知らせない
        _ = new LateTask(() =>
        {
            if (!GameEndChecker.EndingStarted && GameStates.IsInGame)
                Utils.SendMessage(text, title: Utils.ColorString(RoleInfo.RoleColor, GetString("Notary")));
        }, 1f, "Notary Announce");
    }

    /// <summary>
    /// 終了判定の直後 (役職がその場で勝ちを決めた時)。公証された人の勝ちなら取り消して true (試合を続ける)
    /// </summary>
    public static bool TryCancelDirectWin()
    {
        if (!IsNotarizedWin(out var who)) return false;
        // 取り消してもすぐまた同じ勝ちがそろう時 (人数で勝つキラーが残りを全員倒したなど) は、試合が終わらなくなるので止めない
        float now = Time.realtimeSinceStartup;
        if (cancelledAt.TryGetValue(who.PlayerId, out var at) && now - at < 3f)
        {
            Logger.Info($"{who.GetNameWithRole()} の勝ちがすぐまたそろったので、公証でも止めない", nameof(Notary));
            return false;
        }
        cancelledAt[who.PlayerId] = now;
        Announce(who, true);
        CustomWinnerHolder.Reset();
        return true;
    }

    /// <summary>
    /// 勝者を決める段で、単独勝利・乗っ取りがクルーかインポスターの勝ちを上書きした後。公証された人の勝ちなら、もとの陣営の勝ちに戻して true
    /// </summary>
    public static bool TryRestoreBaseWin(CustomWinner original)
    {
        if (original is not (CustomWinner.Crewmate or CustomWinner.Impostor)) return false;
        if (!IsNotarizedWin(out var who)) return false;
        Announce(who, false);
        CustomWinnerHolder.ResetAndSetWinner(original);
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            bool team = original == CustomWinner.Crewmate
                ? pc.Is(CustomRoleTypes.Crewmate)
                : pc.Is(CustomRoleTypes.Impostor) || pc.Is(CustomRoleTypes.Madmate);
            if (team && TownOfHostL.Core.PlayerTraits.WinsWithBaseTeam(pc)) CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
        }
        return true;
    }

    // 公証した人の名前の横に、自分にだけ印を出す
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!Is(seer) || seen.PlayerId == seer.PlayerId || !notarized.Contains(seen.PlayerId)) return "";
        return Utils.ColorString(RoleInfo.RoleColor, "§");
    }

    public override string GetProgressText(bool comms = false)
    {
        if (!Awake) return Utils.ColorString(Color.gray, OptionTasks.GetInt() == 0 ? "[…]" : $"[{MyTaskState.CompletedTasksCount}/{OptionTasks.GetInt()}]");
        return Utils.ColorString(usesLeft > 0 ? RoleInfo.RoleColor : Color.gray, $"({usesLeft})");
    }

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || !Is(seen) || !CanUse) return "";
        return GetString("NotarySuffix").Color(RoleInfo.RoleColor);
    }

    public override int? UsesRemaining => usesLeft;
    public override bool StealOneUse()
    {
        if (usesLeft <= 0) return false;
        usesLeft--;
        return true;
    }
}
