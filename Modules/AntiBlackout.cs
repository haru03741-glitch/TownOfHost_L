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
using TownOfHostL.Roles.Unit;

using TownOfHostL.Core.Modes;
using TownOfHostL.Core.Win;

namespace TownOfHostL;

public static partial class AntiBlackout
{
    public static bool OverrideExiledPlayer
        => Options.NoGameEndByCount.GetBool()
        || Jackal.RoleInfo.IsEnable || StrayWolf.RoleInfo.IsEnable
        || Pirate.RoleInfo.IsEnable || JackOLantern.RoleInfo.IsEnable
        || ModeCatalog.IsCatchCat;

    public static bool IsCached { get; private set; } = false;
    private static Dictionary<byte, (bool isDead, bool Disconnected)> isDeadCache = new();
    private readonly static LogHandler logger = Logger.Handler("AntiBlackout");

    private static RecognizeType recognizeType = RecognizeType.Impostor;
    public static int ExiledPlayerId = -1;

    public static void SetIsDead(bool doSend = true, [CallerMemberName] string callerMethodName = "")
    {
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
            // もう抜けている人は、そのまま数に入れない。つながっているように見せると、抜けたキル役がその客の画面で生きたキル役に数えられる
            if (info.Disconnected) continue;
            info.IsDead = false;
        }
        IsCached = true;
        if (doSend) SendGameData();
    }
    private enum RecognizeType
    {
        Impostor,
        StrayWolf,
        Jackal,
        Pirate,
        // 上のどれも生きていない時の残りのキル陣営 (パブロフ・スタンド・イーターなど)。
        // 本編の客の画面で生存インポスターが 0 人になると、追放の演出の締めでクルーの勝ちとみなして暗転する
        OtherKiller,
    }
    private static bool IsRecognizeType(PlayerControl pc, RecognizeType type)
    {
        if (pc == null) return false;
        var customRole = pc.GetCustomRole();
        var countType = PlayerState.GetByPlayerId(pc.PlayerId).CountType;
        Logger.Info($"RecognizeType {pc?.name}, {countType}, {customRole}({customRole.GetRoleInfo()?.CountType})", "AntiBlackout");
        return type switch
        {
            RecognizeType.Impostor => countType == CountTypes.Impostor && !pc.IsLoneImpostor(),
            RecognizeType.StrayWolf => countType == CountTypes.Impostor && pc.IsLoneImpostor(),
            RecognizeType.Jackal => countType == CountTypes.Jackal,
            RecognizeType.Pirate => countType == CountTypes.Pirate,
            RecognizeType.OtherKiller => GameEndCounts.IsKillerSide(countType),
            _ => false,
        };
    }

    /// <summary>seer の画面に、dummies の外の生きたキル役 (自分も含む) が見えているか</summary>
    private static bool SeesOtherKiller(PlayerControl seer, List<PlayerControl> dummies, bool fillCrew)
    {
        foreach (var target in Main.AllAlivePlayerControls)
        {
            if (target.PlayerId == ExiledPlayerId || dummies.Contains(target)) continue;
            if (RoleView.IsKillerRole(ViewAtCheck(target, seer, fillCrew))) return true;
        }
        return false;
    }

    /// <summary>
    /// 客が頭数を数える時の、seer の画面の target の役職。キルの後は今の画面 (RoleView.Screen)。
    /// 会議の締め (fillCrew) では、客が数えるのは追放の演出の終わりで、その前に会議明けの配り直し (AfterMeeting_RoleSync) が
    /// 生きている人の本人の画面と、デシンクの役職の全員の画面を生きている時の見え方へ送り直す (演出の後まで戻さない身代わりの組は除く)。
    /// その組は生きている時の見え方、それ以外は今の画面で数える
    /// </summary>
    private static RoleTypes ViewAtCheck(PlayerControl target, PlayerControl seer, bool fillCrew)
    {
        if (fillCrew && target.IsAlive()
            && (target.PlayerId == seer.PlayerId || target.GetCustomRole().GetRoleInfo()?.IsDesyncImpostor == true)
            && !IsPendingDummy(target, seer.GetClientId()))
            return RoleView.Living(target, seer);
        return RoleView.Screen(target, seer);
    }

    // 会議の後、本編のクライアントは追放の演出の締めで「生存インポスター ≥ 生存クルー」なら試合が終わるとみなし、
    // ホストの試合終了を待って暗転する。fillCrew のときは各クライアントの見え方で生存クルーが足りなければ、
    // 足りない数だけ死者を生きたクルーに見せ、演出の後で幽霊に戻す (RevertFilledCrew)。
    // ホストの演出はクライアントより先に終わるので、その死者の IsDead を戻して送るのも RevertFilledCrew まで待つ。
    // 謝辞: 死者を見た目だけ生き返らせて頭数をそろえる方法は Endless Host Roles (Gurge44, GPL-3.0) に倣った。
    private static readonly Dictionary<int, List<PlayerControl>> filledCrew = new();
    // 見えない人数を足す画面 (会議の画面が閉じてから送る)
    private static readonly List<(PlayerControl seer, int crew, bool killer)> fillers = new();

    /// <summary>会議の画面が閉じた。足りない画面へ、見えない人数を足す</summary>
    public static void SendFillers()
    {
#if DEBUG
        if (Modules.Net.BlackoutWatch.MakeBlack) { fillers.Clear(); return; }
#endif
        foreach (var (seer, crew, killer) in fillers) Modules.Net.HeadcountFiller.Add(seer, crew, killer);
        fillers.Clear();
    }
    private static readonly Dictionary<byte, (bool isDead, bool Disconnected)> deferredDead = new();
    // デシンクの人の画面に送った身代わり (演出の後で RoleView の見え方へ戻す)
    private static readonly Dictionary<int, (PlayerControl seer, List<PlayerControl> dummies)> desyncDummies = new();

    // 会議の締めで身代わりなどを送ってから、追放の演出の後でそれを戻すまでの間 (この間に客の画面の役職を送り直すと暗転しうる)
    private static bool revertPending;
    public static bool IsRevertPending => revertPending;

    // 追放者を伏せて票を締めた時の追放者。客の画面では追放の締めまで (GameData が届くまで) 生きているので、
    // キル役なら本人・仲間・Impostor と送られた画面で生存インポスターに数えられ、追放の締めで暗転しうる。
    // 戻しまでの間は全員の画面で生きたクルーに見せ、死も戻しの後で送る (追放者がキル役かどうかで判定が変わらないようにする)
    private static int hiddenExiledId = -1;

    // キルの後の送り直しを待っている殺し手と、その送り直しの予定の時刻 (LateTask は試合が閉じると捨てられるので、旗でなく時刻で見る)
    private static readonly HashSet<byte> murderKillers = new();
    private static float murderRoleChangeAt = -1f;

    /// <summary>
    /// キルの 0.5 秒後に送る役職の送り直し (SetRoleChange) を頼む。待っている間に続いたキルは 1 回の送り直しにまとめる。
    /// 1 回の送り直しは客全員へ数通ずつの SetRole なので、波動砲などで何人も同時に倒した時にキルの数だけ重ねると、
    /// 名前の送り直しと合わせて公式サーバーに送りすぎ (Hacking) でホストが切られる (2026-12-14 のログ: 波動砲で 4 人を倒した 1 秒後に切断)
    /// </summary>
    public static void SetRoleChangeAfterMurder(PlayerControl killer)
    {
        var now = UnityEngine.Time.realtimeSinceStartup;
        bool queued = murderRoleChangeAt >= 0f && now < murderRoleChangeAt + 0.5f;
        if (!queued) murderKillers.Clear();
        if (killer != null) murderKillers.Add(killer.PlayerId);
        if (queued) return;
        murderRoleChangeAt = now + 0.5f;
        _ = new LateTask(() =>
        {
            murderRoleChangeAt = -1f;
            var killers = new HashSet<byte>(murderKillers);
            murderKillers.Clear();
            SetRoleChange(killerIds: killers);
        }, 0.5f, "PostMurderSetRoleChange");
    }

    public static void SetRoleChange(PlayerControl killer = null, bool fillCrew = false, ICollection<byte> killerIds = null)
    {
        // キルの後の送り直し (殺し手が 1 人でも、まとめた何人かでも)。殺し手の画面には自分を身代わりとして送らない
        if (killerIds == null && killer != null) killerIds = new[] { killer.PlayerId };
        if (CustomWinnerHolder.WinnerTeam != CustomWinner.Default) return;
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
            // 身代わりも死者の幽霊化も送らない (自分のキル役で生存インポスターが足りる)。頭数が並ぶ時の手当て (下の BalanceView) だけ送る
            // 伏せた追放者は、追放の締めで死が届くと自分のキル役で足りなくなるので、自分がキル役でも身代わりを送る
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

            // 自分の画面で自分がキル役でない身代わり (犬のいるパブロフのオーナーなど) には、他に身代わりがいれば自分を送らない (キルのボタンが出る)
            bool skipSelf = dummies.Count > 1 && dummies.Contains(pc) && !RoleView.IsKillerRole(ViewAtCheck(pc, pc, fillCrew));
            int lacking = 0;
            // 身代わりが多すぎて、死者を生きたクルーに見せても足りない時は、余った身代わりを演出の間だけクルーに見せる (1 人は必ず残す)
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
                // 本編の役職がキル役でない身代わりは、インポスターとして送る
                var dummyRole = dummy.GetCustomRole().GetRoleTypes();
                bool replaced = !RoleView.IsKillerRole(dummyRole);
                if (replaced) dummyRole = RoleTypes.Impostor;
                // キルの後に、本人の手元と同じ役職を本人へ送り直すと、本編が役職を作り直してキルクールを 10 秒・能力のクールを 0 にする。
                // 手元が既にその役職なら身代わりとして数えられているので送らない (会議の締めは会議明けに本編がクールを戻すので送る)
                if (killerIds != null && dummy.PlayerId == pc.PlayerId && dummyRole == RoleView.Screen(pc, pc)) continue;
                // 鬼の体を付けた人は、その画面で既にキル役 (生存インポスター) に数えられている。送り直すと SetRole で鬼の体が外れ、
                // 付け直しの窓 (全員の暗転) がキルのたびに起きるので送らない
                if (!fillCrew && SeekerBody.IsMasked(dummy.PlayerId) && RoleView.IsKillerRole(RoleView.Screen(dummy, pc))) continue;
                sender.WriteSetRole(dummy, pc, dummyRole, transient: true);
                count++;
                // デシンクの人の画面と、デシンクの役職・インポスターに差し替えた身代わり (会議明けの配り直しが見え方へ戻してしまう) は、演出の後で戻す。
                // 本物のインポスターの身代わりは戻さない (戻すと、演出の締めがホストより遅れた客の画面で生存インポスターが 0 人になる)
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
            // 見る本人は最後に回し、ほかの死者で足りる時は本人を生きたクルーにしない
            // (本人へ届く生きた役職は、戻すまでの間その画面を生きた姿・通報ボタンつきの HUD にする)
            foreach (var dead in deadPlayers.OrderBy(d => d.PlayerId == pc.PlayerId))
            {
                bool fill = lacking > 0;
                if (!fill && selfKiller) continue;
                // バイタルで生きているように見せている死者の幽霊の役職は、嘘を受けている人へは送り直さない
                // (その画面では死んだ時に幽霊の役職になっている。送り直すと手元で死亡に戻り、開いているバイタルが死亡のまま戻らない)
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
            // 補える死者が足りない時 (追放前に死者がいない 1 対 1 など) は、追放者を数に入れる。
            // 追放者を伏せて票を締めた時は、客の画面では追放者がまだ生きたクルーなので、その死を送るのを演出の後まで遅らせればよい
            if (lacking > 0 && exiledForFill != null)
            {
                if (!filledCrew.TryGetValue(clientId, out var filled)) filledCrew[clientId] = filled = new();
                filled.Add(exiledForFill);
                lacking--;
            }
            // 死者も追放者も足りない (残りが 2 人の時など) 画面には、見えない人数を足す (足さないと、本編の客はこの会議の後で暗転する)。
            // 身代わりにできる人もいない時は、キル役の分も足す。
            // 身代わりを戻した後の見え方でも数えておき、足りない分も足す。通信の遅れた客は、ホストが見え方を戻した後で演出の締めを迎えることがあり、
            // その時の画面で数えられる (見え方の戻しより長く残す)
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
        // 1 人だけ追放の演出を見ている人の画面にも身代わりを送ったので、頭数をそろえ直す
        if (!fillCrew) Modules.Net.SoloExile.OnHeadcountChanged();
    }

    /// <summary>
    /// 身代わりを送らない画面 (自分や仲間のキル役が見えている) の頭数を、追放の演出の締めで試合が終わらない形にそろえる。
    /// 生きたキル役が生きたクルー以上に見えるなら、本人以外のキル役を演出の間だけクルーに見せ (RevertDesyncDummies で戻す)、
    /// それでも足りない数を返す (死者を生きたクルーに見せて補う)
    /// </summary>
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

    /// <summary>
    /// viewer の画面に dummy を身代わりのインポスターとして見せていて、追放の演出の後まで戻さない時は true。
    /// 会議明けの役職の配り直しは、この組を飛ばす (演出の締めより前に戻すと、客の画面の生存インポスターが 0 人になって暗転する)
    /// </summary>
    public static bool IsPendingDummy(PlayerControl dummy, int viewerClientId)
        => (revertPending && dummy != null && dummy.PlayerId == hiddenExiledId)
        || (desyncDummies.TryGetValue(viewerClientId, out var sent) && sent.dummies.Contains(dummy));

    /// <summary>身代わりのインポスターとして送った人を、見え方の表 (RoleView) どおりに戻す</summary>
    private static void RevertDesyncDummies()
    {
        if (desyncDummies.Count == 0) return;
        if (CustomWinnerHolder.WinnerTeam == CustomWinner.Default && GameStates.IsInGame)
        {
            foreach (var (clientId, (seer, dummies)) in desyncDummies)
            {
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
                    // SetRole の直後に会議が届くと本編の客の会議の画面が壊れるので、落ち着くまで通報を預かる
                    Revive.BeginSettling();
                }
                else sender.Release();
                logger.Info($"身代わりを見え方へ戻した: {seer.name} の画面 ({count} 人)");
            }
        }
        desyncDummies.Clear();
    }

    // 追放者を伏せて票を締めた時だけ、客の画面で生きたクルーに見えている追放者を返す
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

    /// <summary>
    /// 生きたクルーに見せた人なら、死を送るのを RevertFilledCrew まで遅らせて true を返す。
    /// 追放の締めで追放者の IsDead を立てる前に呼ぶ
    /// </summary>
    public static bool IsDeathDeferred(byte playerId) => deferredDead.ContainsKey(playerId);

    /// <summary>
    /// 抜けた人か (控えの間と戻し待ちの間は、書き換える前の控えの値も見る)。
    /// この間はホストの手元の Data.Disconnected が抜けた人も偽になっているので、勝敗の計算などはこちらを読む
    /// </summary>
    public static bool RealDisconnected(NetworkedPlayerInfo info)
        => info != null && (info.Disconnected
            || isDeadCache.TryGetValue(info.PlayerId, out var c) && c.Disconnected
            || deferredDead.TryGetValue(info.PlayerId, out var d) && d.Disconnected);

    /// <summary>
    /// ホストの追放の締め (退避した生死を戻した後) から、身代わりを戻すまでの間か。
    /// 本編の客はこの間にまだ追放の締めの頭数の判定をしていないことがあるので、新しい死は RunAfterRevert で戻しの後へ回す
    /// </summary>
    public static bool InRevertWindow => revertPending && !IsCached;

    public static bool DeferDeathIfFilled(byte playerId)
    {
        if (!deferredDead.TryGetValue(playerId, out var val)) return false;
        deferredDead[playerId] = (true, val.Disconnected);
        return true;
    }

    // 戻しの後まで待たせた処理 (会議明けの道連れなどの死)
    private static readonly List<Action> afterRevert = new();

    /// <summary>
    /// 身代わりを戻すまでの間なら、action を戻しの後まで待たせる。そうでなければすぐ走らせる。
    /// 客の追放の演出の締め (生存インポスターと生存クルーの数での判定) より前に死を送ると、客の画面で頭数が減って暗転しうる
    /// </summary>
    public static void RunAfterRevert(Action action)
    {
        if (revertPending) afterRevert.Add(action);
        else action();
    }

    // 追放の演出の締めで各クライアントが判定を終えた後に呼ぶ
    public static void RevertFilledCrew()
    {
        fillers.Clear();
        // 通信の遅れた客の演出の締めを待ってから消す (その前に会議が開く時は、開く前に消す)
        _ = new LateTask(Modules.Net.HeadcountFiller.ClearAll, 10f, "HeadcountFiller.ClearAll");
        try { RevertFilledCrewCore(); }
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

    private static void RevertFilledCrewCore()
    {
        revertPending = false;
        // 伏せた追放者の死は、この後の RpcExileV3 (追放の締めの Restore IsDead Task) が幽霊の役職と一緒に送る。
        // ここで Data の死を先に送ると、本人の画面に幽霊の役職が死の後に届いて本編が Die を呼ばず、
        // 幽霊なのに当たり判定が残って壁や梯子に引っかかる
        int pendingExileId = hiddenExiledId;
        hiddenExiledId = -1;
        // 身代わりの戻しの例外で、下の生死の戻しを飛ばさない (飛ばすと、生きたクルーに見せた死者がホストの手元でも生きたまま残る)
        try { RevertDesyncDummies(); }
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
                // 控えが生きている人でも、死を確定した人は死亡へ戻す (GM など。戻さないと、次の会議がその値を控えて生きたまま続く)
                bool died = PlayerState.GetByPlayerId(info.PlayerId)?.IsDead == true;
                if (info.PlayerId == pendingExileId && !info.IsDead && !info.Disconnected && !val.Disconnected) continue;
                if (died && !val.isDead) logger.Warn($"{info.PlayerName}: 控えは生きているが、死を確定しているので死亡へ戻す");
                info.IsDead = val.isDead || died;
                // 控えを取った後 (待たせている間) に切断した人を、つながっているように戻さない
                info.Disconnected = val.Disconnected || info.Disconnected;
            }
            deferredDead.Clear();
            SendGameData();
            // 追放の締めの NotifyRoles はこの人をまだ生きているものとして組んだので、死者として見える名前 (他人の役職など) を送り直す。
            // 試合が終わっていれば、結果画面向けの名前を上書きしないよう送らない
            if (CustomWinnerHolder.WinnerTeam == CustomWinner.Default && GameStates.IsInGame) Utils.NotifyRoles();
        }
        if (filledCrew.Count == 0) return;
        // 試合が終わっていれば、結果画面へ向かうクライアントに役職を送り直さない
        if (CustomWinnerHolder.WinnerTeam != CustomWinner.Default || !GameStates.IsInGame)
        {
            filledCrew.Clear();
            return;
        }
        foreach (var (clientId, players) in filledCrew)
        {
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
        logger.Info($"生きたクルーに見せた死者を幽霊に戻した ({filledCrew.Count} 人の画面)");
        filledCrew.Clear();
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
        // 退避中 (IsDead が上書きされている間)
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
    }
}