using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

using AmongUs.GameOptions;
using TownOfHostL.Attributes;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Impostor;
using TownOfHostL.Roles.Neutral;
using TownOfHostL.Roles.Core;

using TownOfHostL.Core.Modes;
using TownOfHostL.Core.Win;

namespace TownOfHostL;

public static partial class AntiBlackout
{
    public static bool OverrideExiledPlayer
        => Options.NoGameEndByCount.GetBool()
        || Jackal.RoleInfo.IsEnable
        || ModeCatalog.IsCatchCat;

    public static bool IsCached { get; private set; } = false;
    private static Dictionary<byte, (bool isDead, bool Disconnected)> isDeadCache = new();
    private readonly static LogHandler logger = Logger.Handler("AntiBlackout");

    private static RecognizeType recognizeType = RecognizeType.Impostor;
    public static int ExiledPlayerId = -1;

    public static void SetIsDead(bool doSend = true, [CallerMemberName] string callerMethodName = "")
    {
        GavelAbility.RestoreAll();
        SetRoleChange(fillCrew: true);

        logger.Info($"SetIsDead is called from {callerMethodName}");
        if (IsCached)
        {
            logger.Info("再度SetIsDeadを実行する前に、RestoreIsDeadを実行してください。");
            return;
        }
        isDeadCache.Clear();
        foreach (var info in GameData.Instance.AllPlayers)
        {
            if (info == null) continue;
            isDeadCache[info.PlayerId] = (info.IsDead, info.Disconnected);
            if (info.Disconnected) continue;
            info.IsDead = false;
        }
        IsCached = true;
        if (doSend) SendGameData();
    }
    private enum RecognizeType
    {
        Impostor,
        LoneImpostor,
        Jackal,
        // 上のどれも生きていない時の残りのキル陣営 (パブロフ・スタンド・イーターなど)。
        // 本編の客の画面で生存インポスターが 0 人になると、追放の演出の締めでクルーの勝ちとみなして暗転する
        OtherKiller,
    }
    private static bool IsRecognizeType(PlayerControl pc, RecognizeType type)
    {
        if (pc == null) return false;
        var customRole = pc.GetCustomRole();
        var countType = PlayerState.GetByPlayerId(pc.PlayerId).CountType;
        Logger.Info($"RecognizeType {pc?.name}, {countType.Key()}, {customRole.Key()}({(customRole.GetRoleInfo()?.CountType)?.Key()})", "AntiBlackout");
        return type switch
        {
            RecognizeType.Impostor => countType == CountTypes.Impostor && !pc.IsLoneImpostor(),
            RecognizeType.LoneImpostor => countType == CountTypes.Impostor && pc.IsLoneImpostor(),
            RecognizeType.Jackal => countType == CountTypes.Jackal,
            RecognizeType.OtherKiller => GameEndCounts.IsKillerSide(countType),
            _ => false,
        };
    }

    private static bool SeesOtherKiller(PlayerControl seer, List<PlayerControl> dummies, bool fillCrew)
    {
        foreach (var target in Main.AllAlivePlayerControls)
        {
            if (target.PlayerId == ExiledPlayerId || dummies.Contains(target)) continue;
            if (RoleView.IsKillerRole(ViewAtCheck(target, seer, fillCrew))) return true;
        }
        return false;
    }

    private static RoleTypes ViewAtCheck(PlayerControl target, PlayerControl seer, bool fillCrew)
    {
        if (fillCrew && target.IsAlive()
            && (target.PlayerId == seer.PlayerId || target.GetCustomRole().GetRoleInfo()?.IsDesyncImpostor == true)
            && !IsPendingDummy(target, seer.GetClientId()))
            return RoleView.Living(target, seer);
        return RoleView.Screen(target, seer);
    }

    // 謝辞: 死者を見た目だけ生き返らせて頭数をそろえる方法は Endless Host Roles (Gurge44, GPL-3.0) に倣った。
    private static readonly Dictionary<int, List<PlayerControl>> filledCrew = new();
    private static readonly List<(PlayerControl seer, int crew, bool killer)> fillers = new();

