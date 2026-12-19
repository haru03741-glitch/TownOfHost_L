using System.Collections.Generic;
using AmongUs.GameOptions;
using HarmonyLib;
using UnityEngine;

using TownOfHostL.Attributes;
using TownOfHostL.Roles.AddOns.Common;

namespace TownOfHostL.Modules;

/// <summary>
/// 通常モードで、本編のかくれんぼの懐中電灯 (向いた先だけが見える円錐と、体の周りの小さな円) を持たせる。
///
/// 本編の客の PlayerControl.IsFlashlightEnabled は、手元の設定の GameMode が HideNSeek か (と UseFlashlight) だけを見て、
/// 試合の種類も役職も見ない。懐中電灯を点ける・消すのは AdjustLighting で、これは視界の半径
/// (ShipStatus.CalculateLightRadius) が変わった時・死んだ時・イントロの終わりにしか呼ばれない。
/// そこで客ごとに次の順で送る (2026-11-24 実機・本編の客):
///   1. かくれんぼ型の設定 (UseFlashlight と大きさ・視界の半径を少しずらす)。半径が変わるので客の手元で懐中電灯が点く
///   2. 少し後に、1 と同じ半径の通常の設定。半径が変わらないので懐中電灯はそのまま残る
/// 1 のままにすると客の手元の LogicOptionsNormal.GameOptions が空になり、毎フレームの例外で歩けなくなるので、すぐ 2 で戻す。
/// 戻した後も半径を動かすと消えるので、ずらした半径のまま送り続け、点け直すたびにずらす向きを替える。
/// 会議明け・停電・暗転などで半径が変わると消えるので、その後に点け直す。点け直しの間 (HoldSeconds) は客が止まる。
/// ホスト自身は手元の判定を書き換えて点ける (電文は要らない)。
/// </summary>
public static class Flashlight
{
    // 点け直すたびに足す・外す視界の倍率。半径が本編の Approximately で別の値になれば足りる
    private const float Shift = 0.02f;
    // かくれんぼ型の設定のままにしておく秒数。この間に客の FixedUpdate が少なくとも 1 回回ればよい
    private const float HoldSeconds = 0.4f;
    // イントロ・会議明けの後、視界の送り直し (暗転対策など) が落ち着くまで待つ秒数
    private const float AfterPhaseDelay = 2f;
    // 停電が始まった・直った後、視界が絞られ終わるまで待つ秒数
    private const float LightsDelay = 4f;
    // 送る視界の値が変わった後に点け直すまでの秒数 (続けて変わる時にまとめる)
    private const float AfterChangeDelay = 1f;
    // 点け直しを人ごとにずらす間隔と、同じ人を続けて点け直さない最短の間隔。
    // 1 回の点け直しは同じ客へ設定の全文を 2 本送るので、全員を同じ瞬間に送らず、同じ客へも詰めて送らない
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
    // 試合が始まって最初の Tick で決める (設定は試合中に変わらない)。毎フレームの判定を軽くする。
    // 試合の始めの初期化で決めると、属性 (AddLight) の初期化より先に走った時に前の試合の値を読む
    private static bool activeThisGame;
    private static bool activeKnown;

    private static bool GlobalOn => Options.FlashlightMode.GetBool();

    /// <summary>この試合で懐中電灯を使うか (通常モードで、全員か属性のどちらかが有効)。</summary>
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

    /// <summary>試合が終わった時に呼ぶ。点け直しの途中の印を残すと、ロビーでその人の設定が送られなくなる。</summary>
    public static void Clear()
    {
        holdUntil.Clear();
        armAt.Clear();
        afterHold.Clear();
        activeThisGame = false;
        activeKnown = true;
    }

    /// <summary>点け直しの最中か。最中は TOHL のふだんの設定の送信を止める (かくれんぼ型を上書きしない)。</summary>
    public static bool IsHolding(byte playerId) => holdUntil.ContainsKey(playerId);
    /// <summary>誰かの点け直しの最中か</summary>
    public static bool AnyHolding => holdUntil.Count > 0;

    // 点け直しの最中の客へ送らずに待たせている電文。客はかくれんぼ型の設定のままだと、役職 (SetRole) や
    // 能力のクールの数え直しを受けた時に手元の設定を読めず例外になるので、通常の設定へ戻した後で送る
    private static readonly Dictionary<byte, List<System.Action>> afterHold = new();

    /// <summary>playerId が点け直しの最中なら、終わって通常の設定を送った後で action を呼ぶ。最中でなければすぐ呼ぶ</summary>
    public static void RunAfterHold(byte playerId, System.Action action)
    {
        if (!IsHolding(playerId)) { action(); return; }
        if (!afterHold.TryGetValue(playerId, out var list)) afterHold[playerId] = list = new();
        list.Add(action);
    }

    /// <summary>懐中電灯を持つ全員の点け直しを予約する (GameManager を出し直して視界が配り直された時など)</summary>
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

