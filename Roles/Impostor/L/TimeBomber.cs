using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

// 時限爆弾魔: キルの代わりに相手へ時限爆弾を付ける。決めた秒数が経つと爆発し、付けられた人 (と周りの人) が死ぬ。
// 設定で、近づいた人へ爆弾が移る・付けられた人に残りの秒が見える・会議を挟んだ時の扱いなどを決められる。
// 爆弾を使い切った後と、ダブルクリック (設定) は普通のキル。
public sealed class TimeBomber : RoleBase, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(TimeBomber),
            player => new TimeBomber(player),
            CustomRoles.TimeBomber,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpL + 1100,
            SetupOptionItem,
            "tbm"
        );

    public TimeBomber(PlayerControl player)
    : base(RoleInfo, player)
    {
        bombsLeft = OptionBombCount.GetInt();
        Holdings.Subscribe(CustomRoleManager.LowerOthers, GetLowerTextOthers);
        Holdings.Subscribe(CustomRoleManager.MarkOthers, GetMarkOthers);
    }

    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionFuse;
    private static OptionItem OptionRadius;
    private static OptionItem OptionHitsImpostors;
    private static OptionItem OptionHitsSelf;
    private static OptionItem OptionBombCount;
    private static OptionItem OptionMaxActive;
    private static OptionItem OptionDoubleClickKill;
    private static OptionItem OptionTargetSees;
    private static OptionItem OptionTeammateSees;
    private static OptionItem OptionPass;
    private static OptionItem OptionPassDistance;
    private static OptionItem OptionPassLock;
    private static OptionItem OptionMeeting;
    private static OptionItem OptionWarnAll;
    private static OptionItem OptionShowBombArt;

    private enum OptionName
    {
        TimeBomberFuse,
        TimeBomberRadius,
        TimeBomberHitsImpostors,
        TimeBomberHitsSelf,
        TimeBomberBombCount,
        TimeBomberMaxActive,
        TimeBomberDoubleClickKill,
        TimeBomberTargetSees,
        TimeBomberTeammateSees,
        TimeBomberPass,
        TimeBomberPassDistance,
        TimeBomberPassLock,
        TimeBomberMeeting,
        TimeBomberWarnAll,
        TimeBomberShowBombArt,
    }

    /// <summary>会議が始まった時の爆弾: 消える / 会議の後に続きから / 会議の後に爆発</summary>
    private static readonly string[] MeetingModes = { "TimeBomberMeeting.Vanish", "TimeBomberMeeting.Continue", "TimeBomberMeeting.Explode" };
    private const int MeetingVanish = 0, MeetingContinue = 1, MeetingExplode = 2;

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(2.5f, 180f, 2.5f), 25f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionFuse = FloatOptionItem.Create(RoleInfo, OptionName.TimeBomberFuse, new(3f, 120f, 1f), 15f, false)
            .SetValueFormat(OptionFormat.Seconds);
        // 0 = 付けられた人だけ
        OptionRadius = FloatOptionItem.Create(RoleInfo, OptionName.TimeBomberRadius, new(0f, 5f, 0.25f), 1f, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionHitsImpostors = BooleanOptionItem.Create(RoleInfo, OptionName.TimeBomberHitsImpostors, false, false, OptionRadius);
        OptionHitsSelf = BooleanOptionItem.Create(RoleInfo, OptionName.TimeBomberHitsSelf, false, false, OptionRadius);
        OptionBombCount = IntegerOptionItem.Create(RoleInfo, OptionName.TimeBomberBombCount, new(1, 15, 1), 3, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionMaxActive = IntegerOptionItem.Create(RoleInfo, OptionName.TimeBomberMaxActive, new(1, 5, 1), 1, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionDoubleClickKill = BooleanOptionItem.Create(RoleInfo, OptionName.TimeBomberDoubleClickKill, true, false);
        OptionTargetSees = BooleanOptionItem.Create(RoleInfo, OptionName.TimeBomberTargetSees, true, false);
        OptionTeammateSees = BooleanOptionItem.Create(RoleInfo, OptionName.TimeBomberTeammateSees, true, false);
        OptionPass = BooleanOptionItem.Create(RoleInfo, OptionName.TimeBomberPass, false, false);
        OptionPassDistance = FloatOptionItem.Create(RoleInfo, OptionName.TimeBomberPassDistance, new(0.25f, 3f, 0.25f), 0.75f, false, OptionPass)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionPassLock = FloatOptionItem.Create(RoleInfo, OptionName.TimeBomberPassLock, new(0f, 15f, 0.5f), 3f, false, OptionPass)
            .SetValueFormat(OptionFormat.Seconds);
        OptionMeeting = StringOptionItem.Create(RoleInfo, OptionName.TimeBomberMeeting, MeetingModes, MeetingVanish, false);
        // 爆発の直前のこの秒数だけ、全員に「爆発まで N!!」を見せる (0 = 見せない)
        OptionWarnAll = FloatOptionItem.Create(RoleInfo, OptionName.TimeBomberWarnAll, new(0f, 10f, 1f), 3f, false)
            .SetValueFormat(OptionFormat.Seconds);
        // 爆弾を付けた時 (爆弾魔にだけ)・移った時 (全員) に、爆弾のドット絵を出す
        OptionShowBombArt = BooleanOptionItem.Create(RoleInfo, OptionName.TimeBomberShowBombArt, true, false);
    }

    private int bombsLeft;
    /// <summary>爆弾を持っている人 → 爆発までの残り秒</summary>
    private readonly Dictionary<byte, float> bombs = new();
    /// <summary>爆弾が移った人 → もう移らない残り秒</summary>
    private readonly Dictionary<byte, float> passLock = new();
    /// <summary>名前に出す残り秒 (整数が変わった時だけ表示を直す)</summary>
    private readonly Dictionary<byte, int> shownSeconds = new();

    public override void Add()
    {
        if (OptionDoubleClickKill.GetBool()) Player.AddDoubleTrigger();
    }

    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (!info.CanKill || bombsLeft <= 0) return;
        var (killer, target) = info.AttemptTuple;
        if (OptionDoubleClickKill.GetBool())
            info.DoKill = killer.CheckDoubleTrigger(target, () => Plant(target));
        else
        {
            info.DoKill = false;
            Plant(target);
        }
        info.DoKill &= info.CanKill;
    }

    private void Plant(PlayerControl target)
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || target == null || !target.IsAlive()) return;
        if (bombsLeft <= 0 || bombs.ContainsKey(target.PlayerId) || bombs.Count >= OptionMaxActive.GetInt()) return;
        bombs[target.PlayerId] = OptionFuse.GetFloat();
        bombsLeft--;
        Player.SetKillCooldown();
        if (OptionShowBombArt.GetBool()) TownOfHostL.Core.RoleFx.Bomb(target.transform.position, Player.PlayerId);
        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} が {target.GetNameWithRole().RemoveHtmlTags()} に時限爆弾を付けた (残り {bombsLeft})", nameof(TimeBomber));
        Utils.NotifyRoles(SpecifySeer: Player);
        if (OptionTargetSees.GetBool()) Utils.NotifyRoles(SpecifySeer: target);
    }

    public override void OnFixedUpdate(PlayerControl _)
    {
        if (bombs.Count == 0 || !AmongUsClient.Instance.AmHost || !GameStates.IsInTask || !Player.IsAlive()) return;
        float dt = Time.fixedDeltaTime;
        foreach (var id in passLock.Keys.ToArray())
            if ((passLock[id] -= dt) <= 0f) passLock.Remove(id);

        foreach (var (id, left) in bombs.ToArray())
        {
            var holder = Utils.GetPlayerById(id);
            if (holder == null || !holder.IsAlive())
            {
                bombs.Remove(id);
                shownSeconds.Remove(id);
                continue;
            }
            var remain = left - dt;
            if (remain <= 0f)
            {
                bombs.Remove(id);
                shownSeconds.Remove(id);
                Explode(holder);
                continue;
            }
            bombs[id] = remain;

            // 近づいた人へ移る (移った直後の人はしばらく移さない)
            if (OptionPass.GetBool() && !passLock.ContainsKey(id))
            {
                var dist = OptionPassDistance.GetFloat();
                var next = Main.AllAlivePlayerControls
                    .Where(pc => pc.PlayerId != id && pc.PlayerId != Player.PlayerId && !bombs.ContainsKey(pc.PlayerId))
                    .Select(pc => (pc, d: Vector2.Distance(pc.transform.position, holder.transform.position)))
                    .Where(t => t.d <= dist)
                    .OrderBy(t => t.d)
                    .Select(t => t.pc)
                    .FirstOrDefault();
                if (next != null)
                {
                    bombs.Remove(id);
                    shownSeconds.Remove(id);
                    bombs[next.PlayerId] = remain;
                    passLock[next.PlayerId] = OptionPassLock.GetFloat();
                    if (OptionShowBombArt.GetBool()) TownOfHostL.Core.RoleFx.Bomb(next.transform.position);
                    Logger.Info($"時限爆弾が {holder.GetNameWithRole().RemoveHtmlTags()} から {next.GetNameWithRole().RemoveHtmlTags()} へ移った", nameof(TimeBomber));
                    Utils.NotifyRoles(SpecifySeer: holder);
                    Utils.NotifyRoles(SpecifySeer: next);
                    Utils.NotifyRoles(SpecifySeer: Player);
                    continue;
                }
            }

            int sec = Mathf.CeilToInt(remain);
            if (!shownSeconds.TryGetValue(id, out var shown) || shown != sec)
            {
                shownSeconds[id] = sec;
                // 最後の数秒は全員に見せるので、全員の表示を直す
                if (sec <= OptionWarnAll.GetFloat()) Utils.NotifyRoles(ForceLoop: true);
                else NotifyWatchers(holder);
            }
        }
    }

    /// <summary>残り秒が見える人 (本人・付けられた人・仲間) の表示を直す</summary>
    private void NotifyWatchers(PlayerControl holder)
    {
        Utils.NotifyRoles(SpecifySeer: Player);
        if (OptionTargetSees.GetBool()) Utils.NotifyRoles(SpecifySeer: holder);
        if (OptionTeammateSees.GetBool())
            foreach (var pc in Main.AllAlivePlayerControls)
                if (pc.PlayerId != Player.PlayerId && pc.Is(CustomRoleTypes.Impostor)) Utils.NotifyRoles(SpecifySeer: pc);
    }

    private void Explode(PlayerControl holder)
    {
        var pos = (Vector2)holder.transform.position;
        var radius = OptionRadius.GetFloat();
        DeathBurst.Blast(pos, Mathf.Max(radius, 0.6f));
        Logger.Info($"{holder.GetNameWithRole().RemoveHtmlTags()} の時限爆弾が爆発 (範囲 {radius})", nameof(TimeBomber));
        var victims = new List<PlayerControl> { holder };
        if (radius > 0f)
        {
            foreach (var pc in Main.AllAlivePlayerControls)
            {
                if (pc.PlayerId == holder.PlayerId) continue;
                if (Vector2.Distance(pos, pc.transform.position) > radius) continue;
                if (pc.PlayerId == Player.PlayerId ? !OptionHitsSelf.GetBool()
                    : (SuddenDeath.Active ? Player.IsTeammate(pc) : pc.Is(CustomRoleTypes.Impostor)) && !OptionHitsImpostors.GetBool()) continue;
                victims.Add(pc);
            }
        }
        foreach (var pc in victims)
        {
            if (!pc.IsAlive()) continue;
            if (CustomRoleManager.OnCheckMurder(Player, pc, pc, pc, true, true, 1, deathReason: CustomDeathReason.Bombed))
                RPC.PlaySound(Player.PlayerId, Sounds.KillSound);
        }
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        passLock.Clear();
        shownSeconds.Clear();
        if (OptionMeeting.GetValue() == MeetingVanish) bombs.Clear();
    }

    public override void AfterMeetingTasks()
    {
        if (OptionMeeting.GetValue() != MeetingExplode || bombs.Count == 0) return;
        // 会議の後に、爆弾を持ったままの人がまとめて爆発する (追放された人は除く)
        var ids = new List<byte>();
        foreach (var id in bombs.Keys)
        {
            var pc = Utils.GetPlayerById(id);
            if (pc == null || !pc.IsAlive() || MeetingVoteManager.LastExiledId == id) continue;
            pc.SetRealKiller(Player);
            ids.Add(id);
        }
        bombs.Clear();
        if (ids.Count > 0) MeetingHudPatch.TryAddAfterMeetingDeathPlayers(CustomDeathReason.Bombed, ids.ToArray());
    }

    private static string Badge(float left) => $"<color=#ff5a3c>◆{Mathf.CeilToInt(left)}</color>";

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !bombs.TryGetValue(seen.PlayerId, out var left)) return "";
        return Badge(left);
    }

    /// <summary>仲間のインポスターにも、爆弾を持った人の残り秒を見せる</summary>
    private string GetMarkOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting)
    {
        seen ??= seer;
        if (isForMeeting || !OptionTeammateSees.GetBool() || seer == null || Is(seer) || !seer.Is(CustomRoleTypes.Impostor)) return "";
        return bombs.TryGetValue(seen.PlayerId, out var left) ? Badge(left) : "";
    }

    /// <summary>付けられた人の名前の下に、爆発までの残り秒を出す</summary>
    /// 最後の数秒 (設定) は、ほかの人にも爆弾を持った人の名前の下に「爆発まで N!!」を見せる。秒ごとに赤と白で点滅させる
    private string GetLowerTextOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting, bool isForHud)
    {
        seen ??= seer;
        if (isForMeeting || seer == null || seen == null || !bombs.TryGetValue(seen.PlayerId, out var left)) return "";
        int sec = Mathf.CeilToInt(left);
        var color = sec % 2 == 0 ? "#ffffff" : "#ff5a3c";
        string text;
        if (seen.PlayerId == seer.PlayerId && OptionTargetSees.GetBool()) text = string.Format(GetString("TimeBomberCarrying"), sec);
        else if (sec <= OptionWarnAll.GetFloat()) text = string.Format(GetString("TimeBomberWarnAllText"), sec);
        else return "";
        return isForHud ? $"<color={color}>{text}</color>" : $"<size=60%><color={color}>{text}</color></size>";
    }

    public override int? UsesRemaining => bombsLeft;
    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(bombsLeft > 0 ? Palette.ImpostorRed : Color.gray, $"({bombsLeft})");
}