    public static void SendFillers()
    {
#if DEBUG
        if (Modules.Net.BlackoutWatch.MakeBlack) { fillers.Clear(); return; }
#endif
        foreach (var (seer, crew, killer) in fillers) Modules.Net.HeadcountFiller.Add(seer, crew, killer);
        fillers.Clear();
    }
    private static readonly Dictionary<byte, (bool isDead, bool Disconnected)> deferredDead = new();
    private static readonly Dictionary<int, (PlayerControl seer, List<PlayerControl> dummies)> desyncDummies = new();

    // 会議の締めで身代わりなどを送ってから、追放の演出の後でそれを戻すまでの間 (この間に客の画面の役職を送り直すと暗転しうる)
    private static bool revertPending;
    public static bool IsRevertPending => revertPending;

    // 追放者を伏せて票を締めた時の追放者。客の画面では追放の締めまで (GameData が届くまで) 生きているので、
    // キル役なら本人・仲間・Impostor と送られた画面で生存インポスターに数えられ、追放の締めで暗転しうる。
    // 戻しまでの間は全員の画面で生きたクルーに見せ、死も戻しの後で送る (追放者がキル役かどうかで判定が変わらないようにする)
    private static int hiddenExiledId = -1;

    private static readonly HashSet<byte> murderKillers = new();
    private const float MurderRoleChangeDelay = 0.5f;
    // ビームで続けて倒している間に待つ上限。会議が呼ばれた時は、これを待たずに送る
    private const float MurderRoleChangeMaxHold = 6f;
    private const float MurderRoleChangeCheck = 0.1f;
    private static float murderRoleChangeAt = -1f;
    private static float murderFirstAt;
    private static bool murderHeld;

    // 客ごとに 1 本ずつ出るので、大人数の部屋で 1 人倒すたびに送ると公式サーバーの送りすぎに寄る。
    // ビームが続けて倒す間は最後の 1 人の後へまとめる (中身は送る時の生死から作るので、途中の分は最後の 1 回に含まれる)
    public static void SetRoleChangeAfterMurder(PlayerControl killer)
    {
        var now = UnityEngine.Time.realtimeSinceStartup;
        bool queued = murderRoleChangeAt >= 0f && now < murderRoleChangeAt + MurderRoleChangeDelay;
        if (!queued)
        {
            murderKillers.Clear();
            murderFirstAt = now;
            murderHeld = false;
        }
        if (killer != null) murderKillers.Add(killer.PlayerId);
        if (BeamHits.MoreToCome) murderHeld = true;
        float due = now + (BeamHits.MoreToCome ? BeamHits.Interval : 0f) + MurderRoleChangeDelay;
        if (queued)
        {
            if (murderHeld) murderRoleChangeAt = Math.Max(murderRoleChangeAt, Math.Min(due, murderFirstAt + MurderRoleChangeMaxHold));
            return;
        }
        murderRoleChangeAt = due;
        _ = new LateTask(SendMurderRoleChange, MurderRoleChangeDelay, "PostMurderSetRoleChange");
    }

    private static void SendMurderRoleChange()
    {
        if (murderHeld && !GameStates.CalledMeeting && UnityEngine.Time.realtimeSinceStartup < murderRoleChangeAt)
        {
            _ = new LateTask(SendMurderRoleChange, MurderRoleChangeCheck, "");
            return;
        }
        murderRoleChangeAt = -1f;
        murderHeld = false;
        var killers = new HashSet<byte>(murderKillers);
        murderKillers.Clear();
        SetRoleChange(killerIds: killers);
    }

