using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;

public sealed class SchrodingerCat : RoleBase, IAdditionalWinner, IDeathReasonSeeable, IKillFlashSeeable//MAD時に使用
{
    public override bool RevengesOnExile => RevengeOnExile && Team == TeamType.None;
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(SchrodingerCat),
            player => new SchrodingerCat(player),
            CustomRoles.SchrodingerCat,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuTOH + 300,
            SetupOptionItem,
            "シュレディンガーの猫",
            "#696969",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );
    public SchrodingerCat(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.ForRecompute
    )
    {
        canWinTheCrewmateBeforeChange = OptionCanWinTheCrewmateBeforeChange.GetBool();
        changeTeamWhenExile = OptionChangeTeamWhenExile.GetBool();
        CanSeeKillableTeammate = OptionCanSeeKillableTeammate.GetBool();
        ConsumeBullet = OptionConsumeBullet.GetBool();
        changeKiller = OptionChangeKiller.GetBool();
        DeadDelay = OptionDeadDelay.GetFloat();
        RevengeOnExile = OptionRevengeOnExile.GetBool();
        taskTrigger = OptionTaskTrigger.GetInt();
    }
    static OptionItem OptionCanWinTheCrewmateBeforeChange;
    static OptionItem OptionChangeTeamWhenExile;
    static OptionItem OptionCanSeeKillableTeammate;
    static OptionItem OptionConsumeBullet;
    static OptionItem OptionChangeKiller;
    static OptionItem OptionDeadDelay;
    static OptionItem OptionRevengeOnExile;
    static OptionItem OptionTaskTrigger;

    enum OptionName
    {
        CanBeforeSchrodingerCatWinTheCrewmate,
        SchrodingerCatExiledTeamChanges,
        SchrodingerCatCanSeeKillableTeammate,
        SchrodingerCatConsumeBullet,
        SchrodingerCatChangeKiller,
        SchrodingerCatDeadDelay,
        SchrodingerCatRevengeOnExile,
        SchrodingerCatTaskTrigger,
    }
    static bool canWinTheCrewmateBeforeChange;
    static bool changeTeamWhenExile;
    public static bool CanSeeKillableTeammate;
    public static bool ConsumeBullet;
    static bool changeKiller;
    public static float DeadDelay;
    public static bool RevengeOnExile;
    static int taskTrigger;

    private ISchrodingerCatOwner owner = null;
    private TeamType _team = TeamType.None;
    /// <summary>
    /// 現在の所属陣営<br/>
    /// 変更する際は特段の事情がない限り<see cref="SetTeam"/>を使ってください
    /// </summary>
    public TeamType Team
    {
        get => _team;
        private set
        {
            logger.Info($"{Player.GetRealName()}の陣営を{value}に変更");
            _team = value;
        }
    }
    public bool AmMadmate => Team == TeamType.Mad;
    public Color DisplayRoleColor => GetCatColor(Team);
    private static LogHandler logger = Logger.Handler(nameof(SchrodingerCat));

    public static void SetupOptionItem()
    {
        OptionCanWinTheCrewmateBeforeChange = BooleanOptionItem.Create(RoleInfo, OptionName.CanBeforeSchrodingerCatWinTheCrewmate, false, false);
        OptionChangeTeamWhenExile = BooleanOptionItem.Create(RoleInfo, OptionName.SchrodingerCatExiledTeamChanges, false, false);
        OptionCanSeeKillableTeammate = BooleanOptionItem.Create(RoleInfo, OptionName.SchrodingerCatCanSeeKillableTeammate, false, false);
        OptionConsumeBullet = BooleanOptionItem.Create(RoleInfo, OptionName.SchrodingerCatConsumeBullet, false, false);
        OptionChangeKiller = BooleanOptionItem.Create(RoleInfo, OptionName.SchrodingerCatChangeKiller, false, false);
        OptionDeadDelay = FloatOptionItem.Create(RoleInfo, OptionName.SchrodingerCatDeadDelay, new(2.5f, 180f, 2.5f), 15f, false, OptionChangeKiller)
            .SetValueFormat(OptionFormat.Seconds);
        OptionRevengeOnExile = BooleanOptionItem.Create(RoleInfo, OptionName.SchrodingerCatRevengeOnExile, false, false);
        OptionTaskTrigger = IntegerOptionItem.Create(RoleInfo, OptionName.SchrodingerCatTaskTrigger, new(0, 99, 1), 10, false).SetValueFormat(OptionFormat.Pieces);
    }
    private bool KnownImpostor()
    {
        return MyTaskState.HasCompletedEnoughCountOfTasks(taskTrigger);
    }
    private void CheckAndAddNameColorToImpostors()
    {
        if (!KnownImpostor()) return;

        foreach (var impostor in Main.AllPlayerControls.Where(pc => pc.Data != null && !pc.Data.Disconnected && pc.GetCustomRole().IsImpostor()))
        {
            NameColorManager.Add(impostor.PlayerId, Player.PlayerId, Utils.GetRoleColorCode(CustomRoles.SchrodingerCat));
        }
    }
    public override void Add()
    {
        CheckAndAddNameColorToImpostors();
    }
    public override bool OnCompleteTask()
    {
        CheckAndAddNameColorToImpostors();
        return true;
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        owner?.ApplySchrodingerCatOptions(opt);
    }
    public static void ApplyMadCatOptions(IGameOptions opt)
    {
        if (Options.MadmateHasImpostorVision.GetBool())
        {
            opt.SetVision(true);
        }
        if (Options.MadmateCanSeeOtherVotes.GetBool())
        {
            opt.SetBool(BoolOptionNames.AnonymousVotes, false);
        }
    }
    // 陣営が決まる前の猫は、キル以外の押し (サイドキック化・誤射・呪いなど) でも押した人の陣営に決まる
    public override bool OnCheckPressAsTarget(MurderInfo info) => OnCheckMurderAsTarget(info);
    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        var killer = info.AttemptKiller;

        if (info.IsSuicide) return true;

        // 純愛者の押しはキルでなく恋人にする能力なので、陣営を決めずに純愛者へ任せる。
        // 先に猫が反応すると、純愛者は陣営の持ち主でないので猫の陣営は決まらず、名前の色だけ見せ合って押しが止まり、
        // 恋人にならないまま純愛者がもう一度押せた (2026-12-14 の報告)
        if (killer.GetRoleClass() is PlatonicLover) return true;

        if (Team == TeamType.None && !killer.Is(CustomRoles.Pirate))
        {
            info.CanKill = false;
            ChangeTeamOnKill(killer);
            return false;
        }
        return true;
    }
    private void ChangeTeamOnKill(PlayerControl killer)
    {
        killer.RpcProtectedMurderPlayer(Player);
        if (Crewmate.MagicalGirl.TryGetEffectiveRole<ISchrodingerCatOwner>(killer, out var catOwner))
        {
            var team = catOwner.SchrodingerCatChangeTo;

            catOwner.OnSchrodingerCatKill(this);
            SetTeam(team);
            owner = catOwner;

            if (changeKiller)
            {
                killer.SetKillCooldown(250f);
                killer.RpcResetAbilityCooldown();
                SchrodingerCatKiller.SetCatKiller(Player, killer);
            }
        }
        else
        {
            logger.Warn($"未知のキル役職からのキル: {killer.GetNameWithRole()}");
        }

        RevealNameColors(killer);

        Utils.NotifyRoles();
        Utils.MarkEveryoneDirtySettings();
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        SchrodingerCatKiller.CheckCatKiller();
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        SchrodingerCatKiller.FixedUpdate(player);
    }
    private void RevealNameColors(PlayerControl killer)
    {
        var teamColorCode = "#" + TownOfHostL.Platform.HtmlColor.ToRgb(GetCatColor(Team));
        if (CanSeeKillableTeammate)
        {
            var killerRoleId = killer.GetCustomRole();
            var killerTeam = Main.AllPlayerControls.Where(player => (AmMadmate && player.Is(CustomRoleTypes.Impostor)) || player.Is(killerRoleId));
            foreach (var member in killerTeam)
            {
                NameColorManager.Add(member.PlayerId, Player.PlayerId, teamColorCode);
                NameColorManager.Add(Player.PlayerId, member.PlayerId);
            }
        }
        else
        {
            NameColorManager.Add(killer.PlayerId, Player.PlayerId, teamColorCode);
            NameColorManager.Add(Player.PlayerId, killer.PlayerId);
        }
    }
    public override void OverrideShowMainRoleText(ref Color roleColor, ref string roleText)
    {
        
        if (Team == TeamType.None) return;
        var seer = PlayerControl.LocalPlayer;
        if (seer.PlayerId != Player.PlayerId)
        {
            if (!NameColorManager.TryGetData(seer, Player, out var cc)) return;
            var defaultCode = RoleInfo.RoleColorCode.TrimStart('#').ToUpperInvariant();
            var entryCode = cc.TrimStart('#').ToUpperInvariant();
            if (entryCode == defaultCode) return;
        }

        switch (Team)
        {
            case TeamType.Crew: roleText = "(Crew)" + roleText; break;
            case TeamType.Mad: roleText = "(Impo)" + roleText; break;
            case TeamType.Jackal: roleText = "(Jack)" + roleText; break;
            case TeamType.Egoist: roleText = "(Ego)" + roleText; break;
            case TeamType.DarkHide: roleText = "(Dark)" + roleText; break;
            case TeamType.Ogre: roleText = "(Ogre)" + roleText; break;
            case TeamType.Pavlov: roleText = "(Pav)" + roleText; break;
        }

        roleColor = DisplayRoleColor;
    }
    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (exiled.PlayerId != Player.PlayerId || Team != TeamType.None || !changeTeamWhenExile)
        {
            return;
        }
        ChangeTeamRandomly();
    }
    /// <summary>
    /// ゲームに存在している陣営の中からランダムに自分の陣営を変更する
    /// </summary>
    private void ChangeTeamRandomly()
    {
        var rand = IRandom.Instance;
        List<TeamType> candidates = new(5)
        {
            TeamType.Crew,
            TeamType.Mad,
        };
        if (CustomRoles.Egoist.IsPresent())
        {
            candidates.Add(TeamType.Egoist);
        }
        if (CustomRoles.Jackal.IsPresent())
        {
            candidates.Add(TeamType.Jackal);
        }
        if (CustomRoles.DarkHide.IsPresent())
        {
            candidates.Add(TeamType.DarkHide);
        }
        if (CustomRoles.Ogre.IsPresent())
        {
            candidates.Add(TeamType.Ogre);
        }
        var team = candidates[rand.Next(candidates.Count)];
        SetTeam(team);
    }
    public bool CheckWin(ref CustomRoles winnerRole)
    {
        bool? won = Team switch
        {
            TeamType.None => CustomWinnerHolder.WinnerTeam == CustomWinner.Crewmate && canWinTheCrewmateBeforeChange,
            TeamType.Mad => CustomWinnerHolder.WinnerTeam == CustomWinner.Impostor,
            TeamType.Crew => CustomWinnerHolder.WinnerTeam == CustomWinner.Crewmate,
            TeamType.Jackal => CustomWinnerHolder.WinnerTeam == CustomWinner.Jackal,
            TeamType.Egoist => CustomWinnerHolder.WinnerTeam == CustomWinner.Egoist,
            TeamType.DarkHide => CustomWinnerHolder.WinnerTeam == CustomWinner.DarkHide,
            TeamType.Ogre => CustomWinnerHolder.AdditionalWinnerRoles.Contains(CustomRoles.Ogre),
            TeamType.Pavlov => CustomWinnerHolder.WinnerTeam == CustomWinner.Pavlov,
            TeamType.CountKiller => CustomWinnerHolder.WinnerTeam == CustomWinner.CountKiller,
            TeamType.Remotekiller => CustomWinnerHolder.WinnerTeam == CustomWinner.Remotekiller,
            TeamType.DoppelGanger => CustomWinnerHolder.WinnerTeam == CustomWinner.DoppelGanger,
            TeamType.MilkyWay => CustomWinnerHolder.WinnerTeam == CustomWinner.MilkyWay,
            TeamType.Betrayer => CustomWinnerHolder.WinnerTeam == CustomWinner.MadBetrayer,
            TeamType.Frust => CustomWinnerHolder.WinnerTeam == CustomWinner.Frust,
            TeamType.Vanity => CustomWinnerHolder.WinnerTeam == CustomWinner.Vanity,
            _ => null,
        };
        if (!won.HasValue)
        {
            logger.Warn($"不明な猫の勝利チェック: {Team}");
            return false;
        }
        return won.Value;
    }
    public void SetTeam(TeamType team) => Team = team;

    // マッド属性化までの間マッド状態時に特別扱いするための応急処置的個別実装
    // マッドが属性化したらマッド状態のシュレ猫にマッド属性を付与することで削除
    // 上にあるApplyMadCatOptions，MeetingHudPatchにある道連れ処理，ShipStatusPatchにあるサボ直しキャンセル処理も同様 - Hyz-sui
    public bool CheckSeeDeathReason(PlayerControl seen) => AmMadmate && Options.MadmateCanSeeDeathReason.GetBool();
    public bool CheckKillFlash(MurderInfo info) => AmMadmate && Options.MadmateCanSeeKillFlash.GetBool();

    public enum TeamType : byte
    {
        None = 0,

        // 10-49 シェリフキルオプションを作成しない変化先

        Mad = 10,
        Impostor,
        Crew,

        Jackal = 50,
        Egoist,
        DarkHide,
        Ogre,
        Pavlov,
        CountKiller,
        Remotekiller,
        DoppelGanger,
        MilkyWay,
        Betrayer,
        Opportunist,
        Frust,
        Vanity,
    }
    public static Color GetCatColor(TeamType catType)
    {
        Color? color = catType switch
        {
            TeamType.None => RoleInfo.RoleColor,
            TeamType.Mad => Utils.GetRoleColor(CustomRoles.Madmate),
            TeamType.Crew => Utils.GetRoleColor(CustomRoles.Crewmate),
            TeamType.Jackal => Utils.GetRoleColor(CustomRoles.Jackal),
            TeamType.Egoist => Utils.GetRoleColor(CustomRoles.Egoist),
            TeamType.DarkHide => Utils.GetRoleColor(CustomRoles.DarkHide),
            TeamType.Ogre => Utils.GetRoleColor(CustomRoles.Ogre),
            TeamType.Pavlov => Utils.GetRoleColor(CustomRoles.PavlovOwner),
            TeamType.CountKiller => Utils.GetRoleColor(CustomRoles.CountKiller),
            TeamType.Remotekiller => Utils.GetRoleColor(CustomRoles.Remotekiller),
            TeamType.DoppelGanger => Utils.GetRoleColor(CustomRoles.DoppelGanger),
            TeamType.MilkyWay => Utils.GetRoleColor(CustomRoles.Vega),
            TeamType.Betrayer => Utils.GetRoleColor(CustomRoles.MadBetrayer),
            TeamType.Opportunist => Utils.GetRoleColor(CustomRoles.Opportunist),
            TeamType.Frust => Utils.GetRoleColor(CustomRoles.Frust),
            TeamType.Vanity => Utils.GetRoleColor(CustomRoles.Vanity),
            _ => null,
        };
        if (!color.HasValue)
        {
            logger.Warn($"不明な猫に対する色の取得: {catType}");
            return Utils.GetRoleColor(CustomRoles.Crewmate);
        }
        return color.Value;
    }
}
