using System.Collections.Generic;
using AmongUs.GameOptions;
using HarmonyLib;
using UnityEngine;

using TownOfHostL.Attributes;
using TownOfHostL.Roles.AddOns.Common;

namespace TownOfHostL.Modules;

/// 会議明け・停電・暗転などで半径が変わると消えるので、その後に点け直す。点け直しの間 (HoldSeconds) は客が止まる。
public static class Flashlight
{
    private const float Shift = 0.02f;
    private const float HoldSeconds = 0.4f;
    // イントロ・会議明けの後、視界の送り直し (暗転対策など) が落ち着くまで待つ秒数
    private const float AfterPhaseDelay = 2f;
    private const float LightsDelay = 4f;
    private const float AfterChangeDelay = 1f;
    private const float ArmStagger = 0.15f;
    private const float MinArmInterval = 1.5f;

    private static readonly HashSet<byte> shifted = new();
    private static readonly Dictionary<byte, float> armAt = new();
    private static readonly Dictionary<byte, float> holdUntil = new();
    private static readonly Dictionary<byte, (float Crew, float Imp)> lastBase = new();
    private static readonly List<byte> work = new();
    private static readonly Dictionary<byte, float> lastArmAt = new();
    private static float nextArmSlot;
    private static bool wasInTask;
    private static float inTaskSince;
    private static bool lightsWere;
    private static float nextLightsCheck;
    private static bool activeThisGame;
    private static bool activeKnown;

    private static bool GlobalOn => Options.FlashlightMode.GetBool();

    public static bool Active
        => Options.CurrentGameMode == CustomGameMode.Standard
           && GameOptionsManager.Instance != null && GameOptionsManager.Instance.currentGameMode == GameModes.Normal
           && (GlobalOn || AddLight.FlashlightOn);

    public static bool Has(PlayerControl pc)
        => pc != null && pc.Data != null && !pc.Data.IsDead && !pc.Data.Disconnected
           && (GlobalOn || (AddLight.FlashlightOn && AddLight.IsThisRole(pc.PlayerId)));

    private static (float Crew, float Imp) Sizes(PlayerControl pc)
    {
        if (AddLight.FlashlightOn && AddLight.IsThisRole(pc.PlayerId)) return (AddLight.FlashlightSize, AddLight.FlashlightSize);
        return (Options.FlashlightCrewSize.GetFloat(), Options.FlashlightImpostorSize.GetFloat());
    }

    [GameModuleInitializer]
    public static void Init()
    {
        shifted.Clear();
        armAt.Clear();
        holdUntil.Clear();
        lastBase.Clear();
        lastArmAt.Clear();
        nextArmSlot = 0f;
        wasInTask = false;
        inTaskSince = 0f;
        lightsWere = false;
        nextLightsCheck = 0f;
        activeKnown = false;
        introHeld.Clear();
        introHoldPending = false;
        afterHold.Clear();
    }

    public static void Clear()
    {
        holdUntil.Clear();
        armAt.Clear();
        afterHold.Clear();
        activeThisGame = false;
        activeKnown = true;
    }

    public static bool IsHolding(byte playerId) => holdUntil.ContainsKey(playerId);
    public static bool AnyHolding => holdUntil.Count > 0;

    private static readonly Dictionary<byte, List<System.Action>> afterHold = new();

    public static void RunAfterHold(byte playerId, System.Action action)
    {
        if (!IsHolding(playerId)) { action(); return; }
        if (!afterHold.TryGetValue(playerId, out var list)) afterHold[playerId] = list = new();
        list.Add(action);
    }

    public static void RequestAll()
    {
        if (!activeThisGame) return;
        foreach (var pc in Core.Players.All)
            if (Has(pc)) RequestArm(pc.PlayerId, AfterChangeDelay);
    }

    private static void RequestArm(byte playerId, float delay)
    {
        float at = Time.realtimeSinceStartup + delay;
        if (!armAt.TryGetValue(playerId, out var cur) || cur < at) armAt[playerId] = at;
    }

