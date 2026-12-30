using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Patches;

namespace TownOfHostL.Roles.Madmate;

public sealed class MadScream : PortedRole, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadScream),
            player => new MadScream(player),
            CustomRoles.MadScream,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 96300,
            SetupOptionItem,
            "Msc",
            "#FF1919"
        );

    public MadScream(PlayerControl player) : base(RoleInfo, player)
    {
        hasMarker = false;
        markerPosition = Vector2.zero;

        SetPetAction(OnPetUsed);
    }

    static OptionItem OptionCanUseVent;

    enum OptionName
    {
    }

    private bool hasMarker;
    private Vector2 markerPosition;

    static void SetupOptionItem()
    {
        OptionCanUseVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
    }

    public override bool CanClickUseVentButton => OptionCanUseVent.GetBool();

    public bool CanUseKillButton() => false;

    public override void OnSpawn(bool initialState = false)
    {
        SetPetAction(OnPetUsed);
    }

    private void OnPetUsed()
    {
        Logger.Info($"{Player.Data?.PlainName()}(MadScream)のOnPetUsedが呼ばれました " +
            $"IsAlive={Player.IsAlive()} hasMarker={hasMarker}", "MadScream");

        if (!Player.IsAlive() || hasMarker) return;

        hasMarker = true;
        markerPosition = Player.GetTruePosition();
        Utils.NotifyRoles(SpecifySeer: Player);

        Utils.SendMessage(GetString("MadScream.MarkerSet"), Player.PlayerId);

        Utils.AddGameLog("MadScream",
            string.Format(GetString("MadScream.LogMarker"), Player.ColoredName()));
    }

    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        if (!Is(info.AttemptTarget)) return true;

        if (hasMarker)
        {
            Player.RpcSnapTo(markerPosition);
        }

        Player.RpcSetRole(RoleTypes.Noisemaker, false);
        Player.SyncSettings();

        return true;
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || seer.PlayerId != seen.PlayerId || !Player.IsAlive()) return "";

        var prefix = isForHud ? "" : "<size=60%>";
        var c = RoleInfo.RoleColorCode;
        var stateText = hasMarker ? GetString("MadScream.Placed") : GetString("MadScream.HowTo");
        return $"{prefix}<color={c}>{stateText}</color>";
    }

}
