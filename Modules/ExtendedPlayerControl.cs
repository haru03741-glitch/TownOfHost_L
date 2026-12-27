using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using InnerNet;
using UnityEngine;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Impostor;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Neutral;
using TownOfHostL.Roles.AddOns.Impostor;
using static TownOfHostL.Translator;
using AmongUs.Data;

using TownOfHostL.Core;
using TownOfHostL.Core.Modes;
using TownOfHostL.Roles.AddOns.Hamo;

namespace TownOfHostL;

public static partial class ExtendedPlayerControl
{
    public static void RpcSetCustomRole(this PlayerControl player, CustomRoles role)
    {
        if (player.GetCustomRole() == role) return;

        Main.ShowRoleInfoAtMeeting.Add(player.PlayerId);

        if (role < CustomRoles.StartAddon)
        {
            PlayerState.GetByPlayerId(player.PlayerId).SetMainRole(role);
            Main.ShowChangeMainRole.Add(player.PlayerId);
        }
        else if (role > CustomRoles.StartAddon)
        {
            PlayerState.GetByPlayerId(player.PlayerId).SetSubRole(role);

        }

        if (AmongUsClient.Instance.AmHost)
        {
            if (role < CustomRoles.StartAddon)
            {
                // 役職が変われば、忘れていた前の役職は関係なくなる
                HamoAddOns.Amnesia.Clear(player.PlayerId);
                var roleClass = player.GetRoleClass();
                if (roleClass != null)
                {
                    roleClass.Dispose();
                    CustomRoleManager.CreateInstance(role, player);
                }
            }
        }
    }

    public static void RpcExile(this PlayerControl player)
    {
        RPC.ExileAsync(player);
    }
    public static InnerNet.ClientData GetClient(this PlayerControl player)
    {
        if (!TownOfHostL.Core.NativeObject.IsAlive(player)) return null;
        return TownOfHostL.Core.Players.ClientOf(player.PlayerId);
    }
    public static int GetClientId(this PlayerControl player)
    {
        var client = player.GetClient();
        return client == null ? -1 : client.Id;
    }
    /// <summary>
    /// 1 人宛てに送る前に呼ぶ。接続が引けなければ記録して true。宛先 -1 は全員宛ての意味なので、true の時は送らない
    /// </summary>
    public static bool LacksClient(this PlayerControl player, string what)
    {
        if (player.GetClientId() >= 0) return false;
        NoClientWarning.Report(player, what);
        return true;
    }
    public static CustomRoles GetCustomRole(this NetworkedPlayerInfo player)
    {
        return player == null || player.Object == null ? CustomRoles.Crewmate : player.Object.GetCustomRole();
    }
    /// <summary>
    /// ※サブロールは取得できません。
    /// </summary>
    public static CustomRoles GetCustomRole(this PlayerControl player)
    {
        if (!TownOfHostL.Core.NativeObject.IsAlive(player))
        {
            var caller = new System.Diagnostics.StackFrame(1, false);
            var callerMethod = caller.GetMethod();
            string callerMethodName = callerMethod.Name;
            string callerClassName = callerMethod.DeclaringType.FullName;
            Logger.Warn(callerClassName + "." + callerMethodName + "がCustomRoleを取得しようとしましたが、対象がnullでした。", "GetCustomRole");
            return CustomRoles.Crewmate;
        }
        var state = PlayerState.GetByPlayerId(player.PlayerId);

        return state?.GetNowMainRole() ?? CustomRoles.Crewmate;
    }

    public static List<CustomRoles> GetCustomSubRoles(this PlayerControl player)
    {
        if (!TownOfHostL.Core.NativeObject.IsAlive(player))
        {
            Logger.Warn("CustomSubRoleを取得しようとしましたが、対象がnullでした。", "getCustomSubRole");
            return new() { CustomRoles.NotAssigned };
        }
        return PlayerState.GetByPlayerId(player.PlayerId)?.SubRoles ?? new();
    }
    public static CountTypes GetCountTypes(this PlayerControl player)
    {
        if (!TownOfHostL.Core.NativeObject.IsAlive(player))
        {
            var caller = new System.Diagnostics.StackFrame(1, false);
            var callerMethod = caller.GetMethod();
            string callerMethodName = callerMethod.Name;
            string callerClassName = callerMethod.DeclaringType.FullName;
            Logger.Warn(callerClassName + "." + callerMethodName + "がCountTypesを取得しようとしましたが、対象がnullでした。", "GetCountTypes");
            return CountTypes.None;
        }

        return PlayerState.GetByPlayerId(player.PlayerId)?.CountType ?? CountTypes.None;
    }
    public static void RpcSetNameEx(this PlayerControl player, string name)
    {
        // 送った名前の覚え書きは RpcSetName の後置 (RpcSetNameMirrorPatch) で全員分を書き換える
        HudManagerPatch.LastSetNameDesyncCount++;

        Logger.Info($"Set:{player?.Data?.PlayerName}:{name} for All", "RpcSetNameEx");
        player.RpcSetName(name);
    }

    public static void RpcSetNamePrivate(this PlayerControl player, string name, bool DontShowOnModdedClient = false, PlayerControl seer = null, bool force = false)
    {
        //player: 名前の変更対象
        //seer: 上の変更を確認することができるプレイヤー
        if (!TownOfHostL.Core.NativeObject.IsAlive(player) || name == null || !AmongUsClient.Instance.AmHost) return;
        if (!TownOfHostL.Core.NativeObject.IsAlive(seer)) seer = player;
        if (!force && Main.LastNotifyNames.TryGetValue((player.PlayerId, seer.PlayerId), out var lastName) && lastName == name)
        {
            return;
        }
        Main.LastNotifyNames[(player.PlayerId, seer.PlayerId)] = name;
        HudManagerPatch.LastSetNameDesyncCount++;

        var clientId = seer.GetClientId();
        if (AmongUsClient.Instance.ClientId == clientId)
        {
            // ボイスチャットのツールと一緒に使う時は、PlayerInfo の名前 (ツールが読む欄) を本当の名前のままにする
            Modules.Net.VoiceChatTools.SetLocalName(player, name);
            return;
        }
        // 宛先が引けない時に -1 のまま送ると全員宛てになり、見る人ごとの名前 (役職・仲間の色) が全員に見える
        if (clientId < 0)
        {
            Main.LastNotifyNames.Remove((player.PlayerId, seer.PlayerId));
            NoClientWarning.Report(seer, "RpcSetNamePrivate");
            return;
        }
        // イントロの 3 枚目が名前を使っている間は、覚えだけ新しくしておく (終わりに出し直す)。
        // 外見の送り直しなどで客の手元の名前が戻った後の出し直し (force) は、3 枚目の名前で出し直す
        if (IntroRolePage.HoldsNames(seer.PlayerId))
        {
            if (!force) return;
            name = IntroRolePage.PageName(seer, player);
        }
        else if (IntroTeamLabel.Holds(player, seer))
        {
            // 陣営の画面の文を出している間も、覚えだけ新しくしておく (終わりに出し直す)
            if (!force) return;
            name = IntroTeamLabel.LabelOf(seer.PlayerId);
        }
        // キルフラッシュの青い四角を出している間は、送り直す名前にも四角を足す (覚えは四角なしのまま)
        else if (SeerFlash.Holds(player, seer)) name = SeerFlash.Wrap(seer, name);
        NameRpcBatcher.Enqueue(clientId, player.NetId, player.Data.NetId, name, DontShowOnModdedClient);
    }
    /// <summary>
    /// clientId の客の画面で、player の本編の役職を role にする (いつも上書き可で送る)。
    /// transient: 一時の見え方 (後で戻す) で、生きている時の見え方の表には書かない
    /// </summary>
    public static void RpcSetRoleDesync(this PlayerControl player, RoleTypes role, int clientId, bool transient = false)
    {

        if (player == null || GameEndChecker.BlocksRoleSend) return;
        // -1 は全員宛てになり、見る人ごとの役職 (デシンク) が全員に効いてしまう
        if (clientId < 0)
        {
            NoClientWarning.Report(player, $"RpcSetRoleDesync({role})");
            return;
        }
        RoleView.NoteByClientId(clientId, player, role, transient);
        if (AmongUsClient.Instance.ClientId == clientId)
        {
            // ホスト自身への役職設定: 非ホスト向け RPC と同様に canOverrideRole = true を使う
            player.StartCoroutine(player.CoSetRole(role, true));
            return;
        }
        SendSetRoleTo(player, role, true, clientId);
    }

