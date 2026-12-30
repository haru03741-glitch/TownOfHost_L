using System.Linq;
using AmongUs.GameOptions;
using Hazel;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

public sealed class BlackVisioner : PortedRole, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(BlackVisioner),
            player => new BlackVisioner(player),
            CustomRoles.BlackVisioner,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 9500,
            SetupOptionItem,
            "bv",
            "#ff1919",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );

    public BlackVisioner(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCooldown = OptionKillCooldown.GetFloat();
        SidekickCooldown = OptionSidekickCooldown.GetFloat();
        CanMadmateUseVent = OptionMadmateCanUseVent.GetBool();

        __blackVisioner = this;
    }

    static OptionItem OptionKillCooldown;
    static OptionItem OptionSidekickCooldown;
    static OptionItem OptionBlackMadMateSection;
    public static OptionItem OptionMadmateCanUseVent;

    enum OptionName
    {
        BlackVisionerSidekickCooldown,
        BlackVisionerMadmateCanUseVent
    }

    private float KillCooldown;
    private float SidekickCooldown;
    public static bool CanMadmateUseVent;

    private static BlackVisioner __blackVisioner;
    public static PlayerControl VisionerPlayer => __blackVisioner?.Player;
    public byte PartnerId = byte.MaxValue;
    private bool PartnerDead;

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 20f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionSidekickCooldown = FloatOptionItem.Create(RoleInfo, OptionName.BlackVisionerSidekickCooldown, new(0f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionMadmateCanUseVent = BooleanOptionItem.Create(RoleInfo, OptionName.BlackVisionerMadmateCanUseVent, true, false);

        OptionBlackMadMateSection = ObjectOptionitem.Create("BlackMadMateSettings", true, null, RoleInfo.Tab)
            .SetParent(Options.CustomRoleSpawnChances[CustomRoles.BlackVisioner])
            .SetParentRole(CustomRoles.BlackVisioner);
        var blackMadMateAddons = RoleAddAddons.Create(RoleInfo, CustomRoles.BlackMadMate, MadMate: true, DefaaultOn: true);
        blackMadMateAddons.GiveAddons.SetParent(OptionBlackMadMateSection);
    }

    public override void ApplyGameOptions(IGameOptions opt) => AURoleOptions.PhantomCooldown = SidekickCooldown;

    public bool CanUseSabotageButton() => true;
    public float CalculateKillCooldown() => KillCooldown;

    public override string GetAbilityButtonText() => "SK";

    bool IUsePhantomButton.IsPhantomRole => PartnerId == byte.MaxValue || PartnerDead;
    bool IUsePhantomButton.IsresetAfterKill => false;
    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        ResetCooldown = true;
        AdjustKillCooldown = true;

        if (PartnerId != byte.MaxValue && !PartnerDead) return;

        var target = Player.GetKillTarget(true);
        if (target == null) return;
        if (target.IsTeammate(Player)) return;

        target.RpcChangeRole(CustomRoles.BlackMadMate);
        SendRoleInfoNextMeeting(target.PlayerId);
        target.RpcSetRole(CanMadmateUseVent ? RoleTypes.Engineer : RoleTypes.Crewmate, true);
        target.MarkDirtySettings();

        RegisterPartner(target.PlayerId);
        Utils.NotifyRoles();
    }

    private enum RPC_type
    {
        SetPartner,
        SetPartnerDead
    }

    public void RegisterPartner(byte partnerId)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        PartnerId = partnerId;
        PartnerDead = false;
        ChangeColor();
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (PartnerId == byte.MaxValue || PartnerDead) return;
        if (Player?.Data == null || !Player.Data.IsDead) return;

        var partner = Utils.GetPlayerById(PartnerId);
        if (partner?.IsAlive() != true) return;

        PartnerDead = true;
        Kill.Suicide(partner);
    }

    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (PartnerId == byte.MaxValue || PartnerDead) return;
        if (exiled.PlayerId != Player.PlayerId) return;

        var partner = Utils.GetPlayerById(PartnerId);
        if (partner?.IsAlive() != true) return;

        PartnerDead = true;
        partner.RpcExileV3(CustomDeathReason.etc, keepExisting: true);
    }

    public override void ChangeColor()
    {
        if (!Player.IsAlive()) return;

        var looks = new System.Collections.Generic.List<(PlayerControl, byte)>();
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc == Player) continue;
            if (PartnerId != byte.MaxValue && !PartnerDead && pc.PlayerId == PartnerId) continue;

            looks.Add((pc, 15));
        }
        PortedHelpers.ShowPlainTo(Player, looks);
    }
}
