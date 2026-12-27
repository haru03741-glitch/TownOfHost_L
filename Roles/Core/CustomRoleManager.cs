using System;
using System.Linq;
using System.Collections.Generic;
using HarmonyLib;
using Hazel;
using Il2CppSystem.Text;

using AmongUs.GameOptions;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Impostor;
using TownOfHostL.Roles.Neutral;
using TownOfHostL.Roles.Unit;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.AddOns;

using TownOfHostL.Core.Modes;
using TownOfHostL.Roles.AddOns.Hamo;

namespace TownOfHostL.Roles.Core;

public static partial class CustomRoleManager
{
    public static Type[] AllRolesClassType;
    // CustomRolesHelper の static 初期化は RoleCatalog 経由でここを引くので、この初期化から CustomRolesHelper を読まない
    public static Dictionary<CustomRoles, SimpleRoleInfo> AllRolesInfo = new();
    public static Dictionary<byte, RoleBase> AllActiveRoles = new(15);

    public static SimpleRoleInfo GetRoleInfo(this CustomRoles role) => AllRolesInfo.TryGetValue(role, out var info) ? info : null;
    public static RoleBase GetRoleClass(this PlayerControl player) => GetByPlayerId(player.PlayerId);
    public static RoleBase GetByPlayerId(byte playerId)
        => AllActiveRoles.TryGetValue(playerId, out var roleBase) && !HamoAddOns.Amnesia.Forgets(playerId) ? roleBase : null;
    public static void Do<T>(this List<T> list, Action<T> action) => list.ToArray().Do(action);
    public static Dictionary<byte, MurderInfo> CheckMurderInfos = new();
    /// <summary>
    ///
    /// </summary>
    /// <param name="attemptKiller">実際にキルを行ったプレイヤー 不変</param>
    /// <param name="attemptTarget">>Killerが実際にキルを行おうとしたプレイヤー 不変</param>
    public static bool OnCheckMurder(PlayerControl attemptKiller, PlayerControl attemptTarget, bool killerMyselfInvoke = false)
        => OnCheckMurder(attemptKiller, attemptTarget, attemptKiller, attemptTarget, killerMyselfInvoke);
    /// <summary>
    ///
    /// </summary>
    /// <param name="attemptKiller">実際にキルを行ったプレイヤー 不変</param>
    /// <param name="attemptTarget">>Killerが実際にキルを行おうとしたプレイヤー 不変</param>
    /// <param name="appearanceKiller">見た目上でキルを行うプレイヤー 可変</param>
    /// <param name="appearanceTarget">見た目上でキルされるプレイヤー 可変</param>
    /// <param name="killerMyselfInvoke">自身で呼び出すときはxxいくつかの処理をスキップ</param>
    public static bool OnCheckMurder(
        PlayerControl attemptKiller, PlayerControl attemptTarget,
        PlayerControl appearanceKiller, PlayerControl appearanceTarget,
        bool killerMyselfInvoke = false)
        => OnCheckMurder(attemptKiller, attemptTarget, appearanceKiller, appearanceTarget, killerMyselfInvoke, false, 1, CustomDeathReason.Kill);
    /// <summary>
    /// キルの力・ガードの力を見るキルチェック。force はキラーのキルチェックを飛ばす、DontRoleAbility は相手の能力を使わせない、
    /// noBody は通った時に死体を残さずに死なせる
    /// </summary>
    public static bool OnCheckMurder(
        PlayerControl attemptKiller, PlayerControl attemptTarget,
        PlayerControl appearanceKiller, PlayerControl appearanceTarget,
        bool? force, bool? DontRoleAbility = false, int Killpower = 1,
        CustomDeathReason deathReason = CustomDeathReason.Kill, bool noBody = false)
    {
        // 占い師系が占いモードでキルボタンを押した時は、キルにせず占いを始める
        if (TaskTurnFortune.TryHandleKill(attemptKiller, attemptTarget)) return false;
        var killerMyselfInvoke = force == true;
        // パワフルのキルは、ふつうの守り (1) を破る
        if (Killpower == 1 && !killerMyselfInvoke && (HamoAddOns.Powerful.Has(attemptKiller) || HamoAddOns.LastNeutral.GivesPower(attemptKiller))) Killpower = 2;
        Logger.Info($"Attempt  :{attemptKiller.GetNameWithRole()} => {attemptTarget.GetNameWithRole()}", "CheckMurder");
        if (appearanceKiller != attemptKiller || appearanceTarget != attemptTarget)
            Logger.Info($"Apperance:{appearanceKiller.GetNameWithRole()} => {appearanceTarget.GetNameWithRole()}", "CheckMurder");

        var info = new MurderInfo(attemptKiller, attemptTarget, appearanceKiller, appearanceTarget, DontRoleAbility, Killpower, 0, deathReason);
        var guardianGuarded = false;

        appearanceKiller.ResetKillCooldown();

        // 無効なキルをブロックする処理 必ず最初に実行する
        if (!CheckMurderPatch.CheckForInvalidMurdering(info, killerMyselfInvoke)) return false;

        // インポスター同士のキル無効 (はぐれ狼のように仲間に数えないインポスターは、殺す側でも殺される側でも、その役職の判定に任せる。
        // 今は仲間もキルできる状態の役職 (ITeammateKiller) が殺す側なら止めない)
        if (!SuddenDeath.Active && attemptKiller.GetCustomRole().IsImpostor() && attemptTarget.GetCustomRole().IsImpostor()
            && !attemptKiller.IsLoneImpostor() && !attemptTarget.IsLoneImpostor()
            && attemptKiller.GetRoleClass() is not ITeammateKiller { CanKillTeammates: true }) return false;
        if (SuddenDeath.BlocksKill(attemptKiller, attemptTarget)) return false;
        // 役職によって今キルできない状態 (ゴッドファーザーのロック・ペンギンの拉致など)
        // 例外は「止めない」として扱う (投げ続ける 1 つのせいで誰もキルできなくならないように)
        if (IsKillBlocked(attemptKiller)) return false;

        var killerRole = attemptKiller.GetRoleClass();

        if (!FirstTurnMeeting.AllowKill(info, deathReason)) return false;

        // 盗人に能力を盗まれていたら、このキルボタンは不発 (役職が自分で起こすキルは止めない)
        if (!killerMyselfInvoke && killerRole is IKiller && TownOfHostL.Roles.Impostor.Thief.StolenAbility.TryConsume(attemptKiller, "キル"))
        {
            attemptKiller.SetKillCooldown();
            return false;
        }

        if (killerRole is IKiller killer)
        {
            var doubleTriggerHandled = false;
            if (killer.IsKiller)
            {
                // 一途な狼の必殺は、相手の守りや能力より先に決まる
                if (killerRole is Impostor.EarnestWolf earnestWolf && earnestWolf.OnCheckMurderAsEarnestWolf(info)) return true;
                // 押されたこと自体への相手の反応 (シュレディンガーの猫など) は、押し方の振り分けより先に通す
                // (キル以外の押しでも、これまで通り相手が反応する)
                if (!killerMyselfInvoke && info.DontRoleAbility is not true
                    && attemptTarget.GetRoleClass() is RoleBase pressed && !pressed.OnCheckPressAsTarget(info))
                {
                    killer.OnCheckMurderDontKill(info);
                    return false;
                }
                // キルボタンをキル以外に使う押し方 (イビルディバイナーの占いなど) は、ガードより先に振り分ける
                // 役職が自分で起こす内部のキル (killerMyselfInvoke) は、押しの振り分けを通さずふつうのキルとして守りを通す
                if (!killerMyselfInvoke && !killer.OnCheckMurderBeforeGuards(info)) return false;
                // IDoubleTrigger の役職の 1 回押しもキルでないので、ガードより先に振り分ける
                // (後で振り分けると、押した相手の守りの回数が減り、守護者が身代わりになる)
                doubleTriggerHandled = DoubleTrigger.OnCheckMurderAsKiller(info);
                if (doubleTriggerHandled && !info.DoKill) return false;
                if (!CheckGuards(info, out guardianGuarded))
                {
                    killer.OnCheckMurderDontKill(info);
                    return false;
                }
            }
            else doubleTriggerHandled = DoubleTrigger.OnCheckMurderAsKiller(info);
            // キラーのキルチェック処理実行 (IDoubleTrigger の役職は上で 1 回押しと 2 回押しを振り分けた)
            if (!doubleTriggerHandled && !killerMyselfInvoke)
            {
                killer.OnCheckMurderAsKiller(info);
            }
            if (killer.IsKiller && ResolveGuard(info, guardianGuarded))
            {
                killer.OnCheckMurderDontKill(info);
                return false;
            }
        }
        // キルボタンを持たない役職が能力で起こすキル (波動砲シェリフのビーム) も、相手の守りを通す
        else if (killerMyselfInvoke)
        {
            if (!CheckGuards(info, out guardianGuarded) || ResolveGuard(info, guardianGuarded)) return false;
        }
        if (ModeCatalog.IsCatchCat)
        {
            CatchCat.LeaderPlayer.OnCheckMurder(info);
            CatchCat.CatPlayer.OnCheckMurder(info);
        }

        //キル可能だった場合のみMurderPlayerに進む
        if (info.CanKill && info.DoKill)
        {
            CheckMurderInfos[appearanceKiller.PlayerId] = info;
            // キルを捨てた時 (会議の直後・連打・ガード) に見た目の役職の電文を出さないよう、通すと決めた後で送る。
            // 役職が起こす自滅に見せたキル (範囲のキルで同じフレームに何人も) では送らない (見る人ごとの電文が人数分重なる)
            if (!info.IsFakeSuicide) CheckMurderPatch.RevealVisualRoleBeforeMurder(appearanceKiller, appearanceTarget);
            if (!noBody)
            {
                TownOfHostL.Roles.Ghost.GhostNoiseSender.BeforeMurder(appearanceTarget);
                foreach (var before in BeforeMurderOthers)
                {
                    try { before(appearanceTarget); }
                    catch (Exception ex) { Logger.Exception(ex, "BeforeMurderOthers"); }
                }
            }
            bool killerIsViper = appearanceKiller.Is(RoleTypes.Viper);
            if (killerIsViper)
            {
                var capKiller = appearanceKiller;
                var capTarget = appearanceTarget;
                _ = new LateTask(() =>
                {
                    if (capKiller == null || capTarget == null) return;
                    // 待つ間に殺し手が死んだ・相手が別の手で死んだ・抜けた時は通さない。キルの判定は通したと返してあるので、
                    // 生きている殺し手の客には、キルの判定で止めた時と同じく失敗の返事を送る (送らないと客のキルの待ちが残りうる)
                    if (!capKiller.IsAlive() || capTarget.Data == null || capTarget.Data.Disconnected || !capTarget.IsAlive())
                    {
                        if (capKiller.IsAlive() && capTarget.Data != null) capKiller.RpcFailedMurderPlayer(capTarget);
                        return;
                    }
                    Kill.Send(capKiller, capTarget, dissolveBody: false, noBody: false);
                }, 0.2f, "ViperMurderDelay");
            }
            else
            {
                // 死体を残さないのは、頼まれた相手その人が死ぬ時だけ (役職の処理で見た目の相手が替わったら、替わった人には死体を残す)
                var withoutBody = noBody && appearanceTarget == attemptTarget;
                var dissolveBody = !withoutBody && attemptKiller.GetRoleClass() is IDissolvingKiller dissolver && dissolver.DissolvesBody(appearanceTarget);
                Kill.Send(appearanceKiller, appearanceTarget, dissolveBody, withoutBody);
            }
            return true;
        }
        else
        {
            if (!info.CanKill) Logger.Info($"{appearanceTarget.GetNameWithRole()}をキル出来ない。", "CheckMurder");
            if (!info.DoKill) Logger.Info($"{appearanceKiller.GetNameWithRole()}はキルしない。", "CheckMurder");
            return false;
        }
    }
    /// <summary>
    /// MurderPlayer実行後の各役職処理
    /// </summary>
    /// <param name="appearanceKiller">見た目上でキルを行うプレイヤー 可変</param>
    /// <param name="appearanceTarget">見た目上でキルされるプレイヤー 可変</param>
    public static void OnMurderPlayer(PlayerControl appearanceKiller, PlayerControl appearanceTarget)
    {
        if (CheckMurderInfos.TryGetValue(appearanceKiller.PlayerId, out var info))
        {
            CheckMurderInfos.Remove(appearanceKiller.PlayerId);
            // 積んだキルが死まで届かなかった時の残り。別の的の情報で役職の処理を回さない
            if (info.AppearanceTarget != appearanceTarget)
            {
                Logger.Info($"古い MurderInfo を捨てる: {info.AppearanceTarget?.PlayerId} ≠ {appearanceTarget?.PlayerId}", "OnMurderPlayer");
                info = null;
            }
        }
        if (info == null)
        {
            //CheckMurderを経由していない場合はappearanceで処理
            info = new MurderInfo(appearanceKiller, appearanceTarget, appearanceKiller, appearanceTarget);
        }

        (var attemptKiller, var attemptTarget) = info.AttemptTuple;

        Logger.Info($"Real Killer={attemptKiller.GetNameWithRole()}", "MurderPlayer");
        if (appearanceKiller != appearanceTarget) PhantomButton.OnKill(appearanceKiller);

        // 役職ごとの処理の例外で、下の死の記録 (SetDead) を飛ばさない。飛ぶと本編では死んでいるのに
        // 生存として数えられ、会議で全員の投票がそろわず、後追いや勝敗の判定も走らない
        //キラーの処理
        try { (attemptKiller.GetRoleClass() as IKiller)?.OnMurderPlayerAsKiller(info); }
        catch (Exception ex) { Logger.Exception(ex, "OnMurderPlayerAsKiller"); }

        try { attemptTarget.GetRoleClass()?.OnMurderPlayerAsTarget(info); }
        catch (Exception ex) { Logger.Exception(ex, "OnMurderPlayerAsTarget"); }

        foreach (var onMurderPlayer in OnMurderPlayerOthers.ToArray())
        {
            try { onMurderPlayer(info); }
            catch (Exception ex) { Logger.Exception(ex, "OnMurderPlayerOthers"); }
        }

        // 恋人・ジャニターの後追いは、下の SetDead の「誰かが死んだ」の知らせで動く

        if (!info.IsMeeting) TargetDeadArrow.UpdateDeadBody();
        VentEnterTask.TaskWinCountAllComplete(attemptTarget.PlayerId);

        var targetState = PlayerState.GetByPlayerId(attemptTarget.PlayerId);
        // 死の知らせの受け手が殺し手を読めるよう、死を確定する前に書く
        attemptTarget.SetRealKiller(attemptKiller, true);

        // 死因が書かれていなければ、キルの判定に渡された死因 (既定は Kill)。
        // ホストの死後のタスク免除は SetDead の中で行う (キル以外の死に方でも効かせるため)
        targetState?.SetDead(info.DeathReason, keepExisting: true);

        Utils.CountAlivePlayers(true);

        if (attemptKiller != attemptTarget && !info.IsMeeting) Modules.AddonRules.Fire("kill", attemptKiller, attemptTarget);
        Utils.TargetDies(info);
                
        if (!AmongUsClient.Instance.IsGameOver)
        {
            Utils.SyncAllSettings();
            Utils.NotifyRoles();
        }
    }
    /// <summary>
    /// その他視点からのMurderPlayer処理
    /// 初期化時にOnMurderPlayerOthers+=で登録
    /// </summary>
    public static HashSet<Action<MurderInfo>> OnMurderPlayerOthers = new();

