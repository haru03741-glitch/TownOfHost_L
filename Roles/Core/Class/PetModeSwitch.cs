using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Modules;

namespace TownOfHostL.Roles.Core;

/// <summary>キルできる役職が、ペットでタスクモードとキルモードを切り替える仕組み (設定はシェリフの「タスクモードで始める」と同じ)</summary>
public sealed class PetModeSwitch
{
    private readonly PlayerControl player;
    private readonly RoleView.KillerMask mask = new();
    public bool TaskMode { get; private set; }

    public PetModeSwitch(PlayerControl player) => this.player = player;

    public static bool Enabled => Crewmate.Sheriff.RequiresTasks;

    public void Start()
    {
        mask.Clear();
        TaskMode = Enabled;
    }
    public bool Toggle()
    {
        if (!AmongUsClient.Instance.AmHost || !Enabled || player == null || !player.IsAlive() || !mask.TryToggle()) return false;
        Set(!TaskMode);
        return true;
    }
    public void Set(bool taskMode)
    {
        TaskMode = taskMode;
        if (!AmongUsClient.Instance.AmHost || player == null || !player.IsAlive()) return;
        if (!taskMode) mask.Hide(player, includeHost: true);
        RoleView.SendIfChanged(player, player, taskMode ? RoleTypes.Crewmate : RoleTypes.Impostor);
        if (taskMode) mask.Restore(player);
        player.ResetKillCooldown();
        player.MarkDirtySettings();
        if (!taskMode) _ = new LateTask(() => { if (!TaskMode && player.IsAlive()) player.SetKillCooldown(delay: true); }, 0.15f, "PetModeSwitch");
        Utils.NotifyRoles(SpecifySeer: player);
    }
    /// <summary>会議明けの配り直しでも今のモードを保つための、本人の画面の役職 (役職の CurrentSelfRole から返す)</summary>
    public RoleTypes? SelfRole => Enabled ? TaskMode ? RoleTypes.Crewmate : RoleTypes.Impostor : null;
    public string ModeText()
        => !Enabled ? "" : Utils.ColorString(Color.yellow, " " + Translator.GetString(TaskMode ? "SheriffTaskModeMark" : "SheriffKillModeMark"));
}