    // clientId の客へ SetRole を送る。懐中電灯の点け直しの最中の客には、終わってから送る
    // (かくれんぼ型の設定のままだと、客の CoSetRole が手元の設定を読めず例外になる)
    private static void SendSetRoleTo(PlayerControl player, RoleTypes role, bool canOverrideRole, int clientId, bool outcome = false)
    {
        if (!outcome && GameEndChecker.BlocksRoleSend) return;
        var seer = AmongUsClient.Instance.GetClient(clientId)?.Character;
        if (seer != null && Flashlight.IsHolding(seer.PlayerId))
        {
            Logger.Info($"SetRole を懐中電灯の点け直しの後へ回す: {player?.name}({role}) → {seer.name}", "RpcSetRole");
            Flashlight.RunAfterHold(seer.PlayerId, () => { if (player != null) SendSetRoleTo(player, role, canOverrideRole, clientId, outcome); });
            return;
        }
        MessageWriter writer = AmongUsClient.Instance.StartRpcImmediately(player.NetId, (byte)RpcCalls.SetRole, Hazel.SendOption.Reliable, clientId);
        writer.Write((ushort)role);
        writer.Write(canOverrideRole);
        AmongUsClient.Instance.FinishRpcImmediately(writer);

        Logger.Info($"RpcSetRoleDesync toClientId:{clientId}) player:{player?.name}({role})", "RpcSetRole");
    }
    public static void RpcSetRoleNormal(this PlayerControl player, RoleTypes role, bool canOverrideRole = false)
    {
        if (player == null || GameEndChecker.BlocksRoleSend) return;
        RoleView.RecordForAll(player, role);
        // Apply locally first (host & clients) so state updates immediately
        if (AmongUsClient.Instance?.AmClient == true)
        {
            try
            {
                player.StartCoroutine(player.CoSetRole(role, canOverrideRole));
            }
            catch (Exception ex)
            {
                Logger.Warn($"CoSetRole invoke failed: {ex.Message}", "RpcSetRoleNormal");
            }
        }
        // Send RPC to all (-1 broadcast). Use public StartRpcImmediately API instead of reflection (reflection was returning null in some lifecycle moments).
        try
        {
            // 懐中電灯の点け直しの最中の客がいる時は、客ごとに送る (最中の客には終わってから送る)
            if (Flashlight.AnyHolding)
            {
                foreach (var client in AmongUsClient.Instance.allClients)
                {
                    if (client == null || client.Id == AmongUsClient.Instance.ClientId || client.Character == null) continue;
                    SendSetRoleTo(player, role, canOverrideRole, client.Id, GameEndChecker.SendingOutcome);
                }
                return;
            }
            var writer = AmongUsClient.Instance.StartRpcImmediately(player.NetId, (byte)RpcCalls.SetRole, Hazel.SendOption.Reliable, -1);
            writer.Write((ushort)role);
            writer.Write(canOverrideRole); // preserve caller intent
            AmongUsClient.Instance.FinishRpcImmediately(writer);
            Logger.Info($"RpcSetRoleNormal toClientId:All(-1) player:{player?.name}({role}) override:{canOverrideRole}", "RpcSetRole");
        }
        catch (Exception ex)
        {
            Logger.Error($"RpcSetRoleNormal failed: {ex.Message}", "RpcSetRoleNormal");
        }
    }

