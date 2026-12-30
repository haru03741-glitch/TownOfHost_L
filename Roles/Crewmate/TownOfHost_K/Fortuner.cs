using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using MS.Internal.Xml.XPath;

using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Madmate;
using static UnityEngine.GraphicsBuffer;
namespace TownOfHostL.Roles.Crewmate;

public sealed class Fortuner : PortedRole, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Fortuner),
            player => new Fortuner(player),
            CustomRoles.Fortuner,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 31500,
            SetUpOptionItem,
            "fo",
            "#34f098",
            true
        );
    public Fortuner(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.True
    )
    {
        Awakened = !OptionAwakening.GetBool() || OptionRemoveAwakenTask.GetInt() < 1;
        UseCount = OptionUseCount.GetInt();
        cooldown = OptionCooldown.GetFloat();
        RemoveAwakenTaskcount = OptionRemoveAwakenTask.GetInt();
        IsGiveOne = OptionGiveOne.GetBool();

        GiveAddons = OptionGiveAddons.GetNowRoleValue();
        giveplayerid = new();
    }
    List<byte> giveplayerid = new();
    int UseCount; static OptionItem OptionUseCount;
    float cooldown; static OptionItem OptionCooldown;
    bool Awakened; static OptionItem OptionAwakening;
    static int RemoveAwakenTaskcount; static OptionItem OptionRemoveAwakenTask;
    static bool IsGiveOne; static OptionItem OptionGiveOne;
    static List<CustomRoles> GiveAddons = new(); static AssignOptionItem OptionGiveAddons;
    enum OptionName
    {
        AwakeningTaskcount,
        FortunerAddGiveAddon,
        FortunerGiveOne
    }
    public static CustomRoles[] DefaltAddon =
    [
        CustomRoles.Autopsy,
        CustomRoles.AddLight,CustomRoles.AddLight,CustomRoles.AddLight,
        CustomRoles.Guesser,
        CustomRoles.TieBreaker,CustomRoles.TieBreaker,
        CustomRoles.Management,CustomRoles.Management,
        CustomRoles.Guarding,CustomRoles.Guarding,
        CustomRoles.AddWatch,CustomRoles.AddWatch,
        CustomRoles.Revenger,
        CustomRoles.PlusVote,
        CustomRoles.AddSeer,
        CustomRoles.Sunglasses,
        CustomRoles.VIP
    ];
    public static CustomRoles[] RemoveAddon =
    [
        CustomRoles.Workhorse,
        CustomRoles.LastImpostor,
        CustomRoles.CompleteCrew,
    ];

    public static void SetUpOptionItem()
    {
        OptionUseCount = IntegerOptionItem.Create(RoleInfo, GeneralOption.OptionCount, new(1, 30, 1), 1, false);
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, OptionBaseCoolTime, 30, false).SetValueFormat(OptionFormat.Seconds);
        OptionAwakening = BooleanOptionItem.Create(RoleInfo, GeneralOption.TaskAwakening, true, false);
        OptionRemoveAwakenTask = IntegerOptionItem.Create(RoleInfo, OptionName.AwakeningTaskcount, new(0, 297, 1), 5, false, OptionAwakening);
        OptionGiveOne = BooleanOptionItem.Create(RoleInfo, OptionName.FortunerGiveOne, true, false);
        OptionGiveAddons = AssignOptionItem.Create(RoleInfo, OptionName.FortunerAddGiveAddon, 0, false, null, false, false, false, false, true, RemoveAddon);
        Options.OverrideTasksData.Create(RoleInfo);
    }
    public override RoleTypes? AfterMeetingRole => MyTaskState.IsTaskFinished ? RoleTypes.Impostor : RoleTypes.Crewmate;
    bool IKiller.CanUseSabotageButton() => false;
    bool IKiller.CanUseImpostorVentButton() => false;
    bool IKiller.IsKiller => false;
    bool IKiller.CanUseKillButton() => MyTaskState.IsTaskFinished && UseCount > 0;
    float IKiller.CalculateKillCooldown() => cooldown;
    void IKiller.OnCheckMurderAsKiller(MurderInfo info)
    {
        if (UseCount <= 0)
        {
            info.DoKill = false;
            return;
        }
        var (killer, target) = info.AttemptTuple;
        if (target.Is(CustomRoles.MadPsycho))
        {
            info.DoKill = false;

            PlayerState.GetByPlayerId(Player.PlayerId).DeathReason = MadPsycho.deathReasons[MadPsycho.OptionDeathReason.GetValue()];
            Kill.Force(target, Player);
            return;
        }
        giveplayerid.Add(info.AppearanceTarget.PlayerId);
        Logger.Info($"{info.AppearanceTarget.PlayerId}-{UseCount}", "F<EGTfaAr>or<canoacw>tu<na!>n<ruanor1>er".RemoveHtmlTags());
        info.DoKill = false;
        UseCount--;
        Player.SetKillCooldown(target: info.AppearanceTarget);
        Utils.NotifyRoles();
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(false);
    }
    public override string GetProgressText(bool comms = false)
        => MyTaskState.IsTaskFinished ? $"<{(UseCount > 0 ? RoleInfo.RoleColorCode : "#cccccc")}> ({UseCount})</color>" : "";
    public override CustomRoles Misidentify() => Awakened ? CustomRoles.NotAssigned : CustomRoles.Crewmate;
    public override bool OnCompleteTask()
    {
        if (MyTaskState.HasCompletedEnoughCountOfTasks(RemoveAwakenTaskcount) && !Awakened)
        {
            Awakened = true;
            Utils.NotifyRoles();
        }
        if (Player.IsAlive() && MyTaskState.IsTaskFinished)
        {
            Player.RpcSetRoleDesync(RoleTypes.Impostor, Player.GetClientId());
            After(() =>
            {
                Player.SetKillCooldown();
                Utils.NotifyRoles();
            }, 0.2f);
        }
        return true;
    }

    public override void OnStartMeeting()
    {
        foreach (var id in giveplayerid)
        {
            var player = Utils.GetPlayerById(id);
            var role = CustomRoles.NotAssigned;
            var roletext = "";
            if (player.IsAlive())
            {
                var giveadd = GiveAddons.Where(add => CanGiveAddon(player, add)).OrderBy(x => Guid.NewGuid()).ToList();
                if (giveadd.Count <= 0)
                {
                    role = DefaltAddon[IRandom.Instance.Next(DefaltAddon.Count())];
                    player.RpcChangeRole(role);
                    Logger.Info($"Give({Player.PlayerId}): {player.PlayerId} + {role.Key()}", "Fortuner");
                }
                else if (IsGiveOne)
                {
                    role = giveadd[IRandom.Instance.Next(giveadd.Count())];
                    player.RpcChangeRole(role);
                    Logger.Info($"Give({Player.PlayerId}): {player.PlayerId} + {role.Key()}", "Fortuner");
                }
                else
                {
                    foreach (var addon in GiveAddons)
                    {
                        if (!CanGiveAddon(player, addon)) continue;
                        roletext += Utils.GetRoleColorAndName(addon);
                        player.RpcChangeRole(addon);
                        role = addon;

                        Logger.Info($"Give({Player.PlayerId}): {player.PlayerId} + {addon.Key()}", "Fortuner");
                    }
                }
            }
            if (role is not CustomRoles.NotAssigned || roletext != "")
            {
                if (roletext == "") roletext += Utils.GetRoleColorAndName(role);
                _ = new LateTask(() =>
                {
                    var send = string.Format(GetString("Fortune_Meg".RemoveHtmlTags()), roletext);
                    Utils.SendMessage(send, player.PlayerId);
                    RoleHooks.MeetingStartMessages.Add((player.PlayerId, send, ""));
                }, 5.5f, "forsendmeg");
            }
        }
        giveplayerid.Clear();
    }

    static bool CanGiveAddon(PlayerControl player, CustomRoles addon)
    {
        return true;
    }

    bool IKiller.OverrideKillButtonText(out string text)
    {
        text = GetString("Fortuner_AbilityButton");
        return true;
    }
}
