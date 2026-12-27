using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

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

    private static readonly string[] MeetingModes = { "TimeBomberMeeting.Vanish", "TimeBomberMeeting.Continue", "TimeBomberMeeting.Explode" };
    private const int MeetingVanish = 0, MeetingContinue = 1, MeetingExplode = 2;

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(2.5f, 180f, 2.5f), 25f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionFuse = FloatOptionItem.Create(RoleInfo, OptionName.TimeBomberFuse, new(3f, 120f, 1f), 15f, false)
            .SetValueFormat(OptionFormat.Seconds);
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
        OptionWarnAll = FloatOptionItem.Create(RoleInfo, OptionName.TimeBomberWarnAll, new(0f, 10f, 1f), 3f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionShowBombArt = BooleanOptionItem.Create(RoleInfo, OptionName.TimeBomberShowBombArt, true, false);
    }

    private int bombsLeft;
    private readonly Dictionary<byte, float> bombs = new();
    private readonly Dictionary<byte, float> passLock = new();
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
                if (sec <= OptionWarnAll.GetFloat()) Utils.NotifyRoles(ForceLoop: true);
                else NotifyWatchers(holder);
            }
        }
    }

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

    private string GetMarkOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting)
    {
        seen ??= seer;
        if (isForMeeting || !OptionTeammateSees.GetBool() || seer == null || Is(seer) || !seer.Is(CustomRoleTypes.Impostor)) return "";
        return bombs.TryGetValue(seen.PlayerId, out var left) ? Badge(left) : "";
    }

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
