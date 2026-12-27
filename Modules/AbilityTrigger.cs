using System.Collections.Generic;
using Hazel;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class AbilityTrigger
{
    private const float Gap = 0.5f;
    private static readonly Dictionary<byte, float> usedAt = new();
    private static float pressedAt;

    private static bool HasPetAbility(PlayerControl pc) => pc.GetRoleClass() is IUsePetButton { UsesPet: true };

    public static bool ShowsButton(PlayerControl pc) => Options.CurrentGameMode == CustomGameMode.Standard && HasPetAbility(pc);

    public static bool Playing => GameStates.InMatch && !MeetingHud.Instance && !ExileController.Instance && !IntroCutscene.Instance;

    private static bool CanActNow(PlayerControl pc)
    {
        if (!AmongUsClient.Instance.AmHost || !pc || pc.Data == null || !pc.IsAlive() || pc.Data.IsDead || pc.Data.Disconnected) return false;
        if (!GameStates.IsInTask || GameStates.IsMeeting || GameStates.InMeetingWindow || ExileController.Instance || FirstTurnMeeting.BeforeFirstMeeting) return false;
        if (pc.inVent || pc.inMovingPlat || pc.onLadder || pc.walkingToVent) return false;
        var anim = pc.MyPhysics?.Animations;
        return anim == null || !(anim.IsPlayingEnterVentAnimation() || anim.IsPlayingAnyLadderAnimation());
    }

    private static void Use(PlayerControl pc)
    {
        if (!CanActNow(pc) || !ShowsButton(pc)) return;
        float now = Time.realtimeSinceStartup;
        if (usedAt.TryGetValue(pc.PlayerId, out var at) && now - at < Gap * 0.8f) return;
        usedAt[pc.PlayerId] = now;
        PetAbility.Activate(pc);
    }

    public static void Press()
    {
        var me = PlayerControl.LocalPlayer;
        if (!me || me.Data == null || me.Data.IsDead || !Playing || !me.CanMove) return;
        if (HudManager.InstanceExists && HudManager.Instance.Chat && HudManager.Instance.Chat.IsOpenOrOpening) return;
        if (Time.realtimeSinceStartup - pressedAt < Gap) return;
        pressedAt = Time.realtimeSinceStartup;
        var client = AmongUsClient.Instance;
        if (client.AmHost) { Use(me); return; }
        if (!Net.ModClientSync.IsLinked) return;
        var w = client.StartRpcImmediately(me.NetId, (byte)CustomRPC.AbilityKey, SendOption.Reliable, client.HostId);
        w.Write(true);
        client.FinishRpcImmediately(w);
    }

    public static void Receive(PlayerControl pc, MessageReader r)
    {
        if (AmongUsClient.Instance.AmHost && pc) Use(pc);
    }
}