    private static Action<PlayerControl>[] fixedUpdateBuffer = new Action<PlayerControl>[8];
    public static void OnFixedUpdate(PlayerControl player)
    {
        if (GameStates.IsInTask)
        {
            player.GetRoleClass()?.OnFixedUpdate(player);
            if (player.AmOwner) PortedRole.TickAll();
            RoomTaskAssign.OnFixedUpdate(player);
            //その他視点処理があれば実行
            // 1 つの例外で、残りと FixedUpdate の後ろ (通報の待ち・設定の定期送信など) を止めない
            // 回している途中の役職替えで新しい役職が登録を足すことがあるので、写しで回す (毎フレーム通るので写しの入れ物は使い回す)
            int n = OnFixedUpdateOthers.Count;
            if (n == 0) return;
            if (fixedUpdateBuffer.Length < n) fixedUpdateBuffer = new Action<PlayerControl>[n];
            OnFixedUpdateOthers.CopyTo(fixedUpdateBuffer);
            for (int i = 0; i < n; i++)
            {
                try { fixedUpdateBuffer[i](player); }
                catch (Exception ex) { Logger.Exception(ex, "OnFixedUpdateOthers"); }
            }
        }
    }
    /// <summary>
    /// タスクターンに常時呼ばれる関数
    /// 他役職への干渉用
    /// Host以外も呼ばれるので注意
    /// 初期化時にOnFixedUpdateOthers+=で登録
    /// </summary>
    public static HashSet<Action<PlayerControl>> OnFixedUpdateOthers = new();

