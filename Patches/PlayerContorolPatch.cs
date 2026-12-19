using System.Collections.Generic;
using System.Linq;
using System.Text;
using AmongUs.GameOptions;
using HarmonyLib;
using Hazel;
using UnityEngine;

using TownOfHostL.Modules;
using TownOfHostL.Roles;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Neutral;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.AddOns.Crewmate;
using static TownOfHostL.Translator;
using TownOfHostL.Roles.Impostor;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

using TownOfHostL.Core.Modes;

namespace TownOfHostL;

[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckProtect))]
[PatchBundle(PatchBundles.Standard)]
class CheckProtectPatch
{
    public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
    {
        if (!AmongUsClient.Instance.AmHost) return false;
        // CNO (客の手元の一覧に残る偽のプレイヤー) は Data がホストの物なので、守るとホストを守ったことになる
        if (Core.CustomNetObject.Is(target) || Core.CustomNetObject.Is(__instance)) return false;
        Logger.Info("CheckProtect発生: " + __instance.GetNameWithRole() + "=>" + target.GetNameWithRole(), "CheckProtect");
        // 一時的に幽霊になっている人 (役職は守護天使) は守護できない
        if (TempGhost.IsGhost(__instance)) return false;
        // 本人の画面だけインポスターのクルー・マッドメイト (シェリフ系など) は、死んだ後に守護できない
        var role = __instance.GetCustomRole();
        if (role.GetRoleInfo()?.IsDesyncImpostor == true && (role.IsCrewmate() || role.IsMadmate()))
        {
            if (__instance.Data.IsDead)
            {
                Logger.Info("守護をブロックしました。", "CheckProtect");
                return false;
            }
        }
        return true;
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckMurder))]
[PatchBundle(PatchBundles.Standard)]
class CheckMurderPatch
{
    public static Dictionary<byte, float> TimeSinceLastKill = new();
    public static void Update()
    {
        for (byte i = 0; i < 15; i++)
        {
            if (TimeSinceLastKill.ContainsKey(i))
            {
                TimeSinceLastKill[i] += Time.deltaTime;
                if (15f < TimeSinceLastKill[i]) TimeSinceLastKill.Remove(i);
            }
        }
    }
    public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
    {
        // プラクティスで TOHL の役職を選ぶ前は、試合の準備が走っていない (役職を選んだ時と同じ準備を先に済ませる)
        if (GameStates.IsFreePlay && !GameStates.IsInGame) FreePlayRole.Prepare();
        if (!AmongUsClient.Instance.AmHost || AmongUsClient.Instance.IsGameOver) return false;
        // ロビーには役職も PlayerState も無いので、キルの判定をしない (客から届いたロビーのキルも通さない)
        if (GameStates.IsLobbyRoom) return false;
        // GameManager を差し替えている窓の間は、客がキルの電文を処理できないのでキルを通さない
        if (GameManagerWindow.InWindow) return false;
        // 分身へのキル (体を分身に重ねている持ち主へのキルも) は、分身が受ける
        if (DecoyClone.TryTakeKill(__instance, target)) return false;
        // CNO へのキルは Core の前置で捨てている (前置は全部走るので、ここでも見る)
        if (Core.CustomNetObject.Is(target) || Core.CustomNetObject.Is(__instance)) return false;

        if (!CustomRoleManager.OnCheckMurder(__instance, target))
        {
            __instance.RpcFailedMurderPlayer(target);
        }

        return false;
    }
    /// <summary>キルを通すと決めた後、キルの電文より前に送る見た目 (ヴァイパーの役職・狙われたノイズメーカー)</summary>
    public static void RevealVisualRoleBeforeMurder(PlayerControl killer, PlayerControl target)
    {

        bool killerIsViper = killer.Is(RoleTypes.Viper);
        if (killerIsViper)
        {
            // 2 秒後に、見せる前の見え方へ戻す。見せは生きている時の見え方の表に書かないので、続けてキルしても表は見せる前のまま
            var before = new Dictionary<byte, RoleTypes>();
            foreach (var seer in Main.AllPlayerControls)
            {
                if (seer.PlayerId == killer.PlayerId) continue;
                if (seer.GetClientId() == -1) continue;
                var was = RoleView.Living(killer, seer);
                // 自分の画面でキルを持つ人 (デシンクの役職) にキル役で見せると、インポスターの仲間になってキルの対象から外れる
                if (RoleView.IsDesync(seer) && !RoleView.IsKillerRole(was)) continue;
                // キル系の役職を隠している人 (ハックモードのナイスハッカーなど) に見せると、隠しが破れて名前が赤くなる
                if (RoleView.IsMasking(seer)) continue;
                before[seer.PlayerId] = was;
                killer.RpcSetRoleDesync(RoleTypes.Viper, seer.GetClientId(), transient: true);
            }

            var capKiller = killer;
            _ = new LateTask(() =>
            {
                // 戻す前に死んでいたら送らない (幽霊の役職を生きた役職で上書きしない)
                if (capKiller == null || !capKiller.IsAlive()) return;
                foreach (var seer in Main.AllPlayerControls)
                {
                    if (seer.PlayerId == capKiller.PlayerId) continue;
                    if (seer.GetClientId() == -1) continue;
                    if (!before.TryGetValue(seer.PlayerId, out var back)) continue;
                    capKiller.RpcSetRoleDesync(back, seer.GetClientId());
                }
            }, 2f, "RevertViperVisualReveal");
        }

        bool targetIsNoisemaker = target.Is(RoleTypes.Noisemaker);
        if (targetIsNoisemaker)
        {
            foreach (var seer in Main.AllPlayerControls)
            {
                if (seer.PlayerId == target.PlayerId) continue;
                if (seer.GetClientId() == -1) continue;
                target.RpcSetRoleDesync(RoleTypes.Noisemaker, seer.GetClientId());
            }
        }
    }

    /// <summary>通報の前置きで役職の OnReportDeadBody を回している間</summary>
    public static bool InReportHooks;

