using System.Collections.Generic;
using System.Linq;
using Hazel;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;

public sealed class Connector : PortedRole, IAdditionalWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Connector),
            player => new Connector(player),
            CustomRoles.Connector,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 79400,
            SetupOptionItem,
            "cnc",
            "#37c1e0",
            introSound: () => GetIntroSound(RoleTypes.Crewmate),
            assignInfo: new RoleAssignInfo(CustomRoles.Connector, CustomRoleTypes.Neutral)
            {
                AssignCountRule = new(0, 1, 1)
            }
        );

    public Connector(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        FollowDeath = OptionFollowDeath.GetBool();
        PartnerCanSense = OptionPartnerCanSense.GetBool();
        AddWinOnly = OptionAddWinOnly.GetBool();

        Connectors.Add(this);
        Holdings.SubscribeShared(CustomRoleManager.OnMurderPlayerOthers, OnMurderPlayerOthers);
    }

    public static OptionItem OptionFollowDeath;
    public static OptionItem OptionPartnerCanSense;
    public static OptionItem OptionAddWinOnly;

    enum OptionName
    {
        ConnectorFollowDeath,
        ConnectorPartnerCanSense,
        ConnectorAddWinOnly
    }

    private static bool FollowDeath;
    private static bool PartnerCanSense;
    private static bool AddWinOnly;

    public static HashSet<Connector> Connectors = new(15);
    public byte PartnerId = byte.MaxValue;
    private bool PartnerDead;

    public static readonly CustomRoles[] ExcludeFromPartner =
    {
        CustomRoles.GM,
        CustomRoles.Jester,
        CustomRoles.Ogre,
        CustomRoles.King,
        CustomRoles.Vega,
        CustomRoles.Altair,
        CustomRoles.Limiter,
        CustomRoles.Madonna,
        CustomRoles.Cupid,
        CustomRoles.Connector,
    };

    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 0);
        OptionFollowDeath = BooleanOptionItem.Create(RoleInfo, OptionName.ConnectorFollowDeath, true, false);
        OptionPartnerCanSense = BooleanOptionItem.Create(RoleInfo, OptionName.ConnectorPartnerCanSense, false, false);
        OptionAddWinOnly = BooleanOptionItem.Create(RoleInfo, OptionName.ConnectorAddWinOnly, false, false);
    }

    public override void Add()
    {
        if (!AmongUsClient.Instance.AmHost) return;

        var playerId = Player.PlayerId;
        List<PlayerControl> candidates = new();
        var rand = IRandom.Instance;

        foreach (var target in Main.AllPlayerControls)
        {
            if (playerId == target.PlayerId) continue;
            if (ExcludeFromPartner.Contains(target.GetCustomRole())) continue;
            candidates.Add(target);
        }

        if (candidates.Count == 0) return;

        var partner = candidates[rand.Next(candidates.Count)];
        PartnerId = partner.PlayerId;
        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} <=> {partner.GetNameWithRole().RemoveHtmlTags()}", "Connector");
    }
    public override void OnDestroy()
    {
        Connectors.Remove(this);
        if (Connectors.Count <= 0)
        {
        }
    }

    // 相方が(通殺/RPC経由で)死亡したときの後追い死。コネクター本人が殺された場合も相方を道連れにする。
    private static void OnMurderPlayerOthers(MurderInfo info)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        var target = info.AttemptTarget;

        foreach (var connector in Connectors.ToArray())
        {
            if (!FollowDeath) continue;
            if (connector.PartnerDead) continue;

            if (connector.PartnerId == target.PlayerId && connector.Player?.IsAlive() == true)
            {
                connector.PartnerDead = true;
                Kill.Suicide(connector.Player);
            }
            else if (connector.Player?.PlayerId == target.PlayerId)
            {
                var partner = Utils.GetPlayerById(connector.PartnerId);
                if (partner?.IsAlive() == true)
                {
                    connector.PartnerDead = true;
                    Kill.Suicide(partner);
                }
            }
        }
    }

    protected override void OnTick(float seconds) => PollFollowDeath();
    private static void PollFollowDeath()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (Connectors.Count == 0) return;

        foreach (var connector in Connectors.ToArray())
        {
            if (!FollowDeath) continue;
            if (connector.PartnerDead) continue;

            var partner = Utils.GetPlayerById(connector.PartnerId);
            if (partner == null) continue;

            bool connectorDead = connector.Player?.Data?.IsDead == true;
            bool partnerDead = partner.Data?.IsDead == true;

            if (partnerDead && connector.Player?.IsAlive() == true)
            {
                connector.PartnerDead = true;
                Kill.Suicide(connector.Player);
            }
            else if (connectorDead && partner.IsAlive())
            {
                connector.PartnerDead = true;
                Kill.Suicide(partner);
            }
        }
    }

    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!FollowDeath) return;
        if (PartnerDead) return;

        if (exiled.PlayerId == PartnerId && Player?.IsAlive() == true)
        {
            PartnerDead = true;
            Player.RpcExileV3(CustomDeathReason.etc, keepExisting: true);
        }
        else if (exiled.PlayerId == Player?.PlayerId)
        {
            var partner = Utils.GetPlayerById(PartnerId);
            if (partner?.IsAlive() == true)
            {
                PartnerDead = true;
                partner.RpcExileV3(CustomDeathReason.etc, keepExisting: true);
            }
        }
    }

    public override void OnPlayerDead(PlayerControl player)
    {
        if (player != null && GameStates.IsMeeting) CheckExileDeath(player.PlayerId);
    }
    private static void CheckExileDeath(byte deadPlayerId)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (Connectors.Count == 0) return;

        foreach (var connector in Connectors.ToArray())
        {
            if (!FollowDeath) continue;
            if (connector.PartnerDead) continue;

            if (connector.PartnerId == deadPlayerId && connector.Player?.IsAlive() == true)
            {
                connector.PartnerDead = true;
                connector.Player.RpcExileV3(CustomDeathReason.etc, keepExisting: true);
            }
            else if (connector.Player?.PlayerId == deadPlayerId)
            {
                var partner = Utils.GetPlayerById(connector.PartnerId);
                if (partner?.IsAlive() == true)
                {
                    connector.PartnerDead = true;
                    partner.RpcExileV3(CustomDeathReason.etc, keepExisting: true);
                }
            }
        }
    }

    public override string GetMark(PlayerControl seer, PlayerControl seen, bool _ = false)
    {
        seen ??= seer;

        if (seer.PlayerId == Player.PlayerId && seen.PlayerId == PartnerId)
            return Utils.ColorString(RoleInfo.RoleColor, "⛓");

        if (PartnerCanSense && seer.PlayerId == PartnerId && seen.PlayerId == Player.PlayerId)
            return Utils.ColorString(RoleInfo.RoleColor, "⛓");

        return "";
    }

    public bool CheckWin(ref CustomRoles winnerRole)
    {
        if (Player?.IsAlive() != true) return false;

        var partner = Utils.GetPlayerById(PartnerId);
        if (partner == null || !partner.IsAlive()) return false;

        var partnerWon = CustomWinnerHolder.WinnerIds.Contains(PartnerId);
        if (!partnerWon) return false;

        if (AddWinOnly && CustomWinnerHolder.WinnerIds.Contains(Player.PlayerId)) return false;

        return true;
    }
}
