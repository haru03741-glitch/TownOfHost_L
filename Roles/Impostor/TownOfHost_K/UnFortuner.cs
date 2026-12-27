using System.Collections.Generic;
using System.Linq;
using Hazel;

using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Madmate;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.AddOns.Common;
using System;

namespace TownOfHostL.Roles.Impostor;

public sealed class UnFortuner : PortedRole, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(UnFortuner),
            player => new UnFortuner(player),
            CustomRoles.UnFortuner,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 7900,
            SetupOptionItem,
            "Uf"
        );
    public UnFortuner(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCooldown = OptionKillCoolDown.GetFloat();
        UseCount = OptionUseCount.GetInt();
        cooldown = OptionCooldown.GetFloat();
        IsGiveOne = OptionGiveOne.GetBool();

        GiveAddons = OptionGiveAddons.GetNowRoleValue();
        giveplayerid = new();
    }
    static float KillCooldown; static OptionItem OptionKillCoolDown;
    List<byte> giveplayerid = new();
    int UseCount; static OptionItem OptionUseCount;
    float cooldown; static OptionItem OptionCooldown;
    static bool IsGiveOne; static OptionItem OptionGiveOne;
    static List<CustomRoles> GiveAddons = new(); static AssignOptionItem OptionGiveAddons;
    enum OptionName
    {
        FortunerAddGiveAddon,
        FortunerGiveOne
    }
    static void SetupOptionItem()
    {
        OptionKillCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, OptionBaseCoolTime, 30f, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionUseCount = IntegerOptionItem.Create(RoleInfo, GeneralOption.OptionCount, new(1, 30, 1), 1, false);
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, OptionBaseCoolTime, 30, false).SetValueFormat(OptionFormat.Seconds);
        OptionGiveOne = BooleanOptionItem.Create(RoleInfo, OptionName.FortunerGiveOne, true, false);
        OptionGiveAddons = AssignOptionItem.Create(RoleInfo, OptionName.FortunerAddGiveAddon, 0, false, null, false, false, false, false, true, Fortuner.RemoveAddon);
    }
    float IKiller.CalculateKillCooldown() => KillCooldown;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = cooldown;
    }
    public override string GetProgressText(bool comms = false)
        => $"<{(UseCount > 0 ? RoleInfo.RoleColorCode : "#cccccc")}> ({UseCount})</color>";
    bool IUsePhantomButton.UseOneclickButton => 0 < UseCount;
    bool IUsePhantomButton.IsPhantomRole => 0 < UseCount;
    public override bool CanUseAbilityButton() => 0 < UseCount;
    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        if (UseCount <= 0)
        {
            AdjustKillCooldown = true;
            ResetCooldown = null;
            return;
        }
        var target = Player.GetKillTarget(true);
        if (target is null)
        {
            AdjustKillCooldown = true;
            ResetCooldown = false;
            return;
        }
        if (target.GetRoleClass() is MadPsycho ms)
        {
            ms.Psycho(Player, 1);
            return;
        }
        AdjustKillCooldown = false;
        ResetCooldown = true;
        giveplayerid.Add(target.PlayerId);
        Logger.Info($"{target}-{UseCount}", "UnFortuner");
        UseCount--;
        Utils.NotifyRoles();

        /* キルク保持しつつ、ターゲットに守護天使ばりあを */
        float TurnTimer = 0;
        IUsePhantomButton.IPPlayerKillCooldown.TryGetValue(Player.PlayerId, out TurnTimer);
        Main.AllPlayerKillCooldown.TryGetValue(Player.PlayerId, out var killcool);
        if (MeetingStates.FirstMeeting && !Options.FixFirstKillCooldown.GetBool() && killcool > 10 &&
        (PlayerState.GetByPlayerId(Player.PlayerId)?.Is10secKillButton == true))
            killcool = 10;
        float cooldown = killcool - TurnTimer;
        if (cooldown <= 1) cooldown = 0.005f;

        Player.SetKillCooldown(cooldown, target: target);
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
                    role = Fortuner.DefaltAddon[IRandom.Instance.Next(Fortuner.DefaltAddon.Count())];
                    player.RpcChangeRole(role);
                    Logger.Info($"Give({Player.PlayerId}): {player.PlayerId} + {role}", "UnFortuner");
                }
                else if (IsGiveOne)// いっこだけ!
                {
                    role = giveadd[IRandom.Instance.Next(giveadd.Count())];
                    player.RpcChangeRole(role);
                    Logger.Info($"Give({Player.PlayerId}): {player.PlayerId} + {role}", "UnFortuner");
                }
                else//全部渡す!!
                {
                    foreach (var addon in GiveAddons)
                    {
                        if (!CanGiveAddon(player, addon)) continue;
                        roletext += Utils.GetRoleColorAndName(addon);
                        player.RpcChangeRole(addon);
                        role = addon;

                        Logger.Info($"Give({Player.PlayerId}): {player.PlayerId} + {addon}", "UnFortuner");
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

    public override string GetAbilityButtonText() => GetString("Fortuner_AbilityButton");
}
