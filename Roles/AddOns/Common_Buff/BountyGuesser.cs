using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Options;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.AddOns.Common;

/// <summary>
/// 属性のバウンティゲッサー。キルできる役職に付く。
/// 会議ごとに (設定で、標的が死ぬまで変えずに) 誰か 1 人が本人に知らされない「標的」に決まる。
/// 会議中のチャットの /bg (番号か色) で標的を当てると、会議の後のキルクールが短くなる (設定で、当てた相手も死ぬ)。外すと自分が死ぬ。
/// </summary>
/// <remarks>
/// TownOfHost-hamo (Roles/AddOns/Common/Buff/BountyGuesser.cs) から移した。
/// hamo は /cmd bg (PlayerId) だったが、TOH_L では /bt と同じ会議の番号 (名前の前に出る数) か色で選ぶ。
/// </remarks>
public static class BountyGuesser
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.BountyGuesser,
        AddOnGroup.Buff,
        "#F15A22",
        "¿",
        setupOptions: SetupCustomOption,
        onAdd: Add,
        chatCommand: "バウンティゲッサー");

    private static readonly List<byte> playerIdList = new();
    private static readonly Dictionary<byte, byte> TargetOf = new();
    // 当てた人の、会議の後に短くするキルクール
    private static readonly Dictionary<byte, float> pendingCooldown = new();

    public static OptionItem SuccessKillCooldown;
    public static OptionItem TargetDiesOnSuccess;
    public static OptionItem TargetPersistsUntilDead;

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.BountyGuesser);
        var spawn = CustomRoleSpawnChances[CustomRoles.BountyGuesser];
        SuccessKillCooldown = FloatOptionItem.Create("BountyGuesserSuccessKillCooldown", new(2.5f, 60f, 0.5f), 10f, TabGroup.Addons, false)
            .SetParent(spawn).SetValueFormat(OptionFormat.Seconds);
        TargetDiesOnSuccess = BooleanOptionItem.Create("BountyGuesserTargetDiesOnSuccess", false, TabGroup.Addons, false).SetParent(spawn);
        TargetPersistsUntilDead = BooleanOptionItem.Create("BountyGuesserTargetPersistsUntilDead", false, TabGroup.Addons, false).SetParent(spawn);
    }

    [GameModuleInitializer]
    public static void Init()
    {
        playerIdList.Clear();
        TargetOf.Clear();
        pendingCooldown.Clear();
    }

    public static void Add(byte playerId)
    {
        if (!playerIdList.Contains(playerId)) playerIdList.Add(playerId);
        // 付いた時に最初の標的を決めておく
        if (AmongUsClient.Instance.AmHost) ResetTarget(playerId);
    }

    /// <summary>試合の始めに、キルできる役職 (インポスター・キルできるクルーとニュートラル) の人へ配る。役職のクラスを作った後に呼ぶ</summary>
    public static void Assign(List<PlayerControl> players)
    {
        foreach (var pc in LAddOnAssign.Pick(CustomRoles.BountyGuesser, players, CanHave))
        {
            LAddOnAssign.Give(pc, CustomRoles.BountyGuesser, true);
            Add(pc.PlayerId);
        }
    }

    static bool CanHave(PlayerControl pc)
        => pc.GetRoleClass() is IKiller { CanKill: true } && !pc.Is(CustomRoles.GM) && !pc.GetCustomRole().IsSpectator();

    public static bool Has(PlayerControl pc) => pc != null && playerIdList.Contains(pc.PlayerId);

    /// <summary>会議の番号を見せる人か (生きていて推測できる)</summary>
    public static bool ShowsNumbers(PlayerControl pc) => Has(pc) && pc.IsAlive();

    // 標的を選び直す。前の標的はできるだけ避ける (賞金稼ぎと同じ)
    private static void ResetTarget(byte playerId)
    {
        if (!AmongUsClient.Instance.AmHost || !playerIdList.Contains(playerId)) return;
        bool hadPrevious = TargetOf.TryGetValue(playerId, out var previous);
        var candidates = Main.AllAlivePlayerControls.Where(pc => pc.PlayerId != playerId && !pc.Is(CustomRoles.GM)).ToList();
        if (hadPrevious && candidates.Count >= 2) candidates.RemoveAll(pc => pc.PlayerId == previous);
        if (candidates.Count == 0)
        {
            Logger.Warn("標的の候補がいません", "BountyGuesser");
            TargetOf.Remove(playerId);
            return;
        }
        var target = candidates[IRandom.Instance.Next(candidates.Count)];
        TargetOf[playerId] = target.PlayerId;
        Logger.Info($"BountyGuesser({playerId}) の標的を {target.PlayerId} にした", "BountyGuesser");
    }

    // 会議の始め: 標的を選び直す (「死ぬまで変えない」で標的が生きていればそのまま)
    private static void OnMeetingStart()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        bool persist = TargetPersistsUntilDead.GetBool();
        foreach (var playerId in playerIdList.ToArray())
        {
            var owner = Utils.GetPlayerById(playerId);
            if (owner == null || !owner.IsAlive()) continue;
            if (persist && TargetOf.TryGetValue(playerId, out var current) && Utils.GetPlayerById(current)?.IsAlive() == true) continue;
            ResetTarget(playerId);
        }
    }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class MeetingStartPatch
    {
        public static void Postfix()
        {
            try { OnMeetingStart(); }
            catch (System.Exception ex) { Logger.Exception(ex, "BountyGuesser"); }
        }
    }

    /// <summary>会議の後: 当てた人のキルクールを短くする (会議明けの処理は 1 回の会議で 2 回来るので、1 回だけ)</summary>
    public static void AfterMeeting()
    {
        if (!AmongUsClient.Instance.AmHost || pendingCooldown.Count == 0) return;
        foreach (var (id, cooldown) in pendingCooldown.ToArray())
        {
            var pc = Utils.GetPlayerById(id);
            if (pc != null && pc.IsAlive()) pc.SetKillCooldown(cooldown);
        }
        pendingCooldown.Clear();
    }

    static void Reply(PlayerControl pc, string text) => Utils.SendMessage(text, pc.PlayerId, Utils.ColorString(Utils.GetRoleColor(CustomRoles.BountyGuesser), GetString("BountyGuesser")));

    /// <summary>/bg (番号か色) の処理 (ホストの側)</summary>
    public static void Run(ChatCommandContext c)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        var pc = c.Player;
        if (pc == null || !GameStates.IsInGame || !pc.IsAlive()) return;
        if (!Has(pc))
        {
            Utils.SendMessage(GetString("NotGuesserError"), pc.PlayerId, Utils.ColorString(Palette.AcceptedGreen, GetString("NotGuesserErrortitle")));
            return;
        }
        if (!GameStates.IsMeeting || MeetingHud.Instance == null)
        {
            Reply(pc, GetString("GuessErrorNotMeeting"));
            return;
        }
        if (GameStates.ExiledAnimate || MeetingHud.Instance.state is MeetingHud.MeetingStates.Results or MeetingHud.MeetingStates.Proceeding)
        {
            Reply(pc, GetString("GuessErrorTuiho"));
            return;
        }
        // 能力を使えない会議 (初手強制会議・革命会議・アサシン会議) では撃てない
        if (!TownOfHostL.Modules.SelfVoteManager.Canuseability())
        {
            Reply(pc, GetString("MeetingTime.CannotUse"));
            return;
        }
        var guessed = GuessCommand.FindTarget(c.Arg(1));
        if (guessed == null || !guessed.IsAlive() || guessed.Data.Disconnected)
        {
            Reply(pc, GetString("BountyGuesserInvalidTarget"));
            return;
        }
        // 自分には撃てない
        if (guessed.PlayerId == pc.PlayerId)
        {
            Reply(pc, GetString("GuessErrorSelf"));
            return;
        }
        if (!TargetOf.TryGetValue(pc.PlayerId, out var targetId))
        {
            ResetTarget(pc.PlayerId);
            if (!TargetOf.TryGetValue(pc.PlayerId, out targetId))
            {
                Reply(pc, GetString("BountyGuesserInvalidTarget"));
                return;
            }
        }

        if (guessed.PlayerId == targetId)
        {
            // 当たり: 会議の後のキルクールを短くする
            pendingCooldown[pc.PlayerId] = SuccessKillCooldown.GetFloat();
            Reply(pc, string.Format(GetString("BountyGuesserSuccess"), guessed.GetRealName()));
            Logger.Info($"{pc.GetNameWithRole().RemoveHtmlTags()}: バウンティの推測が当たった ({guessed.GetNameWithRole().RemoveHtmlTags()})", "BountyGuesser");
            if (TargetDiesOnSuccess.GetBool() && guessed.PlayerId != pc.PlayerId)
                MeetingDeath(pc, guessed, CustomDeathReason.Guess);
            if (!TargetPersistsUntilDead.GetBool() || !guessed.IsAlive())
                ResetTarget(pc.PlayerId);
        }
        else
        {
            // 外れ: 自分が死ぬ
            Reply(pc, GetString("BountyGuesserFail"));
            Logger.Info($"{pc.GetNameWithRole().RemoveHtmlTags()}: バウンティの推測が外れて自害", "BountyGuesser");
            MeetingDeath(pc, pc, CustomDeathReason.Misfire);
        }
    }

    // 会議中に死なせる (ゲッサーと同じやり方で、全員に知らせる)
    static void MeetingDeath(PlayerControl killer, PlayerControl dead, CustomDeathReason reason)
    {
        GuessCommand.Kill(killer, dead, reason);
        Utils.SendMessage(dead.ColoredName() + GetString("Meetingkill"), title: GetString("MSKillTitle"));
    }
}
