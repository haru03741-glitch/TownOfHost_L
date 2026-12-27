using System;
using System.Collections.Generic;
using AmongUs.Data;
using AmongUs.GameOptions;
using HarmonyLib;
using InnerNet;

using TownOfHostL.Modules;
using TownOfHostL.Roles;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Neutral;
using static TownOfHostL.Translator;

namespace TownOfHostL
{
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameJoined))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    class OnGameJoinedPatch
    {
        public static void Postfix(AmongUsClient __instance)
        {
            try
            {
                // 設定は起動時にメインスレッドで読み込み終わっている。ここで待っても (メインスレッドを止めるだけで)
                // 読み込みは進まないので、終わっていなければ記録だけ残す
                if (!Options.IsLoaded) Logger.Warn("設定の読み込みが完了していない状態で部屋に入りました", "OnGameJoined");

                Logger.Info($"{__instance?.GameId}に参加 (公式サーバー: {Modules.Net.OfficialServer.IsActive})", "OnGameJoined");
                Main.playerVersion = new Dictionary<byte, PlayerVersion>();
                // 試合の途中で部屋を抜けた時に残った、人ごとの設定の送り手を捨てる
                // (試合の終わりを通らないので、ロビーの設定を全員へ送る送り手が無いままになる)
                GameOptionsSender.AllSenders.Clear();
                GameOptionsSender.AllSenders.Add(new NormalGameOptionsSender());
                // 試合の後のロビー戻りでも OnGameJoined は来る。部屋に入り直すまで覚える物は、別の部屋の時だけ消す
                bool newRoom = Modules.RoomChange.IsNew;
                Modules.WelcomeMessage.OnGameJoined(newRoom);
                if (newRoom) Modules.RoomRules.OnGameJoined();
                OnPlayerLeftPatch.ResetHandled();
                // 客の版は送らない (客の間は本編の客のまま動くので、ホストが知る必要が無い。
                // 古い版の TOHL のホストは版の違う客がいると開始を止めるため)
                // 本編のかくれんぼの間は送らない (TOHL を入れた客に、役職の届かない TOHL の画面を出させない)
                if (__instance.AmHost && TownOfHostL.Core.Modes.PatchBundleSet.StandardLive) { try { RPC.RpcVersionCheck(); } catch { } }
                try { if (SoundManager.Instance != null) SoundManager.Instance.ChangeAmbienceVolume(DataManager.Settings.Audio.AmbienceVolume); } catch { }

                ChatUpdatePatch.DoBlockChat = false;
                GameStates.InGame = false;
                if (newRoom)
                {
                    Modules.ChatGuard.Reset();
                    Modules.ChatMute.Reset();
                }
                Modules.ChatPushOut.Reset();
                Modules.DevTag.OnGameJoined(newRoom);
                Modules.ReadyCheck.OnGameJoined();
                Modules.LobbyShapeshift.OnGameJoined();
                Modules.Blacklist.OnGameJoined();
                try { ErrorText.Instance.Clear(); } catch { }
                // 通常モードの設定の書き戻し (本編のかくれんぼの部屋では通常モードの設定に触らない)
                if (AmongUsClient.Instance.AmHost && TownOfHostL.Core.Modes.PatchBundleSet.StandardLive) //以下、ホストのみ実行
                {
                    if (Main.NormalOptions != null && Main.NormalOptions.KillCooldown == 0f)
                        Main.NormalOptions.KillCooldown = Main.LastKillCooldown.Value;

                    try { AURoleOptions.SetOpt(Main.NormalOptions.Cast<IGameOptions>()); } catch { }
                    if (AURoleOptions.ShapeshifterCooldown == 0f)
                        AURoleOptions.ShapeshifterCooldown = Main.LastShapeshifterCooldown.Value;

                    _ = new LateTask(() =>
                    {
                        try
                        {
                            if (Main.KillFlashAfterDeadByHost.Value && PlayerControl.LocalPlayer != null)
                            {
                                Main.KillFlashAfterDead.Add(PlayerControl.LocalPlayer.Data.PlayerName);
                            }
                        }
                        catch { }
                    }, 3f, "KillFlashAfterDeadByHost");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"OnGameJoinedPatch.Postfix で例外: {ex.Message}", "OnGameJoinedPatch");
                Logger.Exception(ex, "OnGameJoinedPatch");
            }
        }
    }
    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.DisconnectInternal))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    class DisconnectInternalPatch
    {
        public static void Prefix(InnerNetClient __instance, DisconnectReasons reason, string stringReason)
        {
            try
            {
                Logger.Info($"切断(理由:{reason}:{stringReason}, ping:{__instance?.Ping})", "Session");
                // ホスト自身が部屋から切れた (自分で抜けた時以外)。公式鯖の送りすぎ (Hacking) などはここに出る
                if (reason is not DisconnectReasons.ExitGame and not DisconnectReasons.Destroy)
                    Incidents.Add(reason == DisconnectReasons.Hacking ? Incidents.Kind.AntiCheat : Incidents.Kind.Server,
                        string.Format(Translator.GetString("Incident.HostDisconnected"), reason), $"{stringReason}・ping {__instance?.Ping}");

                // 終了の送信が失敗しても役職の後始末は必ず行う。本編のかくれんぼの試合は本編に任せる
                try
                {
                    if (AmongUsClient.Instance.AmHost && GameStates.InGame && TownOfHostL.Core.Modes.PatchBundleSet.StandardLive)
                        GameManager.Instance.RpcEndGame(GameOverReason.ImpostorDisconnect, false);
                }
                catch (Exception ex)
                {
                    Logger.Warn($"RpcEndGame on disconnect failed: {ex.Message}", "DisconnectInternalPatch");
                }

                CustomRoleManager.Dispose();
            }
            catch (Exception ex)
            {
                Logger.Warn($"DisconnectInternalPatch.Prefix failed: {ex.Message}", "DisconnectInternalPatch");
            }
            // 試合の途中で抜けると試合の終わりを通らない。ホスト用に組んだ設定を部屋の設定として残さない
            try { RoomOptions.Exit("切断"); }
            catch (Exception ex)
            {
                Logger.Warn($"RoomOptions.Exit on disconnect failed: {ex.Message}", "DisconnectInternalPatch");
            }
        }
    }
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnPlayerJoined))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    class OnPlayerJoinedPatch
    {
        public static void Postfix(AmongUsClient __instance, [HarmonyArgument(0)] ClientData client)
        {
            try
            {
                if (client == null) return;
                Logger.Info($"{client.PlayerName}(ClientID:{client.Id}(HashedPUID:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(client.ProductUserId))).ToLowerInvariant()}))が参加", "Session");
                Modules.Net.NetTrace.OnJoined(client);
                CheckJoiner(client);
                Modules.LobbyShapeshift.OnPlayerJoined();
                // 版の確認は通常モードの間だけ (本編のかくれんぼの間は送らない。部屋に入った時と同じ)
                if (!TownOfHostL.Core.Modes.PatchBundleSet.StandardLive) return;
                try { RPC.RpcVersionCheck(); } catch { }
                // 入った直後の版は、入った人の側でホストの PlayerControl がまだ出来ておらず捨てられることがある。
                // TOHL を入れた客は客の間は電文を送らないので、ホストから出来た頃にもう一度送る
                if (AmongUsClient.Instance.AmHost)
                    _ = new LateTask(() => { try { if (GameStates.IsLobby) RPC.RpcVersionCheck(); } catch { } }, 2f, "VersionCheckAfterJoin");
            }
            catch (Exception ex)
            {
                Logger.Warn($"OnPlayerJoinedPatch.Postfix で例外: {ex.Message}", "OnPlayerJoinedPatch");
                Logger.Exception(ex, "OnPlayerJoinedPatch");
            }
        }
        /// <summary>入ってきた人をホストの決まり (フレンドコード無し・ブロック・BAN・禁止名・入室の守り) で確かめる</summary>
        public static void CheckJoiner(ClientData client)
        {
            if (AmongUsClient.Instance.AmHost && client.FriendCode == "" && Options.KickPlayerFriendCodeNotExist.GetBool())
            {
                AmongUsClient.Instance.KickPlayer(client.Id, false);
                Logger.SendInGame(string.Format(GetString("Message.KickedByNoFriendCode"), client.PlayerName));
                Logger.Info($"フレンドコードがないプレイヤー{client?.PlayerName}({client.ProductUserId})をキックしました。", "Kick");
            }
            if (DestroyableSingleton<FriendsListManager>.Instance.IsPlayerBlockedUsername(client.FriendCode) && AmongUsClient.Instance.AmHost)
            {
                AmongUsClient.Instance.KickPlayer(client.Id, true);
                Logger.Info($"ブロック済みのプレイヤー{client?.PlayerName}({client.FriendCode})({client.ProductUserId})をBANしました。", "BAN");
            }
            BanManager.CheckBanPlayer(client);
            BanManager.CheckDenyNamePlayer(client);
            JoinGuard.OnPlayerJoined(client);
        }
    }
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnPlayerLeft))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    class OnPlayerLeftPatch
    {
        // 試合開始の読み込み待ちで本編が客を ClientTimeout で切ると、同じ接続の OnPlayerLeft が 2 回来る。
        // 2 回目は Character が外れた後なので、処理済みの接続は飛ばす。接続 ID は部屋の中で使い回されない。
        static readonly HashSet<int> handledClientIds = new();

        public static void ResetHandled() => handledClientIds.Clear();

        /// <summary>抜けた接続の PlayerId。Character が外れていても GameData の ClientId から引く。見つからなければ null。</summary>
        static byte? ResolvePlayerId(ClientData data)
        {
            if (data.Character != null) return data.Character.PlayerId;
            var gameData = GameData.Instance;
            if (gameData == null) return null;
            foreach (var info in gameData.AllPlayers)
            {
                if (info != null && info.ClientId == data.Id) return info.PlayerId;
            }
            return null;
        }

        static void Prefix([HarmonyArgument(0)] ClientData data)
        {
            try
            {
                if (data == null || data.Character == null || !TownOfHostL.Core.Modes.PatchBundleSet.StandardLive) return;

                VentEnterTask.TaskRemove(data.Character.PlayerId);
            }
            catch (Exception ex)
            {
                Logger.Warn($"OnPlayerLeftPatch.Prefix failed: {ex.Message}", "OnPlayerLeftPatch");
            }
        }
        public static void Postfix(AmongUsClient __instance, [HarmonyArgument(0)] ClientData data, [HarmonyArgument(1)] DisconnectReasons reason)
        {
            try
            {
                if (data != null && ResolvePlayerId(data) is byte leftId) Utils.ForgetReplyRest(leftId);
            }
            catch (Exception ex) { Logger.Warn($"返事の続きを捨てられませんでした: {ex.Message}", "OnPlayerLeftPatch"); }
            // 変な抜け方 (公式鯖のアンチチート・時間切れ・エラーなど) を出来事の控えに残す (同じ接続の 2 回目は残さない)
            try
            {
                if (data != null && __instance.AmHost && !handledClientIds.Contains(data.Id))
                {
                    Incidents.OnPlayerLeft(data, reason);
                    Modules.Net.NetTrace.OnLeft(data, reason);
                }
            }
            catch (Exception ex) { Logger.Exception(ex, "Incident"); }
            bool isFailure = false;
            try
            {
                if (data == null)
                {
                    isFailure = true;
                    Logger.Warn("退出者の接続情報がnull", nameof(OnPlayerLeftPatch));
                }
                else if (!handledClientIds.Add(data.Id))
                {
                    Logger.Info($"{data.PlayerName}(ClientID:{data.Id})の切断は処理済み(理由:{reason})", "Session");
                }
                else if (ResolvePlayerId(data) is not byte playerId)
                {
                    // ロビーで、キャラクターが割り当たる前に抜けた接続。記録する状態が無い
                    if (AmongUsClient.Instance.IsGameStarted) isFailure = true;
                    Logger.Warn($"退出者のプレイヤーが見つからない(ClientID:{data.Id})", nameof(OnPlayerLeftPatch));
                }
                else
                {
                    // 試合の開始からイントロまでの間 (IsInGame がまだ false) に抜けた人も、試合中の離脱として扱う。
                    // 本編のかくれんぼの試合には TOHL の役職が無い (前の通常モードの試合の状態が残っているだけ) ので見ない
                    if (TownOfHostL.Core.Modes.PatchBundleSet.StandardLive
                        && (GameStates.IsInGame || AmongUsClient.Instance.IsGameStarted)
                        && PlayerState.GetByPlayerId(playerId) is PlayerState state)
                    {
                        var wasAlive = !state.IsDead;
                        if (wasAlive && state.SubRoles.Contains(CustomRoles.Lovers))
                        {
                            foreach (var lovers in Lovers.playersList.ToArray())
                            {
                                Lovers.playersList.Remove(lovers);
                                PlayerState.GetByPlayerId(lovers.PlayerId)?.RemoveSubRole(CustomRoles.Lovers);
                            }
                        }
                        if (wasAlive) LoverPair.OnDisconnected(playerId);
                        if (wasAlive) GameLog.OnDisconnected(playerId);
                        // 生きていた人は死因を「切断」にして死なせる (止められたキルの前書きなどで死因が残っていても、生存者に数え続けない)。
                        // 死んでいた人の死因はそのまま
                        if (wasAlive) state.SetDead(CustomDeathReason.Disconnected);
                        if (GameData.Instance != null && GameData.Instance.GetPlayerById(playerId) is NetworkedPlayerInfo info)
                            AntiBlackout.OnDisconnect(info);
                        // 死んでいた人が抜けた時は SetDead を通らない
                        if (!wasAlive) Modules.Net.SoloExile.OnHeadcountChanged();
                        PlayerGameOptionsSender.RemoveSender(playerId);
                        if (wasAlive) Modules.AutoAbort.OnAliveDisconnected();
                        // 役職の OnPlayerLeft と OnPlayerDead はイントロの後だけ届く。開始の時に決めた相手 (処刑人・弁護士など) の
                        // 抜けは、上の SetDead が送る OnPlayerDeadOthers で拾う
                        if (AmongUsClient.Instance.AmHost && GameStates.IsInGame)
                        {
                            CustomRoleManager.NotifyPlayerLeft(playerId);
                            // 抜けた人を覚えていた役職 (狙い・相方・配下など) が状態を戻すので、名前の表示を送り直す。
                            // 会議と追放の演出の間・勝者が決まった後は送らない (会議用の名前を上書きしない・明けに組み直される)。
                            // 暗転対策の戻しを待っている間は、戻しの後に送る
                            if (GameStates.IsInTask && !ExileController.Instance && CustomWinnerHolder.WinnerTeam is CustomWinner.Default)
                                AntiBlackout.RunAfterRevert(() => { if (GameStates.IsInTask && CustomWinnerHolder.WinnerTeam is CustomWinner.Default) Utils.NotifyRoles(); });
                        }
                        // 会議中に最後の未投票の人が抜けた時、残りの全員が票済みなら締める (票が来ないので締めの判定が走らない)
                        if (AmongUsClient.Instance.AmHost && wasAlive && MeetingHud.Instance) MeetingVoteManager.Instance?.CheckAndEndMeeting();
                    }
                    Main.playerVersion.Remove(playerId);
                    AfkDetector.OnPlayerLeft(playerId);
                    LobbyPoll.OnPlayerLeft(playerId);
                    Modules.ReadyCheck.OnPlayerLeft(playerId);
                    Modules.LobbyShapeshift.OnPlayerLeft(playerId);
                    if (!GameStates.IsInGame) SelectRoles.OnPlayerLeft(playerId);
                    Logger.Info($"{data.PlayerName}(ClientID:{data.Id})が切断(理由:{reason}, ping:{AmongUsClient.Instance.Ping})", "Session");
                }
            }
            catch (Exception e)
            {
                Logger.Warn("切断処理中に例外が発生", nameof(OnPlayerLeftPatch));
                Logger.Exception(e, nameof(OnPlayerLeftPatch));
                isFailure = true;
            }

            if (isFailure)
            {
                Logger.Warn($"正常に完了しなかった切断 - 名前:{(data == null || data.PlayerName == null ? "(不明)" : data.PlayerName)}, 理由:{reason}, ping:{AmongUsClient.Instance.Ping}", "Session");
                try { ErrorText.Instance.AddError(AmongUsClient.Instance.GameState is InnerNetClient.GameStates.Started ? ErrorCode.OnPlayerLeftPostfixFailedInGame : ErrorCode.OnPlayerLeftPostfixFailedInLobby); } catch { }
            }
        }
    }
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.CreatePlayer))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Host)]
    class CreatePlayerPatch
    {
        public static void Postfix(AmongUsClient __instance, [HarmonyArgument(0)] ClientData client)
        {
            try
            {
                if (!AmongUsClient.Instance.AmHost) return;
                if (client == null) return;
                Modules.WelcomeMessage.OnPlayerJoined(client);
                Modules.RoomRules.OnPlayerJoined(client);
                // TOHL の案内と前の試合の結果・死因の一覧は、通常モードの試合の物。本編のかくれんぼの間は出さない
                if (!TownOfHostL.Core.Modes.PatchBundleSet.StandardLive) return;
                _ = new LateTask(() =>
                {
                    try
                    {
                        if (client.Character == null) return;
                        if (client.Character.PlayerId == PlayerControl.LocalPlayer.PlayerId) return;
                        if (AmongUsClient.Instance.IsGamePublic) Utils.SendMessageAutoSplit(string.Format(GetString("Message.AnnounceUsingTOH"), Main.PluginVersion), true, sendTo: client.Character.PlayerId);
                    }
                    catch { }
                }, 3f, "Welcome Message");
                if (Options.AutoDisplayLastResult.GetBool() && PlayerState.AllPlayerStates.Count != 0 && Main.clientIdList.Contains(client.Id))
                {
                    _ = new LateTask(() =>
                    {
                        try
                        {
                            if (!AmongUsClient.Instance.IsGameStarted && client.Character != null)
                            {
                                Main.isChatCommand = true;
                                Utils.ShowLastResult(client.Character.PlayerId);
                            }
                        }
                        catch { }
                    }, 3f, "DisplayLastRoles");
                }
                if (Options.AutoDisplayKillLog.GetBool() && PlayerState.AllPlayerStates.Count != 0 && Main.clientIdList.Contains(client.Id))
                {
                    _ = new LateTask(() =>
                    {
                        try
                        {
                            if (!GameStates.IsInGame && client.Character != null)
                            {
                                Main.isChatCommand = true;
                                Utils.ShowKillLog(client.Character.PlayerId);
                            }
                        }
                        catch { }
                    }, 3.2f, "DisplayKillLog");
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"CreatePlayerPatch.Postfix で例外: {ex.Message}", "CreatePlayerPatch");
                Logger.Exception(ex, "CreatePlayerPatch");
            }
        }
    }
}