using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using TownOfHostL.Attributes;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <remarks>TownOfHost-K (KYMario/TownOfHost-K@9236eeda・d7d0ed3b Modules/VentManager.cs CheckVentLimit・OptionHolder.cs CantUseVentMode / MaxInVentMode) を元にした (TownOfHost-hamo rar006/TownOfHost-hamo@f7b00a9e 経由)。</remarks>
public static class VentLimit
{
    static OptionItem enabled;
    static OptionItem banAtAlive;
    static OptionItem maxStay;

    public static void SetupCustomOption()
    {
        enabled = StringOptionItem.Create("VentLimit", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(Color.yellow)
            .SetGameMode(CustomGameMode.Standard).SetAnyMode();
        banAtAlive = IntegerOptionItem.Create("VentBanAtAlive", new(0, 15, 1), 0, TabGroup.ModMainSettings, false).SetParent(enabled)
            .SetValueFormat(OptionFormat.Players).SetZeroNotation(OptionZeroNotation.Off)
            .SetGameMode(CustomGameMode.Standard);
        maxStay = FloatOptionItem.Create("VentMaxStay", new(0f, 60f, 1f), 0f, TabGroup.ModMainSettings, false).SetParent(enabled)
            .SetValueFormat(OptionFormat.Seconds).SetZeroNotation(OptionZeroNotation.Infinity)
            .SetGameMode(CustomGameMode.Standard);
    }

    static bool IsActive => enabled != null && enabled.GetBool() && TownOfHostL.Core.Modes.ModeCatalog.IsPlain;

    static readonly Dictionary<byte, float> enteredAt = new();
    static bool banAnnounced;

    [GameModuleInitializer]
    public static void Init()
    {
        enteredAt.Clear();
        banAnnounced = false;
    }

    static bool IsBanned
    {
        get
        {
            var n = banAtAlive.GetInt();
            return n > 0 && Main.AllAlivePlayerControls.Count() <= n;
        }
    }

    public static bool OnEnterVent(PlayerPhysics physics, int ventId)
    {
        if (!IsActive || physics == null || physics.myPlayer == null) return false;
        var pc = physics.myPlayer;
        if (IsBanned)
        {
            if (!banAnnounced)
            {
                banAnnounced = true;
                Utils.SendMessageAutoSplit(string.Format(GetString("VentLimit.Banned"), banAtAlive.GetInt()), true, GetString("VentLimit.Title"));
            }
            _ = new LateTask(() => { if (physics != null && GameStates.IsInTask) physics.RpcBootFromVent(ventId); }, 0.5f, "VentLimit.Ban");
            return true;
        }
        if (maxStay.GetFloat() > 0f) enteredAt[pc.PlayerId] = Time.time;
        return false;
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.EveryMode)]
    static class FixedUpdatePatch
    {
        static float nextCheck;

        public static void Postfix(PlayerControl __instance)
        {
            if (!__instance.AmOwner || enteredAt.Count == 0 || !AmongUsClient.Instance.AmHost) return;
            if (Time.time < nextCheck) return;
            nextCheck = Time.time + 0.25f;
            if (!IsActive || !GameStates.IsInTask) { enteredAt.Clear(); return; }
            var limit = maxStay.GetFloat();
            var booted = 0;
            foreach (var (id, at) in enteredAt.ToArray())
            {
                var pc = Utils.GetPlayerById(id);
                if (pc == null || !RoleHooks.NowVentId.ContainsKey(id) || !pc.IsAlive())
                {
                    enteredAt.Remove(id);
                    continue;
                }
                if (Time.time - at < limit || booted >= 2) continue;
                booted++;
                enteredAt.Remove(id);
                var vent = RoleHooks.NowVentId[id];
                pc.MyPhysics.RpcBootFromVent(vent);
                Logger.Info($"{pc.Data?.PlayerName} をベントから押し出した ({limit} 秒)", nameof(VentLimit));
            }
        }
    }
}