    public static void SetRoleChange(PlayerControl killer = null, bool fillCrew = false, ICollection<byte> killerIds = null)
    {
        if (killerIds == null && killer != null) killerIds = new[] { killer.PlayerId };
        if (CustomWinnerHolder.WinnerTeam != CustomWinner.Default) return;
        if (fillCrew) GavelAbility.RestoreAll();
        if (fillCrew) revertPending = true;

        RecognizeType remaining = RecognizeType.Impostor;
        List<PlayerControl> list = new();
        foreach (RecognizeType type in Enum.GetValues(typeof(RecognizeType)))
        {
            remaining = type;
            list = Main.AllAlivePlayerControls.Where(pc => pc.PlayerId != ExiledPlayerId && IsRecognizeType(pc, type)).ToList();
            Logger.Info($"CheckRoleCount type: {remaining}, count: {list.Count}, exiled: {ExiledPlayerId}", "AntiBlackout");
            if (list.Count > 0) break;
        }

        recognizeType = remaining;

        Logger.Info($"SetDummyImpostor type: {recognizeType}, count:{list.Count}", "AntiBlackout");
        var deadPlayers = Main.AllDeadPlayerControls.Where(x => x.Data != null && !x.Data.Disconnected).ToList();
        PlayerControl hiddenExiled = null;
        if (fillCrew)
        {
            hiddenExiledId = -1;
            if (OverrideExiledPlayer && ExiledPlayerId >= 0)
            {
                var ex = Utils.GetPlayerById((byte)ExiledPlayerId);
                if (ex != null && ex.IsAlive() && !ex.Data.Disconnected)
                {
                    hiddenExiled = ex;
                    hiddenExiledId = ex.PlayerId;
                }
            }
        }
        var exiledForFill = fillCrew ? GetExiledForFill(list) : null;

        foreach (var pc in Main.AllPlayerControls.Where(x => x.Data != null && !x.Data.Disconnected))
        {
            if (pc.PlayerId == PlayerControl.LocalPlayer.PlayerId) continue;
            // デシンクの人は、自分の画面で自分がキル役なら生存インポスターが自分で足りるので送らない。
            // キルを持つ前の役職 (ワルキューレなど) は自分をクルーに見せ、他人はキルの対象に見せるので、
            // その画面には生存インポスターがいない。追放の演出の締めでクルーの勝ちとみなして暗転する (2026-11-10 実機で確認)
            bool desync = RoleView.IsDesync(pc);
            bool selfKiller = pc.IsAlive() && !(hiddenExiled != null && pc.PlayerId == hiddenExiled.PlayerId) && desync && RoleView.IsKillerRole(ViewAtCheck(pc, pc, fillCrew));
            // 身代わりのインポスターの外に、生きたキル役が既に見えている画面 (役職の能力でキル役になった本人・その仲間) には身代わりを足さない。
            // 足すとその画面の生存インポスターが増え、追放の演出の締めで試合が終わったとみなして暗転する (2026-11-09 実機で確認)。
            // 死者を幽霊のクルーにする分は送る (会議中は全員を生きているとして送るので、死んだキル役の ImpostorGhost も生存インポスターに数えられる)
            var dummies = list;
            bool noDummies = selfKiller || SeesOtherKiller(pc, dummies, fillCrew);
            // キル陣営が 1 人も生きていない (試合を終わらせない設定・追加の勝利条件などで続く時)。生きたキル役が 0 人の画面は必ず暗転するので、
            // 誰か 1 人を演出の間だけインポスターに見せる
            if (fillCrew && !noDummies && dummies.Count == 0)
                dummies = Main.AllAlivePlayerControls.Where(x => x.PlayerId != ExiledPlayerId && x.PlayerId != pc.PlayerId).Take(1).ToList();

            var clientId = pc.GetClientId();
            if (clientId == -1) continue;
            var isKiller = killerIds != null && killerIds.Contains(pc.PlayerId);
            var sender = CustomRpcSender.Create("AntiBlackout.SetRoleChange", Hazel.SendOption.Reliable);
            sender.StartMessage(clientId);
            var count = 0;

            bool skipSelf = dummies.Count > 1 && dummies.Contains(pc) && !RoleView.IsKillerRole(ViewAtCheck(pc, pc, fillCrew));
            int lacking = 0;
            var demoted = new HashSet<byte>();
            if (fillCrew && !noDummies)
            {
                lacking = dummies.Count + 1 - Main.AllAlivePlayerControls.Count(x => x.PlayerId != ExiledPlayerId && !dummies.Contains(x));
                int supply = deadPlayers.Count + (exiledForFill != null ? 1 : 0);
                foreach (var extra in dummies)
                {
                    if (lacking <= supply || dummies.Count - demoted.Count <= (skipSelf ? 2 : 1)) break;
                    if (extra.PlayerId == pc.PlayerId) continue;
                    demoted.Add(extra.PlayerId);
                    lacking -= 2;
                }
            }
            foreach (var dummy in dummies)
            {
                if (noDummies) break;
                if (demoted.Contains(dummy.PlayerId))
                {
                    sender.WriteSetRole(dummy, pc, RoleTypes.Crewmate, transient: true);
                    count++;
                    if (!desyncDummies.TryGetValue(clientId, out var plain)) desyncDummies[clientId] = plain = (pc, new());
                    if (!plain.dummies.Contains(dummy)) plain.dummies.Add(dummy);
                    continue;
                }
                if (isKiller && dummy.PlayerId == pc.PlayerId) continue;
                if (skipSelf && dummy.PlayerId == pc.PlayerId) continue;
                var dummyRole = dummy.GetCustomRole().GetRoleTypes();
                bool replaced = !RoleView.IsKillerRole(dummyRole);
                if (replaced) dummyRole = RoleTypes.Impostor;
                if (killerIds != null && dummy.PlayerId == pc.PlayerId && dummyRole == RoleView.Screen(pc, pc)) continue;
                // 鬼の体を付けた人は、その画面で既にキル役 (生存インポスター) に数えられている。送り直すと SetRole で鬼の体が外れ、
                // 付け直しの窓 (全員の暗転) がキルのたびに起きるので送らない
                if (!fillCrew && SeekerBody.IsMasked(dummy.PlayerId) && RoleView.IsKillerRole(RoleView.Screen(dummy, pc))) continue;
                sender.WriteSetRole(dummy, pc, dummyRole, transient: true);
                count++;
                if ((desync && pc.IsAlive()) || RoleView.IsDesync(dummy) || replaced)
                {
                    if (!desyncDummies.TryGetValue(clientId, out var sent)) desyncDummies[clientId] = sent = (pc, new());
                    if (!sent.dummies.Contains(dummy)) sent.dummies.Add(dummy);
                }
            }
            if (hiddenExiled != null)
            {
                sender.WriteSetRole(hiddenExiled, pc, RoleTypes.Crewmate, transient: true);
                count++;
            }
            if (fillCrew) filledCrew.Remove(clientId);
            if (fillCrew && noDummies)
            {
                // 身代わりを送らない画面でも、見えているキル役 (自分・仲間) が生きたクルー以上なら、追放の演出の締めで試合が終わったとみなして暗転する
                // (ジャッカルとサイドキックの 2 人・インポスター・クルーが残った会議の後、ジャッカルの画面が 2 対 2 で暗転した。2026-11-21 実機で確認)
                lacking = BalanceView(pc, clientId, sender, ref count);
            }
            foreach (var dead in deadPlayers.OrderBy(d => d.PlayerId == pc.PlayerId))
            {
                bool fill = lacking > 0;
                if (!fill && selfKiller) continue;
                if (!fill && Modules.Net.VitalsMask.SkipsGhostRoleFor(pc.PlayerId, dead.PlayerId)) continue;
                if (fill)
                {
                    lacking--;
                    if (!filledCrew.TryGetValue(clientId, out var filled)) filledCrew[clientId] = filled = new();
                    filled.Add(dead);
                }
                sender.WriteSetRole(dead, pc, fill ? RoleTypes.Crewmate : RoleTypes.CrewmateGhost, transient: true);
                count++;
            }
            if (lacking > 0 && exiledForFill != null)
            {
                if (!filledCrew.TryGetValue(clientId, out var filled)) filledCrew[clientId] = filled = new();
                filled.Add(exiledForFill);
                lacking--;
            }
            // 死者も追放者も足りない (残りが 2 人の時など) 画面には、見えない人数を足す (足さないと、本編の客はこの会議の後で暗転する)。
            if (fillCrew && !Modules.Net.BlackoutWatch.IsSafe(pc))
            {
                int killers = 0, crew = 0;
                foreach (var t in Main.AllAlivePlayerControls)
                {
                    if (t.PlayerId == ExiledPlayerId) continue;
                    if (RoleView.IsKillerRole(RoleView.Living(t, pc))) killers++;
                    else crew++;
                }
                bool needKiller = killers == 0 || !noDummies && dummies.Count == 0;
                int need = Math.Max(lacking + (needKiller ? 1 : 0), (killers == 0 ? 1 : killers) + 1 - crew);
                if (need > 0 || needKiller)
                {
                    logger.Info($"{pc.name} の画面に見えない人数を足す (クルー {Math.Max(need, 0)}{(needKiller ? "・キル役 1" : "")}。今の見え方で {lacking} 人・戻した後でキル役 {killers} 対 クルー {crew})");
                    fillers.Add((pc, Math.Max(need, 0), needKiller));
                }
            }

            if (count > 0)
            {
                sender.EndMessage();
                sender.SendMessage();
            }
            else
            {
                sender.Release();
            }
            Logger.Info($"SetDummyImpostor player: {pc?.name} ({count} rpc{(filledCrew.TryGetValue(clientId, out var f) ? $", 生きたクルーに見せた死者 {f.Count}" : "")})", "AntiBlackout");
        }
        ExiledPlayerId = -1;
        if (!fillCrew) Modules.Net.SoloExile.OnHeadcountChanged();
    }