    /// <summary>
    /// キルクールを time 秒から始め直す (time が負なら役職のキルクール)。守護の演出 (target、省略で自分) でクールを始め、1 秒後に設定を戻す。
    /// ForceProtect はキルボタンを使えない時も行う。delay が false なら守護の演出をすぐ送る
    /// </summary>
    private static readonly Dictionary<byte, int> killCooldownSeq = new();
    public static void SetKillCooldown(this PlayerControl player, float time = -1f, bool ForceProtect = false, PlayerControl target = null, bool delay = true, SendOption channel = SendOption.Reliable)
    {
        if (player == null) return;
        if (!ForceProtect && !player.CanUseKillButton()) return;

        if (IUsePhantomButton.IPPlayerKillCooldown.ContainsKey(player.PlayerId))
            IUsePhantomButton.IPPlayerKillCooldown[player.PlayerId] = 0;
        if (PlayerState.GetByPlayerId(player.PlayerId) is { } cooling) cooling.FirstKillCooldown = 0f;
        float newCooldown;
        if (time >= 0f)
        {
            newCooldown = time;
            if (!ForceProtect && PlayerState.GetByPlayerId(player.PlayerId) is PlayerState state) state.Is10secKillButton = false;
        }
        else
        {
            player.ResetKillCooldown();
            newCooldown = Main.AllPlayerKillCooldown[player.PlayerId];
        }

        Main.AllPlayerKillCooldown[player.PlayerId] = newCooldown * 2f;
        player.SyncSettings();
        // 1 秒後の戻しが、その間に始め直した次の呼びの値 (2 倍のクール) を守護の演出より先に消さないよう、最後の呼びの戻しだけを走らせる
        var playerId = player.PlayerId;
        int seq = killCooldownSeq[playerId] = (killCooldownSeq.TryGetValue(playerId, out var last) ? last : 0) + 1;

        void Protect()
        {
            if (player == null) return;
            player.RpcProtectedMurderPlayer(target, channel);

            _ = new LateTask(() =>
            {
                if (player == null) return;
                if (killCooldownSeq.TryGetValue(playerId, out var now) && now != seq) return;
                player.ResetKillCooldown();
                player.SyncSettings();
            }, 1f, "SetKillCooldown_Reset");
        }
        if (delay)
        {
            // 守護の演出を 0.2 秒遅らせる間は、クライアントの画面でクールがまだ始まっていない。
            // キルボタンを能力に使う役職 (噛む・呪う・吸う) で、その隙に別の人へ押すと 2 回目も通るので、連打の窓をその分だけ延ばす。
            // 延ばすのはキルボタンを押したことに答えた時 (押してから 1 秒以内か、2 回押しの判定の後の 1 回押しの能力) だけ。
            // キルボタンと関係なくクールを戻した直後の正しいキルは止めない
            if ((CheckMurderPatch.TimeSinceLastKill.TryGetValue(player.PlayerId, out var sinceKill) && sinceKill < 1f)
                || DoubleTrigger.RunningSingleActionFor == player.PlayerId)
                CheckMurderPatch.TimeSinceLastKill[player.PlayerId] = -0.2f;
            _ = new LateTask(Protect, 0.2f, "SetKillCooldown_ProtectedMurder");
        }
        else Protect();
    }
    /// <summary>
    /// 止めたキルの「失敗したキル」を返す (本編の RpcMurderPlayer(target, false))。
    /// 公式鯖以外 (MOD の自前鯖など) では、ホスト自身のキルの失敗を全員へ送るとホストが切られる鯖があるので、
    /// ホスト自身の分は手元で同じ処理をするだけにする (本編の RpcMurderPlayer も手元では同じ MurderPlayer を呼ぶ)
    /// </summary>
    public static void RpcFailedMurderPlayer(this PlayerControl killer, PlayerControl target)
    {
        if (killer.AmOwner && !TownOfHostL.Modules.Net.OfficialServer.IsActive)
        {
            killer.MurderPlayer(target, MurderResultFlags.FailedError);
            return;
        }
        killer.RpcMurderPlayer(target, false);
    }
    public static void RpcSpecificMurderPlayer(this PlayerControl killer, PlayerControl target = null)
    {
        if (target == null) target = killer;
        if (killer.AmOwner)
        {
            killer.MurderPlayer(target);
        }
        else
        {
            if (killer.LacksClient("MurderPlayer")) return;
            MessageWriter messageWriter = AmongUsClient.Instance.StartRpcImmediately(killer.NetId, (byte)RpcCalls.MurderPlayer, SendOption.Reliable, killer.GetClientId());
            messageWriter.WriteNetObject(target);
            messageWriter.Write((int)SucceededFlags);
            AmongUsClient.Instance.FinishRpcImmediately(messageWriter);
        }
    }
    /// <summary>
    /// 医務室のスキャンの輪を、その人の足元に出す・止める。本編の RpcSetScanner は「タスクの見た目」が OFF だと
    /// 手元で出すだけで電文を送らない (受け側には判定が無い) ので、電文を自前で組んで全員へ送る。
    /// </summary>
    public static void RpcSetScannerForAll(this PlayerControl player, bool on)
    {
        if (!AmongUsClient.Instance.AmHost || player == null) return;
        // 受け側は前より小さい連番を捨てるので、本編と同じく 1 つ進めた番号で送る
        byte count = (byte)(player.scannerCount + 1);
        player.SetScanner(on, count);
        var writer = AmongUsClient.Instance.StartRpcImmediately(player.NetId, (byte)RpcCalls.SetScanner, SendOption.Reliable, -1);
        writer.Write(on);
        writer.Write(count);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }
    [Obsolete]
    public static void RpcSpecificProtectPlayer(this PlayerControl killer, PlayerControl target = null, int colorId = 0)
    {
        if (AmongUsClient.Instance.AmClient)
        {
            killer.ProtectPlayer(target, colorId);
        }
        if (killer.LacksClient("ProtectPlayer")) return;
        MessageWriter messageWriter = AmongUsClient.Instance.StartRpcImmediately(killer.NetId, (byte)RpcCalls.ProtectPlayer, SendOption.Reliable, killer.GetClientId());
        messageWriter.WriteNetObject(target);
        messageWriter.Write(colorId);
        AmongUsClient.Instance.FinishRpcImmediately(messageWriter);
        AbilityCooldownClock.Restart(killer);
    }
    /// <summary>
    /// イントロ明けに全員へまとめて送る、クールの直しの送り方。
    /// 守護・キル失敗の RPC は本来その人が送る物で、Reliable で短い間に集中すると公式サーバーで切断される恐れがあるので、届かなくても困らない送り方にする
    /// (届かなかった時は、その人の初回のクールが直らないだけ)
    /// </summary>
    public static SendOption IntroCooldownChannel => Modules.Net.OfficialServer.IsActive ? SendOption.None : SendOption.Reliable;

