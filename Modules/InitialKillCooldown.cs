using System.Collections.Generic;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// 役職ごとの、試合の始まりだけのキルクール。0 (OFF) なら「初期スポーン時のクールダウン修正」に従う。
/// </summary>
/// <remarks>設定の項目は TownOfHost-hamo が元。</remarks>
public static class InitialKillCooldown
{
    private static readonly Dictionary<CustomRoles, OptionItem> OptionOf = new();
    /// <summary>設定を作り直す前に、前の設定を忘れる</summary>
    public static void Forget() => OptionOf.Clear();

    public static void CreateOption(SimpleRoleInfo info)
    {
        if (info?.ClassType == null || !typeof(IKiller).IsAssignableFrom(info.ClassType)) return;
        if (OptionOf.ContainsKey(info.RoleName) || !Options.CustomRoleSpawnChances.TryGetValue(info.RoleName, out var spawn)) return;
        OptionOf[info.RoleName] = FloatOptionItem.Create("InitialKillCooldown", new(0f, 180f, 0.5f), 0f, info.Tab, false)
            .SetParent(spawn)
            .SetZeroNotation(OptionZeroNotation.Off)
            .SetValueFormat(OptionFormat.Seconds);
    }

    private static float Of(PlayerControl pc) => OptionOf.TryGetValue(pc.GetCustomRole(), out var option) ? option.GetFloat() : 0f;

    /// <summary>試合の始まりのキルクールを始める (イントロの後か、エアシップで湧いた時)。直す必要が無ければ何もしない</summary>
    /// <param name="elapsed">湧いてからもう過ぎた秒数 (その分を引く)</param>
    public static void Start(PlayerControl pc, float elapsed = 0f, Hazel.SendOption channel = Hazel.SendOption.Reliable)
    {
        if (pc == null) return;
        float own = Of(pc);
        if (own <= 0f)
        {
            if (Options.FixFirstKillCooldown.GetBool()) pc.SetKillCooldown(Main.AllPlayerKillCooldown[pc.PlayerId] - elapsed, channel: channel);
            return;
        }
        float time = Mathf.Max(own - elapsed, 0.1f);
        (pc.GetRoleClass() as IKiller)?.OnInitialKillCooldown(time);
        pc.SetKillCooldown(time, channel: channel);
        // 数え直しの後で覚える (SetKillCooldown が消すので)
        if (PlayerState.GetByPlayerId(pc.PlayerId) is { } state) state.FirstKillCooldown = time;
    }
}
