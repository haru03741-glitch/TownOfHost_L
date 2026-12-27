using System;
using AmongUs.Data;
using AmongUs.GameOptions;
using HarmonyLib;
using InnerNet;
using UnityEngine;

using static TownOfHostL.Translator;

namespace TownOfHostL.Core;

/// GameManager を出し直す手順は More Roles Plus (haru03741-glitch/More-Roles-Plus, GPL-3.0) の GameModeSwitch を参考に書き直した。
public static class VanillaHideAndSeek
{
    private enum State { Live, Suspended, Client, Unloaded }

    private static State state = State.Live;
    private static Harmony resident;

    private static GameModes? requested;
    private static GameModes spawnMode;
    private static float spawnAt = -1f;
    private static bool resumeAfterSpawn;

    private static float normalSince = -1f;
    private const float ResumeSettle = 1f;

    // 古い GameManager の破棄が客の側で済んでから新しい物を出す
    // (客が一瞬固まると 0.5 秒では Despawn と Spawn が同じフレームに届き、新しい GameManager が Awake で自分を消す)
    private const float SpawnDelay = 0.8f;

    public static bool IsSuspended => state == State.Suspended;
    public static bool IsSwitching => requested != null || spawnAt >= 0f || resumeAfterSpawn;
    public static bool IsClientMode => state == State.Client;

    private const Modes.PatchBundles ClientBundles = Modes.PatchBundles.Core;

    internal static void AddClientBundle(Modes.PatchBundles bundle)
    {
        if (state == State.Client) Modes.PatchBundleSet.Apply(Modes.PatchBundleSet.Live | bundle);
    }

    public static void Init(Main plugin)
    {
        resident = new Harmony(Main.PluginGuid + ".resident");
        Modules.DelegateTypeCache.Install(resident);
        Modes.PatchCoalescer.Install(resident);
        Patches.ConstantsPatch.Install(resident);
        resident.Patch(AccessTools.Method(typeof(ChatController), nameof(ChatController.SendChat)),
            prefix: new HarmonyMethod(typeof(VanillaHideAndSeek), nameof(SendChatPrefix)) { priority = Priority.First });
        plugin.AddComponent<Driver>();
    }

    public static void UnpatchForUnload()
    {
        state = State.Unloaded;
        Modes.PatchBundleSet.Apply(Modes.PatchBundles.None);
        resident?.UnpatchSelf();
    }

    public static void Command(string[] args)
    {
        var mode = args.Length > 1 ? args[1].ToLowerInvariant() : "";
        GameModes target = mode switch
        {
            "hns" or "hideandseek" or "h" => GameModes.HideNSeek,
            "normal" or "classic" or "n" => GameModes.Normal,
            _ => GameModes.None,
        };
        if (target == GameModes.None) { Say(GetString("ModeSwitch.Usage")); return; }
        Request(target);
    }

    public static bool Request(GameModes target)
    {
        if (Modules.Net.RemoteSettings.Allowed) return Modules.Net.RemoteSettings.SendMode(target);
        var error = CanSwitch(target);
        if (error != null) { Say(GetString(error)); return false; }
        requested = target;
        return true;
    }

    private static string CanSwitch(GameModes target)
    {
        var client = AmongUsClient.Instance;
        if (client == null || !client.AmHost) return "ModeSwitch.HostOnly";
        if (!LobbyBehaviour.Instance || client.GameState != InnerNetClient.GameStates.Joined) return "ModeSwitch.LobbyOnly";
        if (GameStartManager.InstanceExists && GameStartManager.Instance.startState != GameStartManager.StartingStates.NotStarting) return "ModeSwitch.Starting";
        if (requested != null || spawnAt >= 0f || resumeAfterSpawn) return "ModeSwitch.Busy";
        if (CurrentMode == target) return "ModeSwitch.Already";
        return null;
    }

    private static GameModes CurrentMode => GameOptionsManager.Instance?.currentGameMode ?? GameModes.Normal;

    private static float pausedUntil;

    private static void Tick()
    {
        if (state == State.Unloaded || Time.realtimeSinceStartup < pausedUntil) return;
        try
        {
            if (requested is GameModes target)
            {
                requested = null;
                if (CanSwitchNow(target)) StartSwitch(target);
            }
            if (FollowClient()) return;
            if (spawnAt >= 0f && Time.realtimeSinceStartup >= spawnAt) SpawnStep();
            if (resumeAfterSpawn && GameManager.Instance && GameManager.Instance.TryCast<NormalGameManager>() != null)
            {
                resumeAfterSpawn = false;
                Resume();
                Say(GetString("ModeSwitch.DoneNormal"));
            }
            FollowMode();
        }
        catch (Exception ex)
        {
            Logger.Error($"モードの切り替えで例外: {ex}", "VanillaHideAndSeek");
            requested = null;
            spawnAt = -1f;
            resumeAfterSpawn = false;
            pausedUntil = Time.realtimeSinceStartup + 1f;
            EnsureGameManager();
        }
    }

