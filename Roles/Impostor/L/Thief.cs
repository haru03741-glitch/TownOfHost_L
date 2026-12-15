using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

// 盗人: ふつうにキルできるが、キルのクールが長い。ファントムのボタンで一番近い人から、能力を 1 回分盗む。
// 盗める物はどの役職からでも:
//  ・残り回数を持つ役職 (<see cref="RoleBase.StealOneUse"/> を持つ物: シェリフ・ハンターなど) は、その回数を 1 つ減らす
//  ・それ以外は「次に使う能力が 1 回不発になる」印を付ける (<see cref="StolenAbility"/>。キル・シェイプシフト・ファントム・ペット・ベントの能力)
// 盗むたびに自分のキルのクールが短くなる (下限あり)。盗める回数は設定で決まる。盗む相手がいない時はボタンのクールを使わない。
public sealed class Thief : RoleBase, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Thief),
            player => new Thief(player),
            CustomRoles.Thief,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpL + 1200,
            SetupOptionItem,
            "thf"
        );

    public Thief(PlayerControl player)
    : base(RoleInfo, player)
    {
        killCooldown = OptionKillCooldown.GetFloat();
        stealCooldown = OptionStealCooldown.GetFloat();
        reduce = OptionReduce.GetFloat();
        minCooldown = OptionMinCooldown.GetFloat();
        stealLimit = OptionStealLimit.GetInt();
        stealRange = OptionStealRange.GetFloat();
        canStealFromImpostors = OptionCanStealFromImpostors.GetBool();
        victimNoticed = OptionVictimNoticed.GetBool();
        Holdings.Subscribe(CustomRoleManager.LowerOthers, StolenAbility.LowerText);
    }

    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionStealCooldown;
    private static OptionItem OptionStealLimit;
    private static OptionItem OptionStealRange;
    private static OptionItem OptionReduce;
    private static OptionItem OptionMinCooldown;
    private static OptionItem OptionCanStealFromImpostors;
    private static OptionItem OptionVictimNoticed;
    private enum OptionName
    {
        ThiefStealCooldown,
        ThiefStealLimit,
        ThiefStealRange,
        ThiefReduce,
        ThiefMinCooldown,
        ThiefCanStealFromImpostors,
        ThiefVictimNoticed,
    }

    private static float killCooldown;
    private static float stealCooldown;
    private static float reduce;
    private static float minCooldown;
    private static int stealLimit;
    private static float stealRange;
    private static bool canStealFromImpostors;
    private static bool victimNoticed;

    private int stolen;

    private static void SetupOptionItem()
    {
        // ふつうのインポスターより長いキルのクール
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 2.5f), 45f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionStealCooldown = FloatOptionItem.Create(RoleInfo, OptionName.ThiefStealCooldown, new(0f, 180f, 2.5f), 25f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionStealLimit = IntegerOptionItem.Create(RoleInfo, OptionName.ThiefStealLimit, new(1, 30, 1), 3, false)
            .SetValueFormat(OptionFormat.Times);
        OptionStealRange = FloatOptionItem.Create(RoleInfo, OptionName.ThiefStealRange, new(0.5f, 5f, 0.25f), 1.75f, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionReduce = FloatOptionItem.Create(RoleInfo, OptionName.ThiefReduce, new(0f, 30f, 0.5f), 7.5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionMinCooldown = FloatOptionItem.Create(RoleInfo, OptionName.ThiefMinCooldown, new(0f, 60f, 2.5f), 20f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCanStealFromImpostors = BooleanOptionItem.Create(RoleInfo, OptionName.ThiefCanStealFromImpostors, false, false);
        OptionVictimNoticed = BooleanOptionItem.Create(RoleInfo, OptionName.ThiefVictimNoticed, true, false);
    }

    public float CalculateKillCooldown() => Mathf.Max(Mathf.Min(minCooldown, killCooldown), killCooldown - reduce * stolen);

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = stealCooldown;
        AURoleOptions.PhantomDuration = 1f;
    }
    public override string GetAbilityButtonText() => GetString("ThiefButtonText");
    public override int? UsesRemaining => Mathf.Max(0, stealLimit - stolen);

    private bool CanStealFrom(PlayerControl pc)
    {
        if (pc == null || Is(pc) || TownOfHostL.Core.CustomNetObject.Is(pc)) return false;
        if (!pc.IsAlive()) return false;
        if (!canStealFromImpostors && pc.Is(CustomRoleTypes.Impostor)) return false;
        return true;
    }

    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        if (stolen >= stealLimit)
        {
            ResetCooldown = false;
            return;
        }
        var target = Main.AllAlivePlayerControls
            .Where(CanStealFrom)
            .Select(pc => (pc, d: Vector2.Distance(Player.transform.position, pc.transform.position)))
            .Where(x => x.d <= stealRange)
            .OrderBy(x => x.d)
            .Select(x => x.pc)
            .FirstOrDefault();
        if (target == null)
        {
            // 盗む相手がいない時はクールを使わない
            ResetCooldown = false;
            return;
        }
        ResetCooldown = true;
        stolen++;
        // 残り回数を持つ役職はその回数を減らす。持たない役職 (または残りが 0) は、次の能力を 1 回不発にする
        var role = target.GetRoleClass();
        var how = role != null && role.StealOneUse() ? "残り回数" : "次の能力";
        if (how == "次の能力") StolenAbility.Add(target, victimNoticed);
        Logger.Info($"{Player.GetNameWithRole()} が {target.GetNameWithRole()} から能力を 1 回盗んだ ({how}・計 {stolen}/{stealLimit})", nameof(Thief));
        // 短くなったキルのクールを反映する (今のクールの残りはそのまま)
        Player.ResetKillCooldown();
        Player.MarkDirtySettings();
        Utils.NotifyRoles(SpecifySeer: Player);
        Utils.NotifyRoles(SpecifySeer: target);
    }

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(stolen < stealLimit ? RoleInfo.RoleColor : Color.gray, $"[{stealLimit - stolen}]");

    /// <summary>
    /// 盗人に能力を盗まれた人の「次の能力が不発になる」印 (ホストのみ)。
    /// キル・シェイプシフト・ファントム・ペット・ベントの能力の入口で <see cref="TryConsume"/> を呼び、印があれば 1 つ使ってその能力を止める
    /// </summary>
    public static class StolenAbility
    {
        static readonly Dictionary<byte, int> charges = new();
        static readonly HashSet<byte> noticed = new();

        [GameModuleInitializer]
        public static void Init()
        {
            charges.Clear();
            noticed.Clear();
        }

        public static void Add(PlayerControl pc, bool notice)
        {
            charges[pc.PlayerId] = charges.TryGetValue(pc.PlayerId, out var n) ? n + 1 : 1;
            if (notice) noticed.Add(pc.PlayerId);
        }

        public static bool Has(byte playerId) => charges.TryGetValue(playerId, out var n) && n > 0;

        /// <summary>印があれば 1 つ使って true (その能力を止める)。what はログ用</summary>
        public static bool TryConsume(PlayerControl pc, string what)
        {
            if (pc == null || !AmongUsClient.Instance.AmHost) return false;
            if (!charges.TryGetValue(pc.PlayerId, out var n) || n <= 0) return false;
            if (n <= 1) charges.Remove(pc.PlayerId);
            else charges[pc.PlayerId] = n - 1;
            Logger.Info($"{pc.GetNameWithRole()}: 盗まれていたので {what} が不発 (残りの印 {Mathf.Max(0, n - 1)})", nameof(Thief));
            Utils.NotifyRoles(SpecifySeer: pc);
            return true;
        }

        /// <summary>盗まれたことを本人に見せる時の、名前の下の字</summary>
        public static string LowerText(PlayerControl seer, PlayerControl seen, bool isForMeeting, bool isForHud)
        {
            seen ??= seer;
            if (isForMeeting || seer != seen || !noticed.Contains(seer.PlayerId) || !Has(seer.PlayerId)) return "";
            return Utils.ColorString(RoleInfo.RoleColor, GetString("ThiefStolenNotice"));
        }
    }
}