    // 不正キル防止チェック
    public static bool CheckForInvalidMurdering(MurderInfo info, bool killerMyselfInvoke)
    {
        (var killer, var target) = info.AttemptTuple;

        // Killerが既に死んでいないかどうか
        if (!killer.IsAlive())
        {
            Logger.Info($"{killer.GetNameWithRole()}は死亡しているためキャンセルされました。", "CheckMurder");
            return false;
        }
        // targetがキル可能な状態か
        if (
            // PlayerDataがnullじゃないか確認
            target.Data == null ||
            // targetの状態をチェック
            target.inVent ||
            target.MyPhysics.Animations.IsPlayingEnterVentAnimation() ||
            target.MyPhysics.Animations.IsPlayingAnyLadderAnimation() ||
            target.inMovingPlat)
        {
            Logger.Info("targetは現在キルできない状態です。", "CheckMurder");
            return false;
        }
        // targetが既に死んでいないか
        if (!target.IsAlive())
        {
            Logger.Info("targetは既に死んでいたため、キルをキャンセルしました。", "CheckMurder");
            return false;
        }
        // 一時的に幽霊になっている人は、キルできず狙われもしない。
        // 本人の画面だけ生きている幽霊がキルを押したら、止め役 (人形使いなら操るのをやめる) へ回す
        if (TempGhost.IsGhost(killer) || TempGhost.IsGhost(target))
        {
            TempGhost.TryInterrupt(killer);
            Logger.Info("一時的に幽霊になっている人が関わるため、キルをキャンセルしました。", "CheckMurder");
            return false;
        }
        // 会議中・または会議コール直後のキルでないか
        // 追放の演出の間 (ホストの演出が客より遅れた時の客のキル) も通さない。生死の控えを退避している間の死は会議明けまで客に届かない
        if (MeetingHud.Instance != null || (MeetingStates.MeetingCalled && !InReportHooks) || ExileController.Instance != null || AntiBlackout.IsCached)
        {
            Logger.Info("会議中（またはコール直後）のためキルをキャンセルしました。", "CheckMurder");
            return false;
        }

        // 連打キルでないか (キルのボタンの連打を止める物。役職が起こす自滅に見せたキルは、同じフレームに何人も起こしうるので見ない)
        if (!killerMyselfInvoke && !info.IsFakeSuicide)
        {
            float minTime = Mathf.Max(0.02f, AmongUsClient.Instance.Ping / 1000f * 6f); //※AmongUsClient.Instance.Pingの値はミリ秒(ms)なので÷1000
            //TimeSinceLastKillに値が保存されていない || 保存されている時間がminTime以上 => キルを許可
            //↓許可されない場合
            if (TimeSinceLastKill.TryGetValue(killer.PlayerId, out var time) && time < minTime)
            {
                Logger.Info("前回のキルからの時間が早すぎるため、キルをブロックしました。", "CheckMurder");
                return false;
            }
        }
        TimeSinceLastKill[killer.PlayerId] = 0f;

        // キルが可能なプレイヤーか(遠隔は除く)
        if (!info.IsFakeSuicide && !killer.CanUseKillButton())
        {
            Logger.Info(killer.GetNameWithRole() + "はKillできないので、キルはキャンセルされました。", "CheckMurder");
            return false;
        }
        return true;
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.MurderPlayer))]
[PatchBundle(PatchBundles.Standard)]
class MurderPlayerPatch
{
    private static readonly LogHandler logger = Logger.Handler(nameof(PlayerControl.MurderPlayer));
    // 死体を増やすだけの演出 (もう死んでいる人) の間。役職の死の処理は走らせない
    private static bool visualOnly;
    /// <summary>もう死んでいる人の死の演出だけを、ホストの画面で起こす</summary>
    public static void PlayVisualOnly(PlayerControl target, MurderResultFlags flags)
    {
        visualOnly = true;
        try { target.MurderPlayer(target, flags); }
        finally { visualOnly = false; }
    }
    public static void Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target, [HarmonyArgument(1)] MurderResultFlags resultFlags, ref bool __state /* 成功したキルかどうか */ )
    {
        if (visualOnly) { __state = false; return; }
        logger.Info($"{__instance.GetNameWithRole()} => {target.GetNameWithRole()}({resultFlags})");
        var isProtectedByClient = resultFlags.HasFlag(MurderResultFlags.DecisionByHost) && target.IsProtected();
        var isProtectedByHost = resultFlags.HasFlag(MurderResultFlags.FailedProtected);
        var isFailed = resultFlags.HasFlag(MurderResultFlags.FailedError);
        var isSucceeded = __state = !isProtectedByClient && !isProtectedByHost && !isFailed;
        if (isProtectedByClient)
        {
            logger.Info("守護されているため，キルは失敗します");
        }
        if (isProtectedByHost)
        {
            logger.Info("守護されているため，キルはホストによってキャンセルされました");
        }
        if (isFailed)
        {
            logger.Info("キルはホストによってキャンセルされました");
        }

        if (isSucceeded)
        {
            if (target.shapeshifting)
            {
                //シェイプシフトアニメーション中
                //アニメーション時間を考慮して1s、加えてクライアントとのラグを考慮して+0.5s遅延する
                _ = new LateTask(
                    () =>
                    {
                        if (GameStates.IsInTask)
                        {
                            target.RpcShapeshift(target, false);
                        }
                    },
                    1.5f, "RevertShapeshift");
            }
            else
            {
                if (Main.CheckShapeshift.TryGetValue(target.PlayerId, out var shapeshifting) && shapeshifting)
                {
                    //シェイプシフト強制解除
                    target.RpcShapeshift(target, false);
                }
            }
            Camouflage.RpcSetSkin(Camouflage.IsCamouflage, target, ForceRevert: true);
            if (Options.IsSyncColorMode && Options.SCM_RestoredDeadPlayer.GetBool())
            {
                SkinChangeMode.RpcSetSkin(target, target);
            }
        }
    }
    public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target, bool __state)
    {
        if (!__state) return; // キルが成功していない場合，何もしない

        if (target.AmOwner) RemoveDisableDevicesPatch.UpdateDisableDevices();
        if (!target.Data.IsDead || !AmongUsClient.Instance.AmHost) return;
        // 以降ホストしか処理しない
        // ヴァイパーの死体が溶け切る頃に Data の無い CNO を出さない (出すと客の画面で溶け残る)。
        // 役職の処理が例外で止まっても覚えるよう、先に行う
        if (__instance.Is(RoleTypes.Viper)) DissolveKill.NoteDissolve(DissolveKill.ViperSeconds);
        // 処理は全てCustomRoleManager側で行う
        CustomRoleManager.OnMurderPlayer(__instance, target);
        // 0.5 秒の間に続いたキルは 1 回の送り直しにまとめる
        AntiBlackout.SetRoleChangeAfterMurder(__instance);
        // ヴァイパーの見せはキルの前に送り、2 秒後に戻す (RevealVisualRoleBeforeMurder)。
        // キルの後に全員へ送り直すと、見せを飛ばした画面 (デシンクの役職) に戻らないヴァイパーが残る
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckShapeshift))]
[PatchBundle(PatchBundles.Standard)]
public static class PlayerControlCheckShapeshiftPatch
{
    private static readonly LogHandler logger = Logger.Handler(nameof(PlayerControl.CheckShapeshift));

