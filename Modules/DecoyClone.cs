using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Attributes;
using TownOfHostL.Core;
using TownOfHostL.Core.Modes;
using TownOfHostL.Modules.Net;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// 生きている人にそっくりで、キルすると本編の演出で倒れて死体が残る分身 (ホストだけが動かす)。
/// <para>
/// 体は持ち主の PlayerInfo を借りた CNO (<see cref="CustomNetObject.CreateClone"/>)。キルは客ごとに 1 つの包みで
/// 「分身の PlayerId を持ち主の物にする → 殺し手が分身をキル → PlayerId を戻す → 持ち主の PlayerInfo」を送る。
/// 客の手元では演出の頭で借りた PlayerInfo が死亡になるが、同じ包みの PlayerInfo でその場で戻る。死体の色は PlayerId の人の色になる。
/// </para>
/// <para>
/// 本編のキルボタンは、GameData の一覧にある人の体しか狙わない。そこで、殺し手が本物より分身に近い間だけ、その殺し手の画面の中で
/// 持ち主の体と分身の体を入れ替える。持ち主の体は SnapTo で分身の所に置き、番号を先へ進めて持ち主の歩きの電文を古い物として捨てさせる。
/// 分身の体には持ち主の歩きをなぞらせるので、本物が同じ画面にいても、2 人が元の所にいるように見える。
/// 押されたら (持ち主への CheckMurder が届く)、体を本物の位置へ戻してから分身をキルさせる。
/// </para>
/// <para>
/// 分身を消すのは演出が終わってから。終わる前に消すと、客の手元の演出が例外で止まり、殺し手が動けず姿も消える。
/// </para>
/// </summary>
public sealed partial class DecoyClone
{
    private const string Tag = nameof(DecoyClone);

    // 殺し手が分身にこれより近づいたら入れ替える (本編のキルの距離は最長 2.5)
    private const float PinRange = 3.2f;
    private const float EarlyPinRange = 5f;
    // これより離れたら戻す。向きが変わって見える時は、FarRange まで待つ
    private const float UnpinRange = 6f;
    private const float FarRange = 9f;
    // 殺し手が持ち主にこれより近づいたら、向きが変わって見えても戻す
    private const float MustReleaseRange = 2.9f;
    // この間にいる殺せる人の画面で、分身の向きを持ち主に揃えておく (画面の端の外)
    private const float FaceFrom = 10.5f;
    private const float FaceTo = 14f;
    private const float FaceInterval = 1f;
    // 体の向きを変えるために往復させる幅
    private const float FaceStep = 0.05f;
    // ほかの分身の方がこれだけ近くなったら、体をそちらへ移す
    private const float SwitchMargin = 0.7f;
    // 本物より分身がこれだけ近ければ入れ替え、本物がこれだけ近くなったら戻す
    private const float NearMargin = 0.4f;
    // 入れ替えた直後と戻した直後は、届いたキルがどちらを狙った物か分からないので断る
    private const float SwitchLockout = 0.5f;
    // 持ち主の歩きをなぞる電文の、点の間隔・送る間隔・歩きでなくテレポートと見なす距離
    private const float TraceSample = 1f / 30f;
    private const float TraceInterval = 0.1f;
    private const float TraceJump = 1.5f;
    // 分身の番号を、ホストの番号より先へ進める幅 (客の側の番号は spawn の分だけ先にいる)
    private const ushort CloneSidStep = 20;
    // 入れ替えを始めるのに要る財布の残り (入れ替えの 2 本・戻す 4 本・演出の後に戻し直す 3 本と余り)
    private const float PinReserve = 10f;
    // 戻してから次に入れ替えるまでの間 (行き来で SnapTo を使い切らない)
    private const float SwapCooldown = 1f;
    // 持ち主がはしご・動く床・ジップラインへこれより近い間は入れ替えない。使い始めの電文が届くと、その画面では
    // 体が分身の所から歩き出して壁に詰まる。届いてから戻すのでは間に合わない
    private const float RideRange = 2f;
    // ベントなどの演出が、客の画面で終わるのを待つ時間 (途中で入れ替えると SnapTo が番号を書かない)
    private const float BusySettle = 2f;
    // 入れ替える時に持ち主の体の番号を先へ進める幅と、持ち主の番号がここまで追いついたら足す残り。歩いている人の番号は 1 秒に 30 ほど進む
    private const ushort PinSidStep = WrapStep;
    private const short PinSidMargin = 24;
    // 戻す時に番号を一周させる 1 歩の幅 (新しい番号と見なされるのは半周の 32767 まで。3 歩で一周する)
    private const ushort WrapStep = 20000;
    // 体を戻した後、客の画面で SnapTo が後回しになる演出 (ベントに入るなど) が始まっていないかを見る時間
    private const float SettleWindow = 0.6f;
    private const float PinCheckInterval = 0.1f;
    // 届いたキルを通す、ホストから見た殺し手と分身の距離
    private const float MaxKillDistance = 4.5f;
    // 体を戻した後、行き違いで届くキルを待つ時間
    private const float LateKillWindow = 2f;
    private const float DespawnAfterKill = 0.6f;
    // キルから、借りた PlayerInfo の死亡を取り消すまでの時間。死亡の間は本編が分身を隠す。キルの演出が終わる時に取り消し済みだと
    // また見えてしまうので、それより後にする (早く届いても、消すまで立って見えるだけ)
    private const float RestoreDelay = 0.17f;
    // 殺せる人が分身にこれより近づいたら、代わりに倒れる体を用意する
    private const float StuntRange = 6f;
    // 代わりに倒れる体が PlayerInfo を借りる人は、分身からこれより離れている人から選ぶ (キルの時に、その人の姿が一瞬消える)
    private const float StuntLenderRange = 11f;
    private const float StuntKeepRange = 9f;
    private static readonly Vector2 StuntSpot = new(50f, 50f);
    // キルの演出の途中の死体は、客の画面から消さない
    private const float BodySettle = 2.5f;
    // 歩きの電文の間隔と 1 通の点の数。歩くのは新しい方から全体で MaxWalking 体まで (残りは立ち止まる)
    private const float WalkInterval = 0.2f;
    private const int WalkPoints = 6;
    private const int MaxWalking = 2;
    private const float DecoyBodySlack = 1f;

