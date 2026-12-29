using AmongUs.GameOptions;
using System;
using System.Linq;
using UnityEngine;

using TownOfHostL.Roles.Core;
using Hazel;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;

public sealed class Turncoat : PortedRole, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Turncoat),
            player => new Turncoat(player),
            CustomRoles.Turncoat,
            () => OptionCanShapeShift.GetBool() ? RoleTypes.Shapeshifter : RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 55200,
            SetupOptionItem,
            "Tu",
            "#371a1a",
            isDesyncImpostor: true
        );
    public Turncoat(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.False
    )
    {
        cooldown = OptionCooldown.GetFloat();
        duration = OptionCooldown.GetFloat();
    }
    static OptionItem OptionCanTargetImpostor;
    static OptionItem OptionCanTargetNeutral;
    static OptionItem OptionCanTargetMadmate;
    static OptionItem OptionCanShapeShift; static OptionItem OptionCooldown; static OptionItem OptionDuration;
    static float cooldown; static float duration;

    enum OptionName
    {
        TurncoatCanTargetImpostor,
        TurncoatCanTargetMadmate,
        TurncoatCanTargetNeutral
    }
    byte targetid;
    bool IsTargetDied;
    string TargetColorcode;

    private static void SetupOptionItem()
    {
        OptionCanShapeShift = BooleanOptionItem.Create(RoleInfo, "JesterCanUseShapeshift", false, false);
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0f, 180f, 0.5f), 30f, false, OptionCanShapeShift)
                .SetValueFormat(OptionFormat.Seconds);
        OptionDuration = FloatOptionItem.Create(RoleInfo, GeneralOption.Duration, new(0f, 180f, 0.5f), 5f, false, OptionCanShapeShift)
                .SetZeroNotation(OptionZeroNotation.Infinity)
                .SetValueFormat(OptionFormat.Seconds);
        OptionCanTargetImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.TurncoatCanTargetImpostor, false, false);
        OptionCanTargetMadmate = BooleanOptionItem.Create(RoleInfo, OptionName.TurncoatCanTargetMadmate, false, false);
        OptionCanTargetNeutral = BooleanOptionItem.Create(RoleInfo, OptionName.TurncoatCanTargetNeutral, false, false);

        RoleAddAddons.Create(RoleInfo);
    }
    public override void Add()
    {
        targetid = byte.MaxValue;
        IsTargetDied = false;

        if (!AmongUsClient.Instance.AmHost) return;

        var list = Main.AllPlayerControls.Where(pc =>
        {
            if (pc.PlayerId == Player.PlayerId) return false;
            if (pc.Is(CustomRoles.GM)) return false;
            if (pc.Is(CustomRoles.Turncoat)) return false;
            if (pc.IsAlive() is false && !GameStates.Intro) return false;

            var role = pc.GetCustomRole().GetCustomRoleTypes();

            return role switch
            {
                CustomRoleTypes.Crewmate => true,
                CustomRoleTypes.Impostor => OptionCanTargetImpostor.GetBool(),
                CustomRoleTypes.Madmate => OptionCanTargetMadmate.GetBool(),
                CustomRoleTypes.Neutral => OptionCanTargetNeutral.GetBool(),
                _ => false
            };
        });

        if (!list.Any())
            list = Main.AllPlayerControls.Where(pc => pc.PlayerId != Player.PlayerId && !pc.Is(CustomRoles.GM));

        if (!list.Any())
        {
            Logger.Error($"{Player?.Data?.PlainName() ?? "???"}のターゲットが存在しません", "Turncoat");
            return;
        }

        list = list.OrderBy(_ => Guid.NewGuid()).ToArray();

        PlayerControl RandomPlayer = list.ToArray()[IRandom.Instance.Next(list.Count())];
        targetid = RandomPlayer.PlayerId;
        TargetColorcode = $"#{ColorUtility.ToHtmlStringRGB(Palette.PlayerColors[RandomPlayer.cosmetics.ColorId])}";
        Logger.Info($"{Player?.Data?.PlainName() ?? "???"} => {RandomPlayer?.Data?.PlainName() ?? "???"}", "Turncoat");
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || AntiBlackout.IsCached || IsTargetDied || !Player.IsAlive()) return;

        PlayerControl target = Utils.GetPlayerById(targetid);

        if (target?.Data?.Disconnected is true or null)
        {
            Player.RpcChangeRole(CustomRoles.Opportunist);
            return;
        }
        if (!target.IsAlive())
        {
            IsTargetDied = true;
            Utils.NotifyRoles(Player);
        }
    }
    public override void CheckWinner(GameOverReason reason)
    {
        if (!Player.IsAlive()) return;

        if (Utils.GetPlayerById(targetid) is null)
        {
            Logger.Info($"{targetid} is null.", "Turncoat_Wincheck");
            var role = targetid.GetPlayerState().GetNowMainRole();
            var CountTypes = role.GetRoleInfo()?.CountType;
            var subroles = targetid.GetPlayerState().SubRoles;
            if (subroles.Any(role => role is CustomRoles.Amanojaku))
            {
                if (CustomWinnerHolder.WinnerTeam is CustomWinner.Crewmate)
                {
                    Win();
                }
                return;
            }

            if (role.IsCrewmate() && CustomWinnerHolder.WinnerTeam is CustomWinner.Crewmate) return;
            if ((CountTypes == TownOfHostL.CountTypes.Jackal || role is CustomRoles.Jackaldoll) && CustomWinnerHolder.WinnerTeam is CustomWinner.Jackal) return;
            if (role.IsImpostorTeam() && CustomWinnerHolder.WinnerTeam is CustomWinner.Impostor) return;
            if ((CustomWinner)role == CustomWinnerHolder.WinnerTeam &&
            role.Key() == CustomWinnerHolder.WinnerTeam.ToString()) return;

            Win();
            return;
        }

        if (!CustomWinnerHolder.WinnerIds.Contains(targetid)
        && !CustomWinnerHolder.WinnerRoles.Contains(Utils.GetPlayerById(targetid)?.GetCustomRole() ?? CustomRoles.Emptiness))
        {
            Win();
            return;
        }

        if (CustomWinnerHolder.CantWinPlayerIds.Contains(targetid))
        {
            Win();
            return;
        }
        return;
    }
    public void Win()
    {
        CustomWinnerHolder.AdditionalWinnerRoles.Add(CustomRoles.Turncoat);
        CustomWinnerHolder.WinnerIds.Add(Player.PlayerId);
    }
    protected override void RoleNameAsSeer(PlayerControl seen, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
    {
        if (seen.PlayerId == targetid && IsTargetDied)
        {
            enabled = true;
            addon |= false;
        }
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;

        if (Is(seer) && seen.PlayerId == targetid) return $"<color={RoleInfo.RoleColorCode}>★</color>";

        return "";
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Player.IsAlive() || isForMeeting) return "";

        var targetstate = PlayerState.GetByPlayerId(targetid);
        var targetname = targetid.ColoredName();
        if (IsTargetDied)
        {
            var role = targetstate.GetNowMainRole();
            targetname += $"{Utils.ColorString(Utils.GetRoleColor(role), $"({GetString($"{role.Key()}")})")}";
        }
        return $"{string.Format(GetString("TurncoatLowerText"), targetname)}";
    }
    public override string GetProgressText(bool comms = false) => $"<color={TargetColorcode}>★</color>";

    bool IKiller.CanUseImpostorVentButton() => false;
    bool IKiller.CanUseKillButton() => false;
    bool IKiller.CanUseSabotageButton() => false;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.ShapeshifterCooldown = cooldown;
        AURoleOptions.ShapeshifterDuration = duration;
    }
    bool IsRepoter;
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    => IsRepoter = reporter.PlayerId == Player.PlayerId;
    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (exiled is not null && IsRepoter)
        {
        }
    }
}