    public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target, [HarmonyArgument(1)] bool shouldAnimate)
    {
        if (AmongUsClient.Instance.IsGameOver || !AmongUsClient.Instance.AmHost)
        {
            return false;
        }

        // 変身している客が戻すと知らせてきた時、客の手元では変身のクールがもう始まっている
        if (target != null && target.PlayerId == __instance.PlayerId
            && (__instance.CurrentOutfitType == PlayerOutfitType.Shapeshifted || (Main.CheckShapeshift.TryGetValue(__instance.PlayerId, out var shifted) && shifted)))
            AbilityCooldownClock.OnRevertShapeshift(__instance);

        // 無効な変身を弾く．これより前に役職等の処理をしてはいけない
        // CNO (客の手元の一覧に残る偽のプレイヤー) は Data がホストの物なので、ここで先に弾く
        if (Core.CustomNetObject.Is(target) || !CheckInvalidShapeshifting(__instance, target, shouldAnimate))
        {
            __instance.RpcRejectShapeshift();
            return false;
        }
        if (FirstTurnMeeting.BeforeFirstMeeting)
        {
            __instance.RpcRejectShapeshift();
            return false;
        }
        var shapeshifter = __instance;
        var shapeshifting = shapeshifter.PlayerId != target.PlayerId;
        // 変身したとき一番近い人をマッドメイトにする処理
        if (shapeshifter.CanMakeMadmate() && shapeshifting)
        {
            var sidekickable = shapeshifter.GetRoleClass() as ISidekickable;
            var targetRole = sidekickable?.SidekickTargetRole ?? CustomRoles.SKMadmate;

            Vector2 shapeshifterPosition = shapeshifter.transform.position;//変身者の位置
            Dictionary<PlayerControl, float> mpdistance = new();
            float dis;
            foreach (var p in Main.AllAlivePlayerControls)
            {
                if (p.Data.Role.Role != RoleTypes.Shapeshifter && !p.Is(CustomRoleTypes.Impostor) && !p.Is(targetRole))
                {
                    dis = Vector2.Distance(shapeshifterPosition, p.transform.position);
                    mpdistance.Add(p, dis);
                }
            }
            if (mpdistance.Count != 0)
            {
                var min = mpdistance.OrderBy(c => c.Value).FirstOrDefault();//一番値が小さい
                PlayerControl targetm = min.Key;
                // 君臨者・マーリン・独裁者・エイリアンの乗っ取りは変えない
                if (targetm.GetCustomRole() is not (CustomRoles.King or CustomRoles.Merlin or CustomRoles.AlienHijack or CustomRoles.Autocrat))
                {
                    // ワルキューレは役職を替えようとした変身を跳ね返す (変身も取り消す)
                    var source = shapeshifter.Is(CustomRoles.Egoist) || targetRole is CustomRoles.Jackaldoll
                        ? Roles.Crewmate.Walkure.RoleChangeSource.Jackal
                        : Roles.Crewmate.Walkure.RoleChangeSource.Impostor;
                    if (Roles.Crewmate.Walkure.TryRejectRoleChange(shapeshifter, targetm, source))
                    {
                        shapeshifter.RpcRejectShapeshift();
                        return false;
                    }
                    targetm.RpcSetCustomRole(targetRole);
                    Logger.Info($"Make SKMadmate:{targetm.name}", "Shapeshift");
                    Main.SKMadmateNowCount++;
                    Utils.MarkEveryoneDirtySettings();
                    Utils.NotifyRoles();
                }
            }
        }
        // 盗人に能力を盗まれていたら、この変身は不発 (戻すのは止めない)
        if (shapeshifting && TownOfHostL.Roles.Impostor.Thief.StolenAbility.TryConsume(shapeshifter, "シェイプシフト"))
        {
            shapeshifter.RpcRejectShapeshift();
            return false;
        }
        // 役職の処理
        var role = shapeshifter.GetRoleClass();
        if (role?.OnCheckShapeshift(target, ref shouldAnimate) == false)
        {
            if (role.CanDesyncShapeshift)
            {
                shapeshifter.RpcSpecificRejectShapeshift(target, shouldAnimate);
            }
            else
            {
                shapeshifter.RpcRejectShapeshift();
            }
            return false;
        }

        shapeshifter.RpcShapeshift(target, shouldAnimate);
        return false;
    }
    private static bool CheckInvalidShapeshifting(PlayerControl instance, PlayerControl target, bool animate)
    {
        logger.Info($"Checking shapeshift {instance.GetNameWithRole()} -> {(target == null || target.Data == null ? "(null)" : target.GetNameWithRole())}");

        if (!target || target.Data == null)
        {
            logger.Info("targetがnullのため変身をキャンセルします");
            return false;
        }
        if (!instance.IsAlive())
        {
            logger.Info("変身者が死亡しているため変身をキャンセルします");
            return false;
        }
        // RoleInfoによるdesyncシェイプシフター用の判定を追加
        if (instance.Data.Role.Role != RoleTypes.Shapeshifter && instance.GetCustomRole().GetRoleInfo()?.BaseRoleType?.Invoke() != RoleTypes.Shapeshifter)
        {
            logger.Info("変身者がシェイプシフターではないため変身をキャンセルします");
            return false;
        }
        if (instance.Data.Disconnected)
        {
            logger.Info("変身者が切断済のため変身をキャンセルします");
            return false;
        }
        if (target.IsMushroomMixupActive() && animate)
        {
            logger.Info("キノコカオス中のため変身をキャンセルします");
            return false;
        }
        if (MeetingHud.Instance && animate)
        {
            logger.Info("会議中のため変身をキャンセルします");
            return false;
        }
        return true;
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.Shapeshift))]
[PatchBundle(PatchBundles.Standard)]
class ShapeshiftPatch
{
    public static void Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
    {
        // CNO は見た目を入れるためにホストへ変身する。役職の処理も名前の配り直しも要らない
        if (Core.CustomNetObject.Is(__instance)) return;
        // ロビーの変身 (Modules/LobbyShapeshift) は見た目だけ。役職の処理も名前の配り直しも要らない (ロビーでは役職が無く例外になる)
        if (GameStates.IsLobbyRoom) return;
        Logger.Info($"{__instance?.GetNameWithRole()} => {target?.GetNameWithRole()}", "Shapeshift");

        var shapeshifter = __instance;
        var shapeshifting = shapeshifter.PlayerId != target.PlayerId;

        if (Main.CheckShapeshift.TryGetValue(shapeshifter.PlayerId, out var last) && last == shapeshifting)
        {
            Logger.Info($"{__instance?.GetNameWithRole()}:Cancel Shapeshift.Prefix", "Shapeshift");
            return;
        }

        Main.CheckShapeshift[shapeshifter.PlayerId] = shapeshifting;
        Main.ShapeshiftTarget[shapeshifter.PlayerId] = target.PlayerId;

        shapeshifter.GetRoleClass()?.OnShapeshift(target);

        if (!AmongUsClient.Instance.AmHost) return;

        if (!shapeshifting) Camouflage.RpcSetSkin(Camouflage.IsCamouflage, __instance);

        // 本編の変身は名前を変身先の名前に、解除は本名に戻すので、見る人ごとの名前 (役職表示や通信妨害中の隠した名前) を配り直す。
        // 変身はすぐに送る (送り直しの元になる LastNotifyNames を変身先の名前にしておく)。
        // 本編の客は変身の演出の終わりに名前を変身先の名前へ付け直し、すぐに送った名前は上書きされる
        // (変身した本人の画面から役職の表示が消える・2026-11-22 実機の録画で確認) ので、解除と同じだけ待ってもう一度送る。
        // 解除はタイミングがずれて名前が直せないことがあるので、少し待ってから送る
        if (shapeshifting)
        {
            Utils.NotifyRoles(NoCache: true);
            byte shifterId = shapeshifter.PlayerId, targetId = target.PlayerId;
            _ = new LateTask(() =>
            {
                if (!GameStates.IsInTask) return;
                // 1.2 秒の間に解除した (解除の側が送り直す)・別の人へ変身し直した (そちらの送り直しが走る) なら送らない
                if (!Main.CheckShapeshift.TryGetValue(shifterId, out var still) || !still) return;
                if (!Main.ShapeshiftTarget.TryGetValue(shifterId, out var nowTarget) || nowTarget != targetId) return;
                Utils.NotifyRoles(NoCache: true);
            },
            1.2f, "ShapeShiftNotifyAfterEffect");
        }
        else
        {
            _ = new LateTask(() =>
            {
                Utils.NotifyRoles(NoCache: true);
            },
            1.2f, "ShapeShiftNotify");
        }
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckVanish))]
[PatchBundle(PatchBundles.Standard)]
public static class PlayerControlCheckVanishPatch
{
    private static readonly LogHandler logger = Logger.Handler(nameof(PlayerControl.CheckVanish));