    public static bool OnSabotage(PlayerControl player, SystemTypes systemType)
    {
        bool cancel = false;
        foreach (var roleClass in AllActiveRoles.Values.ToArray())
        {
            try
            {
                if (!roleClass.OnSabotage(player, systemType))
                {
                    cancel = true;
                }
            }
            catch (Exception ex) { Logger.Exception(ex, "OnSabotage"); }
        }
        return !cancel;
    }
    // ==初期化関連処理 ==
    // *Others を空にするので一番先に動かす (役職や属性が初期化で登録した物を後から消さない)
    [GameModuleInitializer(InitializePriority.VeryHigh)]
    public static void Initialize()
    {
        AllRolesInfo.Do(kvp => kvp.Value.IsEnable = kvp.Key.IsEnable());
        AllActiveRoles.Clear();
        ClearOthers();
        CoLog.Reset();
        GmAutoPossessTiming.Reset();
        GmAutoPossessPatch.ResetLatch();
    }
    /// <summary>役職や属性が登録した *Others と、キルの橋渡しを空にする。開始と終わりの両方で同じ物を消す</summary>
    private static void ClearOthers()
    {
        MarkOthers.Clear();
        LowerOthers.Clear();
        SuffixOthers.Clear();
        NameColorOthers.Clear();
        KillBlockersOthers.Clear();
        TaskExemptionsOthers.Clear();
        EveryoneNeedsSeenNamesOthers.Clear();
        KillGuardsOthers.Clear();
        OnPlayerDeadOthers.Clear();
        OnPlayerRevivedOthers.Clear();
        CheckMurderInfos.Clear();
        OnMurderPlayerOthers.Clear();
        OnFixedUpdateOthers.Clear();
        OnEnterVentOthers.Clear();
        GameEndCountAdjustersOthers.Clear();
        InstantWinsOthers.Clear();
        BeforeMurderOthers.Clear();
        GameEndByCountHoldersOthers.Clear();
        TaskWinBlockersOthers.Clear();
        RoleHoldings.ResetShared();
    }
    public static void CreateInstance()
    {
        // 1 人分の例外で残りの人の役職を作らずに開始ごと止めない
        foreach (var pc in Main.AllPlayerControls)
        {
            try { CreateInstance(pc.GetCustomRole(), pc); }
            catch (Exception ex) { Logger.Exception(ex, $"CreateInstance {pc?.PlayerId}"); }
        }
    }
    public static void CreateInstance(CustomRoles role, PlayerControl player)
    {
        if (AllRolesInfo.TryGetValue(role, out var roleInfo))
        {
            var roleClass = roleInfo.CreateInstance(player);
            roleClass.Add();
            if (Main.introDestroyed && GameStates.IsInGame && roleClass != null)
            {
                roleClass.OnAddedMidGame();
                if (roleClass is TownOfHostL.Roles.Core.Interfaces.IUsePetButton { UsesPet: true }) TownOfHostL.Modules.PetAbility.EnsurePet(player);
            }
            if (roleClass is TownOfHostL.Roles.Core.Interfaces.ISelfVoter selfVoter) selfVoter.AddSelfVoter(player);
            if (roleClass is TownOfHostL.Roles.Core.Interfaces.IRoomTasker roomTasker) roomTasker.AddRoomTaker(player.PlayerId);
        }
        // 属性の OnAdd は付けた時 (PlayerState.SetSubRole) に走っている。役職を替えるたびに走らせ直すと、
        // 使い切った属性 (ガーディングの守りなど) が戻る
        if (player.Data.Role.Role == RoleTypes.Shapeshifter)
        {
            Main.CheckShapeshift.TryAdd(player.PlayerId, false);
        }
    }
    public static void SubRoleAdd(byte playerId, CustomRoles subRole)
        => AddOnList.Get(subRole)?.OnAdd?.Invoke(playerId);
    public static HashSet<Func<PlayerControl, PlayerControl, bool, string>> MarkOthers = new();
    public static HashSet<Func<PlayerControl, PlayerControl, bool, bool, string>> LowerOthers = new();
    public static HashSet<Func<PlayerControl, PlayerControl, bool, string>> SuffixOthers = new();
    /// <summary>
    /// seer,seenが役職であるかに関わらず発動するMark
    /// 登録されたすべてを結合する。
    /// </summary>
    /// <param name="seer">見る側</param>
    /// <param name="seen">見られる側</param>
    /// <param name="isForMeeting">会議中フラグ</param>
    /// <returns>結合したMark</returns>
    public static string GetMarkOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        // 見る人 × 見られる人のぶん呼ばれる。登録が無ければ何も作らない
        if (MarkOthers.Count == 0) return "";
        var sb = new StringBuilder(100);
        foreach (var marker in MarkOthers)
        {
            sb.Append(marker(seer, seen, isForMeeting));
        }
        return sb.ToString();
    }
    /// <summary>
    /// seer,seenが役職であるかに関わらず発動するLowerText
    /// 登録されたすべてを結合する。
    /// </summary>
    /// <param name="seer">見る側</param>
    /// <param name="seen">見られる側</param>
    /// <param name="isForMeeting">会議中フラグ</param>
    /// <param name="isForHud">ModでHudとして表示する場合</param>
    /// <returns>結合したLowerText</returns>
    public static string GetLowerTextOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        if (LowerOthers.Count == 0) return "";
        var sb = new System.Text.StringBuilder(100);
        foreach (var lower in LowerOthers)
        {
            TownOfHostL.Core.NameParts.AppendLine(sb, lower(seer, seen, isForMeeting, isForHud));
        }
        return sb.ToString();
    }
    /// <summary>
    /// seer,seenが役職であるかに関わらず発動するSuffix
    /// 登録されたすべてを結合する。
    /// </summary>
    /// <param name="seer">見る側</param>
    /// <param name="seen">見られる側</param>
    /// <param name="isForMeeting">会議中フラグ</param>
    /// <returns>結合したSuffix</returns>
    public static string GetSuffixOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        if (SuffixOthers.Count == 0) return "";
        var sb = new StringBuilder(100);
        foreach (var suffix in SuffixOthers)
        {
            sb.Append(suffix(seer, seen, isForMeeting));
        }
        return sb.ToString();
    }
    /// <summary>
    /// seer,seenが役職であるかに関わらず、名前の色を上書きする (seer, seen, 今の色コード) → 新しい色コード。
    /// 色が無い時の色コードは空文字。登録の順にすべて通す。
    /// </summary>
    public static HashSet<Func<PlayerControl, PlayerControl, string, string>> NameColorOthers = new();
    /// <summary>
    /// 役職に関わらず、キルしようとした人が今キルできない状態か (killer → true でキルを取り消す)。
    /// ゴッドファーザーのロック・ペンギンの拉致など、その試合の役職が登録する
    /// </summary>
    public static HashSet<Func<PlayerControl, bool>> KillBlockersOthers = new();

    /// <summary>役職によって今キルできない状態か。例外は「止めない」として扱う</summary>
    private static bool IsKillBlocked(PlayerControl killer)
    {
        foreach (var isBlocked in KillBlockersOthers)
        {
            try { if (isBlocked(killer)) return true; }
            catch (Exception ex) { Logger.Exception(ex, "KillBlocker"); }
        }
        return false;
    }

    /// <summary>
    /// 相手の身代わり (分身) へのキルを通してよいか。本物のキルと同じく、キルできない状態・連打・初手のキルを止める
    /// (相手の守りや役職の反応は、身代わりなので見ない)
    /// </summary>
    public static bool AllowsDecoyKill(PlayerControl killer, PlayerControl target)
    {
        var info = new MurderInfo(killer, target, killer, target, false, 1, 0, CustomDeathReason.Kill);
        killer.ResetKillCooldown();
        return CheckMurderPatch.CheckForInvalidMurdering(info, false) && !IsKillBlocked(killer) && FirstTurnMeeting.AllowKill(info, CustomDeathReason.Kill);
    }
    /// <summary>
    /// 役職に関わらず、その人のタスクを免除するか (true で免除)。死後のタスク免除の設定など、その試合の役職が登録する
    /// </summary>
    public static HashSet<Func<NetworkedPlayerInfo, bool>> TaskExemptionsOthers = new();
    /// <summary>
    /// 見る人に関わらず、全員の他人の名前を組み直す状況か (true で組み直す)。呪い・停電中の変装など、その試合の役職が登録する。
    /// 同じ役職が何人いても 1 つになるよう、捕まえる物の無いラムダか static メソッドで登録する
    /// </summary>
    public static HashSet<Func<bool>> EveryoneNeedsSeenNamesOthers = new();
    /// <summary>
    /// 狙われた人の役職に関わらずキルを止めるガード (ガーディング属性・メディックの守り・背徳者の守りなど)。
    /// order の小さい順に見て、最初に true を返したガードでキルを止め、残りのガードと狙われた人の OnCheckMurderAsTarget は見ない。
    /// 今の order: ガーディング 100・メディック 200・背徳者 300
    /// </summary>
    private static readonly List<(int Order, Func<MurderInfo, bool> TryGuard)> KillGuardsOthers = new();
    /// <summary>キルのガードを登録する。同じデリゲートは 1 つにまとめるので、static メソッドで登録する</summary>
    public static void AddKillGuard(int order, Func<MurderInfo, bool> tryGuard)
    {
        if (KillGuardsOthers.Exists(g => g.TryGuard == tryGuard)) return;
        var index = KillGuardsOthers.FindIndex(g => g.Order > order);
        KillGuardsOthers.Insert(index < 0 ? KillGuardsOthers.Count : index, (order, tryGuard));
    }
    /// <summary>
    /// 誰かが死んだ時 (キル・追放・会議後の死・切断・役職の能力による死など、死に方によらず 1 人 1 回)。ホストだけで呼ぶ。
    /// 引数は死んだ人の PlayerId と死因。PlayerState.SetDead から呼ぶ
    /// </summary>
    public static HashSet<Action<byte, CustomDeathReason>> OnPlayerDeadOthers = new();
    /// <summary>
    /// 誰かが生き返った時 (Modules.Revive)。ホストだけで呼ぶ。OnPlayerDeadOthers で「一度きり」の旗を立てた側が戻すのに使う
    /// </summary>
    public static HashSet<Action<byte>> OnPlayerRevivedOthers = new();
    /// <summary>誰かがベントに入った時 (ホスト)。戻り値は今は使わない (追い出す時は登録した側で RpcBootFromVent を送る)</summary>
    public static HashSet<Func<PlayerPhysics, int, bool>> OnEnterVentOthers = new();
    /// <summary>
    /// 人数による終了判定で、陣営ごとの数を動かす (ジャッカルが全滅してもたまをジャッカル側に数える・死んだアサシンの会議待ちなど)。
    /// 同じ役職が何人いても 1 回だけ効くよう、static メソッドで登録する
    /// </summary>
    public static HashSet<Action<TownOfHostL.Core.Win.GameEndCounts>> GameEndCountAdjustersOthers = new();
    /// <summary>人数の判定より先に調べる、役職ごとの即時の勝ち。勝者を入れたら true を返す。捕まえる物の無いラムダか static メソッドで登録する</summary>
    public static HashSet<Func<TownOfHostL.Core.Win.GameEndCounts, bool>> InstantWinsOthers = new();
    /// <summary>死体の残るキルを送る直前 (ホスト)。死ぬ時の役職をノイズメーカーにして音を鳴らすなどに使う。捕まえる物の無いラムダか static メソッドで登録する</summary>
    public static HashSet<Action<PlayerControl>> BeforeMurderOthers = new();
    /// <summary>true の間は人数による終了判定をしない (アサシンがマーリンを当てている間など)。捕まえる物の無いラムダか static メソッドで登録する</summary>
    public static HashSet<Func<bool>> GameEndByCountHoldersOthers = new();
    /// <summary>true の間はタスクでの勝利をしない (化け狐の設定など)。捕まえる物の無いラムダか static メソッドで登録する</summary>
    public static HashSet<Func<bool>> TaskWinBlockersOthers = new();
    /// <summary>
    /// 投票で追放された人の後処理 (OnExileWrapUp の後の SetDead) の間だけ、その人の PlayerId。それ以外は byte.MaxValue。
    /// 追放を OnExileWrapUp で扱う役職が、知らせの側で同じ死を 2 度扱わないために見る (死因が Vote でも、全員追放や処刑は追放の後処理を通らない)
    /// </summary>
    public static byte ExileWrapUpPlayerId { get; private set; } = byte.MaxValue;
    public static void SetDeadByExile(byte playerId)
    {
        var state = PlayerState.GetByPlayerId(playerId);
        if (state == null) return;
        ExileWrapUpPlayerId = playerId;
        try { state.SetDead(CustomDeathReason.Vote, keepExisting: true); }
        finally { ExileWrapUpPlayerId = byte.MaxValue; }
    }
    public static void NotifyPlayerDead(byte playerId, CustomDeathReason reason)
    {
        foreach (var onDead in OnPlayerDeadOthers.ToArray())
        {
            try { onDead(playerId, reason); }
            catch (Exception ex) { Logger.Exception(ex, "OnPlayerDeadOthers"); }
        }
        if (!GameStates.IsInGame || Utils.GetPlayerById(playerId) is not PlayerControl player) return;
        var killer = PlayerState.GetByPlayerId(playerId)?.RealKiller;
        Modules.AddonRules.Fire("death", player, killer is { } k && k.Item1 != DateTime.MinValue && k.Item2 != playerId ? Utils.GetPlayerById(k.Item2) : null);
        foreach (var role in AllActiveRoles.Values.ToArray())
        {
            try { role.OnPlayerDead(player); }
            catch (Exception ex) { Logger.Exception(ex, "OnPlayerDead"); }
        }
    }
    /// <summary>試合中に誰かが部屋から抜けた時 (ホストのみ)。全員の役職の OnPlayerLeft を呼ぶ</summary>
    public static void NotifyPlayerLeft(byte playerId)
    {
        foreach (var role in AllActiveRoles.Values.ToArray())
        {
            try { role.OnPlayerLeft(playerId); }
            catch (Exception ex) { Logger.Exception(ex, "OnPlayerLeft"); }
        }
    }
    public static void NotifyPlayerRevived(byte playerId)
    {
        if (OnPlayerRevivedOthers.Count == 0) return;
        foreach (var onRevived in OnPlayerRevivedOthers.ToArray())
        {
            try { onRevived(playerId); }
            catch (Exception ex) { Logger.Exception(ex, "OnPlayerRevivedOthers"); }
        }
    }
    /// <summary>
    /// 相手側の守りの段 (殺し手の役職に依らない)。役職に関わらない守り (ガーディング・メディック・背徳者など)、
    /// なければ相手の役職のキルチェック、そのあと守護者。相手の役職がキルを止めた時は false。
    /// 守りの力は <see cref="MurderInfo.GuardPower"/> に積まれ、決着は <see cref="ResolveGuard"/> で付ける
    /// </summary>
    internal static bool CheckGuards(MurderInfo info, out bool guardianGuarded)
    {
        guardianGuarded = false;
        var attemptTarget = info.AttemptTarget;
        if (TryKillGuards(info)) { }
        else if (attemptTarget.GetRoleClass() is RoleBase targetRole && info.DontRoleAbility is not true)
        {
            if (!targetRole.OnCheckMurderAsTarget(info)) return false;
        }
        // 相手の役職がもう自分でキルを止めた時 (追跡者の守りなど) は、守護者を身代わりにしない
        if (info.CanKill && info.KillPower > info.GuardPower && TownOfHostL.Roles.Crewmate.Guardian.FindGuardianFor(attemptTarget.PlayerId) != null)
        {
            info.GuardPower = 1;
            guardianGuarded = true;
        }
        return true;
    }
    /// <summary>
    /// キルの力が守りの力以下なら、守られた見せ方をしてキルを止める (止めた時は true)。守護者が守ったなら守護者が身代わりになる
    /// </summary>
    internal static bool ResolveGuard(MurderInfo info, bool guardianGuarded)
    {
        if (!info.CheckHasGuard()) return false;
        var (attemptKiller, attemptTarget) = info.AttemptTuple;
        info.IsGuard = true;
        info.CanKill = false;
        HamoAddOns.Surrender.OnGuarded(attemptKiller, attemptTarget);
        if (guardianGuarded)
        {
            var guardian = TownOfHostL.Roles.Crewmate.Guardian.FindGuardianFor(attemptTarget.PlayerId);
            guardian?.Sacrifice(attemptTarget);
            Utils.AddGameLog("Guardian", attemptTarget.ColoredName() + ":  " + string.Format(Translator.GetString("GuardMaster.Guard"), attemptKiller.ColoredName()));
        }
        attemptKiller.RpcProtectedMurderPlayer(attemptTarget);
        // 守られた人の画面にだけ、盾のドット絵を出す (守られたことは本編の演出でもキルした人にしか見えないので、守られた人に知らせる)
        if (Options.GuardShieldArt.GetBool()) TownOfHostL.Core.RoleFx.Shield(attemptTarget.transform.position, attemptTarget.PlayerId);
        Utils.NotifyRoles();
        return true;
    }
    private static bool TryKillGuards(MurderInfo info)
    {
        foreach (var (_, tryGuard) in KillGuardsOthers)
        {
            bool guarded;
            try { guarded = tryGuard(info); }
            catch (Exception ex) { Logger.Exception(ex, "KillGuard"); guarded = false; }
            if (guarded) return true;
        }
        return false;
    }
    public static string ApplyNameColorOthers(PlayerControl seer, PlayerControl seen, string colorCode)
    {
        foreach (var overrideColor in NameColorOthers)
            colorCode = overrideColor(seer, seen, colorCode);
        return colorCode;
    }
    /// <summary>
    /// オブジェクトの破棄
    /// </summary>
    public static void Dispose()
    {
        Logger.Info($"Dispose ActiveRoles", "CustomRoleManager");
        ClearOthers();

        AllActiveRoles.Values.ToArray().Do(roleClass => roleClass.Dispose());
    }
}
public class MurderInfo
{
    /// <summary>実際にキルを行ったプレイヤー 不変</summary>
    public PlayerControl AttemptKiller { get; }
    /// <summary>Killerが実際にキルを行おうとしたプレイヤー 不変</summary>
    public PlayerControl AttemptTarget { get; }
    /// <summary>見た目上でキルを行うプレイヤー 可変</summary>
    public PlayerControl AppearanceKiller { get; set; }
    /// <summary>見た目上でキルされるプレイヤー 可変</summary>
    public PlayerControl AppearanceTarget { get; set; }