    public static void ApplyGameOptions(PlayerControl player, IGameOptions opt)
    {
        if (!AmongUsClient.Instance.AmHost || !Active || !Has(player)) return;
        byte id = player.PlayerId;
        float crew = opt.GetFloat(FloatOptionNames.CrewLightMod);
        float imp = opt.GetFloat(FloatOptionNames.ImpostorLightMod);
        if (!lastBase.TryGetValue(id, out var b) || !Mathf.Approximately(b.Crew, crew) || !Mathf.Approximately(b.Imp, imp))
        {
            lastBase[id] = (crew, imp);
            RequestArm(id, AfterChangeDelay);
        }
        // 暗転中 (視界 0) は真っ暗のままにする
        if (crew <= 0f && imp <= 0f) return;
        if (shifted.Contains(id))
        {
            opt.SetFloat(FloatOptionNames.CrewLightMod, crew + Shift);
            opt.SetFloat(FloatOptionNames.ImpostorLightMod, imp + Shift);
        }
    }

    private static bool InTaskNow()
        => GameStates.IsInTask && Main.introDestroyed && ShipStatus.Instance && !ExileController.Instance;

    private static void Tick()
    {
        if (!activeKnown)
        {
            activeThisGame = Active;
            activeKnown = true;
        }
        if (!activeThisGame || !AmongUsClient.Instance.AmHost) return;
        if (GameManagerWindow.InWindow) return;
        float now = Time.realtimeSinceStartup;
        TickIntroHold(now);

        bool inTask = InTaskNow();
        if (inTask && !wasInTask)
        {
            inTaskSince = now;
            foreach (var pc in Core.Players.All)
                if (Has(pc)) RequestArm(pc.PlayerId, AfterPhaseDelay);
        }
        wasInTask = inTask;

        if (now >= nextLightsCheck)
        {
            nextLightsCheck = now + 0.25f;
            bool lights = inTask && Utils.IsActive(SystemTypes.Electrical);
            if (lights != lightsWere)
            {
                lightsWere = lights;
                foreach (var pc in Core.Players.All)
                    if (Has(pc)) RequestArm(pc.PlayerId, LightsDelay);
            }
        }

        if (holdUntil.Count > 0)
        {
            work.Clear();
            foreach (var (id, until) in holdUntil) if (now >= until) work.Add(id);
            foreach (var id in work) FinishHold(id);
        }

        if (armAt.Count == 0 || !inTask || now - inTaskSince < AfterPhaseDelay) return;
        // 暗転対策の戻し (SetRole を直接書いて送る) が済むまでは点け直さない
        if (AntiBlackout.IsRevertPending) return;
        work.Clear();
        foreach (var (id, at) in armAt) if (now >= at) work.Add(id);
        foreach (var id in work)
        {
            if (now < nextArmSlot) break;
            var pc = Core.Players.ById(id);
            if (pc == null || !Has(pc)) { armAt.Remove(id); continue; }
            if (IsHolding(id)) continue;
            if (PlayerState.GetByPlayerId(id)?.IsBlackOut == true) continue;
            if (lastArmAt.TryGetValue(id, out var last) && now - last < MinArmInterval) continue;
            armAt.Remove(id);
            lastArmAt[id] = now;
            nextArmSlot = now + ArmStagger;
            Arm(pc);
        }
    }

    private static PlayerGameOptionsSender SenderOf(byte playerId)
    {
        foreach (var s in GameOptionsSender.AllSenders)
            if (s is PlayerGameOptionsSender ps && ps.player != null && ps.player.PlayerId == playerId) return ps;
        return null;
    }

