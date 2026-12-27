using System.Collections.Generic;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Patches;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Impostor;

public sealed class EvilMoving : PortedRole, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(EvilMoving),
            player => new EvilMoving(player),
            CustomRoles.EvilMoving,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 4300,
            SetupOptionItem,
            "emv"
        );

    public EvilMoving(PlayerControl player) : base(RoleInfo, player)
    {
        TeleportCooldown = OptionTeleportCooldown.GetFloat();
        markedPos = null;
        hasMarked = false;
        cooldownLeft = 0f;
    }

    static OptionItem OptionTeleportCooldown;
    static float TeleportCooldown;

    enum OptionName { EvilMovingTeleportCooldown }

    Vector2? markedPos;
    bool hasMarked;
    float cooldownLeft;

    static void SetupOptionItem()
    {
        OptionTeleportCooldown = FloatOptionItem.Create(RoleInfo, OptionName.EvilMovingTeleportCooldown,
            new(2.5f, 120f, 2.5f), 30f, false).SetValueFormat(OptionFormat.Seconds);
    }

    public float CalculateKillCooldown() => Main.NormalOptions.KillCooldown;
    public bool CanUseSabotageButton() => true;
    public bool CanUseImpostorVentButton() => true;

    bool IUsePhantomButton.IsPhantomRole => true;
    bool IUsePhantomButton.IsresetAfterKill => false;
    bool IUsePhantomButton.UseOneclickButton => true;

    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        ResetCooldown = false;

        if (!Player.IsAlive()) return;
        if (cooldownLeft > 0f) return;

        if (!AmongUsClient.Instance.AmHost)
        {
            return;
        }

        OnPet();
    }

    public override void OnSpawn(bool initialState = false)
    {
        cooldownLeft = TeleportCooldown + 1.5f;
        Player.RpcResetAbilityCooldown(sync: true);
    }

    public override void Add()
    {
        markedPos = null;
        hasMarked = false;
        cooldownLeft = TeleportCooldown;
        SetPetAction(OnPet);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = cooldownLeft > 0f ? cooldownLeft : 0.1f;
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!Player.IsAlive()) return;

        Player.RpcResetAbilityCooldown(sync: true);
    }

    void OnPet()
    {
        if (!Player.IsAlive()) return;
        if (!AmongUsClient.Instance.AmHost) return;

        if (!hasMarked)
        {
            markedPos = Player.transform.position;
            hasMarked = true;
            cooldownLeft = TeleportCooldown;
            Player.RpcResetAbilityCooldown(sync: true);
            Utils.NotifyRoles();
            Utils.SendMessage($"<color=#ff4444>{GetString("EvilMoving.PointSet")}</color>", Player.PlayerId);
            return;
        }

        if (cooldownLeft > 0f) return;

        if (markedPos.HasValue)
        {
            var capturedPos = markedPos.Value;
            cooldownLeft = TeleportCooldown;
            Player.RpcResetAbilityCooldown(sync: true);

            After(() =>
            {
                if (!Player.IsAlive()) return;
                Player.RpcSnapTo(capturedPos);
                Utils.AddGameLog("EvilMoving",
                    string.Format(GetString("EvilMoving.LogWarp"), Player.ColoredName(), capturedPos));
            }, 0.5f, $"EvilMoving.Warp.{Player.PlayerId}");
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

}