    /// <summary>
    /// targetがキル出来るか
    /// </summary>
    public bool CanKill = true;
    /// <summary>
    /// Killerが実際にキルするか
    /// </summary>
    public bool DoKill = true;
    /// <summary>
    ///転落死など事故の場合(キラー不在)
    /// </summary>
    public bool IsAccident = false;

    // 分解用 (killer, target) = info.AttemptTuple; のような記述でkillerとtargetをまとめて取り出せる
    public (PlayerControl killer, PlayerControl target) AttemptTuple => (AttemptKiller, AttemptTarget);
    public (PlayerControl killer, PlayerControl target) AppearanceTuple => (AppearanceKiller, AppearanceTarget);
    /// <summary>
    /// 本来の自殺
    /// </summary>
    public bool IsSuicide => AttemptKiller.PlayerId == AttemptTarget.PlayerId;
    /// <summary>
    /// 遠距離キル代わりの疑似自殺
    /// </summary>
    public bool IsFakeSuicide => AppearanceKiller.PlayerId == AppearanceTarget.PlayerId;
    /// <summary>
    ///会議中キルの場合
    /// </summary>
    public bool IsMeeting => GameStates.IsMeeting;
    public bool IsGuard = false;
    public int KillPower = 1;
    public int GuardPower = 0;
    public bool? DontRoleAbility = false;
    public UnityEngine.Vector2 killerpos;
    public CustomDeathReason DeathReason;
    public bool CheckHasGuard() => KillPower <= GuardPower;
    public bool IsCanKilling => !CheckHasGuard() && !IsSuicide && !IsFakeSuicide && DoKill && CanKill && !IsAccident;
    public MurderInfo(PlayerControl attemptKiller, PlayerControl attemptTarget, PlayerControl appearanceKiller, PlayerControl appearancetarget, bool? DontRoleAbility = false, int Killpower = 1, int guardpower = 0, CustomDeathReason deathReason = CustomDeathReason.Kill)
    {
        AttemptKiller = attemptKiller;
        AttemptTarget = attemptTarget;
        AppearanceKiller = appearanceKiller;
        AppearanceTarget = appearancetarget;
        this.DontRoleAbility = DontRoleAbility;
        killerpos = appearanceKiller.transform.position;
        KillPower = Killpower;
        GuardPower = guardpower;
        DeathReason = deathReason;
    }
}