    private sealed class Pin
    {
        public DecoyClone Clone;
        public ushort Sid;
        public float At;
        // 持ち主の歩きをなぞる点 (まだ送っていない物)
        public readonly List<Vector2> Points = new();
        public Vector2 Last;
        public float SampledAt;
        public float SentAt;
        public bool Moving;
        // 入れ替えた時の持ち主の向き。分身の所に置いた体は、戻すまでこの向きのまま
        public bool BodyFlip;
    }

    // 体を戻した直後の持ち主。ベントへ歩く間と入る演出の間に届いた SnapTo は番号を書かないので、終わってから戻し直す
    private sealed class Settle
    {
        public byte Killer;
        public byte Owner;
        public float Until;
        public bool Again;
        // 歩いている途中で戻した時の番号 (そこで止まったら、止まった所へ合わせ直す)
        public ushort? WalkingSid;
    }

    internal sealed class Body
    {
        public byte Owner;
        // DropBody で置いた物なら、その持ち物
        public FallenBody Fallen;
        public Vector2 Pos;
        public float At;
        public GameObject Local;
    }

    private static readonly List<DecoyClone> all = new();
    // 殺し手の PlayerId → 重ねている分身
    private static readonly Dictionary<byte, Pin> pins = new();
    private static readonly List<Settle> settles = new();
    // 体を戻した (殺し手, 持ち主) → 戻した時刻
    private static readonly Dictionary<(byte Killer, byte Owner), float> released = new();
    // 分身の死体 (会議まで)
    private static readonly List<Body> bodies = new();
    // (PlayerInfo の持ち主, 見る人) → 死亡を取り消す時刻
    private static readonly Dictionary<(byte Who, byte Viewer), float> restores = new();
    private static float nextPinCheckAt;
    // 持ち主の PlayerId → ベント・はしご・動く床を最後に使っていた時刻
    private static readonly Dictionary<byte, float> busyAt = new();
    // はしご・動く床・ジップラインの場所 (使う時に集める)
    private static List<Vector2> rides;

    public byte OwnerId { get; }
    private readonly CustomNetObject cno;
    private Vector2 pos;
    // 代わりに倒れる体 (地図の外に置いておく) と、その PlayerInfo を貸す人。
    // 分身の体が倒れると、貸している持ち主の姿まで一瞬消えるので、遠くの人の PlayerInfo を借りた別の体を分身の所で倒し、分身の体はその場で消す
    private CustomNetObject stunt;
    private byte lenderId = byte.MaxValue;
    private bool stuntHidden;
    private bool killed;
    private bool removed;
    // この分身の体の番号として、その客へ最後に使った物 (clientId →)
    private readonly Dictionary<int, ushort> sentSids = new();
    // 分身の向き (true = 左)。見る人ごとに変えた分は flips
    private bool flip;
    private bool faced;
    private readonly Dictionary<byte, bool> flips = new();
    private readonly Dictionary<byte, float> facedAt = new();
    // 歩く道 (持ち主が実際に歩いた点の並び) と、今の行き先の番号・向き
    private readonly List<Vector2> path;
    private int pathIndex;
    private int pathStep = -1;
    private float lastWalkAt;

    /// <summary>殺された時に呼ぶ</summary>
    public Action Killed { get; set; }

    public bool IsGone => removed || killed || cno.IsGone;

    [GameModuleInitializer]
    public static void Init()
    {
        all.Clear();
        pins.Clear();
        settles.Clear();
        released.Clear();
        foreach (var body in bodies)
            if (body.Local) UnityEngine.Object.Destroy(body.Local);
        bodies.Clear();
        falls.Clear();
        nextPinCheckAt = 0f;
        rides = null;
        busyAt.Clear();
        restores.Clear();
    }

    private DecoyClone(PlayerControl owner, Vector2 position, List<Vector2> path, CustomNetObject cno)
    {
        OwnerId = owner.PlayerId;
        pos = position;
        this.path = path;
        this.cno = cno;
        flip = owner.MyPhysics.FlipX;
        if (path != null) pathIndex = path.Count - 1;
    }

    /// <summary>
    /// <paramref name="owner"/> の分身を置く。<paramref name="path"/> (持ち主が歩いた点の並び・最後が今の位置) を渡すと、その道を行き来する。
    /// 出せない時は null
    /// </summary>
    public static DecoyClone Create(PlayerControl owner, Vector2 position, List<Vector2> path = null)
    {
        if (!AmongUsClient.Instance.AmHost || GameStates.InMeetingUntilRevert || !owner.IsAlive()) return null;
        var cno = CustomNetObject.CreateClone(owner, position);
        if (cno == null) return null;
        var clone = new DecoyClone(owner, position, path is { Count: > 1 } ? path : null, cno);
        all.Add(clone);
        // HashSet なので、2 体目からは増えない (試合の始めに空になる)
        CustomRoleManager.OnFixedUpdateOthers.Add(OnFixedUpdate);
        return clone;
    }

    /// <summary>分身を消す (死体は残さない)</summary>
    public void Remove()
    {
        // 殺された分身は、演出が終わってから Finish が消す
        if (removed || killed) return;
        removed = true;
        ReleaseClone(this);
        all.Remove(this);
        cno.Despawn();
        stunt?.Despawn();
    }

    // ---- 毎フレーム ----