    /// <param name="sync">true なら設定を送ってから少し後に戻す (クールの長さを変えた直後に使う)</param>
    public static void RpcResetAbilityCooldown(this PlayerControl target, bool sync = false, SendOption channel = SendOption.Reliable)
    {
        if (target == null || !AmongUsClient.Instance.AmHost)
        {
            return;
        }
        // 試合の勝者が決まった後は送らない
        if (CustomWinnerHolder.WinnerTeam is not CustomWinner.Default) return;
        // まだ送っていない設定 (クールの長さの変更など) があると、数え直しが先に届いて客は古い長さで数え直す。
        // 設定は 0.2 秒ごとにまとめて送るので、その時は設定を先に送ってから数え直す
        if (!sync && PlayerGameOptionsSender.HasPending(target.PlayerId)) sync = true;
        if (sync)
        {
            target.SyncSettings();
            // 待つ間に会議が始まったら送らない (会議明けに本編が数え直す)
            bool inWindow = GameStates.InMeetingWindow;
            _ = new LateTask(() =>
            {
                if (!inWindow && GameStates.InMeetingWindow) return;
                ResetAbilityCooldownNow(target, channel);
            }, 0.2f, "RpcResetAbilityCooldown.Sync");
            return;
        }
        ResetAbilityCooldownNow(target, channel);
    }
    private static void ResetAbilityCooldownNow(PlayerControl target, SendOption channel)
    {
        // 待つ間にロビーへ戻った・抜けた時は送らない
        if (target == null || !AmongUsClient.Instance.AmHost || !GameStates.IsInGame) return;
        if (CustomWinnerHolder.WinnerTeam is not CustomWinner.Default) return;
        Logger.Info($"アビリティクールダウンのリセット:{target.name}({target.PlayerId})", "RpcResetAbilityCooldown");
        if (PlayerControl.LocalPlayer == target)
        {
            //targetがホストだった場合
            PlayerControl.LocalPlayer.Data.Role.SetCooldown();
        }
        else
        {
            //targetがホスト以外だった場合
            if (target.LacksClient("ResetAbilityCooldown")) return;
            // 懐中電灯の点け直しの最中は、客が手元の設定からクールを読めないので、終わってから送る
            if (Flashlight.IsHolding(target.PlayerId))
            {
                Logger.Info($"{target.name}: クールの数え直しを懐中電灯の点け直しの後へ回す", "RpcResetAbilityCooldown");
                Flashlight.RunAfterHold(target.PlayerId, () => ResetAbilityCooldownNow(target, channel));
                return;
            }
            MessageWriter writer = AmongUsClient.Instance.StartRpcImmediately(target.NetId, (byte)RpcCalls.ProtectPlayer, channel, target.GetClientId());
            writer.WriteNetObject(target);
            writer.Write(0);
            AmongUsClient.Instance.FinishRpcImmediately(writer);
            AbilityCooldownClock.Restart(target);
        }
        /*
            プレイヤーがバリアを張ったとき、そのプレイヤーの役職に関わらずアビリティーのクールダウンがリセットされます。
            ログの追加により無にバリアを張ることができなくなったため、代わりに自身に0秒バリアを張るように変更しました。
            この変更により、役職としての守護天使が無効化されます。
            ホストのクールダウンは直接リセットします。
        */
    }
    public static void RpcSpecificShapeshift(this PlayerControl player, PlayerControl target, bool shouldAnimate)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (player.PlayerId == 0)
        {
            player.Shapeshift(target, shouldAnimate);
            return;
        }
        if (player.LacksClient("Shapeshift")) return;
        MessageWriter messageWriter = AmongUsClient.Instance.StartRpcImmediately(player.NetId, (byte)RpcCalls.Shapeshift, SendOption.Reliable, player.GetClientId());
        messageWriter.WriteNetObject(target);
        messageWriter.Write(shouldAnimate);
        AmongUsClient.Instance.FinishRpcImmediately(messageWriter);
    }
    public static void RpcSpecificRejectShapeshift(this PlayerControl player, PlayerControl target, bool shouldAnimate)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        foreach (var seer in Main.AllPlayerControls)
        {
            if (seer != player)
            {
                if (seer.LacksClient("RejectShapeshift")) continue;
                MessageWriter msg = AmongUsClient.Instance.StartRpcImmediately(player.NetId, (byte)RpcCalls.RejectShapeshift, SendOption.Reliable, seer.GetClientId());
                AmongUsClient.Instance.FinishRpcImmediately(msg);
            }
            else
            {
                player.RpcSpecificShapeshift(target, shouldAnimate);
            }
        }
    }
    public static void RpcDesyncUpdateSystem(this PlayerControl target, SystemTypes systemType, int amount)
    {
        if (target.LacksClient("UpdateSystem")) return;
        MessageWriter messageWriter = AmongUsClient.Instance.StartRpcImmediately(ShipStatus.Instance.NetId, (byte)RpcCalls.UpdateSystem, SendOption.Reliable, target.GetClientId());
        messageWriter.Write((byte)systemType);
        messageWriter.WriteNetObject(target);
        messageWriter.Write((byte)amount);
        AmongUsClient.Instance.FinishRpcImmediately(messageWriter);
    }

    public static void MarkDirtySettings(this PlayerControl player)
    {
        PlayerGameOptionsSender.SetDirty(player.PlayerId);
    }
    public static void SyncSettings(this PlayerControl player)
    {
        PlayerGameOptionsSender.SetDirty(player.PlayerId);
        GameOptionsSender.SendAllGameOptions();
    }
    public static TaskState GetPlayerTaskState(this PlayerControl player)
    {
        return PlayerState.GetByPlayerId(player.PlayerId).GetTaskState();
    }


    public static string GetAllRoleName(this PlayerControl player)
    {
        if (!player) return null;
        var text = Utils.GetRoleName(player.GetCustomRole());
        text += RoleText.GetSubRoleMarks(player.GetCustomSubRoles());  //Markに変更
        // Logでしか使用していないのでここにRemoveTag
        return text.RemoveHtmlTags();
    }
    public static string GetNameWithRole(this PlayerControl player)
    {
        return $"{player?.Data?.PlayerName}" + (GameStates.IsInGame ? $"({player?.GetAllRoleName()})" : "");
    }
    public static string GetRoleColorCode(this PlayerControl player, bool temporaryRole = false)
    {
        var role = player.GetCustomRole();
        if (temporaryRole)
        {
            var standIn = PlayerTraits.StandInRole(player);
            if (standIn != CustomRoles.NotAssigned)
                return Utils.GetRoleColorCode(standIn);
        }

        (Color c, string t) = (Color.clear, "");
        //trueRoleNameでColor上書きあればそれになる
        player.GetRoleClass()?.ApplyShownMainRole(ref c, ref t);//colorのみ
        if (c != Color.clear) return TownOfHostL.Platform.HtmlColor.ToRgb(c);
        else return Utils.GetRoleColorCode(role);
    }
    public static Color GetRoleColor(this PlayerControl player, bool temporaryRole = false)
    {
        var role = player.GetCustomRole();
        if (temporaryRole)
        {
            var standIn = PlayerTraits.StandInRole(player);
            if (standIn != CustomRoles.NotAssigned)
                return Utils.GetRoleColor(standIn);
        }

        (Color c, string t) = (Color.clear, "");
        //trueRoleNameでColor上書きあればそれになる
        player.GetRoleClass()?.ApplyShownMainRole(ref c, ref t);//colorのみ
        if (c != Color.clear) return c;
        else return Utils.GetRoleColor(role);
    }
    public static void ResetPlayerCam(this PlayerControl pc, float delay = 0f)
    {
        if (pc == null || !AmongUsClient.Instance.AmHost || pc.AmOwner) return;

        var systemtypes = Utils.GetCriticalSabotageSystemType();

        _ = new LateTask(() =>
        {
            pc.RpcDesyncUpdateSystem(systemtypes, 128);
        }, 0f + delay, "Reactor Desync");

        _ = new LateTask(() =>
        {
            pc.RpcSpecificMurderPlayer();
        }, 0.2f + delay, "Murder To Reset Cam");

        _ = new LateTask(() =>
        {
            pc.RpcDesyncUpdateSystem(systemtypes, 16);
            if (GameMap.IsAirship) //Airship用
                pc.RpcDesyncUpdateSystem(systemtypes, 17);
        }, 0.4f + delay, "Fix Desync Reactor");
    }
    public static void ReactorFlash(this PlayerControl pc, float delay = 0f)
    {
        if (pc == null) return;
        var systemtypes = Utils.GetCriticalSabotageSystemType();
        float FlashDuration = Options.KillFlashDuration.GetFloat();

        pc.RpcDesyncUpdateSystem(systemtypes, 128);

        _ = new LateTask(() =>
        {
            pc.RpcDesyncUpdateSystem(systemtypes, 16);

            if (GameMap.IsAirship)
                pc.RpcDesyncUpdateSystem(systemtypes, 17);
        }, FlashDuration + delay, "Fix Desync Reactor");
    }

    /// <summary>
    /// 本当の名前 (名前の変え方の設定に関係なく)。人を名前で探す時や客へ返す文にはこれを使う。
    /// 試合中、ホストの手元の Data.PlayerName はホストから見た表示 (役職名・タスク数など) に書き換わっているので、試合の始めに覚えた名前を使う。
    /// ロビーでは覚えた名前を使わない (ロビーに戻ると PlayerId が振り直され、前の試合の別の人の名前になる)。
    /// ロビーのホストの Data.PlayerName は名前の飾りを含むので、ホストは素の名前を使う
    /// </summary>
    public static string GetPlainName(this PlayerControl player)
    {
        if (!TownOfHostL.Core.NativeObject.IsAlive(player)) return null;
        if (GameStates.IsInGame)
            return Main.AllPlayerNames != null && Main.AllPlayerNames.TryGetValue(player.PlayerId, out var n) ? n : player.Data?.PlayerName;
        if (player.AmOwner) return Main.nickName != "" ? Main.nickName : DataManager.player.Customization.Name;
        return Modules.DevTag.Strip(Utils.StripHostHeader(player.Data?.PlayerName));
    }
    public static string GetRealName(this PlayerControl player, bool isMeeting = false)
    {
        try
        {
            if (!TownOfHostL.Core.NativeObject.IsAlive(player)) return null;
            string cachedName = (Main.AllPlayerNames != null && Main.AllPlayerNames.TryGetValue(player.PlayerId, out var n))
                ? n
                : player?.Data?.PlayerName;
            if (Options.GetNameChangeModes() == NameChange.Crew)
                return isMeeting ? cachedName : GetString("CustomRoleTypes.Crewmate");
            return cachedName;
        }
        catch (System.Exception e)
        {
            Logger.Warn($"GetRealNameで例外が発生しました: {e}", "GetRealName");
            try { return player?.name; } catch { return null; }
        }
    }
    public static bool CanUseKillButton(this PlayerControl pc)
    {
        if (!pc.IsAlive() || pc.Data.Role.Role == RoleTypes.GuardianAngel) return false;
        if (pc.GetCustomRole().IsCCLeaderRoles()) return true;
        if (HamoAddOns.NoKill(pc)) return false;

        var roleCanUse = (pc.GetRoleClass() as IKiller)?.CanUseKillButton();

        return roleCanUse ?? pc.Is(CustomRoleTypes.Impostor);
    }
    /// <summary>
    /// 本人の画面にキルボタンを出すか。キルできてもペットで撃つ役職はキルボタンを使わないので出さない
    /// (キルの的の縁取りも付けない)
    /// </summary>
    public static bool HasKillButtonOnScreen(this PlayerControl pc)
        => pc.CanUseKillButton()
           && pc.GetRoleClass() is not TownOfHostL.Roles.Core.Interfaces.IUsePetButton { UsesPet: true, PetReplacesKillButton: true };
    public static bool CanUseImpostorVentButton(this PlayerControl pc)
    {
        if (!pc.IsAlive()) return false;
        if (pc.GetCustomRole().IsCCLeaderRoles()) return !CatchCat.Option.LeaderIgnoreVent.GetBool();

        var roleCanUse = (pc.GetRoleClass() as IKiller)?.CanUseImpostorVentButton();
        if (roleCanUse == true && (TownOfHostL.Roles.AddOns.Common.Minimum.BlocksVent(pc) || HamoAddOns.NoVent(pc))) return false;
        return roleCanUse ?? HamoAddOns.ForgetfulImpostor(pc);
    }
    public static bool CanUseSabotageButton(this PlayerControl pc)
    {
        if (TownOfHostL.Roles.Ghost.DemonicSupporter.CanSabotage(pc)) return true;
        var roleCanUse = (pc.GetRoleClass() as IKiller)?.CanUseSabotageButton();
        if (roleCanUse == true && (TownOfHostL.Roles.AddOns.Common.Minimum.BlocksSabotage(pc) || HamoAddOns.NoSabotage(pc))) return false;

        return roleCanUse ?? HamoAddOns.ForgetfulImpostor(pc);
    }
    public static void ResetKillCooldown(this PlayerControl player)
    {
        Main.AllPlayerKillCooldown[player.PlayerId] = (player.GetRoleClass() as IKiller)?.CalculateKillCooldown() ?? Options.DefaultKillCooldown; //キルクールをデフォルトキルクールに変更
        if (ModeCatalog.IsCatchCat && player.GetCustomRole().IsCCLeaderRoles())
            Main.AllPlayerKillCooldown[player.PlayerId] = CatchCat.LeaderPlayer.CalculateKillCooldown(player);
        if (player.PlayerId == LastImpostor.currentId)
            LastImpostor.SetKillCooldown(player);
        if (TownOfHostL.Roles.Impostor.EvilCommander.TryGetKillCooldownOverride(player.PlayerId, out var overridden))
            Main.AllPlayerKillCooldown[player.PlayerId] = overridden;
        TownOfHostL.Roles.Madmate.MadDevote.AdjustKillCooldown(player);
        TownOfHostL.Roles.Madmate.MadBanana.AdjustKillCooldown(player);
        TownOfHostL.Roles.Madmate.MadContractor.AdjustKillCooldown(player);
        TownOfHostL.Roles.Impostor.Sacrificer.AdjustKillCooldown(player);
        HamoAddOns.AdjustKillCooldown(player);
        TownOfHostL.Roles.AddOns.Common.Minimum.OverrideKillCooldown(player);
        SuddenDeath.OverrideKillCooldown(player);

    }
    public static bool CanMakeMadmate(this PlayerControl player)
    {
        if (
            Options.CanMakeMadmateCount.GetInt() <= Main.SKMadmateNowCount ||
            player == null ||
            player.Data.Role.Role != RoleTypes.Shapeshifter)
        {
            return false;
        }

        var isSidekickableCustomRole = player.GetRoleClass() is ISidekickable sidekickable && sidekickable.CanMakeSidekick();

        return isSidekickableCustomRole ||
            player.GetCustomRole().CanMakeMadmate(); // ISideKickable対応前の役職はこちら
    }
    public static void RpcExileV2(this PlayerControl player)
    {
        player.Exiled();
        MessageWriter writer = AmongUsClient.Instance.StartRpcImmediately(player.NetId, (byte)RpcCalls.Exiled, SendOption.Reliable, -1);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }

    public static void MurderPlayer(this PlayerControl killer, PlayerControl target)
    {
        killer.MurderPlayer(target, SucceededFlags);
    }
    public const MurderResultFlags SucceededFlags = MurderResultFlags.Succeeded | MurderResultFlags.DecisionByHost;
    public static void RpcProtectedMurderPlayer(this PlayerControl killer, PlayerControl target = null, SendOption channel = SendOption.Reliable)
    {
        //killerが死んでいる場合は実行しない
        if (!killer.IsAlive()) return;

        if (target == null) target = killer;
        if (killer.AmOwner)
        {
            killer.MurderPlayer(target, MurderResultFlags.FailedProtected);
        }
        if (killer.PlayerId != 0)
        {
            if (killer.LacksClient("MurderPlayer(FailedProtected)")) return;
            var writer = AmongUsClient.Instance.StartRpcImmediately(killer.NetId, (byte)RpcCalls.MurderPlayer, channel, killer.GetClientId());
            writer.WriteNetObject(target);
            writer.Write((int)MurderResultFlags.FailedProtected);
            AmongUsClient.Instance.FinishRpcImmediately(writer);
        }
    }
    private static int noCheckMeetingExileWaits;
    // 待っている間 (追放の画面・SetRole の落ち着き) に重ねて呼ばれても、会議の後始末を 2 度しない
    // (待ちの LateTask が試合の終わりで捨てられても残らないよう、時刻で持つ)
    private static float noCheckMeetingWaitUntil;
    private static int noCheckMeetingSettleWaits;
    /// <summary>確認なしの会議が、開くのを待っている間か</summary>
    public static bool NoCheckMeetingWaiting => Time.realtimeSinceStartup < noCheckMeetingWaitUntil;
    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void InitNoCheckStartMeeting()
    {
        noCheckMeetingWaitUntil = 0f;
        noCheckMeetingExileWaits = 0;
        noCheckMeetingSettleWaits = 0;
    }
    /// <summary>
    /// 通報の確認を通らずに会議を開く (サボタージュ中でも開く。target が null ならボタン)。
    /// 開いた・開く前の待ちに入ったら true。会議中・試合の外などで開かなかったら false
    /// </summary>
    public static bool NoCheckStartMeeting(this PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (AmongUsClient.Instance.AmHost && Time.realtimeSinceStartup < noCheckMeetingWaitUntil) return false;
        return NoCheckStartMeetingCore(reporter, target);
    }
    private static bool NoCheckStartMeetingCore(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        noCheckMeetingWaitUntil = 0f;
        if (AmongUsClient.Instance.AmHost)
        {
            // 会議中・会議を開くと決めた後・試合の外や終わり際は開かない
            // (通すと会議中の旗と全員の暗転を立てたまま、会議が来ずに残る)
            if (reporter == null || GameStates.IsMeeting || MeetingStates.MeetingCalled || !GameStates.IsInGame
                || AmongUsClient.Instance.IsGameOver || GameEndChecker.EndingStarted)
                return false;
            // 追放の画面の途中に会議を始めると暗転のまま進めなくなるので、終わるまで待つ
            if (ExileController.Instance != null)
            {
                if (noCheckMeetingExileWaits++ >= 40) { noCheckMeetingExileWaits = 0; Logger.Warn("追放の画面が終わらないので、会議を開くのをやめました", "NoCheckStartMeeting"); return false; }
                noCheckMeetingWaitUntil = Time.realtimeSinceStartup + 1f;
                _ = new LateTask(() => NoCheckStartMeetingCore(reporter, target), 0.5f, "NoCheckStartMeeting.WaitExile");
                return true;
            }
            noCheckMeetingExileWaits = 0;
            // 鬼の体と一時的な幽霊は会議の前に戻し、戻す SetRole が落ち着いてから会議を開く
            // (本編の客は SetRole の直後の会議で画面が壊れる。幽霊のまま開くと、会議の間ほかの人の画面で死んだ印が付く)
            bool hold = false;
            if (SeekerBody.Active) { SeekerBody.ReleaseAllForMeeting(); hold = true; }
            if (TempGhost.ReturnAllForMeeting()) hold = true;
            // ほかの役職の SetRole (時間切れで幽霊から戻ったなど) が落ち着く前も待つ (通報の経路は Revive が預かる)
            // (ほかの役職が SetRole を出し続けても会議が来なくならないよう、待つのは 8 回まで)
            if (Revive.IsSettling && noCheckMeetingSettleWaits < 8) hold = true;
            // 暗転対策で客の画面に足した見えない人数は、会議の前に消す
            if (Modules.Net.HeadcountFiller.FlushForMeeting()) hold = true;
            // 会議明けの暗転対策の戻しが終わるまでも待つ (通報の経路は Revive が預かる。この間に開くと、戻しの予約が次の会議の中で走る)
            if (Revive.InAfterMeetingWindow && noCheckMeetingSettleWaits < 8) hold = true;
            // 誰かの画面で、画面の戻しの見えない会議を閉じた後の演出が走っている間も待つ (その途中の客に会議が届くと、会議の画面に入れない)
            if (Modules.Net.ScreenRescue.InCutscene && noCheckMeetingSettleWaits < 8) hold = true;
            if (hold)
            {
                noCheckMeetingSettleWaits++;
                noCheckMeetingWaitUntil = Time.realtimeSinceStartup + Revive.SettleTime + 1f;
                _ = new LateTask(() => NoCheckStartMeetingCore(reporter, target), Revive.SettleTime + 0.1f, "SeekerBody hold meeting");
                return true;
            }
            noCheckMeetingSettleWaits = 0;
            ReportDeadBodyPatch.reporter = reporter.Data;
            ReportDeadBodyPatch.ReportTarget = target;
            ReportDeadBodyPatch.SpecialMeeting = reporter.Data?.PlayerId == target?.PlayerId;
            // 通報の処理を通らないので、会議を開くと決めた後の後始末 (役職の通報の処理・暗転・変身の解除・会議用の名前など) をここでする
            // 後始末の例外で、会議中の旗と全員の暗転を立てたまま会議を開かずに止めない
            try { ReportDeadBodyPatch.PrepareMeeting(reporter, target); }
            catch (Exception ex) { Logger.Exception(ex, "NoCheckStartMeeting"); }
        }
        MeetingRoomManager.Instance.AssignSelf(reporter, target);
        DestroyableSingleton<HudManager>.Instance.OpenMeetingRoom(reporter);
        reporter.RpcStartMeeting(target);
        return true;
    }
    public static bool IsModClient(this PlayerControl player) => Main.playerVersion.ContainsKey(player.PlayerId);
    ///<summary>
    ///プレイヤーのRoleBehaviourのGetPlayersInAbilityRangeSortedを実行し、戻り値を返します。
    ///</summary>
    ///<param name="ignoreColliders">trueにすると、壁の向こう側のプレイヤーが含まれるようになります。守護天使用</param>
    ///<returns>GetPlayersInAbilityRangeSortedの戻り値</returns>
    public static List<PlayerControl> GetPlayersInAbilityRangeSorted(this PlayerControl player, bool ignoreColliders = false) => GetPlayersInAbilityRangeSorted(player, pc => true, ignoreColliders);
    ///<summary>
    ///プレイヤーのRoleBehaviourのGetPlayersInAbilityRangeSortedを実行し、predicateの条件に合わないものを除外して返します。
    ///</summary>
    ///<param name="predicate">リストに入れるプレイヤーの条件 このpredicateに入れてfalseを返すプレイヤーは除外されます。</param>
    ///<param name="ignoreColliders">trueにすると、壁の向こう側のプレイヤーが含まれるようになります。守護天使用</param>
    ///<returns>GetPlayersInAbilityRangeSortedの戻り値から条件に合わないプレイヤーを除外したもの。</returns>
    public static List<PlayerControl> GetPlayersInAbilityRangeSorted(this PlayerControl player, Predicate<PlayerControl> predicate, bool ignoreColliders = false)
    {
        var rangePlayersIL = RoleBehaviour.GetTempPlayerList();
        List<PlayerControl> rangePlayers = new();

        // nullチェック追加
        if (player?.Data?.Role == null)
            return rangePlayers;
        // GameManager を差し替えている窓の間は GameManager が無いか、かくれんぼの物で、本編が能力の距離を引けない
        if (GameManagerWindow.InWindow)
            return rangePlayers;

        player.Data.Role.GetPlayersInAbilityRangeSorted(rangePlayersIL, ignoreColliders);
        foreach (var pc in rangePlayersIL)
        {
            if (predicate(pc)) rangePlayers.Add(pc);
        }
        return rangePlayers;
    }
    public static bool IsNeutralKiller(this PlayerControl player)
        => (player.GetRoleClass() as Roles.Core.PortedRole)?.KillsAsNeutral ?? player.GetCustomRole().IsNeutralKiller();
    public static bool IsCrewKiller(this PlayerControl player)
        => player.GetCustomRole().IsCrewKiller();
    public static bool IsCountedNeutralKiller(this PlayerControl player)
        => player.GetCustomRole().IsCountedNeutralKiller();
    public static bool IsCountedCrewKiller(this PlayerControl player)
        => player.GetCustomRole().IsCountedCrewKiller();
    public static bool KnowDeathReason(this PlayerControl seer, PlayerControl seen)
    {
        // targetが生きてたらfalse
        if (seen.IsAlive())
        {
            return false;
        }
        if (GmOptions.IsGM(seer)) return GmOptions.Get(GmOptions.CanSeeDeathReason);
        if (!seer.IsAlive() && Options.GhostCanSeeDeathReason.GetBool())
        {
            return true;
        }

        if (EvilIgnition.CanBombTarget() &&
            PlayerState.GetByPlayerId(seen.PlayerId).DeathReason == CustomDeathReason.IgnitionBombed)
        {
            return true;
        }
        // 属性などの印は、役職ごとの条件より先に見る
        if (PlayerTraits.SeesDeathReason(seer) || TownOfHostL.Roles.AddOns.Hamo.HamoAddOns.Medicalrecord.Has(seen)) return true;
        return seer.GetRoleClass() is IDeathReasonSeeable deathReasonSeeable && deathReasonSeeable.CheckSeeDeathReason(seen);
    }
    public static string GetRoleInfo(this PlayerControl player, bool InfoLong = false)
    {
        // ほかの役職だと思い込んでいる間は、説明もその役職の物にする (正体の説明では気付いてしまう)
        var believed = player.GetRoleClass()?.DisplayedRole;
        var role = (believed ?? player.GetCustomRole()).VanillaRoleConversion();
        var text = role.ToString();

        if (role.IsVanilla())
        {
            if (!InfoLong) return GetString($"{text}Blurb");
            // 役職辞典 (/h r) と同じく、この MOD の説明があればそちらを出す
            if (Translator.HasString($"{text}InfoLong")) return GetString($"{text}InfoLong");
            // クルーメイトとインポスターは長い説明を持たないので、短い説明を出す
            return "\n" + GetString(role is CustomRoles.Crewmate or CustomRoles.Impostor ? $"{text}Blurb" : $"{text}BlurbLong");
        }

        if (believed == null) text = player.GetRoleClass()?.GetRoleKey(InfoLong) ?? text;
        var info = GetString($"{text}{(InfoLong ? "InfoLong" : "Info")}");
        return InfoLong && SaruWarningOption.ShouldWarn(role) ? $"{info}\n<color=#ff3333>{GetString("SaruWarningText")}</color>" : info;
    }
    public static void SetRoleEx(this PlayerControl player, RoleTypes role)
    {
        bool ghostRole = RoleManager.IsGhostRole(role);
        if (!player.Data || GameManager.Instance == null || !GameManager.Instance) return;
        RoleView.Record(PlayerControl.LocalPlayer, player, role);

        DestroyableSingleton<RoleManager>.Instance.SetRole(player, role);
        player.Data.Role.SpawnTaskHeader(player);
        if (!ghostRole) player.MyPhysics.SetBodyType(player.BodyType);

        if (!player.AmOwner) return;

        if (ghostRole)
        {
            DestroyableSingleton<HudManager>.Instance.ReportButton.gameObject.SetActive(false);
        }
        else
        {
            if (player.Data.Role.IsImpostor)
            {
                DataManager.Player.Stats.IncrementStat(StatID.GamesAsImpostor);
                DataManager.Player.Stats.ResetStat(StatID.CrewmateStreak);
            }
            else
            {
                DataManager.Player.Stats.IncrementStat(StatID.GamesAsCrewmate);
                DataManager.Player.Stats.IncrementStat(StatID.CrewmateStreak);
            }
            DestroyableSingleton<HudManager>.Instance.MapButton.gameObject.SetActive(true);
            DestroyableSingleton<HudManager>.Instance.ReportButton.gameObject.SetActive(true);
            DestroyableSingleton<HudManager>.Instance.UseButton.gameObject.SetActive(true);
        }
    }
    public static void SetRealKiller(this PlayerControl target, PlayerControl killer, bool NotOverRide = false)
    {
        if (target == null)
        {
            Logger.Info("target=null", "SetRealKiller");
            return;
        }
        var State = PlayerState.GetByPlayerId(target.PlayerId);
        // ロビーなど PlayerState の無い間は記録しない
        if (State == null) return;
        if (State.RealKiller.Item1 != DateTime.MinValue && NotOverRide) return; //既に値がある場合上書きしない
        byte killerId = killer == null ? byte.MaxValue : killer.PlayerId;
        if (AmongUsClient.Instance.AmHost && target.IsAlive()) State.KillRoom = target.GetShipRoomName();
        RPC.SetRealKiller(target.PlayerId, killerId);
    }
    public static PlayerControl GetRealKiller(this PlayerControl target)
    {
        var killerId = PlayerState.GetByPlayerId(target.PlayerId).GetRealKiller();
        return killerId == byte.MaxValue ? null : Utils.GetPlayerById(killerId);
    }
    public static PlainShipRoom GetPlainShipRoom(this PlayerControl pc)
    {
        if (!pc.IsAlive()) return null;
        var Rooms = ShipStatus.Instance.AllRooms;
        if (Rooms == null) return null;
        foreach (var room in Rooms)
        {
            if (!room.roomArea) continue;
            if (pc.Collider.IsTouching(room.roomArea))
                return room;
        }
        return null;
    }
    // 以下の TP は、公式サーバーで SnapTo を送りすぎている時は何もせず false を返す (Modules.Net.SnapToBudget)。
    // force は、取りやめるとプレイヤーが戻れなくなる送信 (元の位置へ戻す TP など) にだけ使う。
    public static bool RpcSnapTo(this PlayerControl pc, Vector2 position, bool force = false)
    {
        if (!force && !Modules.Net.SnapToBudget.CanSend()) return false;
        SendSnapTo(pc.NetTransform, position);
        return true;
    }
    public static bool SnapToTeleport(this PlayerControl pc, Vector2 position, bool force = false)
        => pc.RpcSnapTo(position, force);

    // 本編の客は、受けた SnapTo の番号が自分の持つ番号より大きい時だけ動く。
    // 本編の RpcSnapTo は番号を 1 しか進めないので、客の歩きの電文がまだホストに届いていないと負けて捨てられる。
    // 番号を大きめに進め、ホストの手元と送る番号を同じにする (手元より大きく送ると、客の番号だけが先へ進み、
    // 客が歩き出すまで以後の SnapTo がすべて捨てられる)。
    private const ushort SnapToSidStep = 32;
    public static void SendSnapTo(CustomNetworkTransform netTransform, Vector2 position)
    {
        ushort sid = (ushort)(netTransform.lastSequenceId + SnapToSidStep);
        netTransform.SnapTo(position, sid);
        MessageWriter writer = AmongUsClient.Instance.StartRpcImmediately(netTransform.NetId, (byte)RpcCalls.SnapTo, SendOption.Reliable);
        NetHelpers.WriteVector2(position, writer);
        writer.Write(sid);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }
    /// <summary>現在守護されているかどうか</summary>
    public static bool IsProtected(this PlayerControl self) => self.protectedByGuardianId > -1;

    public static bool Is(this PlayerControl target, CustomRoles role) =>
        role > CustomRoles.StartAddon ? target.GetCustomSubRoles().Contains(role) : target.GetCustomRole() == role;
    public static bool Is(this PlayerControl target, CustomRoleTypes type) { return target.GetCustomRole().GetCustomRoleTypes() == type; }
    public static bool Is(this PlayerControl target, RoleTypes type) { return target.GetCustomRole().GetRoleTypes() == type; }
    public static bool Is(this PlayerControl target, CountTypes type) { return target.GetCountTypes() == type; }
    public static bool IsAlive(this PlayerControl target)
    {
        if (GameStates.IsLobbyRoom)
        {
            return true;
        }
        //targetがnullならば切断者なので生きていない
        if (!TownOfHostL.Core.NativeObject.IsAlive(target))
        {
            return false;
        }
        //targetがnullでなく取得できない場合は登録前なので生きているとする
        if (PlayerState.GetByPlayerId(target.PlayerId) is not PlayerState state)
        {
            return true;
        }
        return !state.IsDead;
    }
    /// <summary>死体なしで死なせる。死因は <see cref="PlayerState.SetDead"/> と同じ</summary>
    public static void RpcExileV3(this PlayerControl player, CustomDeathReason reason, bool keepExisting = false)
    {
        if (player == null) return;
        if (GameEndChecker.BlocksRoleSend)
        {
            // 結果の記録だけ残す。手元の Data も死なせる (暗転対策で伏せた追放者は戻しで生きたまま残してあり、
            // ここで死なせないと結果へ送る生死が生きたままになる)。送るのは結果の送信に任せる
            PlayerState.GetByPlayerId(player.PlayerId)?.SetDead(reason, keepExisting);
            if (player.Data != null) player.Data.IsDead = true;
            return;
        }
        // ホストの追放の締めから暗転対策の戻しまでの新しい死は、戻しの後まで待たせる
        // (本編の客がまだ追放の締めの頭数の判定をしていないことがあり、先に死が届くと暗転しうる。キルの送り口と同じ)
        if (AntiBlackout.InRevertWindow && player.Data != null && !player.Data.IsDead)
        {
            Logger.Info($"{player.GetNameWithRole().RemoveHtmlTags()}: 暗転対策の戻しの前なので、死を戻しの後まで待たせます ({reason})", "RpcExileV3");
            AntiBlackout.RunAfterRevert(() =>
            {
                if (player == null || player.Data == null || player.Data.Disconnected || player.Data.IsDead) return;
                player.RpcExileV3(reason, keepExisting);
            });
            return;
        }
        // キルの RPC を送らないので、幽霊の役職は遅らせずに Data の死より先に送る (PlayerControlSetRolePatch.SendGhostRoleNow)
        PlayerControlSetRolePatch.SendGhostRoleNow = true;
        try { player.Exiled(); }
        finally { PlayerControlSetRolePatch.SendGhostRoleNow = false; }
        PlayerState.GetByPlayerId(player.PlayerId)?.SetDead(reason, keepExisting);
        player.Data.IsDead = true;
        GameDataSerializePatch.SerializeMessageCount++;
        try
        {
            RpcSyncAllNetworkedPlayer();
        }
        finally
        {
            GameDataSerializePatch.SerializeMessageCount--;
        }
    }
    // 参考元: SuperNewRoles / TOH-K
    public static void RpcSyncAllNetworkedPlayer(int targetClientId = -1, SendOption sendOption = SendOption.Reliable)
    {
        if (AntiBlackout.IsCached) return;

        if (targetClientId >= 0 && targetClientId == PlayerControl.LocalPlayer.GetClientId()) return;
        MessageWriter writer = MessageWriter.Get(sendOption);
        if (targetClientId < 0)
        {
            writer.StartMessage(5);
            writer.Write(AmongUsClient.Instance.GameId);
        }
        else
        {
            writer.StartMessage(6);
            writer.Write(AmongUsClient.Instance.GameId);
            writer.WritePacked(targetClientId);
        }

        foreach (var player in GameData.Instance.AllPlayers)
        {

            if (writer.Length > 400)
            {
                writer.EndMessage();
                AmongUsClient.Instance.SendOrDisconnect(writer);
                writer.Recycle();

                writer = MessageWriter.Get(sendOption);
                if (targetClientId < 0)
                {
                    writer.StartMessage(5);
                    writer.Write(AmongUsClient.Instance.GameId);
                }
                else
                {
                    writer.StartMessage(6);
                    writer.Write(AmongUsClient.Instance.GameId);
                    writer.WritePacked(targetClientId);
                }
            }

            writer.StartMessage(1);
            writer.WritePacked(player.NetId);
            player.Serialize(writer, false);
            writer.EndMessage();
        }

        writer.EndMessage();
        AmongUsClient.Instance.SendOrDisconnect(writer);
        writer.Recycle();
    }
}