public enum CustomRoles
{
    NotAssigned = -1,

    Crewmate = 0,
    //Impostor(Vanilla)
    Impostor,
    Shapeshifter,
    Phantom,
    Viper,
    NormalImpostor,
    NormalShapeshifter,
    NormalPhantom,
    NormalViper,
    CustomImpostor, EvilWatcher,
    BountyHunter,
    FireWorks,
    Mafia,
    SerialKiller,
    ShapeMaster,
    Sniper,
    Vampire,
    Witch,
    Warlock,
    Mare,
    Penguin,
    Puppeteer,
    TimeThief,
    EvilTracker,
    Stealth,
    NekoKabocha,
    Insider, EvilNekomata, AntiAdminer, CursedWolf, Ambitioner, Scavenger, EvilDiviner, Telepathisters,
    ShapeKiller, StrayWolf, EvilIgnition, Escalationer, BestieWolf,
    EvilGuesser,
    SelfBomber, Charger,
    Chaser,
    CharismaStar,
    EvilHacker, Telekinetic, Jack,
    Madmate,
    MadGuardian,
    MadSnitch,
    MadSheriff, MadDictator, MadNimrod, MadScientist,
    MadJester, MadGuesser, MadConnecter,
    MadProxy, jO,
    SKMadmate,
    //Crewmate(Vanilla)
    Engineer,
    GuardianAngel,
    Scientist,
    Tracker,
    Noisemaker,
    Detective,
    Judge,
    NormalEngineer,
    NormalScientist,
    NormalTracker,
    NormalNoisemaker,
    NormalDetective,
    NormalJudge,
    CustomCrewmate, NiceWatcher,
    Bait,
    Lighter,
    Mayor,
    SabotageMaster,
    Sheriff,
    Snitch,
    SpeedBooster,
    Trapper,
    Dictator,
    Doctor,
    Seer,
    TimeManager,
    Bakery, TaskManager, SillySheriff,
    Hunter, Nekomata, Chairman,
    Express, SeeingOff, Rainbow, Sympathizer, Blinder,
    FortuneTeller,
    Psychic,
    Nimrod, Detector, LoyalDoggy,
    Rabbit, VentManager,
    NiceGuesser, Elder, Lantern,
    Arsonist,
    Egoist,
    Jester,
    Opportunist,
    SchrodingerCat,
    SchrodingerCatKiller,
    Terrorist,
    Executioner,
    Jackal, JSidekick, JClient, AntiComplete,
    Workaholic,
    DarkHide, LoveCutter, PlatonicLover,
    Lawyer,
    Pursuer, Totocalcio,
    God,
    Ogre,
    Pirate,
    Gang, ChainShifter,