    public static bool Prefix(PlayerControl __instance)
    {
        if (AmongUsClient.Instance.IsGameOver)
        {
            return false;
        }

        if (!AmongUsClient.Instance.AmHost)
        {
            return true;
        }

        var phantom = __instance;
        // 前の取り消しの後の「現れる」を待っている間に押し直したら、前の待ちと保険は捨てる (取り消すなら下でまた待つ。
        // 本当に消える時に、前の回の保険が本人にだけ「現れる」を返さないように)
        cancelling.Remove(phantom.PlayerId);
        cancelSerial[phantom.PlayerId] = cancelSerial.GetValueOrDefault(phantom.PlayerId) + 1;
        if (FirstTurnMeeting.BeforeFirstMeeting)
        {
            // 押した客の画面は消える途中になり、ホストの許可を待ち続ける。能力を使わない時と同じ取り消しを本人にだけ返す
            if (phantom.PlayerId != PlayerControl.LocalPlayer.PlayerId) CancelVanishForSelf(phantom);
            return false;
        }
        Logger.Info($"{phantom.GetNameWithRole()} : CheckVanishStart", "CheckVanish");
        // 死んだ後や会議・追放の演出の間に届いた要求では、役職の能力 (ワンクリックのボタンなど) を起こさず、消えさせもしない
        if (!phantom.IsAlive() || GameStates.InMeetingUntilWrapUp)
        {
            Logger.Info($"{phantom.GetNameWithRole()} : 死後か会議の間なので捨てる", "CheckVanish");
            // 会議の中で捨てた押しは、本編の投票の終わり (PhantomRole.OnVotingComplete) が本人の画面を戻す。
            // 会議の後 (追放の演出・暗転対策の戻しの前) に届いた押しは戻す物が無く、本人の画面が消える途中で止まるので、取り消しを本人にだけ返す
            if (phantom.IsAlive() && phantom.PlayerId != PlayerControl.LocalPlayer.PlayerId && AfterMeeting) CancelVanishForSelf(phantom);
            return false;
        }

        // 役職の処理
        var role = phantom.GetRoleClass();

        /***************************** 
         * ◆下記OnCheckVanishがfalseの場合は設定できる
         * ・killCooldown : キルクールが10秒に設定されてしまうため任意に設定する
         * 　　ホストは仕様上キルクールは強制されないが、バニラの仕様に合わせセットする
         * ・canResetAbilityCooldown : アビリティクールダウンをリセットするか設定する
         *****************************/
        // 盗人に能力を盗まれていたら、このボタンは不発
        if (TownOfHostL.Roles.Impostor.Thief.StolenAbility.TryConsume(phantom, "ファントムのボタン"))
        {
            if (phantom.PlayerId != PlayerControl.LocalPlayer.PlayerId) CancelVanishForSelf(phantom);
            else phantom.RpcResetAbilityCooldown();
            return false;
        }
        // ファントムのボタンをワンクリックで使う役職
        if (role is IUsePhantomButton phantomButton && phantomButton.UseOneclickButton)
            return PhantomButton.CheckVanish(phantom, phantomButton);

        float killCooldown = 10.0f;
        bool canResetAbilityCooldown = false;
        if (role?.OnCheckVanish(ref killCooldown, ref canResetAbilityCooldown) == false)
        {
            Logger.Info($"{phantom.GetNameWithRole()} : OnCheckVanish() == false", "CheckVanish");

            if (phantom.IsAlive())
            {
                if (phantom.PlayerId != PlayerControl.LocalPlayer.PlayerId)
                {
                    CancelVanishForSelf(phantom);
                }
                else
                {
                    phantom.RpcResetAbilityCooldown();
                }
            }

            // キルクールリセット           
            if (killCooldown >= 0f)
                phantom.SetKillCooldown(killCooldown);
            // アビリティクールリセット
            if (canResetAbilityCooldown)
            {
                phantom.RpcResetAbilityCooldown();
            }
            return false;
        }

        return true;
    }
    /// <summary>会議の後で、ホストがまだ追放の締めの前にいる間か (会議の中と、通報から会議が始まるまでを除く)。</summary>
    internal static bool AfterMeeting => GameStates.InGame && !MeetingHud.Instance && !MeetingStates.MeetingCalled;

    // 本人の画面の消えている長さがこれ以下の人は、取り消しの後、本人の時間切れの「現れる」を待って本人にだけ返す
    private const float ShortDuration = 1.5f;
    // 本人の時間切れの「現れる」が来ない時に、本人にだけ返すまでの秒数
    private const float CancelFallbackSeconds = 6f;
    // 取り消しの後の、本人の時間切れの「現れる」を待っている人
    private static readonly HashSet<byte> cancelling = new();
    // 取り消しの回の番号。保険の遅れた処理が、その後の押し直しの待ちを消さないように比べる。
    // 試合をまたいだ保険とも比べられるよう、試合ごとには消さない
    private static readonly Dictionary<byte, int> cancelSerial = new();

    [Attributes.GameModuleInitializer]
    public static void Init() => cancelling.Clear();

    /// <summary>取り消しの後の、本人の時間切れの「現れる」を待っていたか (待っていたら待ちを外す)</summary>
    internal static bool TakeCancelledAppear(byte playerId) => cancelling.Remove(playerId);

    /// <summary>本人の画面だけで消えて戻す (他の人の画面では消えていない)。</summary>
    internal static void CancelVanishForSelf(PlayerControl phantom)
    {
        SendVanishToSelfOnly(phantom);
        // 本人の画面のボタンの字 (出現する) と残りの数字は、本人の時間切れ (MakePlayerVisible) でしか戻らない。
        // 本人の長さが短い人に先に「現れる」を返すと、見えているのにボタンが「出現する」のまま残るので、
        // 本人が時間切れで求めてくる「現れる」を本人にだけ返し、ここからの「現れる」は来なかった時の保険にする。
        // 長い人は待つと本人の画面だけ長く透明のまま残るので、今まで通り 1 秒で返す
        float duration = PlayerGameOptionsSender.Of(phantom.PlayerId)?.SentPhantomDuration ?? -1f;
        bool waitSelf = duration > 0f && duration <= ShortDuration;
        byte id = phantom.PlayerId;
        int serial = cancelSerial[id] = cancelSerial.GetValueOrDefault(id) + 1;
        if (waitSelf) cancelling.Add(id);
        _ = new LateTask(() =>
        {
            // この後に押し直していたら、新しい回に任せる
            if (cancelSerial.GetValueOrDefault(id) != serial) return;
            if (waitSelf && !cancelling.Remove(id)) return;
            // 会議の中は本編の投票の終わりが本人の画面を戻す
            if (GameStates.InMeetingUntilWrapUp) return;
            if (phantom != null && phantom.IsAlive()) SendAppearToSelfOnly(phantom);
        }, waitSelf ? CancelFallbackSeconds : 1.0f, "PhantomVanishCancel");
    }
    /// <summary>取り消しの後に本人が求めてきた「現れる」を、本人にだけ返す</summary>
    internal static void AppearToSelfAfterCancel(PlayerControl phantom)
    {
        if (phantom != null && phantom.IsAlive()) SendAppearToSelfOnly(phantom);
    }
    private static void SendVanishToSelfOnly(PlayerControl phantom)
    {
        if (phantom.LacksClient("StartVanish")) return;
        var writer = AmongUsClient.Instance.StartRpcImmediately(
            phantom.NetId, (byte)RpcCalls.StartVanish, SendOption.Reliable, phantom.GetClientId());
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }
    // 動きつきで返す。本人の画面の消える流れ (溜め → 煙 → 透明に描く → 煙) は 1 秒より長く、その途中に動きなしの「現れる」が届くと、
    // 後から透明に描き直されて本人の画面だけ透明のまま残り、時間切れも来ないので戻らない (2026-12-06 実機で確認)。
    // 動きつきなら姿を出す処理が消える流れより後に終わるので、どこに届いても見える姿に落ち着く
    private static void SendAppearToSelfOnly(PlayerControl phantom)
    {
        if (phantom.LacksClient("StartAppear")) return;
        var writer = AmongUsClient.Instance.StartRpcImmediately(
            phantom.NetId, (byte)RpcCalls.StartAppear, SendOption.Reliable, phantom.GetClientId());
        writer.Write(true);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckAppear))]