/// <summary>
/// 本編の RpcSetName は全員に同じ名前を送る。RpcSetNamePrivate の「前と同じなら送らない」は送った名前の覚え書きを見るので、
/// 覚え書きを全員分その名前に書き換えておく。書き換えないと、客の画面は変わったのに覚え書きは古いままになり、
/// 次に同じ名前を組み立てた時に送られず、客の画面が戻らない。
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSetName))]
[PatchBundle(PatchBundles.Host)]
static class RpcSetNameMirrorPatch
{
    public static void Postfix(PlayerControl __instance, string name)
    {
        if (!AmongUsClient.Instance.AmHost || Main.LastNotifyNames == null || __instance == null) return;
        foreach (var seer in Main.AllPlayerControls)
            Main.LastNotifyNames[(__instance.PlayerId, seer.PlayerId)] = name;
    }
}

static class NameRpcBatcher
{
    private const int MaxLength = 1000;
    private const int Overhead = 24;
    // 公式サーバーで 1 件の名前に使ってよい長さ。MaxLength に Overhead 込みで必ず 1 件収まる値にしておく
    // (片方だけ変えると、1 件で上限を超えた名前が分割できない長いメッセージになる)
    private const int OfficialNameBytes = 900;
    private static readonly Dictionary<int, CustomRpcSender> senders = new();