    // TownOfHost-hamo から移植
    Evilgambler, Samurai, HadouHo, Pusher, HateKiller, Framer, Surrogate, Maestro, TimeSleeper, Bomber,
    EvilLinker, Tairou, EvilBlender, Ballooner, AntiReporter, EvilAddoer, SlaveDriver, Assassin, EvilCommander,
    Magician, Evolver, Destroyer, Nova, Reloader, Whiteshark, Limiter,
    MadMagic, MadKaiser, MadAvenger, MadWorker, MadChanger,
    Sage, MeetingSheriff, Balancer, VillageChief, NiceHacker, Guardian, Walkure, King, Repeater, NiceWorkaholic,
    SheriffHadouHo, Analyzer, UltraStar, NiceAddoer, Merlin, Fanatic, Pukupuku,
    Spelunker, Tuna, Vulture, PavlovDog, PavlovOwner, PavlovDogImprint, JackalHadouHo, Tama, Onmyoji, Shikigami,
    Freeter, AntiHero, StandMaster, Stand, Zombie, JackalWolf, Eater, Spectre, SpectreFollower, SpectreImmoralist, PlagueDoctor, Muter, EvilBusker, Busker, JackalBusker,

    Dracula, SilentKiller, Stray, Hero, Sinner, Mourner, OverKiller, HomeSecurityGuard,
    TheFirstLittlePig, TheSecondLittlePig, TheThirdLittlePig,