[PatchBundle(PatchBundles.Standard)]
public static class PlayerControlCheckAppearPatch
{
    // 取り消した「消える」の後に本人が時間切れで求めてくる「現れる」は、他の人の画面では消えていないので全員へ流さず、本人にだけ返す
    public static bool Prefix(PlayerControl __instance)
    {
        if (!AmongUsClient.Instance.AmHost || !__instance) return true;
        if (!PlayerControlCheckVanishPatch.TakeCancelledAppear(__instance.PlayerId)) return true;
        PlayerControlCheckVanishPatch.AppearToSelfAfterCancel(__instance);
        return false;
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CmdCheckVanish))]
[PatchBundle(PatchBundles.Standard)]
public static class PlayerControlCmdCheckVanishPatch
{
    public static bool Prefix(PlayerControl __instance)
    {
        if (!AmongUsClient.Instance.AmHost)
        {
            return true;
        }

        __instance?.CheckVanish();
        return false;
    }
}
[HarmonyPatch(typeof(PhantomRole), nameof(PhantomRole.UseAbility))]
[PatchBundle(PatchBundles.Standard)]
public static class PhantomRoleUseAbilityPatch
{
    public static bool Prefix(PhantomRole __instance)
    {
        if (__instance.Player.AmOwner && !__instance.Player.Data.IsDead && __instance.Player.moveable && !Minigame.Instance && !__instance.IsCoolingDown && !__instance.fading)
        {
            System.Func<RoleEffectAnimation, bool> roleEffectAnimation = x => x.effectType == RoleEffectAnimation.EffectType.Vanish_Charge;
            if (!__instance.Player.currentRoleAnimations.Find(roleEffectAnimation) && !__instance.Player.walkingToVent && !__instance.Player.inMovingPlat)
            {
                if (__instance.isInvisible)
                {
                    __instance.MakePlayerVisible(true, true);
                    return false;
                }
                DestroyableSingleton<HudManager>.Instance.AbilityButton.SetSecondImage(__instance.Ability);
                DestroyableSingleton<HudManager>.Instance.AbilityButton.OverrideText(DestroyableSingleton<TranslationController>.Instance.GetString(StringNames.PhantomAbilityUndo, new Il2CppReferenceArray<Il2CppSystem.Object>((long)0)));
                __instance.Player.CmdCheckVanish(10f);
                return false;
            }
        }
        // いずれの条件も満たさない場合はバニラ処理に委ねる
        return true;
    }

    private static float GetPhantomDuration()
    {
        float duration = 5f;
        // 鬼の体の差し替えの窓の間は GameManager が無い
        if (!GameManager.Instance) return duration;
        var options = GameManager.Instance.LogicOptions;
        try
        {
            var field = options.GetType().GetField("_phantomDuration", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (field != null)
                duration = (float)field.GetValue(options);
        }
        catch
        {
        }
        return duration;
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.ReportDeadBody))]
[PatchBundle(PatchBundles.Standard)]
partial class ReportDeadBodyPatch
{
    public static NetworkedPlayerInfo reporter;
    public static NetworkedPlayerInfo ReportTarget;
    public static bool SpecialMeeting = reporter?.PlayerId == ReportTarget?.PlayerId;

