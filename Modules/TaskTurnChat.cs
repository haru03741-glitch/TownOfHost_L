// Based on TownOfHost-hamo Modules/Utils/Utils.cs SetChatVisible / SetChatVisibleForAll と OptionGameChatSetting
// (元は EHR のバニラ向けの見せ方)
using System;
using HarmonyLib;
using Hazel;
using InnerNet;

namespace TownOfHostL.Modules;

public static class TaskTurnChat
{
    public static OptionItem Enabled;

    public static void SetupCustomOption()
    {
        Enabled = StringOptionItem.Create("TaskTurnChat", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(new UnityEngine.Color32(0, 193, 255, 255))
            .SetGameMode(CustomGameMode.Standard);
    }

    public static bool IsOn => Enabled != null && Enabled.GetBool() && Options.CurrentGameMode == CustomGameMode.Standard && TownOfHostL.Core.Modes.PatchBundleSet.StandardLive;

    // 画面の切り替えの暗転が終わる頃に開く (hamo と同じ 0.5 秒)
    private const float Delay = 0.5f;

    public static void AfterMeeting()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        // 暗転対策の身代わりを戻す前に生死を送ると、客の画面の生死が崩れるので、戻した後にする
        _ = new LateTask(() => AntiBlackout.RunAfterRevert(() =>
        {
            OpenForAll();
            OpenForDead();
        }), Delay, "TaskTurnChat.AfterMeeting");
    }

    /// 追放された人は、暗転対策で会議の終わりの間だけ手元で生きている扱いになっており、本編がチャット欄を閉じたままにする。
    public static void OpenForDead()
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInTask) return;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc.Data == null || !pc.Data.IsDead) continue;
            try { Open(pc); }
            catch (Exception ex) { Logger.Exception(ex, "TaskTurnChat.Dead"); }
        }
    }

    public static void OpenForAll()
    {
        if (!IsOn || !AmongUsClient.Instance.AmHost || !GameStates.IsInTask) return;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (IntroSelfRole.IsPending(pc)) continue;
            if (Revive.IsChoosingSpawn(pc)) { waitingSpawn.Add(pc.PlayerId); continue; }
            try { Open(pc); }
            catch (Exception ex) { Logger.Exception(ex, "TaskTurnChat"); }
        }
    }

    private static readonly System.Collections.Generic.HashSet<byte> waitingSpawn = new();

    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void Init() => waitingSpawn.Clear();

    public static void OnSpawned(PlayerControl pc)
    {
        if (pc == null || !waitingSpawn.Remove(pc.PlayerId)) return;
        if (!IsOn || !AmongUsClient.Instance.AmHost) return;
        _ = new LateTask(() =>
        {
            if (!GameStates.IsInTask || pc == null || !pc.IsAlive()) return;
            Open(pc);
        }, Delay + 0.5f, "TaskTurnChat.Spawned");
    }

    public static void Reopen(PlayerControl pc)
    {
        if (!IsOn || !AmongUsClient.Instance.AmHost) return;
        _ = new LateTask(() =>
        {
            if (!GameStates.IsInTask || pc == null || !pc.IsAlive()) return;
            Open(pc);
        }, Delay, "TaskTurnChat.Reopen");
    }

    private static void Open(PlayerControl pc)
    {
        if (pc == null || pc.Data == null || pc.Data.Disconnected) return;
        if (pc.AmOwner)
        {
            var hud = HudManager.InstanceExists ? HudManager.Instance : null;
            if (hud && hud.Chat) hud.Chat.SetVisible(true);
            return;
        }
        if (TownOfHostL.Core.CustomNetObject.Is(pc) || !HudManager.InstanceExists || HudManager.Instance.MeetingPrefab == null) return;
        if (MeetingHud.Instance || MeetingStates.MeetingCalled || ExileController.Instance) return;
        int clientId = pc.GetClientId();
        if (clientId < 0) return;

        var client = AmongUsClient.Instance;
        bool dead = pc.Data.IsDead;
        var writer = MessageWriter.Get(SendOption.Reliable);
        GameDataSerializePatch.SerializeMessageCount++;
        try
        {
            writer.StartMessage(6);
            writer.Write(client.GameId);
            writer.WritePacked(clientId);

            uint hudId = client.NetIdCnt;
            client.NetIdCnt = hudId + 1U;
            writer.StartMessage(4);
            writer.WritePacked(HudManager.Instance.MeetingPrefab.SpawnId);
            writer.WritePacked(-2);
            writer.Write((byte)SpawnFlags.None);
            writer.WritePacked(1);
            writer.WritePacked(hudId);
            writer.StartMessage(1);
            writer.WritePacked(0);
            writer.EndMessage();
            writer.EndMessage();

            pc.Data.IsDead = true;
            writer.StartMessage(1);
            writer.WritePacked(pc.Data.NetId);
            pc.Data.Serialize(writer, true);
            writer.EndMessage();

            writer.StartMessage(2);
            writer.WritePacked(hudId);
            writer.Write((byte)RpcCalls.CloseMeeting);
            writer.EndMessage();

            pc.Data.IsDead = dead;
            writer.StartMessage(1);
            writer.WritePacked(pc.Data.NetId);
            pc.Data.Serialize(writer, true);
            writer.EndMessage();

            writer.StartMessage(5);
            writer.WritePacked(hudId);
            writer.EndMessage();

            writer.EndMessage();
            client.SendOrDisconnect(writer);
        }
        finally
        {
            pc.Data.IsDead = dead;
            GameDataSerializePatch.SerializeMessageCount--;
            writer.Recycle();
        }
    }

    [HarmonyPatch]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class IntroEndPatch
    {
        static System.Reflection.MethodBase TargetMethod() => TownOfHostL.Platform.IntroEndTarget.Method;
        public static void Postfix()
        {
            if (!IsOn || !AmongUsClient.Instance.AmHost) return;
            _ = new LateTask(OpenForAll, Delay, "TaskTurnChat.Intro");
        }
    }
}