    Berserker, Confiner, Kamikakushi, Dollmaster, Pacemaker, Truant, Gemini,
    Ghoul, EvilChainer, Ruiner, ParentWolf, ChildWolf, Sacrificer, TimeBomber,
    MadCorrode, MadCharisma, MadMayor, MadDevote, PresentThief,
    Antithesis, Melos, Yandere, Depraver, ShiftApprove, KillMe,
    LighthouseKeeper, Gambler, Drifter,
    Stargazer, Archivist, Thief, MadBanana, PoisonTaster,
    Signaler, GoPlayer, RunningMate, Stamper, Waymarker, StrayCat, Notary, Witness,
    NiceHypnotist, MadHypnotist, MovieDirector,
    MadContractor, TreasureHunter, Pacifist, NgWorder,

    // TownOfHost-hamo から戻した役職
    Null, RaccoonParent, RaccoonChild,
    DoubleKiller, Rocket, EvilMoving, Teleporter, Minimalist, Conjurer, Swooper, Spider,
    TeleportKiller, Notifier, Decrescendo, Curser, Alien, AlienHijack, SpeedStar, EvilTeller,
    ProgressKiller, Mole, Jumper, EarnestWolf, Amnesiac, Camouflager, ConnectSaver, EvilSatellite,
    ProBowler, EvilMaker, Eraser, QuickKiller, BorderKiller, Archer, UnFortuner,
    MassMurder, EvilStandMaster, BeginnerImpostor, Experiencer, Professional, VillainWolf,
    BlackVisioner, StepBomber, Infect, Survivor, HydeImp, Administer, ArchVillain,
    LonelyWolf, Clockworker, Abductor, Bloodlust, EvilButtoner, Slugger, Cleaner, Gimlet,
    BlackCat, BlackSanta, MadTeller, MadBait, MadReduced, MadTracker, MadSuicide, MadBetrayer,
    Nue, MadHacker, MadWare, MadPsycho, Hyde, MadCount, BlackMadMate, MadKind,
    MadScream, MadParasite, Infected, MadInvisible, MadSender, Santa, NiceTrapper, Moving,
    NiceTeleporter, MagicalGirl, SuspiciousTeller, NiceNekomata, Gasp, VentMaster,
    ToiletFan, TaskStar, PonkotuTeller, GuardMaster, ShrineMaiden, Comebacker, WhiteHacker, WolfBoy,
    InSender, Staff, Efficient, NiceLogger, NiceEraser, Android, AmateurTeller,
    Cakeshop, Snowman, Stolener, VentOpener, VentHunter, Walker, CandleLighter, Inspector,
    Fortuner, AllArounder, Observer, Satellite, Medium, NiceLinker, Apprentice,
    Milkman, Jailer, BoostLighter, Jizo, Jekyll, JekyllandHyde, Arcana,
    President, Locksmith, Coroner, Typewriter, Astel,
    LegendStar, Nautilus, Resulter, Corexis, Tomorrow, Reversal, Messenger, Fugitive,
    MemoryRestorer, Sender, Cupid, Autocrat, Suicider, Duelist, Remotekiller,
    Chef, JackalMafia, CountKiller, GrimReaper, Madonna, Jackaldoll, Monochromer, DoppelGanger,
    MassMedia, Chameleon, Banker, BakeCat, Emptiness, JackalAlien, CurseMaker, PhantomThief,
    Fox, Turncoat, SantaClaus, Missioneer, Strawdoll, SwitchSheriff, Fool, Chatter, BatGirl,
    Scratcher, Mermaid, Amateras, Ruler,
    Romeo, Juliet, FakeJester, Pharaoh, DarkSheriff, Monika, LoversBreaker,
    Connector, Sleeper, Daoshi, HathorSekhmet, Mario, Obolus, Flatfish, Lupin,
    Parity, Informant, LifeSaver, Driver, Braid, Vega,
    Altair, Abuser, Victim, Trauma, Surmount, Catalyst, Conductor,