    public static void Enqueue(int clientId, uint netId, uint dataNetId, string name, bool dontShowOnModdedClient)
    {
        var bytes = System.Text.Encoding.UTF8.GetByteCount(name);
        if (bytes > OfficialNameBytes && Modules.Net.OfficialServer.IsActive)
        {
            Logger.Warn($"名前が長いので切り詰め: {bytes}バイト", "NameRpcBatcher");
            name = TrimToBytes(name, OfficialNameBytes);
            bytes = System.Text.Encoding.UTF8.GetByteCount(name);
        }
        var size = bytes + Overhead;
        if (senders.TryGetValue(clientId, out var current) && current.stream.Length + size > MaxLength)
        {
            senders.Remove(clientId);
            current.SendMessage();
        }
        if (!senders.TryGetValue(clientId, out var sender))
        {
            sender = CustomRpcSender.Create("NameRpcBatcher", SendOption.Reliable);
            sender.StartMessage(clientId);
            senders[clientId] = sender;
        }
        sender.StartRpc(netId, RpcCalls.SetName)
            .Write(dataNetId)
            .Write(name)
            .Write(dontShowOnModdedClient)
            .EndRpc();
        // 吐き出しは NotifyRolesNow の最後と、毎フレームの ModManager.LateUpdate で行う
    }

