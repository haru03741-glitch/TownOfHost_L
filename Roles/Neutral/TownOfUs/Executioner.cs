using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;
public sealed class Executioner : RoleBase, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Executioner),
            player => new Executioner(player),
            CustomRoles.Executioner,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuTOH + 600,
            SetupOptionItem,
            "エクスキューショナー",
            "#611c3a",
            introSound: () => GetIntroSound(RoleTypes.Shapeshifter)
        );
    public Executioner(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        CanTargetImpostor = OptionCanTargetImpostor.GetBool();
        CanTargetNeutralKiller = OptionCanTargetNeutralKiller.GetBool();
        ChangeRolesAfterTargetKilled = ChangeRoles[OptionChangeRolesAfterTargetKilled.GetValue()];

        Executioners.Add(this);
        Holdings.SubscribeShared(CustomRoleManager.OnPlayerDeadOthers, OnPlayerDeadOthers);

        TargetExiled = false;
    }

    private static OptionItem OptionCanTargetImpostor;
    private static OptionItem OptionCanTargetNeutralKiller;
    public static OptionItem OptionChangeRolesAfterTargetKilled;
    enum OptionName
    {
        ExecutionerCanTargetImpostor,
        ExecutionerCanTargetNeutralKiller,
        ExecutionerChangeRolesAfterTargetKilled
    }

    private static bool CanTargetImpostor;
    private static bool CanTargetNeutralKiller;
    public static CustomRoles ChangeRolesAfterTargetKilled;

    public static HashSet<Executioner> Executioners = new(15);
    public byte TargetId;
    private bool TargetExiled;
    public static CustomRoles[] AdditionalRoles => [ChangeRolesAfterTargetKilled];
    public static readonly CustomRoles[] ChangeRoles =
    {
            CustomRoles.Crewmate, CustomRoles.Jester, CustomRoles.Opportunist,
    };

    private static void SetupOptionItem()
    {
        var cRolesString = ChangeRoles.Select(x => x.ToString()).ToArray();
        OptionCanTargetImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.ExecutionerCanTargetImpostor, false, false);
        OptionCanTargetNeutralKiller = BooleanOptionItem.Create(RoleInfo, OptionName.ExecutionerCanTargetNeutralKiller, false, false);
        OptionChangeRolesAfterTargetKilled = StringOptionItem.Create(RoleInfo, OptionName.ExecutionerChangeRolesAfterTargetKilled, cRolesString, 1, false);
    }
    public override bool NeedsSeenNames => true;

    public override void Add()
    {
        if (!AmongUsClient.Instance.AmHost) return;

        var playerId = Player.PlayerId;
        List<PlayerControl> targetList = new();
        var rand = IRandom.Instance;
        foreach (var target in Main.AllPlayerControls)
        {
            if (playerId == target.PlayerId) continue;
            else if (!CanTargetImpostor && target.Is(CustomRoleTypes.Impostor)) continue;
            else if (!CanTargetNeutralKiller && target.IsCountedNeutralKiller()) continue;
            if (target.GetCustomRole().IsSpectator()) continue;

            targetList.Add(target);
        }
        if (targetList.Count == 0)
        {
            Logger.Warn($"{Player.GetNameWithRole()}:ターゲットの候補がいない", "Executioner");
            TargetId = byte.MaxValue;
            return;
        }
        var SelectedTarget = targetList[rand.Next(targetList.Count)];
        TargetId = SelectedTarget.PlayerId;
        Logger.Info($"{Player.GetNameWithRole()}:{SelectedTarget.GetNameWithRole()}", "Executioner");
    }
    public override void OnDestroy()
    {
        Executioners.Remove(this);

    }
    private byte targetBeforeDeath = byte.MaxValue;
    public override void OnMurderPlayerAsTarget(MurderInfo _)
    {
        if (TargetId != byte.MaxValue) targetBeforeDeath = TargetId;
        TargetId = byte.MaxValue;
    }
    public override void OnRevived()
    {
        var hadTarget = targetBeforeDeath != byte.MaxValue;
        var target = Utils.GetPlayerById(targetBeforeDeath);
        targetBeforeDeath = byte.MaxValue;
        if (TargetId != byte.MaxValue) return;
        if (target == null || !target.IsAlive())
        {
            if (hadTarget) _ = After(() => ChangeRole(), 0.5f, "ExecutionerChangeRoleAfterRevive");
            return;
        }
        TargetId = target.PlayerId;
    }
    public static void OnPlayerDeadOthers(byte playerId, CustomDeathReason _)
    {
        if (playerId == CustomRoleManager.ExileWrapUpPlayerId) return;
        ChangeRoleByTarget(playerId);
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen, bool _ = false)
    {
        seen ??= seer;

        return TargetId == seen.PlayerId ? Utils.ColorString(RoleInfo.RoleColor, "♦") : "";
    }
    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (Player?.IsAlive() != true) return;
        if (exiled.PlayerId != TargetId) return;

        TargetExiled = true;

        if (!DecidedWinner && CustomWinnerHolder.WinnerTeam != CustomWinner.Default) return;
        CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Executioner, Player.PlayerId);
    }
    public bool CheckWin(ref CustomRoles winnerRole)
    {
        return TargetExiled && CustomWinnerHolder.WinnerTeam != CustomWinner.Default;
    }
    public void ChangeRole()
    {
        Player.RpcSetCustomRole(ChangeRolesAfterTargetKilled);
        Utils.NotifyRoles();
    }

    public static void ChangeRoleByTarget(byte targetId)
    {
        foreach (var executioner in Executioners.ToArray())
        {
            if (executioner.TargetId != targetId) continue;

            executioner.ChangeRole();
        }
    }
}