    public static List<byte> CannotReportList;
    public static List<byte> CannotReportByDeadBodyList;
    public static List<byte> DontReportMarkList;
    public static Dictionary<byte, List<NetworkedPlayerInfo>> WaitReport = new();
    public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] NetworkedPlayerInfo target)
    {
        if (GameStates.IsMeeting) return false;
        // プラクティスで TOHL の役職を選んでいない間は、TOHL の試合の準備が走っていない。役職を選んだ時と同じ準備を先に済ませる
        // (下の「試合の外」で捨てると、本編の緊急ボタンが「ホストを待っています」のまま止まる)
        if (GameStates.IsFreePlay && !GameStates.IsInGame) FreePlayRole.Prepare();
        // 試合の外や、試合の終わりを送っている間の通報は会議にしない。
        // 通すと下で「会議中」と全員の暗転を立てたまま本編に捨てられ、戻す会議が来ないまま残る
        // (勝者の値だけでは見ない。役職が決めた勝ちを止める設定では、勝者が入ったまま試合が続く)
        if (AmongUsClient.Instance.AmHost
            && (!GameStates.IsInGame || AmongUsClient.Instance.IsGameOver || GameEndChecker.EndingStarted))
            return false;
        // 会議の見出しが使う通報者と対象は、捨てる通報 (会議の始まった後に遅れて届いた物など) で書き換えない
        reporter = __instance.Data;
        ReportTarget = target;
        SpecialMeeting = reporter?.PlayerId == ReportTarget?.PlayerId;
        Logger.Info($"{__instance.GetNameWithRole()} => {target?.Object?.GetNameWithRole() ?? "null"}", "ReportDeadBody");
        // 生き返った人の死体 (本編の死体は消せずに残る) は通報できない (役職の能力で開く会議は、生きている人を対象にするので見ない)
        if (target != null && !ForceReport && !SpecialMeeting && Revive.WasRevived(target.PlayerId) && !(PlayerState.GetByPlayerId(target.PlayerId)?.IsDead ?? true)) return false;
        // 動かした死体を、動かす前の所 (本編の客の画面では覆いの下に残っている) から通報したものは捨てる
        if (AmongUsClient.Instance.AmHost && !ForceReport && !SpecialMeeting && !DeadBodyMover.AllowsReport(__instance, target)) return false;
        // 分身の死体の通報は捨てて、死体を消す
        if (AmongUsClient.Instance.AmHost && !ForceReport && !SpecialMeeting && !DecoyClone.AllowsReport(__instance, target)) return false;
        // 本人の画面だけ生きている幽霊の通報 (緊急ボタンも) は、会議を開かずに止め役へ回す
        if (AmongUsClient.Instance.AmHost && !ForceReport && TempGhost.TryInterrupt(__instance)) return false;
        // 一時的に幽霊になっている人は、会議の前に戻す (戻す SetRole が落ち着くまで、下で通報を預かる)
        if (AmongUsClient.Instance.AmHost) TempGhost.ReturnAllForMeeting();
        // 鬼の体も会議の前に外す (外す SetRole が落ち着くまで、下で通報を預かる)
        if (AmongUsClient.Instance.AmHost) SeekerBody.ReleaseAllForMeeting();
        // 復活の SetRole が落ち着く前に会議を開くと、本編の客の会議の画面が壊れる。1 件だけ預かり、落ち着いてから通す
        if (AmongUsClient.Instance.AmHost && Revive.HoldReport(__instance, target)) return false;
        // 役職の能力で確認なしに会議を開く
        if (ForceReport)
        {
            ForceReport = false;
            goto confirmed;
        }
        if (SpecialMeeting) return true;
        if (!ModeCatalog.Current.AllowsReport(__instance, target)) return false;
        if (target == null && Options.DisableButtonInMushroomMixup.GetBool() && MushroomMixupUpdateSystemPatch.InSabotage)
        {
            Logger.Info("DisableButton InMushroomMixup", "ReportDeadBody");
            return false;
        }
        if (target != null && TownOfHostL.Core.PlayerTraits.CannotReport(reporter.Object, target.Object))
        {
            // 印を外す 5 秒後には static の reporter が次の通報者に替わっているので、今の通報者を写して使う
            var marked = reporter;
            DontReportMarkList.Add(marked.PlayerId);
            Utils.NotifyRoles(SpecifySeer: marked.Object);
            _ = new LateTask(() =>
            {
                DontReportMarkList.Remove(marked.PlayerId);
                Utils.NotifyRoles(SpecifySeer: marked.Object);
            }, 5f, "Don't Report Mark Remove");
            return false;
        }
        // Scavenger
        if (target != null && CannotReportByDeadBodyList.Contains(target.PlayerId))
        {
            // 印を外す 5 秒後には static の reporter が次の通報者に替わっているので、今の通報者を写して使う
            var marked = reporter;
            DontReportMarkList.Add(marked.PlayerId);
            Utils.NotifyRoles(SpecifySeer: marked.Object);
            _ = new LateTask(() =>
            {
                DontReportMarkList.Remove(marked.PlayerId);
                Utils.NotifyRoles(SpecifySeer: marked.Object);
            }, 5f, "Scavenger DontReportMark Remove");
            return false;
        }

        if (CannotReportList.Contains(__instance.PlayerId))
        {
            WaitReport[__instance.PlayerId].Add(target);
            Logger.Warn($"{__instance.GetNameWithRole()}:通報禁止中のため可能になるまで待機します", "ReportDeadBody");
            return false;
        }

        //会議ボタンの場合、サボタージュ中に呼び出しを受けない
        if (target == null && Utils.IsActiveDontOpenMeetingSabotage(out var sabotage))
        {
            Logger.Warn($"{sabotage}サボタージュ中です", "ReportDeadBody");
            return false;
        }

        if (!AmongUsClient.Instance.AmHost) return true;

        //通報者が死んでいる場合、本処理で会議がキャンセルされるのでここで止める
        if (__instance.Data.IsDead) return false;

        bool countedSyncButton = false;
        if (Options.SyncButtonMode.GetBool() && target == null)
        {
            Logger.Info("最大:" + Options.SyncedButtonCount.GetInt() + ", 現在:" + Options.UsedButtonCount, "ReportDeadBody");
            if (Options.SyncedButtonCount.GetFloat() <= Options.UsedButtonCount)
            {
                Logger.Info("使用可能ボタン回数が最大数を超えているため、ボタンはキャンセルされました。", "ReportDeadBody");
                return false;
            }
            else { Options.UsedButtonCount++; countedSyncButton = true; }
            if (Options.SyncedButtonCount.GetFloat() == Options.UsedButtonCount)
            {
                Logger.Info("使用可能ボタン回数が最大数に達しました。", "ReportDeadBody");
            }
        }

        // 役職による通報の取り消し (開かなかったボタンは、同期ボタンの回数に数えない)
        if (RoleCancelsReport(__instance, target))
        {
            if (countedSyncButton) Options.UsedButtonCount--;
            return false;
        }
        // 残りの緊急ボタンの数
        if (target == null)
        {
            var buttonState = PlayerState.GetByPlayerId(__instance.PlayerId);
            if (buttonState != null && buttonState.NumberOfRemainingButtons > 0)
            {
                buttonState.NumberOfRemainingButtons--;
                // 次に届く SetRole で客の手元の残り回数がこの値になるよう、設定を送り直す
                PlayerGameOptionsSender.SetDirty(__instance.PlayerId);
            }
        }

    confirmed:
        PrepareMeeting(__instance, target);

        if (ShapeKiller.DummyReportDeadBody(__instance, target)) return false;

        if (!__instance.IsAlive())
        {
            //通報者が通報処理中に死亡した場合の強制会議実行
            RPC.ReportDeadBodyForced(__instance, target);
            return false;
        }

        return true;
    }

    /// <summary>
    /// 会議を開くと決めた後の後始末 (ベントの閉じ込め・暗転・変身の解除・役職の通報の処理・会議用の名前と設定)。
    /// 通報の処理の中と、通報を通らずに会議を開く入口 (NoCheckStartMeeting) の両方から 1 回だけ呼ぶ
    /// </summary>
    public static void PrepareMeeting(PlayerControl __instance, NetworkedPlayerInfo target)
    {
        // ベントに閉じ込めた人を出す。会議が開くと決まってから送る (捨てる通報で出さない)。
        // MeetingCalled を立てた後だと、VentCage は会議中と見て送らずに記録だけ消す
        if (AmongUsClient.Instance.AmHost) VentCage.ReleaseAllForMeeting();
        MeetingStates.MeetingCalled = true;
        MeetingStates.AdvanceSerial();
        // バイタルの嘘は、暗転対策の退避や会議の札より前に本物へ戻す
        if (AmongUsClient.Instance.AmHost)
        {
            try { Modules.Net.VitalsMask.EndAll(); }
            catch (System.Exception ex) { Logger.Exception(ex, "VitalsMask.EndAll"); }
        }

        foreach (var pc in Main.AllPlayerControls)
        {
            var state = PlayerState.GetByPlayerId(pc.PlayerId);

            // ブラックアウト
            if (pc.IsAlive())
            {
                state.IsBlackOut = true;
                pc.MarkDirtySettings();
            }

            // 最終位置の部屋の取得・記憶
            state.LastRoom = pc.GetPlainShipRoom();

            // 変身解除処理
            if (Main.CheckShapeshift.ContainsKey(pc.PlayerId))
            {
                Camouflage.RpcSetSkin(Camouflage.IsCamouflage, pc);
            }
        }

        HamoFall.OnReportDeadBody();
        MushroomMixupDeterioratePatch.RestorName();

        // 通報の時に起こす役職のキル (吸血鬼の噛んだ相手など) は、会議の呼び出し直後の止めを通す
        CheckMurderPatch.InReportHooks = true;
        try { RoleHooks.ForEachRole(role => role.OnReportDeadBody(__instance, target), "OnReportDeadBody"); }
        finally { CheckMurderPatch.InReportHooks = false; }

        // 役職変更表示のリセット
        Main.ShowChangeMainRole.Clear();

        // 会議を開くと決めた後なので、付随の処理の例外で本編の通報まで止めない
        // (止まると会議中の旗と全員の暗転が立ったまま会議が開かない)
        // 1 つずつ囲い、前の処理の例外で会議用の名前と設定の送信を飛ばさない
        static void Step(System.Action action, string tag)
        {
            try { action(); }
            catch (System.Exception ex) { Logger.Exception(ex, tag); }
        }
        Step(MeetingTimeManager.OnReportDeadBody, "MeetingTimeManager.OnReportDeadBody");
        // 会議で死体は全部片付くので、死体の覆いも外す
        Step(DeadBodyEraser.OnReportDeadBody, "DeadBodyEraser.OnReportDeadBody");
        Step(DeadBodyMover.OnReportDeadBody, "DeadBodyMover.OnReportDeadBody");
        Step(DecoyClone.OnReportDeadBody, "DecoyClone.OnReportDeadBody");
        Step(AbilityCooldownClock.ClearAll, "AbilityCooldownClock.ClearAll");
        // キルフラッシュの青い四角を、会議の名前を送る前に外す (会議の札に残らないように)
        Step(SeerFlash.ClearAll, "SeerFlash.ClearAll");
        Step(() => Utils.NotifyRoles(isForMeeting: true, NoCache: true), "ReportDeadBody.NotifyRoles");
        Step(Utils.SyncAllSettings, "ReportDeadBody.SyncAllSettings");
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.StartMeeting))]
[PatchBundle(PatchBundles.Standard)]
public static class PlayerControlStartMeetingPatch
{
    public static void Prefix()
    {
        //foreach (var kvp in PlayerState.AllPlayerStates)
        //{
        //    var pc = Utils.GetPlayerById(kvp.Key);
        //    kvp.Value.LastRoom = pc.GetPlainShipRoom();
        //}
    }
}

[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.Start))]
[PatchBundle(PatchBundles.Standard)]
class PlayerStartPatch
{
    public static void Postfix(PlayerControl __instance)
    {
        var roleText = UnityEngine.Object.Instantiate(__instance.cosmetics.nameText);
        roleText.transform.SetParent(__instance.cosmetics.nameText.transform);
        roleText.transform.localPosition = new Vector3(0f, 0.2f, 0f);
        roleText.transform.localScale = new(1f, 1f, 1f);
        roleText.fontSize = Main.RoleTextSize;
        roleText.text = "RoleText";
        roleText.gameObject.name = "RoleText";
        roleText.enabled = false;
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.SetColor))]
[PatchBundle(PatchBundles.Standard)]
class SetColorPatch
{
    public static bool IsAntiGlitchDisabled = false;
    public static bool Prefix(PlayerControl __instance, int bodyColor)
    {
        //色変更バグ対策
        if (!AmongUsClient.Instance.AmHost || Core.CustomNetObject.Is(__instance) || __instance.CurrentOutfit.ColorId == bodyColor || IsAntiGlitchDisabled) return true;
        if (AmongUsClient.Instance.IsGameStarted && ModeCatalog.Current.KillsOnColorChange)
        {
            //ゲーム中に色を変えた場合
            Roles.Core.Kill.Suicide(__instance);
        }
        return true;
    }
}
[HarmonyPatch(typeof(PlayerPhysics), nameof(PlayerPhysics.CoEnterVent))]
[PatchBundle(PatchBundles.Standard)]
class CoEnterVentPatch
{
    public static bool Prefix(PlayerPhysics __instance, [HarmonyArgument(0)] int id)
    {
        if (AmongUsClient.Instance.AmHost)
        {
            // ベントへの閉じ込めは、押し出しも役職の「ベントに入った」も起こさない
            if (Modules.VentCage.Forcing) return true;
            if (FirstTurnMeeting.BeforeFirstMeeting)
            {
                // 待つ間に会議が始まったり死んだりした時は押し出さない
                _ = new LateTask(() =>
                {
                    if (GameStates.IsInTask && __instance != null && __instance.myPlayer.IsAlive()) __instance.RpcBootFromVent(id);
                }, 0.5f, "FirstTurnMeeting.BootVent");
                return true;
            }
            // ベントの制限 (押し出す時も、ベントを能力のボタンにしている役職のために、役職の「ベントに入った」は起こす)
            if (RpcEnterVentPatch.Depth == 0)
                Modules.VentLimit.OnEnterVent(__instance, id);

            // ホストが RpcEnterVent を呼んだ時は、その中で CoEnterVent も走る。役職へは RpcEnterVent の後置処理から 1 回だけ渡す
            if (RpcEnterVentPatch.Depth == 0)
                OnEnterVent(__instance, id);
        }
        return true;
    }

