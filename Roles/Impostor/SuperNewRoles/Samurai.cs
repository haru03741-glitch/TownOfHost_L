using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

public sealed class Samurai : RoleBase, IImpostor, IUsePhantomButton
{
    // 役職の元: SuperNewRoles (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Samurai),
            player => new Samurai(player),
            CustomRoles.Samurai,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 66000,
            SetupOptionItem,
            "sam",
            "#ff1919",
            introSound: () => GetIntroSound(RoleTypes.Shapeshifter)
        );

    static OptionItem OptionKillCooldown;
    static OptionItem OptionAbilityCooldown;
    static OptionItem OptionCanVent;
    static OptionItem OptionCanSabotage;
    static OptionItem OptionSlashRange;

    static float KillCooldown => OptionKillCooldown?.GetFloat() ?? 30f;
    static float AbilityCooldown => OptionAbilityCooldown?.GetFloat() ?? 30f;
    static bool CanVent => OptionCanVent?.GetBool() ?? true;
    static bool CanSabotage => OptionCanSabotage?.GetBool() ?? true;
    static float SlashRange => OptionSlashRange?.GetFloat() ?? 2f;

    enum OptionName
    {
        SamuraiSlashRange
    }

    public Samurai(PlayerControl player)
        : base(RoleInfo, player)
    {
        CanUse = true;
        Holdings.Subscribe(CustomRoleManager.SuffixOthers, SlashSuffix);
        Holdings.Subscribe(CustomRoleManager.EveryoneNeedsSeenNamesOthers, AnySlashing);
    }

    static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0, 180, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionAbilityCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0, 180, 0.5f), 25f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
        OptionCanSabotage = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanUseSabotage, true, false);
        OptionSlashRange = FloatOptionItem.Create(RoleInfo, OptionName.SamuraiSlashRange, new(0.5f, 6f, 0.25f), 2f, false)
            .SetValueFormat(OptionFormat.Multiplier);
    }

    public float CalculateKillCooldown() => KillCooldown;
    public bool CanUseSabotageButton() => CanSabotage;
    public bool CanUseImpostorVentButton() => CanVent;

    bool CanUse;
    public override bool CanClickUseVentButton => CanVent;
    public override bool OnEnterVent(PlayerPhysics physics, int ventId) => CanVent;
    public override bool CanVentMoving(PlayerPhysics physics, int ventId) => CanVent;

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = CanUse ? AbilityCooldown : 200f;
    }

    bool IUsePhantomButton.IsPhantomRole => CanUse;
    bool IUsePhantomButton.IsresetAfterKill => false;

    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        ResetCooldown = false;

        if (!AmongUsClient.Instance.AmHost) return;
        if (!Player.IsAlive()) return;

        if (CanUse)
        {
            var killedCount = KillTargetsInFront();
            if (killedCount <= 0) return;

            CanUse = false;
            Player.MarkDirtySettings();

            Utils.NotifyRoles(SpecifySeer: Player);
        }
    }

    int KillTargetsInFront()
    {
        var origin = (Vector2)Player.transform.position;
        var forward = Player.cosmetics.FlipX ? Vector2.left : Vector2.right;

        var targets =
            Main.AllAlivePlayerControls
                .Where(target => target != null && target.PlayerId != Player.PlayerId)
                .Where(target => IsTargetInSlashArea(target, origin, forward))
                .OrderBy(target => Vector2.Distance(origin, target.GetTruePosition()))
                .ToList();

        if (targets.Count == 0) return 0;

        var killCount = 0;
        foreach (var target in targets)
        {
            if (!target.IsAlive()) continue;
            if (SuddenDeath.Active ? Player.IsTeammate(target) : target.GetCustomRole().IsImpostor()) continue;
            if (CustomRoleManager.OnCheckMurder(Player, target, target, target, true, true, 1, CustomDeathReason.Kill))
            {
                killCount++;
            }
        }

        if (killCount > 0)
        {
            ForceResetKillCooldown();
            RestorePositionWithoutWarp(origin);
            PlaySlash(forward.x < 0f);
        }

        return killCount;
    }

    void RestorePositionWithoutWarp(Vector2 origin)
    {
        if (!Player.IsAlive()) return;

        Player.RpcSnapTo(origin, force: true);
        _ = After(() =>
        {
            Player.RpcSnapTo(origin);
        }, 0.12f, "SamuraiRestorePosition", LateTaskUntil.Death);
    }

    void ForceResetKillCooldown()
    {
        if (!Player.IsAlive()) return;

        Player.ResetKillCooldown();
        Player.SyncSettings();
        Player.RpcResetAbilityCooldown(sync: true);

        _ = After(() =>
        {
            Player.ResetKillCooldown();
            Player.SyncSettings();
            Player.RpcResetAbilityCooldown(sync: true);
        }, 0.15f, "SamuraiForceResetKillCooldown", LateTaskUntil.Death);
    }

    bool IsTargetInSlashArea(PlayerControl target, Vector2 origin, Vector2 forward)
    {
        var offset = target.GetTruePosition() - origin;
        var distance = offset.magnitude;
        if (distance <= 0.01f || distance > SlashRange) return false;

        var forwardDot = Vector2.Dot(offset.normalized, forward);
        return forwardDot >= 0.35f;
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting) return "";
        if (seer.PlayerId != Player.PlayerId || seen.PlayerId != Player.PlayerId || !Player.IsAlive()) return "";
        if (!CanUse) return "";

        if (HidesUsage(isForHud)) return "";
        if (isForHud) return GetString("SamuraiLowerText");
        return $"<size=50%>{GetString("SamuraiLowerText")}</size>";
    }

    static readonly Dictionary<byte, (int frame, bool left)> slashing = new();
    static readonly float[] FrameAt = { 0f, 0.12f, 0.4f, 0.75f };
    const float ForgetAfter = 0.4f;

    static bool AnySlashing() => slashing.Count > 0;

    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void ClearSlashing() => slashing.Clear();

    internal void PlaySlash(bool left)
    {
        var id = Player.PlayerId;
        for (int i = 0; i < FrameAt.Length; i++)
        {
            int frame = i < FrameAt.Length - 1 ? i : -1;
            void Show()
            {
                slashing[id] = (frame, left);
                Utils.NotifyRoles();
            }
            if (i == 0) Show();
            else _ = After(Show, FrameAt[i], "SamuraiSlashFx", LateTaskUntil.Death);
        }
        _ = After(() =>
        {
            if (!slashing.TryGetValue(id, out var s)) return;
            if (s.frame < 0) slashing.Remove(id);
            else if (!Player.IsAlive())
            {
                slashing.Remove(id);
                Utils.NotifyRoles();
            }
        }, FrameAt[^1] + ForgetAfter, "SamuraiSlashFxEnd");
    }

    static string SlashSuffix(PlayerControl seer, PlayerControl seen, bool isForMeeting)
    {
        seen ??= seer;
        if (isForMeeting || seen == null || !slashing.TryGetValue(seen.PlayerId, out var s) || s.frame < 0) return "";
        return SlashArt(s.frame, s.left);
    }

    static string Front(string visible, string pad, bool left)
        => left ? visible + "<alpha=#00>" + pad + "<alpha=#FF>" : "<alpha=#00>" + pad + "<alpha=#FF>" + visible;

    static string SlashArt(int frame, bool left)
    {
        string Streak(float thickness, float length, string color)
        {
            float size = thickness / 0.26f / 0.07f;
            string dot = FormattableString.Invariant($"<{color}>•"), pad = "•";
            return FormattableString.Invariant($"<font=\"Barlow-Bold SDF\"><size={size:0.#}><voffset={-0.64f / (size * 0.07f) - 0.276f:0.##}em><scale={length / thickness:0.#}>")
                + Front(dot, pad, left) + "</scale></voffset></size></font>";
        }
        string Kanji(float size, float drop, string color)
            => $"<size={size}><voffset={drop}em>" + Front($"<color={color}>斬</color>", "斬", left) + "</voffset></size>";
        var layers = frame switch
        {
            0 => new[] { Streak(0.06f, 1.2f, "#FFF") },
            1 => new[] { Streak(0.13f, 1.7f, "#F22"), Streak(0.05f, 1.6f, "#FFF"), Kanji(7f, -0.85f, "#D00000") },
            _ => new[] { Streak(0.11f, 1.7f, "#F225"), Kanji(7f, -0.85f, "#D0000080") },
        };
        return "<size=0.1><alpha=#00>.<alpha=#FF></size><line-height=0>\n"
            + string.Join("\n", layers)
            + "\n<size=1><alpha=#00>.<alpha=#FF></size></line-height>";
    }

    public override string GetAbilityButtonText() => GetString("SamuraiAbilityButtonText");

}
