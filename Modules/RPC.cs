using System;
using System.Linq;
using AmongUs.GameOptions;
using HarmonyLib;
using Hazel;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;
using TownOfHostL.Core;

namespace TownOfHostL
{
    /// <summary>
    /// TOHL の独自の電文。版の知らせの番号はほかの TOHL 系の Mod と同じ (版の違う TOHL と知らせ合えるように)。
    /// 90 から先は、ホストと同じ版の TOHL を入れた客 (<see cref="Modules.Net.ModClientSync"/>) にだけ宛てて送る。本編の客には届かない
    /// </summary>
    public enum CustomRPC
    {
        VersionCheck = 80,
        RequestRetryVersionCheck = 81,
        // 90 からは、ホストが同じ版の TOHL の客へ宛てる電文 (ModClientSync)。間を空けずに続き番号で足す
        ModClientOptions = 90,
        ModClientRoles = 91,
        ModClientEnd = 92,
        ModClientHud = 93,
        ModClientBodyErase = 94,
        ModClientBodyMove = 95,
        ModClientEffect = 96,
        // 逆向き: 同じ版の TOHL の客が、自分の画面で起きた例外をホストにだけ宛てる (ClientErrorReport)
        ModClientError = 97,
        // 客どうし: 二つ名の交換の知らせを、同じ版の TOHL の相手にだけ宛てる (TitleSystem の交換)
        TitleTradeNote = 98,
        // 逆向き: 同じ版の TOHL の客が、自分の PC で AutoMuteUs・BetterCrewLink などを動かしているかをホストにだけ知らせる (VoiceChatTools)
        VoiceToolNote = 99,
        // 逆向き: 同じ版の TOHL の客が、会議の照準で撃った相手と役職をホストにだけ宛てる (GuessSight)
        GuessSightShot = 100,
        // モデレーターが自分の設定画面からホストの設定を変える: ホスト → 客は「変えてよいか」、客 → ホストは変更 (RemoteSettings)
        SettingsEdit = 101,
    }
    public enum Sounds
    {
        KillSound,
        TaskComplete,
        SabotageAlarm
    }
    /// <summary>
    /// 他の人の発言を受けた時のホストの処理 (コマンド・部屋の守り・ミュート・ロビーの投票・コマンド隠しの間の定型文の中継など)。
    /// 本編のかくれんぼの間も動かすため、通常モードの受け口 (RPCHandlerPatch) とは別の束に置く。
    /// 受け口の守り (RpcGuard) が捨てた発言は扱わないよう、後に回して本編の処理が走る時だけ動く
    /// </summary>
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.HandleRpc))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    class ChatReceivePatch
    {
        [HarmonyPriority(Priority.Low)]
        public static void Prefix(PlayerControl __instance, [HarmonyArgument(0)] byte callId, [HarmonyArgument(1)] MessageReader reader, bool __runOriginal)
        {
            if (!__runOriginal || reader == null) return;
            if (GameStates.IsInGame) Modules.Net.BlackoutWatch.OnRpc(__instance, callId);
            // ロビーのコマンド隠しの間は、客の定型文もホストにしか見えないので送り直す
            if ((RpcCalls)callId == RpcCalls.SendQuickChat && Modules.Net.ChatShield.Active)
            {
                var quick = MessageReader.Get(reader);
                try
                {
                    var bytes = quick.ReadBytes(quick.BytesRemaining);
                    Modules.Net.ChatShield.Relay(__instance, callId, w => w.Write(bytes));
                }
                catch (Exception ex) { Logger.Exception(ex, "ChatShield"); }
                finally { quick.Recycle(); }
                return;
            }
            if ((RpcCalls)callId != RpcCalls.SendChat) return;
            var copy = MessageReader.Get(reader);
            try
            {
                var text = copy.ReadString();
                // 発言の処理の例外で、本編の発言の処理 (他の客の画面に出す) まで止めない
                ChatCommands.OnReceiveChat(__instance, text);
            }
            catch (Exception ex) { Logger.Exception(ex, "OnReceiveChat"); }
            finally { copy.Recycle(); }
        }
    }
    /// <summary>
    /// ロビーで受けた本編の RPC へのホストの処理 (ロビーキルの検出・帽子などの禁止)。モードに関係ないので、本編のかくれんぼの間も当てる
    /// </summary>
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.HandleRpc))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    class LobbyRpcPatch
    {
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] byte callId)
        {
            if ((RpcCalls)callId != RpcCalls.MurderPlayer || !GameStates.IsLobbyRoom || !Options.CheatLobbyKill.GetBool()) return true;
            if (!AmongUsClient.Instance.AmHost) return true;
            var client = __instance.GetClient();
            if (client == null) return false;
            // 自動 BAN はこの部屋の BAN と、次の部屋でも効く手元の BAN リストの両方
            bool autoBan = Options.CheaterAutoBan.GetBool();
            if (autoBan) BanManager.AddBanPlayer(client, true);
            AmongUsClient.Instance.KickPlayer(client.Id, autoBan);
            Logger.Info($"LobbyKillCancel {client.PlayerName}, FriendCode={client.FriendCode}, ProductUserId={client.ProductUserId}", "RPCHandlerPatch");
            return false;
        }

        public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] byte callId)
        {
            switch ((RpcCalls)callId)
            {
                case RpcCalls.SetHatStr:
                case RpcCalls.SetSkinStr:
                case RpcCalls.SetPetStr:
                case RpcCalls.SetVisorStr:
                    SkinControle.Check(__instance);
                    break;
            }
        }
    }
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.HandleRpc))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    class RPCHandlerPatch
    {
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] byte callId, [HarmonyArgument(1)] MessageReader reader)
        {
            var rpcType = (RpcCalls)callId;
            // 本編の客なら送らない電文の受け口 (ホストのみ)
            if (RpcGuard.ShouldDrop(__instance, rpcType, reader)) return false;
            if (Logger.IsTagEnabled("ReceiveRPC")) Log.Info("ReceiveRPC", $"{__instance?.Data?.PlayerId}({__instance?.Data?.PlayerName}):{callId}({RPC.GetRpcName(callId)})");
            switch (rpcType)
            {
                case RpcCalls.SetName:
                case RpcCalls.SetRole:
                case RpcCalls.SendChat:
                case RpcCalls.StartMeeting:
                    break;
                case RpcCalls.CheckVanish:
                case RpcCalls.MurderPlayer:
                    return HandleWithoutRead(__instance, rpcType);
                case RpcCalls.CheckAppear:
                    // 透明の客が姿を現すと知らせてきた時、客の手元では能力のクールがもう始まっている
                    if (AmongUsClient.Instance.AmHost) AbilityCooldownClock.OnAppear(__instance);
                    return true;
                default:
                    return true;
            }
            // 読む電文だけ写しを作り、読み終えたら返す (返さないと電文ごとに写しの入れ物が増える)
            MessageReader subReader = MessageReader.Get(reader);
            try { return HandleRead(__instance, rpcType, subReader); }
            finally { subReader.Recycle(); }
        }
        static bool HandleRead(PlayerControl __instance, RpcCalls rpcType, MessageReader subReader)
        {
            switch (rpcType)
            {
                case RpcCalls.SetName: //SetNameRPC
                    subReader.ReadUInt32();
                    string name = subReader.ReadString();
                    if (subReader.BytesRemaining > 0 && subReader.ReadBoolean()) return false;
                    Logger.Info("名前変更:" + __instance.GetNameWithRole() + " => " + name, "SetName");
                    // 長すぎる名前は頭の 350 字だけを手元に当てる
                    if (name.Length > 350 && AmongUsClient.Instance.AmHost)
                    {
                        __instance.SetName(name.Substring(0, 350));
                        return false;
                    }
                    break;
                case RpcCalls.SetRole: //SetNameRPC
                    var role = (RoleTypes)subReader.ReadUInt16();
                    bool canOverride = subReader.ReadBoolean();
                    Logger.Info("役職:" + __instance.GetRealName(Options.GetNameChangeModes() == NameChange.Crew) + " => " + role, "SetRole");
                    break;
                case RpcCalls.SendChat:
                    var text = subReader.ReadString();
                    Logger.Info($"{__instance.GetNameWithRole()}:{Modules.WebLink.ForLog(text)}", "SendChat");
                    // コマンドなどの処理は ChatReceivePatch (どのモードでも当たるホストの束) が行う
                    // リプレイに会議のチャットを控える (コマンドは控えない)
                    Modules.ReplayRecorder.OnChat(__instance, text);
                    Modules.TrollReport.OnChat(__instance, text);
                    break;
                case RpcCalls.StartMeeting:
                    var p = Utils.GetPlayerById(subReader.ReadByte());
                    Logger.Info($"{__instance.GetNameWithRole()} => {p?.GetNameWithRole() ?? "null"}", "StartMeeting");
                    break;
            }
            return true;
        }
        static bool HandleWithoutRead(PlayerControl __instance, RpcCalls rpcType)
        {
            switch (rpcType)
            {
                case RpcCalls.CheckVanish:
                    // 本人の画面だけファントムの役職 (デシンク) は、ホストの手元ではファントムでないので、本編が確認を捨てる。
                    // 本人の基底がファントムか、今の本人の画面でファントム (波動砲シェリフのビームモードなど) の、生きている人の確認だけ、ホストの判定 (PlayerControlCheckVanishPatch) へ直接回す。
                    // それ以外 (基底がファントムでない・死んでいる・一時的な幽霊) は本編と同じく捨てる
                    // (受け取った確認を判定へ回す形は End K not の Modules/RPC.cs を参考にした)
                    if (AmongUsClient.Instance.AmHost && __instance.Data?.Role?.Role != RoleTypes.Phantom)
                    {
                        if (__instance.IsAlive() && !TempGhost.IsGhost(__instance)
                            && (RoleView.SelfRole(__instance) == RoleTypes.Phantom || RoleView.Screen(__instance, __instance) == RoleTypes.Phantom))
                        {
                            if (GameStates.IsInTask && !ExileController.Instance && !AntiBlackout.IsCached) __instance.CheckVanish();
                            // 会議の後の窓に届いた確認は、捨てると本人の画面が消える途中で止まるので、取り消しを本人にだけ返す (会議の中は本編の投票の終わりが戻す)
                            else if (PlayerControlCheckVanishPatch.AfterMeeting) PlayerControlCheckVanishPatch.CancelVanishForSelf(__instance);
                        }
                        return false;
                    }
                    break;
                // ロビーキルの検出は LobbyRpcPatch (どのモードでも当たるホストの束)
            }
            return true;
        }
        static float lastRetryVersionCheck = float.NegativeInfinity;
        public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] byte callId, [HarmonyArgument(1)] MessageReader reader)
        {
            switch ((RpcCalls)callId)
            {
            }

            //CustomRPC以外は処理しない
            if (callId < (byte)CustomRPC.VersionCheck) return;

            var rpcType = (CustomRPC)callId;
            switch (rpcType)
            {
                case CustomRPC.VersionCheck:
                    try
                    {
                        Version version = Version.Parse(reader.ReadString());
                        string tag = reader.ReadString();
                        // ForkId は本家の古い版 (3 より前) だけが載せない。版の数字ではなく、残りがあるかで読む (TOHL の版は 0 から始まる)
                        string forkId = reader.BytesRemaining > 0 ? reader.ReadString() : Main.OriginalForkId;
                        var pv = new PlayerVersion(version, tag, forkId);
                        Main.playerVersion[__instance.PlayerId] = pv;
                        Modules.Net.ModClientSync.OnVersionFromClient(__instance, pv);
                    }
                    catch
                    {
                        Logger.Warn($"{__instance?.Data?.PlayerName}({__instance.PlayerId}): バージョン情報が無効です", "RpcVersionCheck");
                        _ = new LateTask(() =>
                        {
                            if (__instance.LacksClient("RequestRetryVersionCheck")) return;
                            MessageWriter writer = AmongUsClient.Instance.StartRpcImmediately(PlayerControl.LocalPlayer.NetId, (byte)CustomRPC.RequestRetryVersionCheck, SendOption.Reliable, __instance.GetClientId());
                            AmongUsClient.Instance.FinishRpcImmediately(writer);
                        }, 1f, "Retry Version Check Task");
                    }
                    break;
                case CustomRPC.RequestRetryVersionCheck:
                    // 頼むのはホストだけ。1 通で全員宛ての Reliable を出し直すので、ホスト以外の頼みと連打は受けない
                    if (__instance.OwnerId != AmongUsClient.Instance.HostId) break;
                    if (UnityEngine.Time.realtimeSinceStartup - lastRetryVersionCheck < 1f) break;
                    lastRetryVersionCheck = UnityEngine.Time.realtimeSinceStartup;
                    RPC.RpcVersionCheck();
                    break;
            }
        }
    }
    public static partial class RPC
    {
        public static void ExileAsync(PlayerControl player)
        {
            MessageWriter writer = AmongUsClient.Instance.StartRpcImmediately(player.NetId, (byte)RpcCalls.Exiled, Hazel.SendOption.Reliable, -1);
            AmongUsClient.Instance.FinishRpcImmediately(writer);
            player.Exiled();
        }
        public static void RpcVersionCheck()
        {
            // Task.Delay で待つと続きがメインスレッド外で動くので、LateTask で待ち直す
            if (PlayerControl.LocalPlayer == null)
            {
                if (AmongUsClient.Instance != null && !GameStates.IsNotJoined)
                    _ = new LateTask(RpcVersionCheck, 0.5f, "");
                return;
            }
            MessageWriter writer = AmongUsClient.Instance.StartRpcImmediately(
                PlayerControl.LocalPlayer.NetId,
                (byte)CustomRPC.VersionCheck,
                Hazel.SendOption.Reliable,
                -1
            );
            writer.Write(Main.PluginVersion);
            writer.Write($"{ThisAssembly.Git.Commit}({ThisAssembly.Git.Branch})");
            writer.Write(Main.ForkId);
            AmongUsClient.Instance.FinishRpcImmediately(writer);

            Main.playerVersion[PlayerControl.LocalPlayer.PlayerId] = new PlayerVersion(
                Main.PluginVersion,
                $"{ThisAssembly.Git.Commit}({ThisAssembly.Git.Branch})",
                Main.ForkId
            );
        }

        public static void PlaySound(byte playerID, Sounds sound)
        {
            if (PlayerControl.LocalPlayer.PlayerId == playerID)
            {
                switch (sound)
                {
                    case Sounds.KillSound:
                        SoundManager.Instance.PlaySound(PlayerControl.LocalPlayer.KillSfx, false, 0.8f);
                        break;
                    case Sounds.SabotageAlarm:
                        if (ShipStatus.Instance != null && ShipStatus.Instance.SabotageSound != null)
                            SoundManager.Instance.PlaySound(ShipStatus.Instance.SabotageSound, false, 0.8f);
                        break;
                    case Sounds.TaskComplete:
                        SoundManager.Instance.PlaySound(DestroyableSingleton<HudManager>.Instance.TaskCompleteSound, false, 0.8f);
                        break;
                }
            }
        }
        public static string GetRpcName(byte callId)
        {
            string rpcName;
            if ((rpcName = Enum.GetName(typeof(RpcCalls), callId)) != null) { }
            else if ((rpcName = Enum.GetName(typeof(CustomRPC), callId)) != null) { }
            else rpcName = callId.ToString();
            return rpcName;
        }
        public static void SetRealKiller(byte targetId, byte killerId)
        {
            var state = PlayerState.GetByPlayerId(targetId);
            state.RealKiller.Item1 = DateTime.Now;
            state.RealKiller.Item2 = killerId;
        }
        public static void ReportDeadBodyForced(this PlayerControl player, NetworkedPlayerInfo target)
        {
            if (!AmongUsClient.Instance.AmHost) return;
            Logger.Info($"会議を開く: {player?.GetNameWithRole()} (dead={player?.Data?.IsDead}) => {target?.PlayerName ?? "button"}", "ReportDeadBody");
            MeetingRoomManager.Instance.AssignSelf(player, target);
            if (AmongUsClient.Instance.AmHost)
            {
                DestroyableSingleton<HudManager>.Instance.OpenMeetingRoom(player);
                player.RpcStartMeeting(target);
            }
        }
    }

    [HarmonyPatch(typeof(InnerNet.InnerNetClient), nameof(InnerNet.InnerNetClient.StartRpcImmediately))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    class StartRpcImmediatelyPatch
    {
        public static void Prefix(
            InnerNet.InnerNetClient __instance,
            [HarmonyArgument(0)] uint targetNetId,
            byte callId,
            [HarmonyArgument(3)] int targetClientId = -1)
        {
            if ((RpcCalls)callId == RpcCalls.SnapTo) Modules.Net.SnapToBudget.Record();

            // 送るたびに通る。記録が切られている時は、名前を引く処理 (全員の走査など) をしない
            if (!Logger.IsTagEnabled("SendRPC")) return;
            string rpcName = RPC.GetRpcName(callId);
            string target = targetClientId < 0 ? "All" : AmongUsClient.Instance.GetClient(targetClientId)?.PlayerName ?? targetClientId.ToString();
            string from = Main.AllPlayerControls.FirstOrDefault(c => c.NetId == targetNetId)?.Data?.PlayerName ?? targetNetId.ToString();

            Log.Info("SendRPC", $"送信RPC From:{from} Target:{target} CallID:{callId}({rpcName})");
        }
    }
}