    private static int BalanceView(PlayerControl pc, int clientId, CustomRpcSender sender, ref int count)
    {
        var killers = new List<PlayerControl>();
        int alive = 0;
        foreach (var target in Main.AllAlivePlayerControls)
        {
            if (target.PlayerId == ExiledPlayerId) continue;
            alive++;
            if (RoleView.IsKillerRole(ViewAtCheck(target, pc, fillCrew: true))) killers.Add(target);
        }
        int visible = killers.Count;
        if (visible == 0) return 0;
        foreach (var target in killers)
        {
            if (visible <= 1 || alive - visible > visible) break;
            if (target.PlayerId == pc.PlayerId) continue;
            sender.WriteSetRole(target, pc, RoleTypes.Crewmate, transient: true);
            count++;
            visible--;
            if (!desyncDummies.TryGetValue(clientId, out var sent)) desyncDummies[clientId] = sent = (pc, new());
            if (!sent.dummies.Contains(target)) sent.dummies.Add(target);
            logger.Info($"{pc.name} の画面で {target.name} を演出の間だけクルーに見せる");
        }
        return visible + 1 - (alive - visible);
    }

    /// 会議明けの役職の配り直しは、この組を飛ばす (演出の締めより前に戻すと、客の画面の生存インポスターが 0 人になって暗転する)
    public static bool IsPendingDummy(PlayerControl dummy, int viewerClientId)
        => (revertPending && dummy != null && dummy.PlayerId == hiddenExiledId)
        || (desyncDummies.TryGetValue(viewerClientId, out var sent) && sent.dummies.Contains(dummy));

