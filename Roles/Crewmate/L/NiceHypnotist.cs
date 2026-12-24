using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

// ナイス催眠術師: ペットを撫でて、タスクモードと催眠モードを切り替える (シェリフと同じ)。催眠モードではキルボタンで催眠をかける (キルはできない)。
// 設定で、会議で自分に投票してかける形にもできる。かけられた人の票は、会議で自分と同じ所へ入る。
// 票の移しと知らせは Hypnosis が持つ (マッド催眠術師と共通)。
public sealed class NiceHypnotist : RoleBase, IKiller, IUsePetButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(NiceHypnotist),
            player => new NiceHypnotist(player),
            CustomRoles.NiceHypnotist,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewL + 1500,
            SetupOptionItem,
            "nhy",
            "#a98bff",
            isDesyncImpostor: true,
            introSound: () => GetIntroSound(RoleTypes.Crewmate)
        );

    public NiceHypnotist(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.True)
    {
        cooldown = new(this);
        usesLeft = settings.Uses;
    }

    private static Hypnosis.Settings settings;
    private static OptionItem OptionTasks;
    private enum OptionName { HypnotistTasks }

    private static void SetupOptionItem()
    {
        settings = new(RoleInfo, tellDefault: true);
        OptionTasks = IntegerOptionItem.Create(RoleInfo, OptionName.HypnotistTasks, new(0, 20, 1), 0, false)
            .SetValueFormat(OptionFormat.Pieces)
            .SetZeroNotation(OptionZeroNotation.Hyphen);
    }

    // タスクモード (本人の画面でクルー・タスクができる) か、催眠モード (本人の画面でインポスター・キルボタンで催眠をかける) か
    private bool taskMode = true;
    // 催眠のクール。タスクモードの間も減る (数え方だけを借りる)
    private readonly PetKill cooldown;
    private readonly RoleView.KillerMask killerMask = new();
    private int usesLeft;

    private bool Awake => IsTaskFinished || MyTaskState.CompletedTasksCount >= OptionTasks.GetInt();
    private bool CanCast => Player.IsAlive() && Awake && usesLeft > 0 && Hypnosis.CastCount(Player.PlayerId) < settings.PerTurn;

    public override void Add()
    {
        taskMode = true;
        killerMask.Clear();
        cooldown.Restart(settings.Cooldown);
    }
    public override void OnDestroy() => Hypnosis.Release(Player.PlayerId);
    public override void OnFixedUpdate(PlayerControl player) => cooldown.Tick();

    public override RoleTypes? CurrentSelfRole => taskMode ? RoleTypes.Crewmate : RoleTypes.Impostor;
    // 会議の始めにタスクモードへ戻している
    public override RoleTypes? AfterMeetingRole => CurrentSelfRole;
    bool IKiller.GhostDoesTasks => true;
    public override bool CanTask() => (taskMode || !Player.IsAlive()) && base.CanTask();

    public float CalculateKillCooldown() => CanUseKillButton() ? settings.Cooldown : 0f;
    public bool CanUseKillButton() => CanCast && !taskMode;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;
    public override void ApplyGameOptions(IGameOptions opt) => opt.SetVision(false);
    public void OnInitialKillCooldown(float seconds) => cooldown.Restart(seconds);
    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("HypnotistButtonText");
        return true;
    }

    // ---- ペットでモードを切り替える ----
    // 会議でだけかける設定の時は、切り替えずにずっとタスクモード
    bool IUsePetButton.UsesPet => settings.InTask;
    string IUsePetButton.PetButtonText => GetString("PetButtonSwitchMode");
    void IUsePetButton.OnPet()
    {
        // もうかけられない時は、催眠モードへは入れない (タスクモードへは戻れる)
        if (!Player.IsAlive() || !settings.InTask || (taskMode && !CanCast)) return;
        if (!killerMask.TryToggle()) return;
        SwitchMode(!taskMode);
        Logger.Info($"{Player.GetNameWithRole()} : {(taskMode ? "タスクモード" : "催眠モード")}へ切り替え", nameof(NiceHypnotist));
    }

    private void SwitchMode(bool toTaskMode)
    {
        taskMode = toTaskMode;
        if (!Player.IsAlive()) return;
        // 催眠モードの間は本人の画面で本人がインポスターになるので、本人の画面でキル系の役職に見える人を科学者に見せる
        if (!toTaskMode) killerMask.Hide(Player, includeHost: true);
        RoleView.SendIfChanged(Player, Player, toTaskMode ? RoleTypes.Crewmate : RoleTypes.Impostor);
        if (toTaskMode) killerMask.Restore(Player);
        Player.ResetKillCooldown();
        Player.MarkDirtySettings();
        if (!toTaskMode)
        {
            // 役職が客に届いてから、残りのクールをキルボタンへ入れる
            _ = After(() =>
            {
                if (!taskMode && Player.IsAlive()) Player.SetKillCooldown(Mathf.Max(cooldown.Seconds, 0.1f), ForceProtect: true);
            }, 0.15f, "NiceHypnotist.ModeCooldown", LateTaskUntil.Death);
        }
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    // キルボタンは催眠をかけるだけ。かけたらタスクモードへ戻る
    public bool OnCheckMurderBeforeGuards(MurderInfo info)
    {
        if (!Is(info.AttemptKiller) || info.IsSuicide) return true;
        var target = info.AttemptTarget;
        if (taskMode || !CanCast || !cooldown.Ready || !Hypnosis.CanTarget(target.PlayerId, Player.PlayerId, settings)) return false;
        usesLeft--;
        cooldown.Restart(settings.Cooldown);
        Hypnosis.Cast(Player, target, nameof(NiceHypnotist));
        RPC.PlaySound(Player.PlayerId, Sounds.TaskComplete);
        taskMode = true;
        _ = After(() => { if (taskMode) SwitchMode(true); }, 0.3f, "NiceHypnotist.BackToTaskMode", LateTaskUntil.Death | LateTaskUntil.Meeting);
        Utils.NotifyRoles(SpecifySeer: Player);
        return false;
    }

    // ---- 会議で自分に投票してかける ----
    private bool CanCastInMeeting => settings.InMeeting && CanCast && SelfVoteManager.Canuseability();
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || !CanCastInMeeting) return true;
        if (Hypnosis.TryCastByVote(Player, votedForId, nameof(NiceHypnotist), settings, Title, out var voteCounts))
        {
            usesLeft--;
            Utils.NotifyRoles(SpecifySeer: Player, ForceLoop: true);
        }
        return voteCounts;
    }

    private static string Title => Utils.ColorString(RoleInfo.RoleColor, GetString("HypnotistTitle"));

    public override void OnStartMeeting()
    {
        taskMode = true;
        if (Player.IsAlive() && settings.TellTarget) Hypnosis.TellTargets(Player.PlayerId, Title);
    }
    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return;
        cooldown.Restart(settings.Cooldown);
        // 暗転対策の身代わりを戻すまでは送らない (先に送ると、客の追放の締めの頭数が崩れて暗転しうる)
        AntiBlackout.RunAfterRevert(() =>
        {
            if (Player.GetRoleClass() == this) SwitchMode(true);
        });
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
    {
        var text = Utils.ColorString(CanCast ? RoleInfo.RoleColor : Color.gray, $"({usesLeft})");
        if (!Awake) text += Utils.ColorString(Color.gray, $"[{MyTaskState.CompletedTasksCount}/{OptionTasks.GetInt()}]");
        if (!Player.IsAlive() || GameStates.IsMeeting || !settings.InTask) return text;
        text += Utils.ColorString(RoleInfo.RoleColor, " " + GetString(taskMode ? "SheriffTaskModeMark" : "HypnotistModeMark"));
        return CanCast ? text + cooldown.CooldownText : text;
    }

    public override int? UsesRemaining => usesLeft;
    public override bool UsesOnKillButton => settings.InTask;
    public override bool StealOneUse()
    {
        if (usesLeft <= 0) return false;
        usesLeft--;
        return true;
    }
}
