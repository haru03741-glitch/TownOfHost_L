// Ported from TownOfHost_Zero (GPL-3.0) https://github.com/botsu221211/TownOfHost_Zero
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Core;
using TownOfHostL.Core.Win;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

public sealed class Zeus : RoleBase, IKiller, IUsePetButton, ISystemTypeUpdateHook, ISoloWinner, IRoleCommand
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Zeus),
            player => new Zeus(player),
            CustomRoles.Zeus,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuL + 1000,
            SetupOptionItem,
            "zeu",
            "#f5d76e",
            isDesyncImpostor: true,
            introSound: () => GetIntroSound(RoleTypes.Crewmate),
            countType: CountTypes.Zeus
        );

    public Zeus(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.ForRecompute)
    {
        cooldown = new(this);
        revealsLeft = OptionRevealTimes.GetInt();
        Holdings.SubscribeShared(CustomRoleManager.InstantWinsOthers, CheckInstantWin);
    }

    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionRevealTasks;
    private static OptionItem OptionRevealTimes;
    private static OptionItem OptionRevealCount;
    private static OptionItem OptionRevealIncludeDead;
    private static OptionItem OptionRequiredKills;
    private static OptionItem OptionCanFixSabotage;
    private enum OptionName
    {
        ZeusRevealTasks,
        ZeusRevealTimes,
        ZeusRevealCount,
        ZeusRevealIncludeDead,
        ZeusRequiredKills,
        ZeusCanFixSabotage,
    }

    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 20);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 1f), 25f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionRevealTasks = IntegerOptionItem.Create(RoleInfo, OptionName.ZeusRevealTasks, new(0, 99, 1), 5, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionRevealTimes = IntegerOptionItem.Create(RoleInfo, OptionName.ZeusRevealTimes, new(0, 999, 1), 2, false, OptionRevealTasks)
            .SetValueFormat(OptionFormat.Times);
        OptionRevealCount = IntegerOptionItem.Create(RoleInfo, OptionName.ZeusRevealCount, new(0, 15, 1), 2, false, OptionRevealTasks)
            .SetValueFormat(OptionFormat.Players);
        OptionRevealIncludeDead = BooleanOptionItem.Create(RoleInfo, OptionName.ZeusRevealIncludeDead, false, false, OptionRevealTasks);
        OptionRequiredKills = IntegerOptionItem.Create(RoleInfo, OptionName.ZeusRequiredKills, new(0, 14, 1), 3, false)
            .SetValueFormat(OptionFormat.Players);
        OptionCanFixSabotage = BooleanOptionItem.Create(RoleInfo, OptionName.ZeusCanFixSabotage, false, false);
        Options.OverrideTasksData.Create(RoleInfo);
    }

    private const float BoltDelay = 0.45f;

    private readonly PetKill cooldown;
    private readonly RoleView.KillerMask killerMask = new();
    private bool killMode;
    private bool resting;
    private byte striking = byte.MaxValue;
    private CustomRoles? designated;
    private int kills;
    private int tasksSinceReveal;
    private int revealsLeft;
    private string revealedText = "";
    private string firstRolesText;

    private static string Title => Utils.ColorString(RoleInfo.RoleColor, GetString("ZeusTitle"));
    private static string NameOf(CustomRoles role) => Utils.ColorString(Utils.GetRoleColor(role), Utils.GetRoleName(role));
    private void Tell(string text) => Utils.SendMessage(text, Player.PlayerId, Title);

    public override void Add()
    {
        killerMask.Clear();
        cooldown.Restart(OptionKillCooldown.GetFloat());
    }
    public override void OnFixedUpdate(PlayerControl player) => cooldown.Tick();
    public override void OnShowRole(IntroCutscene intro) => ZeusIntro.TryPlay(intro);

    public override RoleTypes? CurrentSelfRole => killMode && !resting ? RoleTypes.Impostor : RoleTypes.Crewmate;
    public override RoleTypes? AfterMeetingRole => RoleTypes.Crewmate;
    public override bool CanTask() => (!killMode || !Player.IsAlive()) && base.CanTask();
    public override CustomRoles TellResults(PlayerControl seer) => killMode ? CustomRoles.Impostor : CustomRoles.Crewmate;
    public override void ApplyGameOptions(IGameOptions opt) => opt.SetVision(false);

    public bool IsKiller => killMode;
    bool IKiller.GhostDoesTasks => true;
    public bool CanUseKillButton() => Player.IsAlive() && killMode && !resting;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;
    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();
    public void OnInitialKillCooldown(float seconds) => cooldown.Restart(seconds);
    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("ZeusButtonText");
        return true;
    }

    string IUsePetButton.PetButtonText => GetString("PetButtonSwitchMode");
    void IUsePetButton.OnPet()
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInTask || GameStates.CalledMeeting || !Player.IsAlive() || resting || !killerMask.TryToggle()) return;
        SwitchMode(!killMode);
        Logger.Info($"{Player.GetNameWithRole()} : {(killMode ? "天罰モード" : "タスクモード")}", nameof(Zeus));
    }

    private void SwitchMode(bool toKillMode)
    {
        killMode = toKillMode;
        if (!Player.IsAlive()) return;
        if (killMode) killerMask.Hide(Player, includeHost: true);
        RoleView.SendIfChanged(Player, Player, killMode ? RoleTypes.Impostor : RoleTypes.Crewmate);
        if (!killMode) killerMask.Restore(Player);
        Player.ResetKillCooldown();
        Player.MarkDirtySettings();
        if (killMode)
            After(() =>
            {
                if (killMode) Player.SetKillCooldown(Mathf.Max(cooldown.Seconds, 0.1f), ForceProtect: true);
            }, 0.15f, "Zeus.ModeCooldown", LateTaskUntil.Death);
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    private void StartCooldown()
    {
        cooldown.Restart(CalculateKillCooldown());
        Player.SetKillCooldown();
    }

    public bool OnCheckMurderBeforeGuards(MurderInfo info)
    {
        if (!Is(info.AttemptKiller) || info.IsSuicide) return true;
        var target = info.AttemptTarget;
        if (striking == target.PlayerId) return true;
        if (!CanUseKillButton() || striking != byte.MaxValue || !cooldown.Ready) return false;
        if (designated is not { } role)
        {
            Logger.Info($"{Player.GetNameWithRole()} : 役職を指定していないので天罰できない", nameof(Zeus));
            StartCooldown();
            return false;
        }
        if (IsRole(target, role))
        {
            StartCooldown();
            Strike(target);
            return false;
        }
        Logger.Info($"{Player.GetNameWithRole()} : {target.GetNameWithRole()} は {role.Key()} ではなかったので自滅", nameof(Zeus));
        SwitchMode(false);
        MyState.DeathReason = CustomDeathReason.Suicide;
        Kill.Suicide(Player);
        return false;
    }

    private static bool IsRole(PlayerControl target, CustomRoles role)
        => target.GetCustomRole() == role || Utils.GetRoleName(target.GetCustomRole()) == Utils.GetRoleName(role);

    private void Strike(PlayerControl target)
    {
        striking = target.PlayerId;
        RoleFx.Thunder(target.GetTruePosition());
        After(() =>
        {
            try
            {
                if (GameStates.IsInTask && !GameStates.CalledMeeting && Player.IsAlive() && target != null && target.IsAlive())
                {
                    CheckMurderPatch.TimeSinceLastKill.Remove(Player.PlayerId);
                    CustomRoleManager.OnCheckMurder(Player, target);
                }
            }
            finally { striking = byte.MaxValue; }
        }, BoltDelay, "Zeus.Strike");
    }

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (!Is(info.AttemptKiller) || info.IsSuicide) return;
        kills++;
        Logger.Info($"{Player.GetNameWithRole()} : 天罰成功 ({kills}/{OptionRequiredKills.GetInt()})", nameof(Zeus));
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override void OnStartMeeting()
    {
        revealedText = "";
        resting = true;
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return;
        After(() =>
        {
            if (!GameStates.IsMeeting || !Player.IsAlive()) return;
            if (firstRolesText == null) Tell(firstRolesText = AllRolesText());
            Tell(string.Format(GetString("ZeusGuide"), designated is { } role ? NameOf(role) : GetString("ZeusNoTarget")));
        }, 5f, "Zeus.Guide");
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) { resting = false; return; }
        cooldown.Restart(CalculateKillCooldown());
        AntiBlackout.RunAfterRevert(() =>
        {
            if (Player == null || Player.GetRoleClass() != this) return;
            resting = false;
            SwitchMode(killMode);
        });
    }

    string IRoleCommand.RoleCommand => "/zeus";
    void IRoleCommand.OnRoleCommand(ChatCommandContext c)
    {
        var name = string.Join(" ", c.Args.Skip(1)).Trim();
        if (name.ToLowerInvariant() is "一覧" or "いちらん" or "list" or "all")
        {
            Tell(firstRolesText ?? GetString("ZeusListNotYet"));
            return;
        }
        if (!Player.IsAlive() || !GameStates.IsMeeting) { Tell(GetString("ZeusOnlyMeeting")); return; }
        if (name == "") { Tell(GetString("ZeusUsage")); return; }
        var found = ChatCommands.FindRoles(name).Where(r => !r.IsAttribute() && r is not CustomRoles.GM).ToList();
        if (found.Count == 0) { Tell(GetString("Message.HelpRoleNone")); return; }
        if (found.Count > 1) { Tell(string.Format(GetString("Message.RoleAmbiguous"), name, ChatCommands.RoleCandidates(found))); return; }
        designated = found[0];
        Logger.Info($"{Player.GetNameWithRole()} : 天罰の役職を {found[0].Key()} に指定", nameof(Zeus));
        Tell(string.Format(GetString("ZeusDesignated"), NameOf(found[0])));
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    private IEnumerable<PlayerControl> Others => Main.AllPlayerControls.Where(pc => !Is(pc) && !pc.Is(CustomRoles.GM));

    private string AllRolesText()
    {
        var roles = Others.Select(pc => pc.GetCustomRole()).ToList();
        var sb = new StringBuilder(GetString("ZeusAllRoles"));
        foreach (var (type, label) in new[]
        {
            (CustomRoleTypes.Impostor, "Impostor"), (CustomRoleTypes.Madmate, "Madmate"),
            (CustomRoleTypes.Crewmate, "Crewmate"), (CustomRoleTypes.Neutral, "Neutral"),
        })
        {
            var group = roles.Where(r => r.GetCustomRoleTypes() == type).GroupBy(r => r).OrderBy(g => g.Key.Key(), System.StringComparer.Ordinal)
                .Select(g => g.Count() > 1 ? $"{NameOf(g.Key)}×{g.Count()}" : NameOf(g.Key)).ToArray();
            if (group.Length > 0) sb.Append($"\n<size=90%>■ {GetString(label)}</size>\n").Append(string.Join(" ・ ", group));
        }
        return sb.ToString();
    }

    public override bool OnCompleteTask()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return true;
        var need = OptionRevealTasks.GetInt();
        if (need > 0 && revealsLeft > 0 && ++tasksSinceReveal >= need)
        {
            tasksSinceReveal = 0;
            revealsLeft--;
            Reveal();
        }
        if (MyTaskState.IsTaskFinished)
        {
            var before = MyTaskState.AllTasksCount;
            Player.Data.RpcSetTasks(System.Array.Empty<byte>());
            MyTaskState.AllTasksCount = before + Player.Data.Tasks.Count;
            Player.SyncSettings();
            Logger.Info($"{Player.GetNameWithRole()} : タスクを配り直した ({MyTaskState.CompletedTasksCount}/{MyTaskState.AllTasksCount})", nameof(Zeus));
        }
        return true;
    }

    private void Reveal()
    {
        var dead = OptionRevealIncludeDead.GetBool();
        var pool = Others.Where(pc => dead || pc.IsAlive()).Select(pc => pc.GetCustomRole()).Distinct()
            .OrderBy(_ => IRandom.Instance.Next(int.MaxValue)).Take(OptionRevealCount.GetInt()).ToArray();
        if (pool.Length == 0) return;
        revealedText = string.Join(" ・ ", pool.Select(NameOf));
        Logger.Info($"{Player.GetNameWithRole()} : 全知全能 {string.Join(",", pool.Select(r => r.Key()))} (残り {revealsLeft} 回)", nameof(Zeus));
        Tell(string.Format(GetString(dead ? "ZeusRevealed" : "ZeusRevealedAlive"), revealedText, revealsLeft));
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    private static bool CanRepair => OptionCanFixSabotage.GetBool();
    bool ISystemTypeUpdateHook.UpdateReactorSystem(ReactorSystemType reactorSystem, byte amount) => CanRepair;
    bool ISystemTypeUpdateHook.UpdateHeliSabotageSystem(HeliSabotageSystem heliSabotageSystem, byte amount) => CanRepair;
    bool ISystemTypeUpdateHook.UpdateLifeSuppSystem(LifeSuppSystemType lifeSuppSystem, byte amount) => CanRepair;
    bool ISystemTypeUpdateHook.UpdateHudOverrideSystem(HudOverrideSystemType hudOverrideSystem, byte amount) => CanRepair;
    bool ISystemTypeUpdateHook.UpdateHqHudSystem(HqHudSystemType hqHudSystemType, byte amount) => CanRepair;
    bool ISystemTypeUpdateHook.UpdateSwitchSystem(SwitchSystem switchSystem, byte amount) => CanRepair;

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        return !Is(seer) || Is(seen) || seen.IsAlive() ? "" : Utils.GetTeamMark(seen.GetCustomRole(), 100, false);
    }

    public override string GetProgressText(bool comms = false)
    {
        var need = OptionRequiredKills.GetInt();
        var text = Utils.ColorString(kills >= need ? Color.green : Color.white, $"[{kills}/{need}]");
        if (!Player.IsAlive() || !GameStates.IsInTask) return text;
        text += " " + Utils.ColorString(killMode ? Palette.ImpostorRed : Palette.CrewmateBlue, GetString(killMode ? "ZeusKillModeMark" : "SheriffTaskModeMark"));
        return killMode && !cooldown.Ready ? text + cooldown.CooldownText : text;
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || !Is(seen) || !Player.IsAlive()) return "";
        var text = string.Format(GetString("ZeusLower"), designated is { } role ? NameOf(role) : GetString("ZeusNoTargetShort"));
        if (!isForMeeting && revealedText != "") text += "\n" + string.Format(GetString("ZeusLowerRevealed"), revealedText);
        return Utils.ColorString(RoleInfo.RoleColor, text);
    }

    private static bool StillKills(PlayerControl pc)
        => !pc.Is(CustomRoles.Zeus) && !pc.Is(CountTypes.OutOfGame)
           && (Factions.IsKillerSide(pc.GetCountTypes()) || pc.CanUseKillButton() || (pc.GetRoleClass() is Sheriff sheriff && sheriff.ShotLimit > 0));

    private static List<byte> Winners()
        => Main.AllAlivePlayerControls.Any(StillKills) ? new()
            : Main.AllAlivePlayerControls.Where(pc => pc.GetRoleClass() is Zeus zeus && zeus.kills >= OptionRequiredKills.GetInt()).Select(pc => pc.PlayerId).ToList();

    private static bool CheckInstantWin(GameEndCounts counts)
    {
        if (counts[CountTypes.Zeus] == 0) return false;
        var winners = Winners();
        if (winners.Count > 0)
        {
            CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Zeus);
            CustomWinnerHolder.WinPriority = System.Math.Max(0, WinPriority.Of(CustomWinner.Zeus));
            CustomWinnerHolder.WinnerIds.UnionWith(winners);
            return true;
        }
        if (!Main.AllAlivePlayerControls.All(pc => pc.Is(CustomRoles.Zeus))) return false;
        CustomWinnerHolder.ResetAndSetWinner(CustomWinner.None);
        return true;
    }

    SoloWinTier ISoloWinner.SoloWinTier => SoloWinTier.Survival;
    bool ISoloWinner.CheckSoloWin(WinnerResolver.Context ctx, out CustomWinner winner)
    {
        winner = CustomWinner.Zeus;
        return Winners().Contains(Player.PlayerId);
    }
}
