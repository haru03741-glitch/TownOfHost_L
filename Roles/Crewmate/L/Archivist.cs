using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

// 記録係: 死体を自分で通報すると、その人が死ぬ前の数秒間にそばにいた人の数が、会議の始めに自分にだけ分かる。名前は分からない。
// 数えるのは死んだ人以外で、その時に生きていた人 (キルした人も入る)。ホストが 0.25 秒おきに全員の位置を覚えて数える。
public sealed class Archivist : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Archivist),
            player => new Archivist(player),
            CustomRoles.Archivist,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewL + 600,
            SetupOptionItem,
            "arv",
            "#b08a5a"
        );

    public Archivist(PlayerControl player)
    : base(RoleInfo, player)
    {
        seconds = OptionSeconds.GetFloat();
        range = OptionRange.GetFloat();
    }

    private static OptionItem OptionSeconds;
    private static OptionItem OptionRange;
    private enum OptionName
    {
        ArchivistSeconds,
        ArchivistRange,
    }

    private static float seconds;
    private static float range;

    private const float SampleGap = 0.25f;
    private float sampleTimer;
    // 覚えた位置 (時刻と、生きていた人の位置)
    private readonly Queue<(float time, Dictionary<byte, Vector2> pos)> history = new();
    // 死んだ人ごとの、そばにいた人の数
    private readonly Dictionary<byte, int> nearby = new();
    private (byte victim, int count)? pending;

    private static void SetupOptionItem()
    {
        OptionSeconds = FloatOptionItem.Create(RoleInfo, OptionName.ArchivistSeconds, new(2.5f, 30f, 2.5f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionRange = FloatOptionItem.Create(RoleInfo, OptionName.ArchivistRange, new(1f, 5f, 0.25f), 2.5f, false);
    }

    public override void OnFixedUpdate(PlayerControl _)
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInTask || GameStates.IsMeeting || GameStates.Intro) return;
        sampleTimer -= Time.fixedDeltaTime;
        if (sampleTimer > 0f) return;
        sampleTimer = SampleGap;
        var now = Time.time;
        var snap = new Dictionary<byte, Vector2>();
        foreach (var pc in Main.AllAlivePlayerControls) snap[pc.PlayerId] = pc.GetTruePosition();
        history.Enqueue((now, snap));
        while (history.Count > 0 && now - history.Peek().time > seconds + 1f) history.Dequeue();
    }

    public override void OnPlayerDead(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || player == null || Is(player) || GameStates.IsMeeting) return;
        var now = Time.time;
        var seen = new HashSet<byte>();
        foreach (var (time, pos) in history)
        {
            if (now - time > seconds) continue;
            if (!pos.TryGetValue(player.PlayerId, out var at)) continue;
            foreach (var (id, p) in pos)
                if (id != player.PlayerId && Vector2.Distance(at, p) <= range) seen.Add(id);
        }
        nearby[player.PlayerId] = seen.Count;
        Logger.Info($"{player.GetNameWithRole()} のそばにいた人: {seen.Count} 人", nameof(Archivist));
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        pending = null;
        if (!Is(reporter) || target == null || !Player.IsAlive()) return;
        if (nearby.TryGetValue(target.PlayerId, out var count)) pending = (target.PlayerId, count);
    }

    public override void OnStartMeeting()
    {
        if (!AmongUsClient.Instance.AmHost || pending is not (byte victim, int count)) return;
        pending = null;
        var name = Utils.GetPlayerById(victim) is PlayerControl v ? v.ColoredName() : "?";
        RoleHooks.MeetingStartMessages.Add((Player.PlayerId, string.Format(GetString("ArchivistResult"), name, seconds, count),
            Utils.ColorString(RoleInfo.RoleColor, GetString("Archivist"))));
    }
}
