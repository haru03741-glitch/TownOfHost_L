using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Madmate;

// マッド催眠術師: キルボタンで催眠をかける (キルはできない)。設定で、会議で自分に投票してかける形にもできる。かけられた人の票は、会議で自分と同じ所へ入る。
// 票の移しと知らせは Hypnosis が持つ (ナイス催眠術師と共通)。
public sealed class MadHypnotist : RoleBase, IKiller, IKillFlashSeeable, IDeathReasonSeeable
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadHypnotist),
            player => new MadHypnotist(player),
            CustomRoles.MadHypnotist,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.MadL + 700,
            SetupOptionItem,
            "mhy",
            "#ff1919",
            isDesyncImpostor: true,
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );

    public MadHypnotist(PlayerControl player)
    : base(RoleInfo, player)
    {
        usesLeft = settings.Uses;
    }

    private static Hypnosis.Settings settings;
    private static OptionItem OptionCanVent;

    private static void SetupOptionItem()
    {
        settings = new(RoleInfo, tellDefault: false);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        Options.SetUpAddOnOptions(RoleInfo.RoleName, RoleInfo.Tab);
    }

    private int usesLeft;
    private bool CanCast => Player.IsAlive() && usesLeft > 0 && Hypnosis.CastCount(Player.PlayerId) < settings.PerTurn;

    public override void OnDestroy() => Hypnosis.Release(Player.PlayerId);

    public bool CheckKillFlash(MurderInfo info) => Options.MadmateCanSeeKillFlash.GetBool();
    public bool CheckSeeDeathReason(PlayerControl seen) => Options.MadmateCanSeeDeathReason.GetBool();
    public override CustomRoles TellResults(PlayerControl player) => Options.MadTellOpt();

    public float CalculateKillCooldown() => settings.Cooldown;
    public bool CanUseKillButton() => CanCast && settings.InTask;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => OptionCanVent.GetBool();
    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("HypnotistButtonText");
        return true;
    }

    // キルボタンは催眠をかけるだけ
    public bool OnCheckMurderBeforeGuards(MurderInfo info)
    {
        var target = info.AttemptTarget;
        if (!CanUseKillButton() || !Hypnosis.CanTarget(target.PlayerId, Player.PlayerId, settings)) return false;
        usesLeft--;
        Hypnosis.Cast(Player, target, nameof(MadHypnotist));
        Player.SetKillCooldown();
        Utils.NotifyRoles(SpecifySeer: Player);
        return false;
    }

    // ---- 会議で自分に投票してかける ----
    private bool CanCastInMeeting => settings.InMeeting && CanCast && SelfVoteManager.Canuseability();
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !CanCastInMeeting) return true;
        if (Hypnosis.TryCastByVote(Player, votedForId, nameof(MadHypnotist), settings, Title, out var voteCounts))
        {
            usesLeft--;
            Utils.NotifyRoles(SpecifySeer: Player, ForceLoop: true);
        }
        return voteCounts;
    }

    private static string Title => Utils.ColorString(RoleInfo.RoleColor, GetString("HypnotistTitle"));

    public override void OnStartMeeting()
    {
        if (Player.IsAlive() && settings.TellTarget) Hypnosis.TellTargets(Player.PlayerId, Title);
    }

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        return Is(seer) && Hypnosis.IsUnder(seen.PlayerId, Player.PlayerId) ? Utils.ColorString(RoleInfo.RoleColor, "◎") : "";
    }

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!isForMeeting || !Is(seer) || !Is(seen) || !Player.IsAlive()) return "";
        var text = CanCastInMeeting ? GetString("HypnotistSelfVoteSuffix") : "";
        if (Hypnosis.HasActive(Player.PlayerId)) text += (text == "" ? "" : "\n") + GetString("HypnotistSuffix");
        return text == "" ? "" : text.Color(RoleInfo.RoleColor);
    }

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(CanCast ? RoleInfo.RoleColor : Color.gray, $"({usesLeft})");

    public override int? UsesRemaining => usesLeft;
    public override bool UsesOnKillButton => settings.InTask;
    public override bool StealOneUse()
    {
        if (usesLeft <= 0) return false;
        usesLeft--;
        return true;
    }
}