    public static void OnEnterVent(PlayerPhysics physics, int id)
    {
        var user = physics.myPlayer;
        if (user == null) return;
        // 誰かがベントに入った時の処理・今いるベントの記録
        RoleHooks.NowVentId[user.PlayerId] = (byte)id;
        // 死んだ後や会議・追放の演出の間に届いたベントの要求では、役職の能力 (放火魔の焼殺・回数の消費・会議を開くベントなど) を起こさない
        if (!user.IsAlive() || GameStates.InMeetingUntilWrapUp)
        {
            Logger.Info($"{user.GetNameWithRole()}: 死後か会議の間のベントなので、役職の能力を起こさない", "EnterVent");
            return;
        }
        foreach (var vent in CustomRoleManager.OnEnterVentOthers.ToArray())
        {
            try { vent(physics, id); }
            catch (System.Exception ex) { Logger.Exception(ex, "OnEnterVentOthers"); }
        }
        // 1 つの役職の例外で、本編のベントの処理と下の押し出しを止めない (止まると客がベントに入ったまま、ホストは入っていない扱いになる)
        bool roleAllowsVent = false, ventTaskAllows = false;
        try
        {
            var ventRole = user.GetRoleClass();
            // 盗人に能力を盗まれていたら、ベントで使う役職の能力は不発 (ベントを能力に使う役職だけ: OnEnterVent を自分で持つ役職)
            if (ventRole != null && ventRole.GetType().GetMethod(nameof(RoleBase.OnEnterVent))?.DeclaringType != typeof(RoleBase)
                && TownOfHostL.Roles.Impostor.Thief.StolenAbility.TryConsume(user, "ベントの能力"))
                roleAllowsVent = false;
            else
                roleAllowsVent = ventRole?.OnEnterVent(physics, id) ?? false;
        }
        catch (System.Exception ex) { Logger.Exception(ex, "OnEnterVent"); }
        try { ventTaskAllows = VentEnterTask.OnEnterVent(physics, id); }
        catch (System.Exception ex) { Logger.Exception(ex, "VentEnterTask.OnEnterVent"); }

        // どれか 1 つでも「入れない」なら押し出す。ベントのタスクを持たない人は ventTaskAllows が true (止めない)。
        // 役職が止めた時 (任命モードの村長・ハックモードのナイスハッカーなど)・本来ベントを使えない人が入った時 (デシンクの役職の画面にボタンが出る) が当たる
        bool isCat = user.GetCustomRole().IsCCCatRoles();
        bool catCanVent = isCat && CatchCat.CatPlayer.CanUseVent(user);
        bool boot = !roleAllowsVent
            || !ventTaskAllows
            || (isCat && !catCanVent)
            || (!catCanVent && !SeesSelfAsEngineer(user) && !user.CanUseImpostorVentButton());
        if (boot)
        {
            Logger.Info($"{user.GetNameWithRole()}: ベントから押し出す (役職={roleAllowsVent}, タスク={ventTaskAllows})", "EnterVent");
            // 役職が自分ですぐ押し出した時 (ドールマスター・灯台守など) は、もう出ているので重ねて送らない
            _ = new LateTask(() => { if (physics != null && physics.myPlayer != null && physics.myPlayer.inVent && GameStates.IsInTask) physics.RpcBootFromVent(id); }, 0.5f, "Cancel Vent");
        }
    }

    // 本人の画面で Engineer か。デシンクの役職 (陰陽師など) や、試合の途中で本人にだけ Engineer を送る役職 (アナライザーなど) は、
    // ホストの手元の Data.Role が Scientist や Crewmate のままなので、本人へ送った役職も見る
    static bool SeesSelfAsEngineer(PlayerControl user)
        => user.Data.Role.Role == RoleTypes.Engineer || RoleView.Living(user, user) == RoleTypes.Engineer;
}
[HarmonyPatch(typeof(PlayerPhysics), nameof(PlayerPhysics.RpcEnterVent))]
[PatchBundle(PatchBundles.Standard)]
class RpcEnterVentPatch
{
    /// <summary>RpcEnterVent の実行中なら 1 以上</summary>
    public static int Depth;

    public static void Prefix() => Depth++;
    public static void Finalizer() => Depth--;

    public static void Postfix(PlayerPhysics __instance, [HarmonyArgument(0)] int id)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        Modules.VentLimit.OnEnterVent(__instance, id);
        CoEnterVentPatch.OnEnterVent(__instance, id);
    }
}

[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.SetName))]
[PatchBundle(PatchBundles.Standard)]
class SetNamePatch
{
    public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] string name)
    {
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CompleteTask))]
[PatchBundle(PatchBundles.Standard)]
class PlayerControlCompleteTaskPatch
{
    /// <summary>true の間の完了は数えない (タスクを配り直した後、済んでいた物を済みに戻す時)</summary>
    public static bool Silent = false;
    public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] uint idx)
    {
        // プラクティスで TOHL の役職を選ぶ前は、試合の準備が走っていない (役職を選んだ時と同じ準備を先に済ませる)
        if (GameStates.IsFreePlay && !GameStates.IsInGame) FreePlayRole.Prepare();
        if (Silent) return true;
        var pc = __instance;

        // 済んだタスク・持っていないタスクの完了は本編も数えない。こちらの数え (役ごとのタスク数) も進めない。
        // 同じ完了を重ねて送られると、タスクを終えずに役のタスク完了 (単独勝利や能力の解放) が立つ
        var taskInfo = pc.Data?.FindTaskById(idx);
        if (taskInfo == null || taskInfo.Complete)
        {
            Logger.Warn($"{pc.GetNameWithRole()}: 済んだか持っていないタスクの完了 (id:{idx}) は数えない", "CompleteTask");
            return true;
        }

        Logger.Info($"TaskComplete:{pc.GetNameWithRole()}", "CompleteTask");
        var taskState = pc.GetPlayerTaskState();
        taskState.Update(pc);

        var roleClass = pc.GetRoleClass();
        var ret = true;
        if (roleClass != null)
        {
            ret = roleClass.OnCompleteTask();
        }
        //属性クラスの扱いを決定するまで仮置き
        ret &= Workhorse.OnCompleteTask(pc);
        CompreteCrew.OnCompleteTask(pc);

        if (ModeCatalog.IsCatchCat) CatchCat.CatPlayer.OnCompleteTask(pc, taskState);
        HamoModes.OnCompleteTask(pc, taskState);

        Utils.NotifyRoles();
        return ret;
    }
    public static void Postfix()
    {
        //人外のタスクを排除して再計算
        GameData.Instance.RecomputeTaskCounts();
        Logger.Info($"TotalTaskCounts = {GameData.Instance.CompletedTasks}/{GameData.Instance.TotalTasks}", "TaskState.Update");
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.ProtectPlayer))]
[PatchBundle(PatchBundles.Standard)]
class PlayerControlProtectPlayerPatch
{
    public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
    {
        Logger.Info($"{__instance.GetNameWithRole()} => {target.GetNameWithRole()}", "ProtectPlayer");
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RemoveProtection))]
[PatchBundle(PatchBundles.Standard)]
class PlayerControlRemoveProtectionPatch
{
    public static void Postfix(PlayerControl __instance)
    {
        Logger.Info($"{__instance.GetNameWithRole()}", "RemoveProtection");
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSetRole))]
[PatchBundle(PatchBundles.Standard)]
class PlayerControlSetRolePatch
{
    private const float GhostRoleSyncDelay = 0.5f;