    private static void EnsureGameManager()
    {
        try
        {
            var client = AmongUsClient.Instance;
            if (client == null || !client.AmHost || !LobbyBehaviour.Instance || GameManager.Instance) return;
            var mode = CurrentMode is GameModes.HideNSeek ? GameModes.HideNSeek : GameModes.Normal;
            if (GameOptionsManager.Instance.currentGameMode != mode) SwitchOptions(mode);
            var gm = GameManagerCreator.CreateGameManager(mode);
            if (!gm) return;
            client.Spawn(gm, -2, SpawnFlags.None);
            gm.LogicOptions?.SyncOptions();
            Logger.Warn($"GameManager が無かったので {mode} の物を出し直しました", "VanillaHideAndSeek");
        }
        catch (Exception ex)
        {
            Logger.Error($"GameManager を出し直せませんでした: {ex.Message}", "VanillaHideAndSeek");
        }
    }

    private static bool CanSwitchNow(GameModes target)
    {
        var client = AmongUsClient.Instance;
        if (client == null || !client.AmHost || !LobbyBehaviour.Instance || CurrentMode == target) return false;
        if (GameStartManager.InstanceExists && GameStartManager.Instance.startState != GameStartManager.StartingStates.NotStarting) return false;
        return true;
    }

    private static void StartSwitch(GameModes target)
    {
        var prev = CurrentMode;
        if (target == GameModes.HideNSeek) Suspend();
        try
        {
            RespawnGameManager(target);
        }
        catch (Exception ex)
        {
            Logger.Error($"{target} への切り替えに失敗したので {prev} に戻します: {ex}", "VanillaHideAndSeek");
            Say(GetString("ModeSwitch.Failed"));
            spawnAt = -1f;
            RespawnGameManager(prev);
        }
    }

    private static void SwitchOptions(GameModes mode)
    {
        var gom = GameOptionsManager.Instance;
        var room = OptionsOf(gom, gom.currentGameMode);
        gom.SwitchGameMode(mode);
        var opts = gom.CurrentGameOptions;
        SettingsUI.VanillaGame.KeepRoomLanguage(opts, room);
        if (opts != null) gom.GameHostOptions = opts; // ロビーで部屋の設定を置き換える
    }

    private static IGameOptions OptionsOf(GameOptionsManager gom, GameModes mode) => mode == GameModes.HideNSeek
        ? gom.currentHideNSeekGameOptions?.Cast<IGameOptions>()
        : gom.currentNormalGameOptions?.Cast<IGameOptions>();

    private static void RespawnGameManager(GameModes mode)
    {
        SwitchOptions(mode);
        var old = GameManager.Instance;
        if (old)
        {
            AmongUsClient.Instance.Despawn(old);
            GameManager.Instance = null;
        }
        spawnMode = mode;
        spawnAt = Time.realtimeSinceStartup + SpawnDelay;
        Logger.Info($"GameManager を消しました。{SpawnDelay} 秒後に {mode} の物を出します", "VanillaHideAndSeek");
    }

    private static void SpawnStep()
    {
        spawnAt = -1f;
        var client = AmongUsClient.Instance;
        if (client == null || !client.AmHost || !LobbyBehaviour.Instance) return;
        var gm = GameManagerCreator.CreateGameManager(spawnMode);
        if (!gm) throw new InvalidOperationException("CreateGameManager returned null");
        client.Spawn(gm, -2, SpawnFlags.None);
        gm.LogicOptions?.SyncOptions();
        if (spawnMode == GameModes.Normal && GameStartManager.InstanceExists) GameStartManager.Instance.MinPlayers = 1;
        Logger.Info($"{gm.GetIl2CppType().Name} を出しました (netId={gm.NetId})", "VanillaHideAndSeek");
        if (spawnMode == GameModes.Normal && state == State.Suspended) resumeAfterSpawn = true;
        else if (spawnMode == GameModes.HideNSeek) Say(GetString("ModeSwitch.DoneHns"));
    }

