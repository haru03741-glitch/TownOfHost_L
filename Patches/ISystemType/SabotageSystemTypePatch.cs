using HarmonyLib;
using Hazel;
using TownOfHostL.Attributes;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

using TownOfHostL.Core.Modes;

namespace TownOfHostL.Patches.ISystemType;

[HarmonyPatch(typeof(SabotageSystemType), nameof(SabotageSystemType.UpdateSystem))]
[PatchBundle(PatchBundles.Standard)]
public static class SabotageSystemTypeUpdateSystemPatch
{
    private static bool isCooldownModificationEnabled;
    private static float modifiedCooldownSec;
    private static readonly LogHandler logger = Logger.Handler(nameof(SabotageSystemType));

    [GameModuleInitializer]
    public static void Initialize()
    {
        isCooldownModificationEnabled = Options.ModifySabotageCooldown.GetBool();
        modifiedCooldownSec = Options.SabotageCooldown.GetFloat();
    }

    public static bool Prefix([HarmonyArgument(0)] PlayerControl player, [HarmonyArgument(1)] MessageReader msgReader)
    {
        byte amount;
        {
            var newReader = MessageReader.Get(msgReader);
            amount = newReader.ReadByte();
            newReader.Recycle();
        }

        var nextSabotage = (SystemTypes)amount;
        logger.Info($"PlayerName: {player.GetNameWithRole()}, SabotageType: {nextSabotage}");

        if (!ModeCatalog.Current.AllowsSabotage) return false;
        if (FirstTurnMeeting.BeforeFirstMeeting) return false;
        if (IsDisabledType(nextSabotage)) return false;
        if (Modules.RuleEffects.Has(player, "nosab")) return false;
        if (Options.DeadImpostorCannotSabotage.GetBool() && !player.IsAlive() && !Roles.Ghost.DemonicSupporter.CanSabotage(player)) return false;
        if (!CustomRoleManager.OnSabotage(player, nextSabotage))
        {
            return false;
        }
        if (TownOfHostL.Roles.AddOns.Common.Minimum.BlocksSabotage(player)) return false;
        var roleClass = player.GetRoleClass();
        bool allowed;
        if (Roles.Ghost.DemonicSupporter.CanSabotage(player)) allowed = true;
        else if (roleClass is IKiller killer)
        {
            if (!killer.CanUseSabotageButton()) return false;
            allowed = roleClass.OnInvokeSabotage(nextSabotage);
        }
        else
        {
            allowed = CanSabotage(player);
        }
        if (allowed && TownOfHostL.Roles.AddOns.Common.MechanicalDeafness.TryReroll(player, nextSabotage, IsDisabledType)) return false;
        if (allowed)
        {
            Modules.AddonRules.Fire("sabotage", player);
            Modules.AbilityTrigger.On(Modules.AbilityTrigger.Kind.Sabotage, player);
        }
        return allowed;
    }
    private static bool IsDisabledType(SystemTypes type) => type switch
    {
        SystemTypes.Reactor or SystemTypes.Laboratory or SystemTypes.HeliSabotage => Options.DisableSabotageReactor.GetBool(),
        SystemTypes.LifeSupp => Options.DisableSabotageO2.GetBool(),
        SystemTypes.Electrical => Options.DisableSabotageLights.GetBool(),
        SystemTypes.Comms => Options.DisableSabotageComms.GetBool(),
        SystemTypes.MushroomMixupSabotage => Options.DisableSabotageMushroom.GetBool(),
        _ => false,
    };
    private static bool CanSabotage(PlayerControl player)
    {
        if (!player.Is(CustomRoleTypes.Impostor))
        {
            return false;
        }
        return true;
    }
    public static void Postfix(SabotageSystemType __instance, bool __runOriginal )
    {
        var reduction = TownOfHostL.Roles.Madmate.MadWare.RemoveSabotageCooldown;
        if (!__runOriginal || (!isCooldownModificationEnabled && reduction == 0f) || !AmongUsClient.Instance.AmHost)
        {
            return;
        }
        __instance.Timer = UnityEngine.Mathf.Max(0f, (isCooldownModificationEnabled ? modifiedCooldownSec : __instance.Timer) + reduction);
        __instance.IsDirty = true;
    }
}

[HarmonyPatch(typeof(ElectricTask), nameof(ElectricTask.Initialize))]
[PatchBundle(PatchBundles.Standard)]
public static class ElectricTaskInitializePatch
{
    public static void Postfix()
    {
        Utils.MarkEveryoneDirtySettings();
        if (!GameStates.IsMeeting)
            Utils.NotifyRoles(ForceLoop: true);
    }
}
[HarmonyPatch(typeof(ElectricTask), nameof(ElectricTask.Complete))]
[PatchBundle(PatchBundles.Standard)]
public static class ElectricTaskCompletePatch
{
    public static void Postfix()
    {
        Utils.MarkEveryoneDirtySettings();
        if (!GameStates.IsMeeting)
            Utils.NotifyRoles(ForceLoop: true);
    }
}
