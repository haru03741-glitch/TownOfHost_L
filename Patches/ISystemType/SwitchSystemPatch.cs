using HarmonyLib;
using Hazel;
using TownOfHostL.Core;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Neutral;
using UnityEngine;

namespace TownOfHostL.Patches.ISystemType;

[HarmonyPatch(typeof(SwitchSystem), nameof(SwitchSystem.UpdateSystem))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
public static class SwitchSystemUpdateSystemPatch
{
    private static bool wasActive;

    public static bool Prefix(SwitchSystem __instance, [HarmonyArgument(0)] PlayerControl player, [HarmonyArgument(1)] MessageReader msgReader)
    {
        wasActive = __instance.IsActive;

        byte amount;
        {
            var newReader = MessageReader.Get(msgReader);
            amount = newReader.ReadByte();
            newReader.Recycle();
        }

        if (!AmongUsClient.Instance.AmHost)
        {
            return true;
        }
        // 停電サボタージュが鳴らされた場合は関係なし(ホスト名義で飛んでくるため誤爆注意)
        if (amount.HasBit(SwitchSystem.DamageSystem))
        {
            return true;
        }
        var isMadmate = PlayerTraits.IsMadmateForSabotage(player, player.GetRoleClass());
        if ((isMadmate && !Options.MadmateCanFixLightsOut.GetBool() && player.GetRoleClass() is not TownOfHostL.Roles.Madmate.MadWare) || PlayerTraits.IsClumsy(player) || !TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.CanFix(player, SystemTypes.Electrical))
        {
            return false;
        }
        if (GameMap.IsAirship)
        {
            var truePosition = player.GetTruePosition();
            if (Options.DisableAirshipViewingDeckLightsPanel.GetBool() && Vector2.Distance(truePosition, new(-12.93f, -11.28f)) <= 2f) return false;
            if (Options.DisableAirshipGapRoomLightsPanel.GetBool() && Vector2.Distance(truePosition, new(13.92f, 6.43f)) <= 2f) return false;
            if (Options.DisableAirshipCargoLightsPanel.GetBool() && Vector2.Distance(truePosition, new(30.56f, 2.12f)) <= 2f) return false;
        }

        // amount分だけ1を左にずらす
        // 各桁が各ツマミに対応する
        // 一番左のツマミが操作されたら(amount: 0) 00001
        // 一番右のツマミが操作されたら(amount: 4) 10000
        // ref: SwitchSystem.RepairDamage, SwitchMinigame.FixedUpdate
        var switchedKnob = (byte)(0b_00001 << amount);
        // ExpectedSwitches: すべてONになっているときのスイッチの上下状態
        // ActualSwitches: 実際のスイッチの上下状態
        // 操作されたツマミについて，ExpectedとActualで同じならそのツマミは既に直ってる
        var repair = (__instance.ActualSwitches & switchedKnob) != (__instance.ExpectedSwitches & switchedKnob);
        Logger.Info($"SwitchCondition actual: {__instance.ActualSwitches}, expected: {__instance.ExpectedSwitches}, player: {player?.name}, amount: {amount}, repair: {repair}", "SwitchSystem.UpdateSystem");

        // サボタージュによる破壊ではない && 配電盤を下げられなくするオプションがオン
        if (Options.BlockDisturbancesToSwitches.GetBool())
        {
            if (!repair)
            {
                __instance.IsDirty = true; //同期ずれ状態解消のため
                Logger.Info($"BlockDisturbances player: {player?.name}, amount: {amount}", "SwitchSystem.UpdateSystem");
                return false;
            }
        }

        if (player.GetRoleClass() is ISystemTypeUpdateHook systemTypeUpdateHook && !systemTypeUpdateHook.UpdateSwitchSystem(__instance, amount))
        {
            return false;
        }
        return true;
    }

    public static void Postfix(SwitchSystem __instance)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (wasActive != __instance.IsActive)
        {
            Utils.SyncAllSettings();
        }
    }
}
