using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using UnityEngine;
using Hazel;
using HarmonyLib;

using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Medium : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Medium),
            player => new Medium(player),
            CustomRoles.Medium,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 32600,
            SetupOptionItem,
            "med",
            "#66a6ff",
            introSound: () => GetIntroSound(RoleTypes.Scientist)
        );

    private static OptionItem OptionMaximum;
    private static OptionItem OptionShowDeathReason;
    private static OptionItem OptionRole;
    private static OptionItem OptionCanTaskcount;
    private static OptionItem Option1MeetingMaximum;
    private static OptionItem OptAwakening;

    private int usedCount;
    private int meetingUsedCount;
    private bool awakened;
    private static float cantaskcount;
    private static float onemeetingmaximum;

    private readonly Dictionary<byte, DivinationResult> divinationResults = new();

    private readonly struct DivinationResult
    {
        public CustomRoles Role { get; }
        public CustomDeathReason DeathReason { get; }

        public DivinationResult(CustomRoles role, CustomDeathReason deathReason)
        {
            Role = role;
            DeathReason = deathReason;
        }
    }

    private enum OptionName
    {
        TellMaximum,
        MediumShowDeathReason,
        TellRole,
    }

    public Medium(PlayerControl player)
        : base(RoleInfo, player)
    {
        usedCount = 0;
        meetingUsedCount = 0;
        awakened = !OptAwakening.GetBool() || OptionCanTaskcount.GetInt() < 1;
        cantaskcount = OptionCanTaskcount.GetFloat();
        onemeetingmaximum = Option1MeetingMaximum.GetFloat();
        divinationResults.Clear();
    }

    private static void SetupOptionItem()
    {
        OptionMaximum = IntegerOptionItem.Create(RoleInfo, OptionName.TellMaximum, new(1, 99, 1), 3, false)
            .SetValueFormat(OptionFormat.Times);
        OptionShowDeathReason = BooleanOptionItem.Create(RoleInfo, OptionName.MediumShowDeathReason, false, false);
        OptionRole = BooleanOptionItem.Create(RoleInfo, OptionName.TellRole, true, false);
        OptionCanTaskcount = IntegerOptionItem.Create(RoleInfo, GeneralOption.cantaskcount, new(0, 99, 1), 0, false);
        Option1MeetingMaximum = IntegerOptionItem.Create(RoleInfo, GeneralOption.MeetingMaxTime, new(0, 99, 1), 0, false)
            .SetValueFormat(OptionFormat.Times).SetZeroNotation(OptionZeroNotation.Infinity);
        OptAwakening = BooleanOptionItem.Create(RoleInfo, GeneralOption.AbilityAwakening, false, false);
    }

    private int RemainingCount => Math.Max(0, OptionMaximum.GetInt() - usedCount);

    public override void OnStartMeeting() => meetingUsedCount = 0;

    public override CustomRoles Misidentify() => awakened ? CustomRoles.NotAssigned : CustomRoles.Crewmate;

    public override bool OnCompleteTask()
    {
        if (MyTaskState.HasCompletedEnoughCountOfTasks((int)cantaskcount))
        {
            if (!awakened)
                SendRoleInfoNextMeeting(Player.PlayerId);
            awakened = true;
        }
        return true;
    }

    public override string GetProgressText(bool comms = false)
    {
        var canUse = Player.IsAlive() && RemainingCount > 0 && awakened;
        return Utils.ColorString(canUse ? Color.cyan : Color.gray, $"({RemainingCount})");
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!isForMeeting) return "";
        if (!Player.IsAlive()) return "";
        if (seer == null || seen == null) return "";
        if (seer.PlayerId != Player.PlayerId || seen.PlayerId != Player.PlayerId) return "";
        if (RemainingCount <= 0 || !awakened) return "";

        var hint = $"<color={RoleInfo.RoleColorCode}>{GetString("Medium.HowTo")}</color>";
        return isForHud ? hint : $"<size=40%>{hint}</size>";
    }

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!isForMeeting) return "";
        if (!Player.IsAlive()) return "";
        if (seer == null || seen == null) return "";
        if (seer.PlayerId != Player.PlayerId) return "";
        if (seen.PlayerId == seer.PlayerId || seen.IsAlive()) return "";
        return Utils.ColorString(Color.yellow, $" {seen.PlayerId}");
    }

    private static string GetTeamText(CustomRoleTypes roleType)
    {
        return roleType switch
        {
            CustomRoleTypes.Crewmate => $"<#8cffff>{GetString("Medium.TeamCrew")}</color>",
            CustomRoleTypes.Impostor or CustomRoleTypes.Madmate => $"<#ff1919>{GetString("Medium.TeamImpostor")}</color>",
            CustomRoleTypes.Neutral => $"<#cccccc>{GetString("Medium.TeamNeutral")}</color>",
            _ => $"<#cccccc>{GetString("Medium.TeamNeutral")}</color>",
        };
    }

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;

        if (seer == null || seen == null) return "";
        if (seer.PlayerId != Player.PlayerId) return "";
        if (!divinationResults.TryGetValue(seen.PlayerId, out var result)) return "";

        var infoText = OptionRole.GetBool()
            ? $"<color={Utils.GetRoleColorCode(result.Role)}>{GetString(result.Role.ToString())}</color>"
            : GetTeamText(result.Role.GetCustomRoleTypes());

        if (OptionShowDeathReason.GetBool())
        {
            var deathReason = Utils.GetDeathReason(result.DeathReason);
            return $"<size=65%><#ffffff>({deathReason})</color></size><size=80%>({infoText})</size>";
        }

        return $"\n<size=80%>({infoText})</size>";
    }

    private bool CanUseAbility(out string error)
    {
        if (!Player.IsAlive())
        {
            error = GetString("Medium.ErrorDead");
            return false;
        }
        if (!GameStates.IsMeeting)
        {
            error = GetString("Medium.ErrorNotMeeting");
            return false;
        }
        if (!awakened)
        {
            error = GetString("Medium.ErrorLocked");
            return false;
        }
        if (RemainingCount <= 0)
        {
            error = GetString("Medium.ErrorNoUses");
            return false;
        }
        if (onemeetingmaximum > 0 && meetingUsedCount >= onemeetingmaximum)
        {
            error = GetString("Medium.ErrorMeetingLimit");
            return false;
        }
        error = "";
        return true;
    }

    private void UseAbility(byte targetId)
    {
        var title = $"<#66a6ff>{GetString("Medium.Title")}</color>";

        if (!CanUseAbility(out var error))
        {
            Utils.SendMessage(error, Player.PlayerId, title);
            return;
        }

        var target = Utils.GetPlayerById(targetId);
        if (target == null || target.Data == null || target.Data.Disconnected)
        {
            Utils.SendMessage(GetString("Medium.ErrorNoPlayer"), Player.PlayerId, title);
            return;
        }
        if (target.IsAlive())
        {
            Utils.SendMessage(GetString("Medium.ErrorAlive"), Player.PlayerId, title);
            return;
        }

        usedCount++;
        meetingUsedCount++;

        var role = target.GetTellResults(Player);
        var deathReason = target.GetPlayerState()?.DeathReason ?? CustomDeathReason.etc;

        divinationResults[target.PlayerId] = new DivinationResult(role, deathReason);

        string roleText;
        if (OptionRole.GetBool())
            roleText = $"<b>{Utils.ColorString(Utils.GetRoleColor(role), GetString(role.ToString()))}</b>";
        else
            roleText = GetTeamText(role.GetCustomRoleTypes());

        string deathInfo = "";
        if (OptionShowDeathReason.GetBool())
        {
            var deathText = Utils.GetDeathReason(deathReason);
            deathInfo = $"\n{string.Format(GetString("Medium.DeathReason"), deathText)}";
        }

        var remaining = onemeetingmaximum > 0
            ? string.Format(GetString("RemainingOneMeetingCount"), Math.Min(onemeetingmaximum - meetingUsedCount, RemainingCount))
            : string.Format(GetString("RemainingCount"), RemainingCount);

        var text = string.Format(GetString("Medium.Result"), target.ColoredName(), roleText, deathInfo, remaining);
        Utils.SendMessage(text, Player.PlayerId, title);
    }

    /// <summary>/sp 番号: 会議中に、死んだ人の役職を霊視する</summary>
    public static void Command(PlayerControl pc, string id)
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInGame || pc == null) return;
        var medium = pc.GetRoleClass() as Medium ?? (pc.GetRoleClass() as MagicalGirl)?.Transformed as Medium;
        string title = Utils.ColorString(Utils.GetRoleColor(CustomRoles.Medium), GetString("Medium"));
        if (medium == null) Utils.SendMessage(string.Format(GetString("Medium.CommandOnly"), GetString("Medium")), pc.PlayerId, title);
        else if (!byte.TryParse(id, out var targetId)) Utils.SendMessage(GetString("Medium.CommandUsage"), pc.PlayerId, title);
        else medium.UseAbility(targetId);
    }
}
