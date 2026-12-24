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
        // 斬った時の演出は名前の下の行に出す (ダミーを使わない)。演出の間だけ、全員の画面の他人の名前を組み直す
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
        // 使い切った後は押せるボタンを残さない (1 試合に 1 回)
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

        // 戻しは予算で取りやめない (取りやめると斬った先に取り残される)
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
        // 必殺技は 1 試合に 1 回。使った後は案内を出さない
        if (!CanUse) return "";

        if (HidesUsage(isForHud)) return "";
        if (isForHud) return GetString("SamuraiLowerText");
        return $"<size=50%>{GetString("SamuraiLowerText")}</size>";
    }

    // ---- 斬った時の演出 (名前の下の行) ----
    // 白い一閃 → 赤い「斬」と太刀筋 → 薄れる → 消す。名前の書き換えは消す分を入れて 4 回だけ
    // 演出の中のサムライ (番号 → 今のコマ・左向きか)。コマ -1 は「消した名前を送る間」で、送り終えたら外す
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
        // 途中で死ぬと消すコマ (-1) が走らないので、死んでいたらここで外して名前を戻す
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

    // 体の前に出すため、見える部分と同じ幅の透明な字を反対側に置く (名前は真ん中そろえなので、見える部分が体の前にずれる)
    static string Front(string visible, string pad, bool left)
        => left ? visible + "<alpha=#00>" + pad + "<alpha=#FF>" : "<alpha=#00>" + pad + "<alpha=#FF>" + visible;

    // 太刀筋は、ふちの無いフォントの丸 (•) を横に引き伸ばした、両端が細くなる線。文字は「斬」。体の高さまで下げて重ねる
    static string SlashArt(int frame, bool left)
    {
        // thickness は線の太さ、length は長さ (マス)。文字の大きさ 1 の 1em は 0.07 マス、丸は 0.26em で真ん中は 0.276em 上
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
            // 抜いた瞬間の白い一閃 (細く・短く)
            0 => new[] { Streak(0.06f, 1.2f, "#FFF") },
            // 赤い太刀筋に白い芯を重ね、前に大きな「斬」
            1 => new[] { Streak(0.13f, 1.7f, "#F22"), Streak(0.05f, 1.6f, "#FFF"), Kanji(7f, -0.85f, "#D00000") },
            _ => new[] { Streak(0.11f, 1.7f, "#F225"), Kanji(7f, -0.85f, "#D0000080") },
        };
        // 名前は、字の行の並び (行の数・最後の行の大きさ) で上下の真ん中に置かれる。絵の行を足すと名前が動き、役職名などと重なるので、
        // ごく小さい透明な行の後で行の高さを 0 にして絵を同じ高さに重ね、最後も小さい透明な行で閉じる (名前はほとんど動かない)
        return "<size=0.1><alpha=#00>.<alpha=#FF></size><line-height=0>\n"
            + string.Join("\n", layers)
            + "\n<size=1><alpha=#00>.<alpha=#FF></size></line-height>";
    }

    public override string GetAbilityButtonText() => GetString("SamuraiAbilityButtonText");

    public void OnCheckMurderAsKiller(MurderInfo info)
    {
    }

}
