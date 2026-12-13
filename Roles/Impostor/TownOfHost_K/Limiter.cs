using System;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

/// <summary>
/// リミッター。決めた日数・時間・キル数のどれかに届くと「限界」になり、次のキルボタンで周りを巻き込んで自爆する。
/// 限界のまま会議が開かれると (設定で切れる) その場で爆発して死ぬ。ラストインポスターにはならない。
/// </summary>
public sealed class Limiter : RoleBase, IImpostor
{
    // 役職の元: TownOfHost_K (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Limiter),
            player => new Limiter(player),
            CustomRoles.Limiter,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 5200,
            SetupOptionItem,
            "Lm",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );
    public Limiter(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        LimiterTurnLimit = OptionLimiterTurnLimit.GetInt();
        blastrange = Optionblastrange.GetFloat();
        KillCooldown = OptionKillCooldown.GetFloat();
        LimitTimer = OptionLimitTimer.GetFloat() != 0;
        Timer = 0;
        killcount = 0;
    }

    static OptionItem OptionLimiterTurnLimit;
    static OptionItem OptionLastTurnKillcool;
    static OptionItem Optionblastrange;
    static OptionItem OptionKillCooldown;
    static OptionItem OptionLimitTimer;
    static OptionItem OptionLimitKill;
    static OptionItem OptionLimitMeeting;
    enum OptionName
    {
        LimiterTurnLimit,
        LimiterLastTurnKillCool,
        LimiterTimeLimit,
        LimiterKillLimit,
        LimiterLimitMeeting,
        LimiterBlastRange,
    }
    static bool LimitTimer;
    static int LimiterTurnLimit;
    static float blastrange;
    static float KillCooldown;
    bool Limit;
    float Timer;
    int killcount;
    int lastDay = -1;

    public bool CanBeLastImpostor => false;

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 25f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionLastTurnKillcool = FloatOptionItem.Create(RoleInfo, OptionName.LimiterLastTurnKillCool, new(0f, 180f, 0.5f), 25f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionLimitMeeting = BooleanOptionItem.Create(RoleInfo, OptionName.LimiterLimitMeeting, false, false);
        OptionLimiterTurnLimit = IntegerOptionItem.Create(RoleInfo, OptionName.LimiterTurnLimit, new(0, 15, 1), 3, false)
            .SetZeroNotation(OptionZeroNotation.Off).SetValueFormat(OptionFormat.day);
        OptionLimitTimer = FloatOptionItem.Create(RoleInfo, OptionName.LimiterTimeLimit, new(0, 300, 5), 180, false)
            .SetZeroNotation(OptionZeroNotation.Infinity).SetValueFormat(OptionFormat.Seconds);
        OptionLimitKill = IntegerOptionItem.Create(RoleInfo, OptionName.LimiterKillLimit, new(0, 15, 1), 4, false)
            .SetZeroNotation(OptionZeroNotation.Off);
        Optionblastrange = FloatOptionItem.Create(RoleInfo, OptionName.LimiterBlastRange, new(0.5f, 20f, 0.5f), 5f, false);
    }
    public float CalculateKillCooldown() => KillCooldown;

    void ReachLimit(string why, float delay)
    {
        if (Limit) return;
        Limit = true;
        Logger.Info($"{Player.GetNameWithRole()} が限界 ({why})", nameof(Limiter));
        if (!AmongUsClient.Instance.AmHost) return;
        _ = After(() =>
        {
            if (!Player.IsAlive()) return;
            Player.SetKillCooldown(OptionLastTurnKillcool.GetFloat());
            Utils.NotifyRoles(SpecifySeer: Player);
        }, delay, "Limiter Limit");
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (GameStates.Intro || GameStates.CalledMeeting || !GameStates.IsInTask) return;
        if (Limit || !player.IsAlive() || !LimitTimer) return;

        Timer += Time.fixedDeltaTime;
        if (Timer > OptionLimitTimer.GetFloat()) ReachLimit("時間", 0.3f);
    }

    // 限界の時のキルボタンは爆発 (押した相手の守りは使わせず、範囲の全員を巻き込む)
    public bool OnCheckMurderBeforeGuards(MurderInfo info)
    {
        if (!Limit) return true;
        Explode();
        return false;
    }
    void Explode()
    {
        var center = Player.GetTruePosition();
        TownOfHostL.Modules.DeathBurst.Blast(Player.transform.position, blastrange);
        foreach (var target in Main.AllAlivePlayerControls.ToArray())
        {
            if (target.PlayerId == Player.PlayerId) continue;
            if (Vector2.Distance(center, target.GetTruePosition()) > blastrange) continue;
            // インポスター同士のキルはキルの判定で無効になるので、巻き込む仲間は直に死なせる
            if (target.GetCustomRole().IsImpostor() && !target.GetCustomRole().IsLoneImpostor())
            {
                PlayerState.GetByPlayerId(target.PlayerId).DeathReason = CustomDeathReason.Bombed;
                target.SetRealKiller(Player);
                Kill.Force(target, target);
            }
            else Kill.Attempt(Player, target, realKiller: Player, deathReason: CustomDeathReason.Bombed, killPower: 10);
        }
        MyState.DeathReason = CustomDeathReason.Bombed;
        Player.SetRealKiller(Player);
        Kill.Suicide(Player);
        Utils.AddGameLog("Limiter", string.Format(GetString("LimiterExplodeLog"), Player.ColoredName()));
    }

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        var (killer, _) = info.AppearanceTuple;
        if (killer.PlayerId != Player.PlayerId || Limit || !Player.IsAlive()) return;
        if (OptionLimitKill.GetInt() == 0) return;
        killcount++;
        if (OptionLimitKill.GetInt() <= killcount) ReachLimit("キル数", 0.3f);
    }
    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("LimiterExplodeButton");
        return Limit;
    }

    public override void AfterMeetingTasks()
    {
        if (!MeetingStates.OncePerDay(ref lastDay)) return;
        if (LimiterTurnLimit == 0 || Limit) return;
        if (LimiterTurnLimit <= MeetingStates.Day && Player.IsAlive()) ReachLimit("日数", 5f);
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seen != seer || seer != Player || isForMeeting) return "";
        return Limit && Player.IsAlive() ? Utils.ColorString(Color.red, GetString("LimiterBom")) : "";
    }
    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (seen != seer || seer != Player || !isForMeeting || !Player.IsAlive()) return "";
        if (Limit) return $"<size=60%>{Utils.ColorString(Color.red, GetString("LimiterBom"))}</size>";

        var text = "";
        if (LimitTimer)
        {
            int rest = (int)(OptionLimitTimer.GetFloat() - (int)Math.Round(Timer));
            text += $"(Ⓣ{rest}s)";
        }
        if (LimiterTurnLimit != 0) text += $"(Ⓓ{MeetingStates.Day}/{LimiterTurnLimit})";
        if (OptionLimitKill.GetInt() != 0) text += $"(Ⓚ{killcount}/{OptionLimitKill.GetInt()})";
        return text == "" ? "" : $"<size=60%>{Utils.ColorString(new Color32(255, 140, 0, 255), text)}</size>";
    }
    // 限界のまま会議になると、その場で爆発して死ぬ (設定で切れる)
    public override void OnReportDeadBody(PlayerControl repo, NetworkedPlayerInfo target)
    {
        if (OptionLimitMeeting.GetBool() || !Limit || !Player.IsAlive()) return;
        MyState.DeathReason = CustomDeathReason.Bombed;
        Player.SetRealKiller(Player);
        Player.RpcExileV3(CustomDeathReason.Bombed);
    }
}