    private static void RevertDesyncDummies(Func<int, bool> pick)
    {
        if (desyncDummies.Count == 0) return;
        if (CustomWinnerHolder.WinnerTeam == CustomWinner.Default && GameStates.IsInGame)
        {
            foreach (var (clientId, (seer, dummies)) in desyncDummies)
            {
                if (!pick(clientId)) continue;
                if (seer == null || seer.Data == null || seer.Data.Disconnected) continue;
                var sender = CustomRpcSender.Create("AntiBlackout.RevertDesyncDummies", Hazel.SendOption.Reliable);
                sender.StartMessage(clientId);
                int count = 0;
                foreach (var dummy in dummies)
                {
                    if (dummy == null || dummy.Data == null || dummy.Data.Disconnected || !dummy.IsAlive()) continue;
                    sender.WriteSetRole(dummy, seer, RoleView.Living(dummy, seer), transient: true);
                    count++;
                }
                if (count > 0)
                {
                    sender.EndMessage();
                    sender.SendMessage();
                    Revive.BeginSettling();
                }
                else sender.Release();
                logger.Info($"身代わりを見え方へ戻した: {seer.name} の画面 ({count} 人)");
            }
        }
        foreach (var id in desyncDummies.Keys.Where(pick).ToArray()) desyncDummies.Remove(id);
    }

    private static PlayerControl GetExiledForFill(List<PlayerControl> impostorLike)
    {
        if (!OverrideExiledPlayer || ExiledPlayerId < 0) return null;
        var exiled = Utils.GetPlayerById((byte)ExiledPlayerId);
        if (exiled == null || !exiled.IsAlive() || exiled.Data.Disconnected || impostorLike.Contains(exiled)) return null;
        var role = exiled.GetCustomRole();
        bool seenAsImpostor = role.GetRoleInfo()?.IsDesyncImpostor != true
            && role.GetRoleTypes() is RoleTypes.Impostor or RoleTypes.Shapeshifter or RoleTypes.Phantom;
        return seenAsImpostor ? null : exiled;
    }