    /// <summary>
    /// 1 人分の設定を組み終えた所で呼ぶ (PlayerGameOptionsSender.BuildGameOptions の最後)。
    /// 視界の値が変わったら点け直しを予約し、ずらしている人には半径のずれを足す。
    /// </summary>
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
        // GameManager を差し替えている窓の間は設定を送れない
        if (GameManagerWindow.InWindow) return;
        float now = Time.realtimeSinceStartup;
        TickIntroHold(now);

        bool inTask = InTaskNow();
        if (inTask && !wasInTask)
        {
            // イントロの後・会議明け。視界が配り直されるので、落ち着いてから点け直す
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
            // 1 回の Tick で点け直すのは 1 人まで。次の人は ArmStagger 後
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
            // ホストは手元の判定 (下のパッチ) で点くので、点け直しを促すだけ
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

    /// <summary>normal の値を写した、懐中電灯つきのかくれんぼ型の設定</summary>
    private static HideNSeekGameOptionsV12 BuildHns(IGameOptions normal, float crewLight, float impLight, float crewSize, float impSize)
    {
        var hns = new HideNSeekGameOptionsV12(new InnerNet.UnityLogger().Cast<Hazel.ILogger>());
        int count = GameData.Instance ? GameData.Instance.PlayerCount : 4;
        hns.SetRecommendations(Mathf.Max(count, 4), true);
        hns.MapId = normal.MapId;
        // 部屋そのものの値 (最大人数・言語) は部屋の設定と同じにする。公式鯖は、部屋と違う言語の入った設定を客へ送ったホストを
        // その場で切断する (かくれんぼ型の既定の言語のままだと日本語の部屋で切られる・2026-11-27 公式アジアで実測)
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

    // --- スマホのジョイスティック操作 ---
    // 本編の客は懐中電灯の向きを、ジョイスティック操作なら右のジョイスティック (HudManager.joystickR) で決める。
    // joystickR は HudManager.SetTouchType の中で、手元の設定の UseFlashlight が真の時にしか作られない。
    // SetTouchType は HUD ができた時と、イントロの終わり (GameManager.StartGame → HudManager.OnGameStart) の 0.3 秒後に呼ばれるので
    // (v19a・逆アセンブル)、ふだんの点け方では作られず、懐中電灯の向きが変わらない (タップ操作は画面に触れた位置で決めるので動く)。
    // そこで懐中電灯を持つスマホの客には、イントロの途中からかくれんぼ型の設定を送っておき、イントロの終わりを越えてから通常の設定へ戻す。
    // 戻すまでの間、その客は歩けない (イントロの後の少しの間だけ)。
    // 客は役職 (SetRole) を受けた時に、緊急会議の回数や能力のクールを手元の設定から読むので、
    // かくれんぼ型を送るのはイントロの役職の送り直し (Main.IsSetRoleFinished) が済んでからにする
    // ホストのイントロが終わってから戻すまでの秒数。客のイントロの終わりはホストと前後し、0.3 秒後の SetTouchType も
    // 重い端末では 0.7 秒ほど後になるので、その先まで待つ (1 秒では 3 台中 2 台が 10ms 差で間に合わなかった・2026-11-29 エミュ)
    private const float AfterIntroHold = 2.5f;
    // ホストのイントロの終わりが来なかった時に戻すまでの秒数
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

    // Tick から呼ぶ。役職の送り直しが済んだら、イントロの終わりまでのかくれんぼ型を送る
    private static void TickIntroHold(float now)
    {
        if (!introHoldPending || !Main.IsSetRoleFinished) return;
        // 役職の電文を送った LateTask の次の Tick で送る (電文の順は保たれるので、客は役職を先に処理する)
        if (setRoleSeenAt <= 0f) { setRoleSeenAt = now; return; }
        introHoldPending = false;
        // ホストのイントロが先に終わっていたら、客のイントロの終わりにも間に合わないので送らない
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
        if (introHeld.Count > 0) Logger.Info($"スマホの客 {introHeld.Count} 人へ、イントロの終わりまでかくれんぼ型の設定を送る", nameof(Flashlight));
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

    // かくれんぼ型を送った後、同じ半径の通常の設定へ戻す
    private static void FinishHold(byte id)
    {
        holdUntil.Remove(id);
        if (!shifted.Remove(id)) shifted.Add(id);
        var sender = SenderOf(id);
        if (sender == null) return;
        // 会議の電文より前に届くよう、組み直してすぐ送る (SendAllGameOptions を待たない)。
        // 止めていた間に溜まった変更もこれで送られる。dirty は残してよい (同じ中身は送り直さない)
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

    /// <summary>会議を開く直前に呼ぶ。かくれんぼ型のまま会議に入ると客の会議の画面が壊れるので、先に通常へ戻す。</summary>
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

    // RpcStartMeeting は本編の通報の処理に埋め込まれていて、普通の通報ではパッチが呼ばれない。
    // ホストは RPC を送る前に StartMeeting を手元で呼ぶので、そちらに掛ける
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

    // ホスト自身: 本編は設定の GameMode で判定するので、ホストの分はここで点ける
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