    private static void Arm(PlayerControl pc)
    {
        if (pc.AmOwner)
        {
            pc.AdjustLighting();
            return;
        }
        var sender = SenderOf(pc.PlayerId);
        if (sender == null || pc.LacksClient("Flashlight")) return;
        var normal = sender.BuildGameOptions();
        if (normal == null) return;
        byte id = pc.PlayerId;
        bool nowShifted = shifted.Contains(id);
        float crew = normal.GetFloat(FloatOptionNames.CrewLightMod) - (nowShifted ? Shift : 0f);
        float imp = normal.GetFloat(FloatOptionNames.ImpostorLightMod) - (nowShifted ? Shift : 0f);
        if (crew <= 0f && imp <= 0f) return;
        float next = nowShifted ? 0f : Shift;
        var (crewSize, impSize) = Sizes(pc);

        var hns = BuildHns(normal, crew + next, imp + next, crewSize, impSize);
        holdUntil[id] = Time.realtimeSinceStartup + HoldSeconds;
        sender.SendRaw(hns.Cast<IGameOptions>());
        Logger.Info($"{pc.Data?.PlayerName}: 懐中電灯を点ける (視界 {crew:0.00}/{imp:0.00} + {next}・"
            + $"map {hns.MapId}・imp {hns.NumImpostors}・max {hns.MaxPlayers}・kw {(uint)hns.Keywords}・speed {hns.PlayerSpeedMod:0.###}・kcd {hns.KillCooldown:0.###}・kdist {hns.KillDistance}・"
            + $"size {crewSize:0.##}/{impSize:0.##})", nameof(Flashlight));
    }

    private static HideNSeekGameOptionsV12 BuildHns(IGameOptions normal, float crewLight, float impLight, float crewSize, float impSize)
    {
        var hns = new HideNSeekGameOptionsV12(new InnerNet.UnityLogger().Cast<Hazel.ILogger>());
        int count = GameData.Instance ? GameData.Instance.PlayerCount : 4;
        hns.SetRecommendations(Mathf.Max(count, 4), true);
        hns.MapId = normal.MapId;
        hns.MaxPlayers = normal.MaxPlayers;
        hns.Keywords = normal.Keywords;
        hns.NumImpostors = normal.NumImpostors;
        hns.PlayerSpeedMod = normal.GetFloat(FloatOptionNames.PlayerSpeedMod);
        hns.KillCooldown = normal.GetFloat(FloatOptionNames.KillCooldown);
        hns.KillDistance = normal.GetInt(Int32OptionNames.KillDistance);
        hns.CrewLightMod = crewLight;
        hns.ImpostorLightMod = impLight;
        hns.useFlashlight = true;
        hns.CrewmateFlashlightSize = crewSize;
        hns.ImpostorFlashlightSize = impSize;
        return hns;
    }

    private static bool IsMobile(InnerNet.ClientData client)
        => client?.PlatformData?.Platform is Platforms.Android or Platforms.IPhone;

    private const float AfterIntroHold = 2.5f;
    private const float IntroHoldCap = 12f;
    private static readonly List<byte> introHeld = new();
    private static bool introHoldPending;
    private static bool hostIntroEnded;
    private static float setRoleSeenAt;

    private static void OnIntroBegin()
    {
        introHeld.Clear();
        hostIntroEnded = false;
        setRoleSeenAt = 0f;
        introHoldPending = AmongUsClient.Instance.AmHost && Active;
    }

    private static void TickIntroHold(float now)
    {
        if (!introHoldPending || !Main.IsSetRoleFinished) return;
        if (setRoleSeenAt <= 0f) { setRoleSeenAt = now; return; }
        introHoldPending = false;
        if (hostIntroEnded || GameStates.IsMeeting) return;
        StartIntroHold(now);
    }

    private static void StartIntroHold(float now)
    {
        foreach (var pc in Core.Players.All)
        {
            if (pc.AmOwner || !Has(pc) || !IsMobile(pc.GetClient())) continue;
            Arm(pc);
            if (!holdUntil.ContainsKey(pc.PlayerId)) continue;
            holdUntil[pc.PlayerId] = now + IntroHoldCap;
            lastArmAt[pc.PlayerId] = now;
            introHeld.Add(pc.PlayerId);
        }
        if (introHeld.Count > 0) Logger.Info($"スマホのプレイヤー {introHeld.Count} 人へ、イントロの終わりまでかくれんぼ型の設定を送る", nameof(Flashlight));
    }