    public static bool IsDeathDeferred(byte playerId) => deferredDead.ContainsKey(playerId);

    public static bool RealDisconnected(NetworkedPlayerInfo info)
        => info != null && (info.Disconnected
            || isDeadCache.TryGetValue(info.PlayerId, out var c) && c.Disconnected
            || deferredDead.TryGetValue(info.PlayerId, out var d) && d.Disconnected);

    public static bool InRevertWindow => revertPending && !IsCached;

    public static bool DeferDeathIfFilled(byte playerId)
    {
        if (!deferredDead.TryGetValue(playerId, out var val)) return false;
        deferredDead[playerId] = (true, val.Disconnected);
        return true;
    }

    private static readonly List<Action> afterRevert = new();

    /// 客の追放の演出の締め (生存インポスターと生存クルーの数での判定) より前に死を送ると、客の画面で頭数が減って暗転しうる
    public static void RunAfterRevert(Action action)
    {
        if (revertPending) afterRevert.Add(action);
        else action();
    }

    public static void RevertPassed() => RevertScreens(Modules.Net.SpawnGate.HasPassed);
    public static void RevertRest() => RevertScreens(static _ => true);

    private static void RevertScreens(Func<int, bool> pick)
    {
        try { RevertDesyncDummies(pick); }
        catch (Exception ex)
        {
            logger.Exception(ex);
            desyncDummies.Clear();
        }
        RevertFilledScreens(pick);
    }

    public static void RevertFilledCrew() => RevertFilledCrew(false);
    public static void RevertFilledCrew(bool onlyPassed)
    {
        fillers.Clear();
        Modules.Net.HeadcountFiller.ClearLater(10f);
        try { RevertFilledCrewCore(onlyPassed ? Modules.Net.SpawnGate.HasPassed : static _ => true); }
        finally
        {
            if (afterRevert.Count > 0)
            {
                var actions = afterRevert.ToArray();
                afterRevert.Clear();
                foreach (var action in actions)
                {
                    try { action(); }
                    catch (Exception ex) { logger.Exception(ex); }
                }
            }
        }
    }

    private static void RevertFilledCrewCore(Func<int, bool> pick)
    {
        revertPending = false;
        int pendingExileId = hiddenExiledId;
        hiddenExiledId = -1;
        try { RevertDesyncDummies(pick); }
        catch (Exception ex)
        {
            logger.Exception(ex);
            desyncDummies.Clear();
        }
        if (deferredDead.Count > 0)
        {
            foreach (var info in GameData.Instance.AllPlayers)
            {
                if (info == null || !deferredDead.TryGetValue(info.PlayerId, out var val)) continue;
                bool died = PlayerState.GetByPlayerId(info.PlayerId)?.IsDead == true;
                if (info.PlayerId == pendingExileId && !info.IsDead && !info.Disconnected && !val.Disconnected) continue;
                if (died && !val.isDead) logger.Warn($"{info.PlayerName}: 控えは生きているが、死を確定しているので死亡へ戻す");
                info.IsDead = val.isDead || died;
                info.Disconnected = val.Disconnected || info.Disconnected;
            }
            deferredDead.Clear();
            SendGameData();
            if (CustomWinnerHolder.WinnerTeam == CustomWinner.Default && GameStates.IsInGame) Utils.NotifyRoles();
        }
        RevertFilledScreens(pick);
    }