    private static void OnFixedUpdate(PlayerControl player)
    {
        if (!player.AmOwner || !AmongUsClient.Instance.AmHost) return;
        if (!GameStates.IsInTask || GameStates.InMeetingUntilRevert || AmongUsClient.Instance.IsGameOver) return;
        float now = Time.realtimeSinceStartup;
        try { SendRestores(now); }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
        try
        {
            StepFalls(now);
            LightHostButton(player);
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
        int walking = 0;
        for (int i = all.Count - 1; i >= 0; i--)
        {
            var clone = all[i];
            var owner = Utils.GetPlayerById(clone.OwnerId);
            // 持ち主が死ぬと、借りた PlayerInfo が死亡になり、生きている人の画面から分身が消える
            if (owner == null || !owner.IsAlive() || owner.Data == null || owner.Data.Disconnected || (!clone.killed && clone.cno.IsGone))
            {
                clone.Remove();
                continue;
            }
            if (IsBusy(owner)) busyAt[clone.OwnerId] = now;
            if (clone.path != null && !clone.IsGone && clone.cno.IsLive && walking++ < MaxWalking) clone.Walk(now, owner);
        }
        // なぞれなくても、下の戻す処理までは必ず進める
        try
        {
            foreach (var (killerId, pin) in pins) Trace(killerId, pin, now);
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
        if (now < nextPinCheckAt) return;
        nextPinCheckAt = now + PinCheckInterval;
        foreach (var clone in all)
        {
            // 見た目の支度でつまずいても、下の戻す処理までは必ず進める
            try
            {
                clone.CheckStunt();
                clone.CheckFacing(Utils.GetPlayerById(clone.OwnerId));
            }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
        CheckPins();
        StepSettles(now);
    }

    // ---- 歩き ----

    private void Walk(float now, PlayerControl owner)
    {
        if (now - lastWalkAt < WalkInterval) return;
        float dt = Mathf.Min(now - lastWalkAt, WalkInterval * 2f);
        lastWalkAt = now;
        // 入れ替えている間は立ち止まる (置いた体は歩かないので、ずれる)
        foreach (var pin in pins.Values)
            if (pin.Clone == this) return;
        float step = AURoleOptions.PlayerSpeedMod * owner.MyPhysics.Speed * dt / WalkPoints;
        var points = new Vector2[WalkPoints];
        var from = pos;
        for (int i = 0; i < WalkPoints; i++)
        {
            float left = step;
            // 道の点が重なっていても回り続けないよう、回数で切る
            for (int n = 0; n <= path.Count && left > 0f; n++)
            {
                var to = path[pathIndex];
                float d = Vector2.Distance(pos, to);
                if (d > left)
                {
                    pos = Vector2.MoveTowards(pos, to, left);
                    break;
                }
                pos = to;
                left -= d;
                if (pathIndex + pathStep < 0 || pathIndex + pathStep >= path.Count) pathStep = -pathStep;
                pathIndex += pathStep;
            }
            float dx = pos.x - (i == 0 ? from.x : points[i - 1].x);
            if (Mathf.Abs(dx) > 0.001f) flip = dx < 0f;
            points[i] = pos;
        }
        flips.Clear();
        cno.WalkAlong(points);
    }

    // ---- 体の入れ替え ----

    private static bool CanBeStandIn(PlayerControl owner)
        => owner != null && owner.IsAlive() && owner.Data != null && !owner.Data.Disconnected
           && !owner.petting && !IsBusy(owner) && !(busyAt.TryGetValue(owner.PlayerId, out float at) && Time.realtimeSinceStartup - at < BusySettle)
           && !TempGhost.IsGhost(owner) && !NearRide(LatestPosition(owner));

    private static bool IsBusy(PlayerControl pc)
        => pc.inVent || pc.walkingToVent || pc.onLadder || pc.inMovingPlat || pc.MyPhysics.Animations.IsPlayingEnterVentAnimation();

    private static bool NearRide(Vector2 at)
    {
        if (rides == null)
        {
            if (!ShipStatus.Instance) return false;
            rides = new();
            foreach (var x in UnityEngine.Object.FindObjectsOfType<Ladder>()) rides.Add(x.transform.position);
            foreach (var x in UnityEngine.Object.FindObjectsOfType<PlatformConsole>()) rides.Add(x.transform.position);
            foreach (var x in UnityEngine.Object.FindObjectsOfType<ZiplineConsole>()) rides.Add(x.transform.position);
        }
        foreach (var ride in rides)
            if (Vector2.Distance(at, ride) < RideRange) return true;
        return false;
    }

    private static bool CanKillNow(PlayerControl pc)
        => pc != null && pc.IsAlive() && pc.Data != null && !pc.Data.Disconnected && pc.CanUseKillButton()
           && !pc.inVent && !TempGhost.IsGhost(pc);

    private static bool CanReceive(PlayerControl pc)
        => pc != null && !pc.AmOwner && pc.Data != null && !pc.Data.Disconnected && pc.GetClientId() >= 0;

    // 分身が本物よりこれだけ近いか
    private static bool Nearer(PlayerControl killer, DecoyClone clone, PlayerControl owner, float margin)
        => Vector2.Distance(killer.transform.position, clone.pos) + margin < Vector2.Distance(killer.transform.position, LatestPosition(owner));

    private static void CheckPins()
    {
        foreach (var killerId in pins.Keys.ToArray())
        {
            var killer = Utils.GetPlayerById(killerId);
            var pin = pins[killerId];
            var owner = Utils.GetPlayerById(pin.Clone.OwnerId);
            if (!pin.Clone.IsGone && CanKillNow(killer) && CanBeStandIn(owner) && KeepsPin(killer, pin, owner))
            {
                // 同じ持ち主の、もっと近い分身がいれば、そちらへ移す
                var near = NearestFor(killer);
                bool moved = near != null && near != pin.Clone && near.OwnerId == pin.Clone.OwnerId
                    && Vector2.Distance(killer.transform.position, near.pos) + SwitchMargin < Vector2.Distance(killer.transform.position, pin.Clone.pos);
                if (moved && SnapToBudget.HasHeadroom(PinReserve * 2f))
                {
                    Release(killerId);
                    Begin(killer, near);
                }
                // 持ち主が歩いて番号が追いついてきたら、先へ進め直す
                else if ((short)(pin.Sid - owner.NetTransform.lastSequenceId) <= PinSidMargin) RefreshPin(killer, owner, pin);
                continue;
            }
            Release(killerId);
        }
        if (all.Count == 0) return;
        foreach (var killer in Main.AllAlivePlayerControls)
        {
            if (!CanReceive(killer) || pins.ContainsKey(killer.PlayerId) || !CanKillNow(killer)) continue;
            var best = NearestFor(killer);
            if (best == null || !MayBegin(killer, best)) continue;
            if (released.TryGetValue((killer.PlayerId, best.OwnerId), out float at) && Time.realtimeSinceStartup - at < SwapCooldown) continue;
            Begin(killer, best);
        }
    }

    // 入れ替えたまま続けるか。戻すと持ち主の向きが変わって見える間は、持ち主がキルの届く所へ来るまで待つ
    private static bool KeepsPin(PlayerControl killer, Pin pin, PlayerControl owner)
    {
        float d = Vector2.Distance(killer.transform.position, pin.Clone.pos);
        if (d <= UnpinRange && Nearer(killer, pin.Clone, owner, -NearMargin)) return true;
        return d <= FarRange && !IsWalking(owner) && owner.MyPhysics.FlipX != pin.BodyFlip
            && Vector2.Distance(killer.transform.position, owner.transform.position) > MustReleaseRange;
    }

    // 入れ替えを始めてよいか。分身の向きが変わって見える間は、キルの届く手前まで待つ
    private static bool MayBegin(PlayerControl killer, DecoyClone clone)
        => Vector2.Distance(killer.transform.position, clone.pos) <= PinRange
           || Utils.GetPlayerById(clone.OwnerId).MyPhysics.FlipX == clone.FlipFor(killer.PlayerId);

    private static bool IsWalking(PlayerControl pc) => pc.MyPhysics.body.velocity.sqrMagnitude > 0.05f;

    private bool FlipFor(byte viewer) => flips.TryGetValue(viewer, out bool f) ? f : flip;

    // 置いた時の持ち主の向きにし、画面の外にいる殺せる人の画面では、今の持ち主の向きに揃えておく
    private void CheckFacing(PlayerControl owner)
    {
        if (IsGone || !cno.IsLive) return;
        if (!faced)
        {
            faced = true;
            if (path == null && flip) cno.WalkAlong(FacePoints(pos, flip));
            return;
        }
        if (path != null) return;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (!CanReceive(pc) || pc.PlayerId == OwnerId || pins.ContainsKey(pc.PlayerId) || !CanKillNow(pc) || cno.IsHiddenFrom(pc.OwnerId)) continue;
            float d = Vector2.Distance(pc.transform.position, pos);
            bool want = owner.MyPhysics.FlipX;
            if (d < FaceFrom || d > FaceTo || FlipFor(pc.PlayerId) == want) continue;
            // 持ち主が行き来している間、送り続けない
            if (facedAt.TryGetValue(pc.PlayerId, out float last) && Time.realtimeSinceStartup - last < FaceInterval) continue;
            facedAt[pc.PlayerId] = Time.realtimeSinceStartup;
            flips[pc.PlayerId] = want;
            SendFacing(pc, pos, want);
        }
    }

    // 少し戻って元の所へ歩かせると、最後に進んだ向きで止まる
    private static Vector2[] FacePoints(Vector2 at, bool left) => new[] { at + new Vector2(left ? FaceStep : -FaceStep, 0f), at };

    private void SendFacing(PlayerControl viewer, Vector2 at, bool left)
    {
        ushort first = NextSid(viewer, CloneSidStep, 2);
        Send(viewer, SendOption.Reliable, m => WritePoints(m, cno.NetTransform, first, FacePoints(at, left)));
        RaiseSid(viewer);
    }

    // 次に全員へ送る分身の電文が、この客でも古い番号にならないように、ホストの番号を進める
    private void RaiseSid(PlayerControl viewer)
    {
        ushort sid = sentSids[viewer.OwnerId];
        if ((short)(sid - cno.NetTransform.lastSequenceId) > 0) cno.NetTransform.lastSequenceId = sid;
    }

    private static void WritePoints(MessageWriter m, CustomNetworkTransform nt, ushort first, IReadOnlyCollection<Vector2> points)
    {
        m.StartMessage(1);
        m.WritePacked(nt.NetId);
        m.Write(first);
        m.WritePacked(points.Count);
        foreach (var point in points) NetHelpers.WriteVector2(point, m);
        m.EndMessage();
    }

    private static DecoyClone NearestFor(PlayerControl killer)
    {
        DecoyClone best = null;
        float bestDistance = EarlyPinRange;
        foreach (var clone in all)
        {
            if (clone.IsGone || !clone.cno.IsLive || clone.OwnerId == killer.PlayerId) continue;
            float d = Vector2.Distance(killer.transform.position, clone.pos);
            if (d > bestDistance) continue;
            var owner = Utils.GetPlayerById(clone.OwnerId);
            if (!CanBeStandIn(owner) || clone.cno.IsHiddenFrom(killer.OwnerId) || !Nearer(killer, clone, owner, NearMargin)) continue;
            best = clone;
            bestDistance = d;
        }
        return best;
    }

    private static void Begin(PlayerControl killer, DecoyClone clone)
    {
        if (!SnapToBudget.HasHeadroom(PinReserve)) return;
        var owner = Utils.GetPlayerById(clone.OwnerId);
        // 見えている所から歩きを続けさせる (受け取り済みの先の位置へ飛ばさない)
        Vector2 at = owner.transform.position;
        bool face = owner.MyPhysics.FlipX;
        var pin = new Pin { BodyFlip = face, Clone = clone, Sid = (ushort)(owner.NetTransform.lastSequenceId + PinSidStep), At = Time.realtimeSinceStartup, Last = at };
        ushort sid = clone.NextSid(killer, CloneSidStep, 3);
        bool turn = !IsWalking(owner) && clone.FlipFor(killer.PlayerId) != face;
        Send(killer, SendOption.Reliable, m =>
        {
            WriteSnap(m, owner.NetTransform, clone.pos, pin.Sid);
            WriteSnap(m, clone.cno.NetTransform, at, sid);
            if (turn) WritePoints(m, clone.cno.NetTransform, (ushort)(sid + 1), FacePoints(at, face));
        });
        settles.RemoveAll(t => t.Killer == killer.PlayerId && t.Owner == owner.PlayerId);
        pins[killer.PlayerId] = pin;
        Logger.Info($"{killer.PlayerId} の画面で {owner.PlayerId} の体を分身と入れ替えます", Tag);
    }

    private static void RefreshPin(PlayerControl killer, PlayerControl owner, Pin pin)
    {
        ushort ahead = (ushort)(owner.NetTransform.lastSequenceId + PinSidStep);
        pin.Sid = (short)(ahead - pin.Sid) > 0 ? ahead : (ushort)(pin.Sid + 1);
        SendSnap(killer, owner, pin.Clone.pos, pin.Sid);
    }

    // 分身の体の次の番号。ホストの番号と、この客へ最後に使った番号の、新しい方より先
    private ushort NextSid(PlayerControl viewer, ushort lead, int count = 1)
    {
        ushort sid = (ushort)(cno.NetTransform.lastSequenceId + lead);
        if (sentSids.TryGetValue(viewer.OwnerId, out ushort last) && (short)(last + 1 - sid) > 0) sid = (ushort)(last + 1);
        sentSids[viewer.OwnerId] = (ushort)(sid + count - 1);
        return sid;
    }

    // 入れ替えている間、分身の体に持ち主の歩きをなぞらせる (足の動きと向きも付く)
    private static void Trace(byte killerId, Pin pin, float now)
    {
        var clone = pin.Clone;
        if (clone.IsGone || !clone.cno.IsLive) return;
        var killer = Utils.GetPlayerById(killerId);
        var owner = Utils.GetPlayerById(clone.OwnerId);
        if (!CanReceive(killer) || owner == null) return;
        if (now - pin.SampledAt >= TraceSample)
        {
            pin.SampledAt = now;
            Vector2 at = owner.transform.position;
            float d = Vector2.Distance(at, pin.Last);
            if (d > TraceJump && SnapToBudget.CanSend())
            {
                pin.Points.Clear();
                pin.Last = at;
                ushort sid = clone.NextSid(killer, 1);
                Send(killer, SendOption.Reliable, m => WriteSnap(m, clone.cno.NetTransform, at, sid));
                return;
            }
            if (d > 0.001f || pin.Points.Count > 0)
            {
                pin.Points.Add(at);
                pin.Last = at;
            }
        }
        if (now - pin.SentAt < TraceInterval) return;
        if (pin.Points.Count == 0)
        {
            // 歩きの電文は届かないことがあるので、止まった所だけは確実に届ける
            if (!pin.Moving) return;
            pin.Moving = false;
            pin.Points.Add(pin.Last);
        }
        else pin.Moving = true;
        pin.SentAt = now;
        int count = pin.Points.Count;
        ushort first = clone.NextSid(killer, 1, count);
        Send(killer, pin.Moving ? SendOption.None : SendOption.Reliable, m =>
        {
            WritePoints(m, clone.cno.NetTransform, first, pin.Points);
        });
        pin.Points.Clear();
    }

    private static void Send(PlayerControl viewer, SendOption option, Action<MessageWriter> write)
    {
        var client = AmongUsClient.Instance;
        var m = MessageWriter.Get(option);
        m.StartMessage(6);
        m.Write(client.GameId);
        m.WritePacked(viewer.GetClientId());
        write(m);
        m.EndMessage();
        client.SendOrDisconnect(m);
        m.Recycle();
    }

    private static void WriteSnap(MessageWriter m, CustomNetworkTransform nt, Vector2 at, ushort sid)
    {
        m.StartMessage(2);
        m.WritePacked(nt.NetId);
        m.Write((byte)RpcCalls.SnapTo);
        NetHelpers.WriteVector2(at, m);
        m.Write(sid);
        m.EndMessage();
        SnapToBudget.Record();
    }

    private static void SendSnap(PlayerControl viewer, PlayerControl who, Vector2 at, params ushort[] sids)
        => Send(viewer, SendOption.Reliable, m =>
        {
            foreach (ushort sid in sids) WriteSnap(m, who.NetTransform, at, sid);
        });

    /// <summary>番号 (lastSequenceId) まで受け取った、この人の一番新しい位置</summary>
    // 番号と揃った位置。ホストの画面の位置は受け取った点を追いかけている途中なので、それを今の番号で送ると、そこで止まった人がずれたまま残る
    public static Vector2 LatestPosition(PlayerControl owner)
    {
        var queue = owner.AmOwner ? null : owner.NetTransform.incomingPosQueue;
        return queue is { Count: > 0 } ? queue.ToArray()[^1] : (Vector2)owner.transform.position;
    }

    // 体を今の位置へ戻す。番号も一周させて本物の番号ちょうどへ戻すので、次の歩きの電文から客がそのまま受け取り、足の動きも向きも付く
    // (先の番号のままだと、本物の番号が追いつくまで歩きの電文が捨てられ、位置だけが滑って見える)
    private static void SendHome(PlayerControl viewer, PlayerControl owner, Vector2 at)
    {
        ushort now = owner.NetTransform.lastSequenceId;
        SendSnap(viewer, owner, at, (ushort)(now + WrapStep), (ushort)(now + WrapStep * 2), now);
    }

    // 殺し手の画面の持ち主の体を、本物の位置へ戻す (戻せないと、その画面で持ち主が分身の所に見え続けるので、財布が空でも送る)
    private static void Release(byte killerId)
    {
        if (!pins.Remove(killerId, out var pin)) return;
        released[(killerId, pin.Clone.OwnerId)] = Time.realtimeSinceStartup;
        var killer = Utils.GetPlayerById(killerId);
        var owner = Utils.GetPlayerById(pin.Clone.OwnerId);
        if (!CanReceive(killer) || owner == null || owner.Data == null || owner.Data.Disconnected) return;
        var nt = pin.Clone.cno.NetTransform;
        if (!pin.Clone.cno.IsGone && nt)
        {
            var clone = pin.Clone;
            ushort sid = clone.NextSid(killer, 1, 3);
            bool face = clone.FlipFor(killerId);
            Send(killer, SendOption.Reliable, m =>
            {
                WriteSnap(m, nt, clone.pos, sid);
                if (owner.MyPhysics.FlipX != face) WritePoints(m, nt, (ushort)(sid + 1), FacePoints(clone.pos, face));
            });
            clone.RaiseSid(killer);
        }
        // 歩いている途中なら、見えている所へ戻して、続きの歩きの電文に任せる (受け取り済みの先の位置へ飛ばさない)
        bool walking = IsWalking(owner) && !owner.AmOwner;
        if (walking) SendHome(killer, owner, owner.transform.position);
        else SendHome(killer, owner, LatestPosition(owner));
        settles.Add(new Settle
        {
            Killer = killerId, Owner = owner.PlayerId, Until = Time.realtimeSinceStartup + SettleWindow,
            WalkingSid = walking ? owner.NetTransform.lastSequenceId : null
        });
    }

    /// <summary>
    /// この人を本当に殺す電文の前に呼ぶ。分身に重ねている体を全員の画面で本物の位置へ戻す
    /// (戻さないと、その画面では殺した人と死体が分身の所に出る)
    /// </summary>
    public static void ReleaseOwner(byte ownerId)
    {
        if (pins.Count == 0) return;
        foreach (var killerId in pins.Where(p => p.Value.Clone.OwnerId == ownerId).Select(p => p.Key).ToArray()) Release(killerId);
    }

    /// <summary>客の画面で体の位置をまとめて動かす前に呼ぶ。分身に重ねている体を、全部本物の位置へ戻す</summary>
    public static void ReleaseAll()
    {
        foreach (var killerId in pins.Keys.ToArray()) Release(killerId);
    }

    private static void ReleaseClone(DecoyClone clone)
    {
        foreach (var killerId in pins.Where(p => p.Value.Clone == clone).Select(p => p.Key).ToArray()) Release(killerId);
    }

    private static void StepSettles(float now)
    {
        for (int i = settles.Count - 1; i >= 0; i--)
        {
            var t = settles[i];
            var killer = Utils.GetPlayerById(t.Killer);
            var owner = Utils.GetPlayerById(t.Owner);
            if (!CanReceive(killer) || owner == null || owner.Data == null || owner.Data.Disconnected)
            {
                settles.RemoveAt(i);
                continue;
            }
            if (IsBusy(owner))
            {
                t.Again = true;
                t.Until = now + SettleWindow;
            }
            if (now < t.Until) continue;
            settles.RemoveAt(i);
            if (t.Again || t.WalkingSid == owner.NetTransform.lastSequenceId) SendHome(killer, owner, LatestPosition(owner));
        }
    }

    // ---- キル ----

    /// <summary>
    /// 届いたキルが分身への物なら、分身に受けさせて true (本物のキルとしては扱わない)。
    /// 対象が分身の体 (ホストのキル) か、体を重ねている持ち主の時
    /// </summary>
    public static bool TryTakeKill(PlayerControl killer, PlayerControl target)
    {
        if ((all.Count == 0 && released.Count == 0) || killer == null || target == null) return false;
        DecoyClone clone;
        if (CustomNetObject.Is(target))
        {
            clone = all.FirstOrDefault(c => c.cno.NetId == target.NetId);
            if (clone == null) return false;
        }
        else
        {
            if (!pins.TryGetValue(killer.PlayerId, out var pin) || pin.Clone.OwnerId != target.PlayerId)
            {
                // 体を戻す前の画面で押されたキルが、戻した後に届いた物。通すと、離れた所にいる本物の持ち主が死ぬ
                if (!released.TryGetValue((killer.PlayerId, target.PlayerId), out float at)) return false;
                float since = Time.realtimeSinceStartup - at;
                if (since > LateKillWindow) return false;
                // 戻してすぐは、近くにいる本物と分身のどちらを狙ったのか分からない
                if (since > SwitchLockout && Vector2.Distance(killer.transform.position, target.transform.position) <= MaxKillDistance) return false;
                Logger.Info($"{killer.PlayerId} の遅れて届いた分身へのキルを捨てます", Tag);
                Refuse(killer, target);
                return true;
            }
            if (Time.realtimeSinceStartup - pin.At < SwitchLockout)
            {
                Logger.Info($"{killer.PlayerId} の入れ替えた直後のキルを断ります", Tag);
                Refuse(killer, target);
                return true;
            }
            clone = pin.Clone;
        }
        if (clone.IsGone || !clone.cno.IsLive || GameStates.InMeetingUntilRevert || GameDataSerializePatch.DontTouch || !CanKillNow(killer)
            || Vector2.Distance(killer.transform.position, clone.pos) > MaxKillDistance)
        {
            Logger.Info($"{killer.PlayerId} の分身へのキルを捨てます", Tag);
            Refuse(killer, target);
            return true;
        }
        var owner = Utils.GetPlayerById(clone.OwnerId);
        if (owner != null && CustomRoleManager.AllowsDecoyKill(killer, owner)) clone.Kill(killer);
        else Refuse(killer, target);
        return true;
    }

    // 通らなかったキルには、本編が断る時と同じ失敗の返事を返す
    private static void Refuse(PlayerControl killer, PlayerControl target)
    {
        // CNO への返事は客に届けない (CNO を狙えるのはホストだけ)
        if (killer.AmOwner) killer.isKilling = false;
        if (!CustomNetObject.Is(target)) killer.RpcFailedMurderPlayer(target);
    }

    private void Kill(PlayerControl killer)
    {
        var owner = Utils.GetPlayerById(OwnerId);
        ReleaseClone(this);
        killed = true;
        Logger.Info($"{killer.GetNameWithRole()} が {OwnerId} の分身をキル", Tag);
        // 押してもキルにならない役職 (印を付ける役職など) では、倒さずに消すだけにする
        bool isKill = (killer.GetRoleClass() as IKiller)?.IsKiller ?? true;
        if (isKill && owner != null)
        {
            try { SendKill(killer, owner); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            bodies.Add(new Body { Owner = OwnerId, Pos = pos, At = Time.realtimeSinceStartup, Local = MakeLocalBody(owner, pos) });
            new LateTask(Finish, DespawnAfterKill, "DecoyCloneDespawn");
            // 客の手元では、演出が殺し手を死体の位置へ寄せ、クールも始める。ホストの手元では演出が走らないので、同じことをする
            // (寄せないと、ホストの位置の番号が客の手元より遅れ、次の位置の電文が捨てられる)
            if (killer.AmOwner)
            {
                killer.isKilling = false;
                killer.NetTransform.SnapTo(pos);
                killer.SetKillCooldown(delay: false);
            }
            else
            {
                // 演出を受けないホストと持ち主の画面でも、殺し手を死体の位置へ動かす (殺し手の客は、次に歩くまで位置を送らない)
                killer.NetTransform.SnapTo(pos);
                if (CanReceive(owner)) SendSnap(owner, killer, pos, killer.NetTransform.lastSequenceId);
            }
        }
        else
        {
            Finish();
            if (killer.AmOwner) killer.isKilling = false;
            killer.SetKillCooldown();
        }
        Killed?.Invoke();
    }

    private void Finish()
    {
        removed = true;
        all.Remove(this);
        cno.Despawn();
        stunt?.Despawn();
    }

    // この人の画面で、代わりの体を使ってよいか。貸す人の画面では自分が死んだことになり、貸す人のそばにいる人には姿が消えて見えるので使わない
    private bool CanSeeStunt(PlayerControl viewer, PlayerControl lender)
        => viewer.PlayerId != lender.PlayerId && Far(viewer, lender.transform.position) && !SeerCamouflage.IsActive(viewer.PlayerId);

    private static bool Far(PlayerControl pc, Vector2 at) => Vector2.Distance(pc.transform.position, at) > StuntLenderRange;

    private bool CanLend(PlayerControl pc, float range = StuntLenderRange)
        => pc != null && pc.PlayerId != OwnerId && pc.IsAlive() && pc.Data != null && !pc.Data.IsDead && !pc.Data.Disconnected
           && Vector2.Distance(pc.transform.position, pos) > range;

    // 殺せる人が近づいたら、代わりに倒れる体を用意する。貸す人が近くへ来た・死んだ時は作り直す
    private void CheckStunt()
    {
        if (IsGone || !cno.IsLive || GameDataSerializePatch.DontTouch) return;
        if (stunt != null && !stunt.IsGone && CanLend(Utils.GetPlayerById(lenderId), StuntKeepRange))
        {
            if (stunt.IsLive && !stuntHidden) HideStunt(Utils.GetPlayerById(lenderId));
            return;
        }
        bool wanted = false;
        foreach (var pc in Main.AllAlivePlayerControls)
            if (pc.PlayerId != OwnerId && CanKillNow(pc) && Vector2.Distance(pc.transform.position, pos) < StuntRange) wanted = true;
        if (!wanted) return;
        var lender = Main.AllAlivePlayerControls.Where(pc => CanLend(pc)).OrderByDescending(pc => Vector2.Distance(pc.transform.position, pos)).FirstOrDefault();
        if (lender == null) return;
        stunt?.Despawn();
        stunt = CustomNetObject.CreateClone(lender, StuntSpot);
        lenderId = lender.PlayerId;
        stuntHidden = false;
    }

    // 代わりの体を、地図の外にいるうちに見えなくしておく。貸す人を少しの間だけ死亡にすると、本編が体を隠し、取り消しても隠れたまま残る
    // (隠しておかないと、倒す時に貸した人の姿が 1 コマ映る)
    private void HideStunt(PlayerControl lender)
    {
        stuntHidden = true;
        foreach (var target in Main.AllPlayerControls)
        {
            if (!CanReceive(target) || target.PlayerId == OwnerId || stunt.IsHiddenFrom(target.OwnerId) || !CanSeeStunt(target, lender)) continue;
            MarkDead(lenderId, target.PlayerId);
            Send(target, SendOption.Reliable, m => WriteData(m, lender, dead: true));
        }
    }

    private void SendKill(PlayerControl killer, PlayerControl owner)
    {
        var client = AmongUsClient.Instance;
        var body = cno.Body;
        if (!body) return;
        // 持ち主の画面では倒さずに消す (倒すと、自分の死体を自分で通報できてしまう)
        if (!owner.AmOwner) cno.HideFromClient(owner.OwnerId);
        var lender = Utils.GetPlayerById(lenderId);
        var standIn = stunt is { IsLive: true, IsGone: false } && CanLend(lender, StuntKeepRange) ? stunt : null;
        foreach (var target in Main.AllPlayerControls)
        {
            if (!CanReceive(target) || target.PlayerId == OwnerId || cno.IsHiddenFrom(target.OwnerId)) continue;
            if (standIn != null && CanSeeStunt(target, lender) && !standIn.IsHiddenFrom(target.OwnerId))
            {
                MarkDead(lenderId, target.PlayerId);
                SendStuntKill(killer, target, standIn, lender);
                cno.HideFromClient(target.OwnerId);
                continue;
            }
            var m = MessageWriter.Get(SendOption.Reliable);
            m.StartMessage(6);
            m.Write(client.GameId);
            m.WritePacked(target.GetClientId());
            m.StartMessage(1);
            m.WritePacked(body.NetId);
            m.Write(OwnerId);
            m.EndMessage();
            m.StartMessage(2);
            m.WritePacked(killer.NetId);
            m.Write((byte)RpcCalls.MurderPlayer);
            m.WriteNetObject(body);
            m.Write((int)MurderResultFlags.Succeeded);
            m.EndMessage();
            m.StartMessage(1);
            m.WritePacked(body.NetId);
            m.Write(body.PlayerId);
            m.EndMessage();
            // 分身が見えない所にいる人の画面では、その場で取り消して、持ち主の姿が消えないようにする
            if (Far(target, pos)) WriteData(m, owner);
            else MarkDead(OwnerId, target.PlayerId);
            m.EndMessage();
            client.SendOrDisconnect(m);
            m.Recycle();
        }
    }

    // 見る人の画面でこの人を死亡にする前に呼ぶ (送る途中で例外が出ても取り消せるように、送る前に覚える)。続けて死亡にした時は、後の方に合わせる
    private static void MarkDead(byte who, byte viewer) => restores[(who, viewer)] = Time.realtimeSinceStartup + RestoreDelay;

    // 代わりの体を分身の所へ置いて倒す。先に貸す人を死亡にしておくと、演出の頭で代わりの体が表示されない
    private void SendStuntKill(PlayerControl killer, PlayerControl target, CustomNetObject body, PlayerControl lender)
        => Send(target, SendOption.Reliable, m =>
        {
            WriteData(m, lender, dead: true);
            var nt = body.NetTransform;
            WriteSnap(m, nt, pos, (ushort)(nt.lastSequenceId + CloneSidStep));
            m.StartMessage(1);
            m.WritePacked(body.NetId);
            m.Write(OwnerId);
            m.EndMessage();
            m.StartMessage(2);
            m.WritePacked(killer.NetId);
            m.Write((byte)RpcCalls.MurderPlayer);
            m.WriteNetObject(body.Body);
            m.Write((int)MurderResultFlags.Succeeded);
            m.EndMessage();
            m.StartMessage(1);
            m.WritePacked(body.NetId);
            m.Write(body.Body.PlayerId);
            m.EndMessage();
        });

    private static void WriteData(MessageWriter m, PlayerControl owner, bool dead = false)
    {
        m.StartMessage(1);
        m.WritePacked(owner.Data.NetId);
        // 送信のパッチに、書き出しを止めさせない (止めると死亡のまま戻らない)。
        // 宛先 1 人への書き出しで未送信の印を消さない (消すと、ほかの客へ配る更新が届かなくなる)
        uint dirty = owner.Data.DirtyBits;
        bool wasDead = owner.Data.IsDead;
        GameDataSerializePatch.SerializeMessageCount++;
        if (dead) owner.Data.IsDead = true;
        try { owner.Data.Serialize(m, false); }
        finally
        {
            GameDataSerializePatch.SerializeMessageCount--;
            owner.Data.IsDead = wasDead;
            owner.Data.DirtyBits = dirty;
        }
        m.EndMessage();
    }

    // 借りた PlayerInfo の死亡の取り消し。会議が決まった時は、待たずに全部送る
    private static void SendRestores(float now)
    {
        if (restores.Count == 0) return;
        foreach (var key in restores.Where(x => x.Value <= now).Select(x => x.Key).ToArray())
        {
            restores.Remove(key);
            var who = Utils.GetPlayerById(key.Who);
            var viewer = Utils.GetPlayerById(key.Viewer);
            if (who != null && who.Data != null && CanReceive(viewer)) Send(viewer, SendOption.Reliable, m => WriteData(m, who));
        }
    }

    // ホストの手元の死体の絵。通報や死体を使う能力の対象にならないよう、DeadBody を外しておく
    private static GameObject MakeLocalBody(PlayerControl owner, Vector2 at)
    {
        try
        {
            var body = UnityEngine.Object.Instantiate(GameManager.Instance.deadBodyPrefab[0]);
            foreach (var r in body.bodyRenderers) owner.SetPlayerMaterialColors(r);
            owner.SetPlayerMaterialColors(body.bloodSplatter);
            var v = (Vector3)at + owner.KillAnimations[0].BodyOffset;
            v.z = v.y / 1000f;
            body.transform.position = v;
            var go = body.gameObject;
            go.tag = "Untagged";
            foreach (var c in go.GetComponentsInChildren<Collider2D>()) c.enabled = false;
            UnityEngine.Object.DestroyImmediate(body);
            return go;
        }
        catch (Exception ex)
        {
            Logger.Exception(ex, Tag);
            return null;
        }
    }

    // ---- 通報・会議 ----

    /// <summary>通報を通してよいか。分身の死体の通報は会議を開かず、その死体を消す</summary>
    public static bool AllowsReport(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (bodies.Count == 0 || reporter == null || target == null) return true;
        var from = reporter.GetTruePosition();
        float nearest = float.PositiveInfinity;
        FallenBody fallen = null;
        // 同じ色の物が並んでいたら、この人の画面でまだ通報できる物を選ぶ
        bool fresh = false;
        foreach (var b in bodies)
        {
            byte seen = b.Fallen != null && b.Owner == reporter.PlayerId ? b.Fallen.AltId : b.Owner;
            float d = Vector2.Distance(from, b.Pos);
            if (seen != target.PlayerId) continue;
            bool can = b.Fallen == null || b.Fallen.CanReport(reporter.PlayerId);
            if (can == fresh ? d >= nearest : fresh) continue;
            nearest = d;
            fresh = can;
            fallen = b.Fallen;
        }
        if (float.IsPositiveInfinity(nearest)) return true;
        if (!Utils.GetPlayerById(target.PlayerId).IsAlive())
        {
            var real = UnityEngine.Object.FindObjectsOfType<DeadBody>().FirstOrDefault(b => b != null && b.gameObject.activeSelf && b.ParentId == target.PlayerId);
            if (real != null && Vector2.Distance(from, real.TruePosition) <= nearest) return true;
            if (nearest > reporter.MaxReportDistance + DecoyBodySlack) return true;
        }
        if (fallen != null)
        {
            var reply = fallen.Answer(reporter);
            Logger.Info($"{reporter.PlayerId} が {target.PlayerId} の死体に見える物を通報: {reply}", Tag);
            if (reply == ReportReply.Erase) fallen.Remove();
            return reply == ReportReply.Open;
        }
        Logger.Info($"{reporter.PlayerId} の通報は {target.PlayerId} の分身の死体なので捨てます", Tag);
        EraseBodies(target.PlayerId);
        return false;
    }

    /// <summary>この人の分身の死体を画面から消す。本編の客の画面は、ホストの手元の死体に合わせ直すことで消える</summary>
    private static void EraseBodies(byte ownerId)
    {
        foreach (var body in bodies.Where(b => b.Owner == ownerId && b.Fallen == null).ToArray())
        {
            float wait = BodySettle - (Time.realtimeSinceStartup - body.At);
            if (wait > 0f) new LateTask(() => Erase(body), wait, "DecoyBodyErase");
            else Erase(body);
        }
    }

    private static void Erase(Body body)
    {
        // 記録は会議まで残す (画面の死体をまだ消せていない客の通報を捨てるため)
        if (!bodies.Contains(body) || GameStates.InMeetingUntilRevert) return;
        if (body.Local) UnityEngine.Object.Destroy(body.Local);
        EraseOnPeers(body);
        ClientBodySync.Request();
    }

    /// <summary>会議が決まった時。体を戻し、分身を全部消す (死体は会議の始まりに客の手元で消える)</summary>
    public static void OnReportDeadBody()
    {
        ReleaseAll();
        SendRestores(float.PositiveInfinity);
        foreach (var clone in all.ToArray()) clone.Remove();
        foreach (var fall in falls.ToArray()) fall.Remove();
        foreach (var body in bodies)
            if (body.Local) UnityEngine.Object.Destroy(body.Local);
        bodies.Clear();
    }

    // ホストがキルする時に狙える分身の体。今の狙いの人より近い時だけ返す
    private static PlayerControl HostTarget(PlayerControl killer, float killDistance, PlayerControl current)
    {
        PlayerControl best = null;
        var from = killer.GetTruePosition();
        float bestDistance = current ? Mathf.Min(killDistance, Vector2.Distance(from, current.GetTruePosition())) : killDistance;
        foreach (var clone in all)
        {
            var body = clone.cno.Body;
            if (clone.IsGone || !clone.cno.IsLive || clone.OwnerId == killer.PlayerId || !body) continue;
            var owner = Utils.GetPlayerById(clone.OwnerId);
            if (!CanBeStandIn(owner)) continue;
            var at = body.GetTruePosition();
            float d = Vector2.Distance(from, at);
            if (d > bestDistance || PhysicsHelpers.AnythingBetween(from, at, Constants.ShipAndObjectsMask, false)) continue;
            best = body;
            bestDistance = d;
        }
        return best;
    }

    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(ImpostorRole), nameof(ImpostorRole.FindClosestTarget))]
    private static class HostTargetPatch
    {
        public static void Postfix(ImpostorRole __instance, ref PlayerControl __result)
        {
            if (all.Count == 0 || !AmongUsClient.Instance.AmHost || GameManagerWindow.InWindow) return;
            var player = __instance.Player;
            if (!player || !player.AmOwner || !CanKillNow(player)) return;
            var clone = HostTarget(player, __instance.GetAbilityDistance(), __result);
            if (clone) __result = clone;
        }
    }
}