    // TOH-K・TOH-Pko に居て、L に無かった役職
    NoisePsychic, Shyboy, Gatekeeper, Sentry, Sweetgifter, Juggler, Predator, Siren, SmokeMaker, Soulbinder,
    SoulSlave, PokerFace, Betrayer, Dancer, Decolor, Frust, Huntman, DollBetrayer, Moira, Vanity, MadPukupuku,

    GM, JackOLantern,

    // ほかの人が作った役職パックの役職に配る番号 (Modules/ExtraPacks.cs)。番号と役職の組は bot が決め、一度配った番号は使い回さない。
    // 配った DLL の中に番号がそのまま入るので、上に役職を足しても動かないよう 690 から始める
    Extra001 = 690, Extra002, Extra003, Extra004, Extra005, Extra006, Extra007, Extra008, Extra009, Extra010,
    Extra011, Extra012, Extra013, Extra014, Extra015, Extra016, Extra017, Extra018, Extra019, Extra020,
    Extra021, Extra022, Extra023, Extra024, Extra025, Extra026, Extra027, Extra028, Extra029, Extra030,
    Extra031, Extra032, Extra033, Extra034, Extra035, Extra036, Extra037, Extra038, Extra039, Extra040,
    Extra041, Extra042, Extra043, Extra044, Extra045, Extra046, Extra047, Extra048, Extra049, Extra050,
    Extra051, Extra052, Extra053, Extra054, Extra055, Extra056, Extra057, Extra058, Extra059, Extra060,
    Extra061, Extra062, Extra063, Extra064, Extra065, Extra066, Extra067, Extra068, Extra069, Extra070,
    Extra071, Extra072, Extra073, Extra074, Extra075, Extra076, Extra077, Extra078, Extra079, Extra080,
    Extra081, Extra082, Extra083, Extra084, Extra085, Extra086, Extra087, Extra088, Extra089, Extra090,
    Extra091, Extra092, Extra093, Extra094, Extra095, Extra096, Extra097, Extra098, Extra099, Extra100,
    Extra101, Extra102, Extra103, Extra104, Extra105, Extra106, Extra107, Extra108, Extra109, Extra110,
    Extra111, Extra112, Extra113, Extra114, Extra115, Extra116, Extra117, Extra118, Extra119, Extra120,
    Extra121, Extra122, Extra123, Extra124, Extra125, Extra126, Extra127, Extra128, Extra129, Extra130,
    Extra131, Extra132, Extra133, Extra134, Extra135, Extra136, Extra137, Extra138, Extra139, Extra140,
    Extra141, Extra142, Extra143, Extra144, Extra145, Extra146, Extra147, Extra148, Extra149, Extra150,
    Extra151, Extra152, Extra153, Extra154, Extra155, Extra156, Extra157, Extra158, Extra159, Extra160,
    Extra161, Extra162, Extra163, Extra164, Extra165, Extra166, Extra167, Extra168, Extra169, Extra170,
    Extra171, Extra172, Extra173, Extra174, Extra175, Extra176, Extra177, Extra178, Extra179, Extra180,
    Extra181, Extra182, Extra183, Extra184, Extra185, Extra186, Extra187, Extra188, Extra189, Extra190,
    Extra191, Extra192, Extra193, Extra194, Extra195, Extra196, Extra197, Extra198, Extra199, Extra200,
    MaxMain,
    /************/

    ONStart = 900,

    MaxON,

    HamoModeStart = 920,
    TaskPlayerB,
    MaxHamoMode,
    /************/

    CCStart = 980,
    CCRedLeader,
    CCBlueLeader,
    CCYellowLeader,
    CCNoCat,
    CCRedCat,
    CCBlueCat,
    CCYellowCat,

    MaxCC,
    /************/

    HASStart = 990,
    HASFox,
    HASTroll,
    HASPortalMaker,
    HASMimic,

    MaxHAS,
    /************/

    StartAddon = 1000,
    LastImpostor,
    CompleteCrew,
    Lovers,
    Workhorse,

    AddWatch,
    AddLight,
    AddSeer,
    Autopsy,
    VIP,
    Revenger,
    Management,
    Sending,
    TieBreaker,
    Loyalty,
    PlusVote,
    Guarding,
    AddBait,
    Refusing,
    Revealer,

    Sunglasses,
    Clumsy,
    InfoPoor,
    NonReport,

    Archenemy, ChainShifterAddon,
    Guesser,
    Locker,
    MechanicalDeafness,
    Bipolar,
    Suspect,
    MagicBarrier,
    Exposure,
    Minimum,
    Mistletoe,
    BountyGuesser,
    MadonnaLovers,
    CupidLovers,
    Jiangshi,
    Arsene,

    // 幽霊役職 (Roles/Ghost)
    Ghostbuttoner,
    GhostNoiseSender,
    GhostReseter,
    GhostRumour,
    GhostFloodlight,
    GhostSaboteur,
    GhostGuardianAngel,
    GhostInfluencer,
    AsistingAngel,
    DemonicTracker,
    DemonicCrusher,
    DemonicVenter,
    DemonicSupporter,

    // hamo の属性 (Roles/AddOns/Hamo)
    OneWolf, SlowStarter,
    Symbol, LastCrewmate, Inheritance, Murder, BetrayGuesser,
    LastNeutral, Amanojaku, Faction, Twins, Triplets,
    RedLovers, YellowLovers, BlueLovers, GreenLovers, WhiteLovers, PurpleLovers, OneLove,
    Speeding, Opener, Moon, Powerful, MagicHand, Serial, BerserkerAddon, Absorb, ToughGuy, Damudo, AntiTeleporter, Connecting, Comorbidity, Stack,
    Amnesia, Notvoter, Elector, Securer, Sealer, Slacker, Water, Transparent, Reporting, SilverBuzzer, News, Notice, Surrender, Stamina, Jumbo, Surviving,
    Medicalrecord, Border,

    MaxAddon,

    DummyNext = 10000,
}
public enum CustomRoleTypes
{
    Impostor,
    Madmate,
    Crewmate,
    Neutral,
    Unit
}
public enum HasTask
{
    True,
    False,
    ForRecompute
}