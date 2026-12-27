using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Patches;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Moving : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Moving),
            player => new Moving(player),
            CustomRoles.Moving,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 33100,
            SetupOptionItem,
            "mv",
            "#00FF00"
        );

    public Moving(PlayerControl player) : base(RoleInfo, player)
    {
        TeleportCooldown = OptionTeleportCooldown.GetFloat();

        markedPos = null;
        hasMarked = false;
        cooldownLeft = 0f;

        SetPetAction(OnPet);
    }

    static OptionItem OptionTeleportCooldown;
    static float TeleportCooldown;

    enum OptionName { MovingTeleportCooldown }

    static void SetupOptionItem()
    {
        OptionTeleportCooldown = FloatOptionItem.Create(
            RoleInfo, OptionName.MovingTeleportCooldown,
            new(2.5f, 120f, 2.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
    }

    Vector2? markedPos;
    bool hasMarked;
    float cooldownLeft;

    void OnPet()
    {
        if (!Player.IsAlive()) return;
        if (!AmongUsClient.Instance.AmHost) return;

        if (!hasMarked)
        {
            markedPos = Player.transform.position;
            hasMarked = true;
            cooldownLeft = TeleportCooldown;
            Player.MarkDirtySettings();
            Player.RpcResetAbilityCooldown(sync: true);
            Utils.NotifyRoles();
            Utils.SendMessage(
                $"<color=#00ccff>{GetString("Moving.PointSet")}</size>",
                Player.PlayerId);
            return;
        }

        if (cooldownLeft > 0f) return;

        if (markedPos.HasValue)
        {
            var capturedPos = markedPos.Value;
            cooldownLeft = TeleportCooldown;
            Player.MarkDirtySettings();
            Player.RpcResetAbilityCooldown(sync: true);

            After(() =>
            {
                if (!Player.IsAlive()) return;
                Player.RpcSnapTo(capturedPos);
                Utils.AddGameLog("Moving",
                    string.Format(GetString("Moving.LogWarp"), Player.ColoredName(), capturedPos));
            }, 0.5f, $"Moving.Warp.{Player.PlayerId}");
        }
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!Player.IsAlive()) return;
        if (!hasMarked || cooldownLeft <= 0f) return;

        float prev = cooldownLeft;
        cooldownLeft -= Time.fixedDeltaTime;
        if (cooldownLeft < 0f) cooldownLeft = 0f;

        if (Mathf.FloorToInt(prev) != Mathf.FloorToInt(cooldownLeft))
        {
            Player.MarkDirtySettings();
        }
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = cooldownLeft > 0f ? cooldownLeft : TeleportCooldown;
        AURoleOptions.EngineerInVentMaxTime = 0f;
    }

    public override bool CanClickUseVentButton => false;
    public override bool OnEnterVent(PlayerPhysics physics, int ventId) => false;

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null,
        bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || seer.PlayerId != seen.PlayerId || !Player.IsAlive()) return "";
        if (isForMeeting) return "";

        string size = isForHud ? "" : "<size=60%>";
        string color = RoleInfo.RoleColorCode;

        if (!hasMarked)
            return $"{size}<color={color}>{GetString("Moving.HowToSet")}</color>";
        return $"{size}<color={color}>{GetString("Moving.HowToWarp")}</color>";
    }

}