    // 文字の途中で切らず、末尾に書きかけのタグ (<color=#... など) が残ったら取り除く。書きかけのタグがあると表示が崩れる
    private static string TrimToBytes(string text, int maxBytes)
    {
        int bytes = 0;
        int end = 0;
        while (end < text.Length)
        {
            int len = char.IsSurrogatePair(text, end) ? 2 : 1;
            int charBytes = System.Text.Encoding.UTF8.GetByteCount(text.AsSpan(end, len));
            if (bytes + charBytes > maxBytes) break;
            bytes += charBytes;
            end += len;
        }
        var trimmed = text[..end];
        int open = trimmed.LastIndexOf('<');
        if (open >= 0 && trimmed.IndexOf('>', open) < 0) trimmed = trimmed[..open];
        return trimmed;
    }

    /// <summary>送らずに捨てる。部屋を出た後に前の部屋宛ての名前を送らないため、試合が閉じた時に呼ぶ。</summary>
    public static void Discard()
    {
        foreach (var sender in senders.Values) sender.Release();
        senders.Clear();
    }

    public static void Flush()
    {
        if (senders.Count == 0) return;
        var pending = senders.Values.ToList();
        senders.Clear();
        foreach (var sender in pending)
        {
            try { sender.SendMessage(); }
            catch (Exception ex) { Logger.Exception(ex, "NameRpcBatcher.Flush"); }
        }
    }
}
