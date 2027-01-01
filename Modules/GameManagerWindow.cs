using System;
using AmongUs.GameOptions;
using HarmonyLib;
using InnerNet;
using TownOfHostL.Attributes;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class GameManagerWindow
{
    private const float SpawnGap = 0.8f;
    private const float SendDelay = 0.2f;
    private const float Hold = 0.8f;
    private const float BetweenWindows = 1f;
    // 暗転させてから GameManager を消すまで (視界が暗くなり終えるまで)
    private const float CoverLead = 0.4f;
    private const float RepairDelay = 2f;

    private enum Phase { Idle, Cover, SpawnTemp, Send, DespawnTemp, SpawnNormal }

    private static Phase phase;
    private static float nextAt;
    private static float idleSince;
    private static int recoverTries;
    private static GameModes tempMode;
    private static Action onSend;
    private static Action onClosed;
    private static bool repairing;
    private static float repairAt = float.PositiveInfinity;

    public const float DimVision = 0.15f;
    private static readonly System.Collections.Generic.HashSet<byte> dimmed = new();

    public static bool InWindow => phase != Phase.Idle && GameStates.IsInGame;
    public static bool IsDimmed(byte playerId) => dimmed.Count > 0 && GameStates.IsInGame && dimmed.Contains(playerId);

    public static float CrewLightCompensation()
    {
        var ship = ShipStatus.Instance;
        if (!ship || !ship.Systems.TryGetValue(SystemTypes.Electrical, out var system)) return 1f;
        var lights = system.TryCast<SwitchSystem>();
        if (lights == null) return 1f;
        float radius = Mathf.Lerp(ship.MinLightRadius, ship.MaxLightRadius, lights.Level);
        if (radius <= 0.01f) return 1f;
        return Mathf.Clamp(ship.MaxLightRadius / radius, 1f, 10f);
    }

    [GameModuleInitializer]
    public static void Init()
    {
        phase = Phase.Idle;
        nextAt = 0f;
        idleSince = 0f;
        recoverTries = 0;
        onSend = null;
        onClosed = null;
        repairing = false;
        repairAt = float.PositiveInfinity;
        dimmed.Clear();
    }

    public static bool CanOpen()
    {
        if (phase != Phase.Idle) return false;
        if (Time.realtimeSinceStartup - idleSince < BetweenWindows) return false;
        if (!GameStates.IsInTask || GameStates.IsMeeting || MeetingHud.Instance || ExileController.Instance) return false;
        if (!Main.introDestroyed || !GameManager.Instance || !ShipStatus.Instance) return false;
        if (AntiBlackout.IsRevertPending || AntiBlackout.IsCached || Revive.HasHeldReport) return false;
        if (Flashlight.AnyHolding) return false;
        if (CustomWinnerHolder.WinnerTeam != CustomWinner.Default || AmongUsClient.Instance.IsGameOver) return false;
        return GameOptionsManager.Instance.currentGameMode == GameModes.Normal;
    }

    public static void Open(GameModes mode, Action send, Action closed)
    {
        var client = AmongUsClient.Instance;
        if (!client || !client.AmHost || phase != Phase.Idle) return;
        tempMode = mode;
        onSend = send;
        onClosed = closed;
        repairing = false;
        repairAt = float.PositiveInfinity;
        try { StartWindow(); }
        catch (Exception ex) { Fail(client, ex); }
    }

    private static void Update()
    {
        float now = Time.realtimeSinceStartup;
        if (phase == Phase.Idle)
        {
            if (now >= repairAt) TryStartRepair();
            return;
        }
        if (now < nextAt) return;
        var client = AmongUsClient.Instance;
        if (!client || !client.AmHost || !GameStates.IsInGame) return;
        try { Advance(client); }
        catch (Exception ex) { Fail(client, ex); }
    }

    private static void TryStartRepair()
    {
        var client = AmongUsClient.Instance;
        if (!client || !client.AmHost || !GameStates.IsInGame || !GameStates.IsInTask || GameStates.IsMeeting
            || MeetingHud.Instance || ExileController.Instance || !GameManager.Instance || !ShipStatus.Instance
            || CustomWinnerHolder.WinnerTeam != CustomWinner.Default || client.IsGameOver
            || GameOptionsManager.Instance.currentGameMode != GameModes.Normal)
        {
            repairAt = float.PositiveInfinity;
            return;
        }
        if (Flashlight.AnyHolding) return;
        repairAt = float.PositiveInfinity;
        repairing = true;
        onSend = null;
        onClosed = null;
        Logger.Info("通常の GameManager を出し直す", nameof(GameManagerWindow));
        try { StartWindow(); }
        catch (Exception ex) { Fail(client, ex); }
    }

    private static void Fail(InnerNetClient client, Exception ex)
    {
        Logger.Exception(ex, nameof(GameManagerWindow));
        Recover(client);
    }

    private static void StartWindow()
    {
        Revive.BeginSettling();
        // 直しは GameManager が無い間 (SpawnGap) だけ止まるので暗くしない (窓の直後にもう一度暗くなると、暗転が 2 回に見える)
        if (repairing)
        {
            phase = Phase.Cover;
            nextAt = Time.realtimeSinceStartup;
            return;
        }
        // 暗転の設定は窓に入る前 (phase を変える前) に送る (窓の間は送れない)
        Cover();
        phase = Phase.Cover;
        nextAt = Time.realtimeSinceStartup + CoverLead;
    }

    private static void Cover()
    {
        foreach (var pc in Main.AllPlayerControls)
            if (pc.Data != null && !pc.Data.Disconnected) dimmed.Add(pc.PlayerId);
        Utils.MarkEveryoneDirtySettings();
        Utils.SyncAllSettings();
    }

    private static void Advance(InnerNetClient client)
    {
        float now = Time.realtimeSinceStartup;
        Revive.BeginSettling();
        switch (phase)
        {
            case Phase.Cover:
                Discard(client);
                phase = repairing ? Phase.SpawnNormal : Phase.SpawnTemp;
                nextAt = now + SpawnGap;
                break;
            case Phase.SpawnTemp:
                client.Spawn(GameManagerCreator.CreateGameManager(tempMode), -2, SpawnFlags.None);
                phase = Phase.Send;
                nextAt = now + SendDelay;
                break;
            case Phase.Send:
                onSend?.Invoke();
                phase = Phase.DespawnTemp;
                nextAt = now + Hold;
                break;
            case Phase.DespawnTemp:
                Discard(client);
                phase = Phase.SpawnNormal;
                nextAt = now + SpawnGap;
                break;
            case Phase.SpawnNormal:
                SpawnNormal(client);
                FinishWindow();
                break;
        }
    }

    /// 今の GameManager を客と手元の両方から消す。
    /// 本編の Despawn は客に消させるだけでホストの手元の物は壊さない。残すと前の試合の時計が動き続け、ロビーで時間切れになって試合が終わる。
    internal static void Discard(InnerNetClient client)
    {
        var old = GameManager.Instance;
        GameManager.Instance = null;
        if (!old) return;
        client.Despawn(old);
        UnityEngine.Object.Destroy(old.gameObject);
    }

    private static void SpawnNormal(InnerNetClient client)
    {
        var gm = GameManagerCreator.CreateGameManager(GameModes.Normal);
        client.Spawn(gm, -2, SpawnFlags.None);
        gm.LogicOptions?.SyncOptions();
        // 開始済みにしないと、本編が試合の終わりの判定を呼ばない (通常の部品の開始の処理は空)
        gm.StartGame();
    }

    private static void FinishWindow()
    {
        phase = Phase.Idle;
        recoverTries = 0;
        idleSince = Time.realtimeSinceStartup;
        repairAt = repairing ? float.PositiveInfinity : idleSince + RepairDelay;
        Logger.Info(repairing ? "直しを終えた" : "窓を閉じた", nameof(GameManagerWindow));
        repairing = false;
        // 暗転を明ける。出し直した GameManager は全員に同じ設定を配ったので、人ごとの設定を送り直す。懐中電灯も消えるので点け直す
        dimmed.Clear();
        try
        {
            Utils.MarkEveryoneDirtySettings();
            Flashlight.RequestAll();
            Revive.BeginSettling();
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(GameManagerWindow)); }
        var closed = onClosed;
        onSend = null;
        onClosed = null;
        try { closed?.Invoke(); }
        catch (Exception ex) { Logger.Exception(ex, nameof(GameManagerWindow)); }
    }

    private static void Recover(InnerNetClient client)
    {
        try
        {
            if (GameManager.Instance && GameManager.Instance.TryCast<NormalGameManager>() != null)
            {
                if (!GameManager.Instance.GameHasStarted) GameManager.Instance.StartGame();
                FinishWindow();
                return;
            }
            if (recoverTries++ < 2)
            {
                Discard(client);
                phase = Phase.SpawnNormal;
                nextAt = Time.realtimeSinceStartup + SpawnGap;
                return;
            }
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(GameManagerWindow)); }
        FinishWindow();
    }

    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.FixedUpdate))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class TickPatch
    {
        public static void Postfix() => Update();
    }

    [HarmonyPatch(typeof(ImpostorRole), nameof(ImpostorRole.FindClosestTarget))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class FindClosestTargetPatch
    {
        public static bool Prefix(ref PlayerControl __result)
        {
            if (!InWindow) return true;
            __result = null;
            return false;
        }
    }

    [HarmonyPatch(typeof(LogicGameFlowHnS), nameof(LogicGameFlowHnS.CheckEndCriteria))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class HnsEndPatch
    {
        public static bool Prefix() => !InWindow;
    }
}