    private static void OnHostIntroEnd()
    {
        hostIntroEnded = true;
        if (introHeld.Count == 0) return;
        float until = Time.realtimeSinceStartup + AfterIntroHold;
        foreach (var id in introHeld)
            if (holdUntil.ContainsKey(id)) holdUntil[id] = until;
        introHeld.Clear();
    }

    [HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.CoBegin))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class IntroBeginPatch
    {
        public static void Postfix()
        {
            try { OnIntroBegin(); }
            catch (System.Exception ex) { Logger.Exception(ex, nameof(Flashlight)); }
        }
    }

    [HarmonyPatch(typeof(HudManager), nameof(HudManager.OnGameStart))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class HostIntroEndPatch
    {
        public static void Postfix()
        {
            try { if (AmongUsClient.Instance.AmHost) OnHostIntroEnd(); }
            catch (System.Exception ex) { Logger.Exception(ex, nameof(Flashlight)); }
        }
    }

    private static void FinishHold(byte id)
    {
        holdUntil.Remove(id);
        if (!shifted.Remove(id)) shifted.Add(id);
        var sender = SenderOf(id);
        if (sender == null) return;
        sender.SetDirty();
        try { sender.SendGameOptions(); }
        catch (System.Exception ex) { Logger.Exception(ex, nameof(Flashlight)); }
        if (afterHold.Remove(id, out var actions))
        {
            foreach (var action in actions)
            {
                try { action(); }
                catch (System.Exception ex) { Logger.Exception(ex, nameof(Flashlight)); }
            }
        }
    }

    public static void BeforeMeeting()
    {
        if (holdUntil.Count == 0) return;
        work.Clear();
        work.AddRange(holdUntil.Keys);
        foreach (var id in work) FinishHold(id);
    }

    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.FixedUpdate))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class TickPatch
    {
        public static void Postfix() => Tick();
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class GameEndPatch
    {
        public static void Postfix() => Clear();
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.StartMeeting))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class MeetingPatch
    {
        public static void Prefix()
        {
            try { if (AmongUsClient.Instance.AmHost) BeforeMeeting(); }
            catch (System.Exception ex) { Logger.Exception(ex, nameof(Flashlight)); }
        }
    }

    private static bool HostHas
        => AmongUsClient.Instance && AmongUsClient.Instance.AmHost && !LobbyBehaviour.Instance && Active && Has(PlayerControl.LocalPlayer);

#if ANDROID
    // Android の本編は IsFlashlightEnabled を this なしで呼ぶ所がある (スキャンの演出から・直前の判定の値が this の位置に残る)。
    // Harmony の入口はその値をオブジェクトとして読んで落ちるので、this を読まないフックで当てる
    [PluginModuleInitializer]
    public static void HookHostEnabled()
        => Platform.ThislessHook.AddPostfix(AccessTools.Method(typeof(PlayerControl), nameof(PlayerControl.IsFlashlightEnabled)), static (in Platform.ThislessHook.Args _, ref nint r) =>
        {
            if (TownOfHostL.Core.Modes.PatchBundleSet.StandardLive && (r & 0xFF) == 0 && HostHas) r = 1;
        });
#else
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.IsFlashlightEnabled))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class HostEnabledPatch
    {
        public static void Postfix(ref bool __result)
        {
            if (!__result && HostHas) __result = true;
        }
    }
#endif

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.AdjustLighting))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class HostLightingPatch
    {
        public static bool Prefix(PlayerControl __instance)
        {
            if (__instance != PlayerControl.LocalPlayer || !HostHas || !__instance.lightSource) return true;
            var (crewSize, impSize) = Sizes(__instance);
            float size = __instance.Data.Role != null && __instance.Data.Role.IsImpostor ? impSize : crewSize;
            __instance.SetFlashlightInputMethod();
            __instance.lightSource.SetupLightingForGameplay(true, size, __instance.TargetFlashlight ? __instance.TargetFlashlight.transform : null);
            return false;
        }
    }
}
