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
        // プラクティスで TOHL の役職を選ぶ前は、試合の準備が走っていない (役職を選んだ時と同じ準備を先に済ませる)
        if (GameStates.IsFreePlay && !GameStates.IsInGame) FreePlayRole.Prepare();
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
        if (Options.DeadImpostorCannotSabotage.GetBool() && !player.IsAlive()) return false;
        if (!CustomRoleManager.OnSabotage(player, nextSabotage))
        {
            return false;
        }
        if (TownOfHostL.Roles.AddOns.Common.Minimum.BlocksSabotage(player)) return false;
        var roleClass = player.GetRoleClass();
        bool allowed;
        if (roleClass is IKiller killer)
        {
            //そもそもサボタージュボタン使用不可ならサボタージュ不可
            if (!killer.CanUseSabotageButton()) return false;
            //その他処理が必要であれば処理
            allowed = roleClass.OnInvokeSabotage(nextSabotage);
        }
        else
        {
            allowed = CanSabotage(player);
        }
        // 機械音痴: 決めた確率で別のサボタージュに変える (変えた方を送り直し、元のは止める)
        if (allowed && TownOfHostL.Roles.AddOns.Common.MechanicalDeafness.TryReroll(player, nextSabotage, IsDisabledType)) return false;
        return allowed;
    }
    /// <summary>設定で無効にした種類のサボタージュか</summary>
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
        //サボタージュ出来ないキラー役職はサボタージュ自体をキャンセル
        if (!player.Is(CustomRoleTypes.Impostor))
        {
            return false;
        }
        return true;
    }
    public static void Postfix(SabotageSystemType __instance, bool __runOriginal /* Prefixの結果，本体処理が実行されたかどうか */ )
    {
        if (!__runOriginal || !isCooldownModificationEnabled || !AmongUsClient.Instance.AmHost)
        {
            return;
        }
        // サボタージュクールダウンを変更
        __instance.Timer = modifiedCooldownSec;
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