    /// <summary>
    /// true の間の幽霊化は遅らせずに送る。遅らせるのはキルの RPC より先に届かせないためで、キルの RPC を送らない死 (RpcExileV3) では要らない。
    /// 本編の客は、幽霊の役職が届いた時に Data でもう死んでいると Die を呼ばず、当たり判定が生きている人の層のまま残って壁を抜けられない。
    /// 死を Data で送るより先に幽霊の役職を届ける
    /// </summary>
    public static bool SendGhostRoleNow;

    static void RunGhostRoleSync(System.Action action, string name)
    {
        if (SendGhostRoleNow) action();
        else _ = new LateTask(() =>
        {
            // 終わりの送信が始まった後に届くと、勝ち負けを決める幽霊の役職を上書きして、勝者の画面が「敗北」になる
            if (!GameEndChecker.EndingStarted) action();
        }, GhostRoleSyncDelay, name);
    }

    public static bool Prefix(PlayerControl __instance, ref RoleTypes roleType, bool canOverrideRole)
    {
        if (RpcSetRoleReplacer.DoReplace()) return true;

        // 終わりの送信の後の死 (待たせていた追放など) の幽霊の役職は、勝ち負けを決める幽霊の役職を上書きするので送らない
        if (GameEndChecker.BlocksRoleSend) return false;

        var target = __instance;
        var targetName = __instance.GetNameWithRole();
        Logger.Info($"{targetName} =>{roleType}", "PlayerControl.RpcSetRole");
        if (!ShipStatus.Instance.enabled) return true;
        bool isGhostConversion = roleType is RoleTypes.CrewmateGhost or RoleTypes.ImpostorGhost;
        if (isGhostConversion)
        {
            var ghostRoles = new Dictionary<PlayerControl, RoleTypes>();
            // 海賊の一味になる時は、全員から見てクルーの幽霊にする。一味にする処理 (役職・タスクの配り直し) は 1 回だけ
            bool becomesGang = Pirate.TargetSetGhostAndTask(target);
            foreach (var seer in Main.AllPlayerControls)
                ghostRoles[seer] = becomesGang ? RoleTypes.CrewmateGhost : RoleView.Ghost(target, seer);
            if (ghostRoles.All(kvp => kvp.Value == RoleTypes.CrewmateGhost))
            {
                roleType = RoleTypes.CrewmateGhost;
            }
            else if (ghostRoles.All(kvp => kvp.Value == RoleTypes.ImpostorGhost))
            {
                roleType = RoleTypes.ImpostorGhost;
            }
            else
            {
                foreach ((var seer, var role) in ghostRoles)
                {
                    Logger.Info($"Desync {targetName} =>{role} for{seer.GetNameWithRole()}", "PlayerControl.RpcSetRole");
                    var capTarget = target;
                    var capRole = role;
                    var capSeer = seer;
                    RunGhostRoleSync(() =>
                    {
                        capTarget.RpcSetRoleDesync(capRole, capSeer.GetClientId());
                    }, "DelayedGhostRoleSyncDesync");
                }
                return false;
            }
        }

        if (isGhostConversion)
        {
            var capTarget2 = target;
            var capRoleType = roleType;
            // 本編の死 (AssignRoleOnDeath) は canOverride を false で送る。false の SetRole は本編の客でその人の roleAssigned を立て、
            // 以後その人への幽霊でない SetRole (復活・暗転対策の頭数合わせ・死体の合わせ直し) を全部捨てさせるので、true で送る
            RunGhostRoleSync(() =>
            {
                capTarget2.RpcSetRoleNormal(capRoleType, canOverrideRole: true);
            }, "DelayedGhostRoleSyncNormal");
        }
        else
        {
            target.RpcSetRoleNormal(roleType, canOverrideRole);
        }

        return false;
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.Die))]
[PatchBundle(PatchBundles.Standard)]
public static class PlayerControlDiePatch
{
    public static void Postfix(PlayerControl __instance)
    {
        if (AmongUsClient.Instance.AmHost)
        {
            // 死者の最終位置にペットが残るバグ対応
            PetAbility.RemovePet(__instance);
            bool wasKillerOnOwnScreen = !__instance.AmOwner
                && RoleView.TryGetOnScreen(__instance, __instance, out var ownRole) && RoleView.IsKillerRole(ownRole);
            RoleView.OnDied(__instance);
            if (wasKillerOnOwnScreen) KeepCrewGhost(__instance);
        }
    }

    /// <summary>
    /// 能力の形態の間だけ本人の画面で Impostor 系になる役職 (村長の任命・シェリフのキルなど) がそのまま死ぬと、
    /// 本編は死んだ本人の手元の役職の既定の幽霊 (インポスターの幽霊) を選ぶので、クルーの勝ちに数えるタスクが本人の画面から消える。
    /// 本来クルーの幽霊でタスクを続ける人には、少し待ってからクルーの幽霊を送り直す
    /// </summary>
    static void KeepCrewGhost(PlayerControl pc)
    {
        var id = pc.PlayerId;
        _ = new LateTask(() =>
        {
            var target = Utils.GetPlayerById(id);
            if (target == null || target.IsAlive() || target.Data == null || target.Data.Disconnected) return;
            if (GameEndChecker.BlocksRoleSend || !GameStates.IsInGame) return;
            if (RoleView.Ghost(target, target) != RoleTypes.CrewmateGhost || !Utils.HasTasks(target.Data, true)) return;
            if (RoleView.SendIfChanged(target, target, RoleTypes.CrewmateGhost))
                Logger.Info($"{target.GetNameWithRole().RemoveHtmlTags()} は本人の画面が Impostor 系のまま死んだので、クルーの幽霊を送り直した", "KeepCrewGhost");
        }, 0.3f, "KeepCrewGhost");
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckUseZipline))]
[PatchBundle(PatchBundles.Standard)]
public static class PlayerControlCheckUseZiplinePatch
{
    public static bool Prefix(PlayerControl target, ZiplineBehaviour ziplineBehaviour, bool fromTop)
    {
        if (AmongUsClient.Instance.AmHost)
        {
            if (Options.FungleCanUseZiplineFromTop.GetBool() && fromTop) return false;
            if (Options.FungleCanUseZiplineFromUnder.GetBool() && !fromTop) return false;
        }

        return true;
    }
    public static void Postfix(PlayerControl target, bool fromTop, bool __runOriginal)
    {
        if (!__runOriginal) return;
        Roles.Neutral.Spelunker.OnZiplineUsed(target, fromTop);
        ClientBodySync.OnZiplineUsed(target);
    }
}
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckSporeTrigger))]
[PatchBundle(PatchBundles.Standard)]
public static class PlayerControlCheckSporeTriggerPatch
{
    public static bool Prefix()
    {
        return !Options.FungleCanSporeTrigger.GetBool();
    }
}