    private static readonly System.Collections.Generic.Dictionary<byte, int> clientIdsAtSuspend = new();
    private static void Suspend()
    {
        if (state != State.Live) return;
        try
        {
            if (AmongUsClient.Instance && AmongUsClient.Instance.AmHost && PlayerControl.LocalPlayer)
            {
                var name = Main.nickName != "" ? Main.nickName : DataManager.player.Customization.Name;
                if (PlayerControl.LocalPlayer.Data && PlayerControl.LocalPlayer.Data.PlayerName != name) PlayerControl.LocalPlayer.RpcSetName(name);
            }
            Modules.DevTag.RemoveAll();
        }
        catch (Exception ex) { Logger.Warn($"名前を戻せませんでした: {ex.Message}", "VanillaHideAndSeek"); }
        clientIdsAtSuspend.Clear();
        foreach (var pc in PlayerControl.AllPlayerControls)
            if (pc && pc.Data) clientIdsAtSuspend[pc.PlayerId] = pc.GetClientId();
        if (LateTask.Tasks.Count > 0) Logger.Info($"休む前に LateTask を {LateTask.Tasks.Count} 件捨てます", "VanillaHideAndSeek");
        LateTask.Tasks.Clear();
        Modes.PatchBundleSet.Apply(Modes.ModeCatalog.Vanilla.LiveBundles);
        HudManagerPatch.HideOptionShower();
        if (GameStartManager.InstanceExists) GameStartManagerPatch.ResetLobbyUiForSuspend(GameStartManager.Instance);
        if (GameStartManager.InstanceExists) GameStartManager.Instance.MinPlayers = 1;
        state = State.Suspended;
        Logger.Info("かくれんぼの間 TOHL を休ませます", "VanillaHideAndSeek");
    }

    private static void Resume()
    {
        if (state != State.Suspended) return;
        Modes.PatchBundleSet.Apply(Modes.ModeCatalog.Standard.LiveBundles);
        state = State.Live;
        Logger.Info("TOHL を戻しました", "VanillaHideAndSeek");
        if (LobbyBehaviour.Instance) ResumeLobby();
    }