    private static void RevertFilledScreens(Func<int, bool> pick)
    {
        if (filledCrew.Count == 0) return;
        if (CustomWinnerHolder.WinnerTeam != CustomWinner.Default || !GameStates.IsInGame)
        {
            filledCrew.Clear();
            return;
        }
        int reverted = 0;
        foreach (var (clientId, players) in filledCrew)
        {
            if (!pick(clientId)) continue;
            reverted++;
            var sender = CustomRpcSender.Create("AntiBlackout.RevertFilledCrew", Hazel.SendOption.Reliable);
            sender.StartMessage(clientId);
            int count = 0;
            foreach (var dead in players)
            {
                if (dead == null || dead.Data == null || dead.Data.Disconnected) continue;
                sender.StartRpc(dead.NetId, RpcCalls.SetRole)
                    .Write((ushort)RoleTypes.CrewmateGhost)
                    .Write(true)
                    .EndRpc();
                RoleView.NoteByClientId(clientId, dead, RoleTypes.CrewmateGhost, transient: true);
                count++;
            }
            if (count > 0)
            {
                sender.EndMessage();
                sender.SendMessage();
                Revive.BeginSettling();
            }
            else
            {
                sender.Release();
            }
        }
        if (reverted == 0) return;
        logger.Info($"生きたクルーに見せた死者を幽霊に戻した ({reverted} 人の画面)");
        foreach (var id in filledCrew.Keys.Where(pick).ToArray()) filledCrew.Remove(id);
    }
    public static void RestoreIsDead(bool doSend = true, [CallerMemberName] string callerMethodName = "")
    {
        logger.Info($"RestoreIsDead is called from {callerMethodName}");
        var filledIds = filledCrew.Values.SelectMany(x => x).Where(x => x != null).Select(x => x.PlayerId).ToHashSet();
        foreach (var info in GameData.Instance.AllPlayers)
        {
            if (info == null) continue;
            if (isDeadCache.TryGetValue(info.PlayerId, out var val))
            {
                if (filledIds.Contains(info.PlayerId) || info.PlayerId == hiddenExiledId)
                {
                    deferredDead[info.PlayerId] = val;
                    continue;
                }
                // 退避の間に死んだ人 (退避中は死を送らないので、控えのまま戻すと客の画面で生きたままになる)。
                // 客の追放の演出の締めより前に死を送ると暗転しうるので、生きたクルーに見せた死者と同じく戻しの後で送る
                if (!val.isDead && PlayerState.GetByPlayerId(info.PlayerId)?.IsDead == true)
                {
                    logger.Info($"{info.PlayerName}: 退避の間に死んだので、死を戻しの後で送る");
                    deferredDead[info.PlayerId] = (true, val.Disconnected);
                    info.IsDead = false;
                    continue;
                }
                info.IsDead = val.isDead;
                info.Disconnected = val.Disconnected;
            }
        }
        isDeadCache.Clear();
        IsCached = false;
        if (doSend) SendGameData();
    }

    public static void SendGameData([CallerMemberName] string callerMethodName = "")
    {
        logger.Info($"SendGameData is called from {callerMethodName}");
        foreach (var innerNetObject in GameData.Instance.AllPlayers)
        {
            innerNetObject.SetDirtyBit(uint.MaxValue);
        }
    }
    public static void OnDisconnect(NetworkedPlayerInfo player)
    {
        if (!AmongUsClient.Instance.AmHost || !player.Disconnected) return;
        // 追放の締めから戻しまでの間は、本編の客がまだ頭数の判定をしていないことがある。身代わりのインポスターなどが抜けて
        // 頭数が崩れると暗転するので、キルの死と同じく、抜けたことも戻し (RevertFilledCrew) まで待たせる
        if (InRevertWindow && CustomWinnerHolder.WinnerTeam == CustomWinner.Default)
        {
            deferredDead[player.PlayerId] = (true, true);
            player.Disconnected = false;
            player.SetDirtyBit(uint.MaxValue);
            logger.Info($"{player.PlayerName}: 戻しの前に抜けたので、抜けたことを戻しの後で送る");
            return;
        }
        if (!IsCached) return;
        isDeadCache[player.PlayerId] = (true, true);
        player.IsDead = player.Disconnected = false;
        SendGameData();
    }


    [GameModuleInitializer]
    public static void Reset()
    {
        logger.Info("==Reset==");
        if (isDeadCache == null) isDeadCache = new();
        isDeadCache.Clear();
        IsCached = false;
        recognizeType = RecognizeType.Impostor;
        ExiledPlayerId = -1;
        filledCrew.Clear();
        fillers.Clear();
        deferredDead.Clear();
        desyncDummies.Clear();
        afterRevert.Clear();
        revertPending = false;
        hiddenExiledId = -1;
        murderKillers.Clear();
        murderRoleChangeAt = -1f;
        murderHeld = false;
    }
}