    private static void ResumeLobby()
    {
        if (GameStartManager.InstanceExists)
            GameStartManagerPatch.EnsureLobbyUi(GameStartManager.Instance);
        if (HudManager.InstanceExists) HudManagerPatch.EnsureOptionShower(HudManager.Instance);
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            if (pc && pc.cosmetics && pc.cosmetics.nameText && !pc.cosmetics.nameText.transform.Find("RoleText"))
                PlayerStartPatch.Postfix(pc);
        }
        Players.Invalidate();
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
        try { RPC.RpcVersionCheck(); }
        catch (Exception ex) { Logger.Warn($"バージョンの確認を送れませんでした: {ex.Message}", "VanillaHideAndSeek"); }
        if (clientIdsAtSuspend.Count > 0)
        try
        {
            foreach (var id in System.Linq.Enumerable.ToArray(Main.playerVersion.Keys))
            {
                if (PlayerControl.LocalPlayer && id == PlayerControl.LocalPlayer.PlayerId) continue;
                var pc = Utils.GetPlayerById(id);
                int clientId = pc != null ? pc.GetClientId() : -1;
                if (clientId < 0 || !clientIdsAtSuspend.TryGetValue(id, out var before) || before != clientId)
                    Main.playerVersion.Remove(id);
            }
        }
        catch (Exception ex) { Logger.Warn($"版の記録を確かめられませんでした: {ex.Message}", "VanillaHideAndSeek"); }
        clientIdsAtSuspend.Clear();
        // 休んでいる間に入ってきた人は、参加の時の確認 (BAN・名前) を通っていない
        foreach (var client in AmongUsClient.Instance.allClients)
        {
            if (client == null || client.Id == AmongUsClient.Instance.ClientId) continue;
            try
            {
                BanManager.CheckBanPlayer(client);
                BanManager.CheckDenyNamePlayer(client);
            }
            catch (Exception ex) { Logger.Warn($"{client.PlayerName} の参加の確認に失敗: {ex.Message}", "VanillaHideAndSeek"); }
        }
    }

    private static void FollowMode()
    {
        if (spawnAt >= 0f || resumeAfterSpawn || requested != null) return;
        var client = AmongUsClient.Instance;
        bool inRoom = client != null && (client.GameState != InnerNetClient.GameStates.NotJoined || client.connection != null);
        var mode = CurrentMode;
        if (mode == GameModes.HideNSeek && inRoom)
        {
            normalSince = -1f;
            if (state == State.Live) Suspend();
            return;
        }
        if (state != State.Suspended) { normalSince = -1f; return; }
        bool normalRoom = mode != GameModes.HideNSeek && GameManager.Instance && GameManager.Instance.TryCast<NormalGameManager>() != null;
        if (inRoom && !normalRoom) { normalSince = -1f; return; }
        if (!inRoom) { normalSince = -1f; Resume(); return; }
        var now = Time.realtimeSinceStartup;
        if (normalSince < 0f) { normalSince = now; return; }
        if (now - normalSince < ResumeSettle) return;
        normalSince = -1f;
        Resume();
    }

    private const int JoinWriteWaitMs = 50;

    private static bool joinSettled;

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
    [Modes.PatchBundle(Modes.PatchBundles.Core)]
    private static class JoinSettledPatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Prefix() => joinSettled = true;
    }

    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.DisconnectInternal))]
    [Modes.PatchBundle(Modes.PatchBundles.Core)]
    private static class JoinUnsettledPatch
    {
        public static void Prefix() => joinSettled = false;
    }

    private static bool FollowClient()
    {
        var client = AmongUsClient.Instance;
        if (state != State.Client)
        {
            bool joined = client != null && client.GameState is InnerNetClient.GameStates.Joined or InnerNetClient.GameStates.Started;
            if (!joined) { joinSettled = false; return false; }
            if (client.AmHost) return false;
            if (!joinSettled)
            {
                if (client.mode == MatchMakerModes.HostAndClient) return false;
                System.Threading.Thread.Sleep(JoinWriteWaitMs);
                if (client.AmHost) return false;
            }
            EnterClient();
            return true;
        }
        bool inRoom = client != null && (client.GameState != InnerNetClient.GameStates.NotJoined || client.connection != null);
        bool hosting = inRoom && client.GameState == InnerNetClient.GameStates.NotJoined && client.mode == MatchMakerModes.HostAndClient;
        if (!inRoom || hosting)
        {
            joinSettled = false;
            LeaveClient();
            return false;
        }
        return true;
    }

    private static void EnterClient()
    {
        requested = null;
        spawnAt = -1f;
        resumeAfterSpawn = false;
        normalSince = -1f;
        if (LateTask.Tasks.Count > 0) Logger.Info($"プレイヤーになる前に LateTask を {LateTask.Tasks.Count} 件捨てます", "ClientMode");
        LateTask.Tasks.Clear();
        Main.playerVersion = new();
        Modules.Net.ModClientSync.Reset();
        GameStates.InGame = false;
        Modes.PatchBundleSet.Apply(ClientBundles);
        state = State.Client;
        Logger.Info("プレイヤーとして部屋に入ったので、TOHL のホストの処理を外してMOD なしのプレイヤーのまま遊びます", "ClientMode");
    }

    private static void LeaveClient()
    {
        Modules.Net.ModClientSync.Reset();
        state = State.Live;
        Modes.PatchBundleSet.Apply(Modes.ModeCatalog.Standard.LiveBundles);
        Logger.Info("プレイヤーの間に外していた TOHL の処理を戻しました", "ClientMode");
        if (LobbyBehaviour.Instance) ResumeLobby();
    }

    private static bool SendChatPrefix(ChatController __instance)
    {
        if (state == State.Client) return SendChatAsClient(__instance);
        if (state != State.Suspended) return true;
        var field = __instance.freeChatField;
        if (!field || !field.textArea) return true;
        var text = field.textArea.text;
        if (string.IsNullOrEmpty(text)) return true;
        var args = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (args.Length == 0 || args[0] != "/mode") return true;
        field.textArea.Clear();
        Command(args);
        return false;
    }

    private static bool SendChatAsClient(ChatController chat)
    {
        try
        {
            var field = chat.freeChatField;
            if (!field || !field.textArea) return true;
            var text = field.textArea.text;
            if (string.IsNullOrEmpty(text)) return true;
            TownOfHostL.Modules.ChatInput.Remember(text);
            var args = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (args.Length == 0) return true;
            bool viaCmd = TownOfHostL.ChatCommands.StripCmd(ref args);
            var command = TownOfHostL.ChatCommandTable.Find(args[0]);
            if (command?.Local != null)
            {
                var ctx = new TownOfHostL.ChatCommandContext(args, PlayerControl.LocalPlayer, chat);
                try { command.Local(ctx); }
                catch (Exception ex) { Logger.Exception(ex, "ClientMode.Local"); }
                field.textArea.Clear();
                field.textArea.SetText(ctx.CancelText);
                return false;
            }
            if (viaCmd || command?.Remote == null) return true;
            var cmdText = $"/cmd {text.Trim()}";
            TownOfHostL.Modules.ChatInput.SetText(field.textArea, cmdText, cmdText.Length);
        }
        catch (Exception ex) { Logger.Exception(ex, "ClientMode"); }
        return true;
    }

    private static void Say(string text)
    {
        try
        {
            if (HudManager.InstanceExists && PlayerControl.LocalPlayer)
                TownOfHostL.Modules.HostNote.Post(text);
        }
        catch { }
        Logger.Info(text, "VanillaHideAndSeek");
    }

    public class Driver : MonoBehaviour
    {
        public Driver(IntPtr ptr) : base(ptr) { }
        public void Update() => Tick();
        public void LateUpdate()
        {
            if (state == State.Unloaded) return;
            try { Modules.WinterEffects.Tick(); }
            catch (Exception ex) { Logger.Exception(ex, "WinterEffects.Tick"); }
        }
    }
}
