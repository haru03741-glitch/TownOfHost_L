using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Core.Modes;
using TownOfHostL.Modules.Net;
using UnityEngine;

namespace TownOfHostL.Core;

/// <summary>
/// 名前の文字で絵を描く、偽の PlayerControl (CNO)。客の mod が無くても見える物 (ポータル・罠など) を置くのに使う。
/// ホストだけが作り、どのモードでも動く (Core の束)。役職は <see cref="Create"/> で作り、<see cref="MoveTo"/> と
/// <see cref="ChangeSprite"/> で動かし、<see cref="Despawn"/> で消す。試合が終われば全部消える。
///
/// 出し方 (公式鯖の本編のかくれんぼで客の画面に映る手順):
/// 1. PlayerPrefab を作って spawn (持ち主 -2)。公式鯖では子の 3 つの netId を空の spawn で埋める。
/// 2. 0.1 秒後、客ごとに「CNO の PlayerId をその客の ID に差し替え → MurderPlayer(FailedError) → 戻す」を送る (4 人/包み)。
/// 3. 0.4 秒後、ホストの外見を一瞬だけ「絵の名前・体の色・装飾なし」にして Data を送り、CNO をホストに変身させ、外見を戻す。
/// 4. 0.3 秒後に SnapTo をもう一度送る (ResendSprite を呼んだ物は、見た目も)。客の側は spawn で通し番号が 1 つ進んでいるので、これが無いと映らない。
///
/// 公式鯖のキックを避ける決まり:
/// - イントロが終わってから 13 秒、会議 (追放の演出を含む) が明けてから 10 秒は出さない。
/// - 出すのは 1 体ずつ。次は前の可視化から max(0.2 秒, 客の数 / 12) 空ける (可視化は 1 秒に 12 人分まで)。
/// - 客が 0 人なら可視化の包みは送らない (空の包みは切断される)。
/// - SnapTo は <see cref="SnapToBudget"/> から払う。見た目の包みは順番に意味があるので、分割されない 1000 バイト以下に収める。
/// - 客の操作が CNO を指すことがある (客の手元の一覧には残る)。キルや変身の対象が CNO なら受け付けない。
///
/// 客の画面では体も描かれる。本編 (2026 年版) では体だけを消す手段が無い (死んだ扱いにすると、生きている人からは
/// 名前ごと隠れる)。そこで体は絵より北 (<see cref="Lift"/>) の画面の外へ置き、名前の文字だけを voffset で絵の場所へ戻す。
/// 前後は体の y で決まる (z = y / 1000、名前の文字は体より 0.5 手前) ので、絵は体の手前・全員の名前の奥になる。
/// 体そのものを使う物 (死体の作り直しの殺し手・分身) は、体を絵の所に置く。
/// TOHL のホストと客の画面では、絵を持つ CNO の体の描画を手元で止める (<see cref="HideSpriteBodies"/>。分身は除く)。
///
/// 謝辞: 名前で絵を描く CNO は MoreGamemodes (Rabek009, GPL-3.0) の AllObjects が元で、
/// 公式鯖で通る形 (空の spawn・開始と会議明けの待ち) は Endless Host Roles (Gurge44, GPL-3.0) の CustomNetObject に倣った。
/// PlayerId を 200〜253 で回して使う形は End K not に倣った。
/// </summary>
[PatchBundle(PatchBundles.Core)]
public sealed class CustomNetObject
{
    private const string Tag = "CNO";
    /// <summary>絵の前に付ける改行。名前の位置を測る時は、絵の前にこれを付けて測る。</summary>
    public const string SpriteNamePrefix = "<size=14><br></size>";
    // 本物のプレイヤーは 0〜14。CNO は 100〜251 を回して使う (本編は同じ ID を消してすぐ出すと 2 回目を無視する)。
    // 252〜255 は本編の投票の印 (死者・スキップ・未投票など) と同じ値なので使わない
    public const byte MinPlayerId = 100;
    private const byte MaxPlayerId = 251;
    /// <summary>本編の色の番号 (Palette.PlayerColors)。</summary>
    public const byte ColorBlack = 6, ColorPurple = 8;
    /// <summary>
    /// 体を絵から北へ離す距離の刻み。体がいつも y = <see cref="BandBottom"/>〜<see cref="MaxCoordinate"/> (どのマップからも映らない高さ) に
    /// 来るよう、絵の高さに応じて何倍かにする。
    /// </summary>
    private const float Lift = 18f;
    private const float BandBottom = 32f;
    // 動いている物は、体がここより下がるまで距離を変えない (境目で揺れる物が見た目を送り直し続けないように)
    private const float BandSlack = 31f;
    // 名前の文字は縦の中央揃えなので、voffset で下げた分の半分だけ動く (絵の大きさ・行の数を変えても同じ。2026-12-01 実測)
    private const float ShiftPerEm = 0.0805f;
    // 行の間隔を決めていない複数行の絵は、自動の行間に下げた分が足されて行がばらばらになるので、間隔を決める
    // 名前の文字の大きさ (本編の名前の文字。下げる voffset の em はこの大きさで数える)。測れない時の値
    private const float DefaultNameSize = 2.25f;
    // 絵の中で行ごとに上下をずらしている所 (「<size=数><voffset=数em>」の組)。voffset は前の物を上書きするので、ここにも下げる分を足す
    private static readonly System.Text.RegularExpressions.Regex SizedVoffset = new(@"<size=(\d+(?:\.\d+)?)><voffset=(-?\d+(?:\.\d+)?)em>");
    private static string Lowered(string sprite, int level, float nameSize)
    {
        float lower = -level * Lift / ShiftPerEm;
        if (level != 0 && sprite.Contains("<voffset"))
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            sprite = SizedVoffset.Replace(sprite, m =>
            {
                float size = float.Parse(m.Groups[1].Value, inv);
                float off = float.Parse(m.Groups[2].Value, inv);
                if (size <= 0f) return m.Value;
                return FormattableString.Invariant($"<size={m.Groups[1].Value}><voffset={off + lower * nameSize / size:0.###}em>");
            });
        }
        return FormattableString.Invariant($"<voffset={lower:0.#}em>")
            + (sprite.Contains('\n') && !sprite.Contains("<line-height") ? "<line-height=100%>" : "") + sprite;
    }
    // 電文で送れる座標の端 (本編の NetHelpers)
    private const float MaxCoordinate = 50f;
    // spawn 前の置き場 (誰にも見えない所)
    private static readonly Vector2 Hidden = new(50f, 50f);

    private const float AfterIntro = 13f;
    private const float AfterMeeting = 10f;
    // 1 体ずつ出す間隔。一度にたくさん出すと MOD なしの客が落ちると報告があったので、間を空ける (2026-12-12)
    private const float MinSpawnGap = 0.5f;
    private const float VisibilityPerSecond = 8f;
    private const int VisibilityTargetsPerEnvelope = 4;
    private const float VisibilityDelay = 0.1f;
    // spawn から見た目までが短いと、重い客の手元では見た目が届いた時に CNO がまだ無く、絵が出ないまま残る
    // (2026-12-02 実測: 録画で重くした Android 3 台で、0.15 秒だと 18 体中 1〜8 体が出ない・0.4 秒だと全部出る)
    private const float SpriteDelay = 0.4f;
    private const float ResnapDelay = 0.3f;
    // 見た目の包みの間隔 (全 CNO で)
    private const float SpritePacketGap = 0.2f;
    // 見た目の包みは財布から払い、空なら待たせる (待つ間に変わった絵は最新の 1 枚だけ送る)。間を空けるだけだと、絵を変え続けた時に
    // 毎秒 4KB を送り続け、細い回線の客では送り直しが積み重なって 30 秒ほどで切れた (取りこぼし 15%・毎秒 6KB で実測)。
    // 客の回線の詰まりはホストからは見えない (受け取りの返事をするのは鯖) ので、量そのものを抑える。波動砲 1 発は財布の中に収まる
    // まだ出ていない物がある間は、初めの 1 枚の分 (SpriteReserve) を残し、動く絵より先に出す
    private const float SpriteBurst = 6000f, SpriteRefill = 1500f, SpriteReserve = 900f;
    private static float spriteTokens = SpriteBurst, spriteTokensAt;
    // 今、見た目を送り直す番の物 (いちばん長く送っていない物)
    private static CustomNetObject spriteTurn;
    // 動かしている間の SnapTo の間隔と、止まってから最後の位置を確かに送り直すまでの間
    private const float MoveSendGap = 0.1f;
    private const float SettleDelay = 0.5f;
    // 包みの残りはホストの名前と装飾の ID で約 330 バイト。分割の境 (1000) に届かないよう、絵はここまでにする
    private const int MaxSpriteBytes = 600;
    private const int MaxPacketBytes = 1000;
    // 1 つの包みで変身させる CNO の数。ノヴァのビーム (24 体) を 1 つで送った直後に、MOD なしの客が全員落ちたことがあるので、
    // 数体ずつに分けて SpritePacketGap おきに送る
    // (2026-12-12: 一度にたくさん変えると落ちると報告があったので 6 から 3 へ)
    private const int MaxShapeshiftsPerPacket = 3;
    // 同時に置ける CNO の数。客の画面では 1 体ずつがプレイヤーなので、数に比例して MOD なしの客の fps が落ちる
    // (2026-12-03 実機: 0 体 55〜60 → 54 体 38〜53 → 100 体 26〜39 → 150 体 20〜30・どれも切断なし・画面の外でも同じ)。
    // 会議の後は全部が位置を送り直し、SnapToBudget (100 本) から払うので、それに収まる 80 体にする (ノヴァのビーム 3 人分 75 体が入る)。
    // MOD なしの客が落ちたのは同時にいる数ではなく、一度にまとめて送った時 (spawn・可視化・変身・位置・消す電文)。
    // それは MinSpawnGap・MaxShapeshiftsPerPacket で間を空け、位置と消す電文は 1 つの包みにまとめて防ぐ (2026-12-15・12-25 見直し)
    private const int MaxObjects = 80;
    // 位置 (SnapTo) と消す電文は、1 つの包みにこの数までまとめ、包みの間を空ける。1 体に 1 通ずつ送ると、
    // 40 体を動かすだけで一瞬に 80 通を超え、回線の悪い客で取りこぼしと送り直しが積み重なる (2026-12-25 に取りこぼし 10% の回線で実測)
    private const int BatchSize = 10;
    private const float SnapPacketGap = 0.05f, DespawnPacketGap = 0.1f;
    // Hazel は届いた順に渡すので、spawn の包みが取りこぼされて送り直しになると、可視化と見た目が先に着く。本編は相手のいない電文を
    // 少し待って捨てるため、その客の画面では中身の無い体が残り、変身の処理が例外で止まる (取りこぼし 5〜10% の回線で 40 体に 1〜4 体)。
    // そこで出し終えて少したった物は、可視化と見た目をもう一度送る。可視化は客 1 人に 1 通へまとめる
    private const float RepairDelay = 2.5f, RepairSweepGap = 5f, RepairPacketGap = 0.1f, RepairSpriteDelay = 0.7f;
    private const int RepairBatch = 24;
    // 鯖からの受け取りの返事がたまっている・途切れている・この 1 秒に送りすぎている間は、新しく出さず、見た目も変えない
    private const int BusyPending = 24, BusyMissedPings = 3, BusyBytes = 16 * 1024;
    private const float BusySpriteWait = 3f;
    // 可視化の包みの間隔 (客が多い時、1 体分の包みを同じ瞬間に何通も送らない)
    private const float VisibilityEnvelopeGap = 0.05f;

    // 会議が始まると、客は手元の一覧の全員 (CNO も) を席へ動かし、通し番号を進める。会議の画面が開いた後と、会議の後に位置を送り直す。
    // ホストの手元の CNO は一覧に無く番号が進まないので、送り直す前に客を追い越す分だけ進める
    private const float SeatDelay = 4f;
    private const ushort SeatSidStep = 4;

    private enum State { Waiting, Spawned, Visible, Sprited, Live, Gone }

    private static readonly List<CustomNetObject> all = new();
    private static readonly HashSet<byte> usedIds = new();
    private static byte nextId = MaxPlayerId;
    private static float? introEndedAt;
    private static float lastMeetingAt = float.NegativeInfinity;
    private static float nextSpawnAt;
    private static float nextSpritePacketAt;
    // 会議中 (追放の演出を含む) は見た目の包みを送らない。名前を戻す側の PlayerInfo が会議中は送られず、絵の名前がホストに残るため
    private static bool inMeeting;
    private static float seatFixAt = float.PositiveInfinity;
    // まとめて同じ絵に変える CNO (ChangeSpriteAll)。1 つの包みで送る
    private static List<CustomNetObject> pendingGroup;
    private static float nextSnapPacketAt, nextDespawnPacketAt;
    // 直しの途中の物・相手と、次に送る相手の番号
    private static List<CustomNetObject> repairing;
    private static List<PlayerControl> repairTargets;
    private static int repairIndex;
    private static float nextRepairAt;
    private static bool busy;
    private static float busyCheckAt;
    // 消す電文の順番待ち (netId)。BatchSize ずつ 1 つの包みで送る
    private static readonly Queue<uint> despawnQueue = new();

    private State state = State.Waiting;
    private PlayerControl pc;
    private byte playerId;
    private float stepAt;
    private string pendingSprite;
    private bool moved;
    private bool seated;
    private float lastSnapAt = float.NegativeInfinity;
    private float settleAt = float.PositiveInfinity;
    // 可視化を送り終えた客の数 (包みを間を空けて送る)
    private int visibilitySent;
    private List<PlayerControl> visibilityTargets;
    // この人の画面にだけ出す (ほかの客へは出し終えてから消す)。null なら全員
    private byte? onlyVisibleTo;
    // この条件に合う人の画面には出さない (出し終えてから消す)。null なら全員に出す
    private Func<PlayerControl, bool> hiddenFrom;
    // 消す電文を送った客 (clientId)。その客の手元に、この CNO はもう無い
    private HashSet<int> hiddenClients;
    // 出し終えたら消す電文を送る客 (出し終える前に HideFromClient で頼まれた分)
    private HashSet<int> hideRequests;
    // spawn から可視化までの待ちに足す秒数
    private float visibilityHold;
    private bool resendSprite;
    private float repairAt = float.PositiveInfinity;
    // 直しのための見た目の送り直し。ほかに送る絵が無く、財布に余裕がある時だけ送る
    private bool repairSprite;
    private float lastSpriteAt = float.NegativeInfinity;

    public Vector2 Position { get; private set; }
    public string Sprite { get; private set; }
    private readonly byte bodyColorId;
    /// <summary>客の画面に出し終えた。</summary>
    public bool IsLive => state == State.Live;
    public bool IsGone => state == State.Gone;
    /// <summary>まだ spawn していない (消しても客には何も届いていない)。</summary>
    public bool IsWaiting => state == State.Waiting;
    /// <summary>
    /// 絵の名前を載せたホストの PlayerInfo を書き出している間だけ真。PlayerInfo の送信を書き換えるパッチ
    /// (送る間だけ本当の名前に戻す物など) は、この間は手を出さない。
    /// </summary>
    public static bool SerializingSprite { get; private set; }

    /// <summary>spawn した後の netId。spawn する前と消した後は 0。</summary>
    public uint NetId => pc ? pc.NetId : 0u;

    /// <summary>spawn した直後 (<see cref="NetId"/> が決まった時) に 1 回呼ぶ。MOD の客へ netId を渡す演出に使う。</summary>
    public Action<CustomNetObject> Spawned { get; set; }

    // 生きている人にそっくりの体 (CreateClone)。この人の PlayerInfo を客の手元で借りる
    private PlayerControl cloneOf;

    /// <summary>ホストの手元の体 (出していなければ null)</summary>
    public PlayerControl Body => pc ? pc : null;

    // 体を絵の所に置く (体そのものを使う物)
    private readonly bool bodyAtSprite;
    private int liftLevel = 2;

    // 距離を選び直す。変わったら true。地図の外へ置く物はそのまま
    private bool ChooseLift() => ChooseLift(Position.y);

    private bool ChooseLift(float spriteY)
    {
        if (bodyAtSprite || spriteY >= BandBottom) return false;
        float y = spriteY + liftLevel * Lift;
        if (y >= BandSlack && y <= MaxCoordinate) return false;
        liftLevel = Mathf.CeilToInt((BandBottom - spriteY) / Lift);
        return true;
    }

    /// <summary>
    /// 体の位置 (電文で送る座標)。地図の外に置いた物 (<see cref="MaxCoordinate"/> を超える) は端に留める
    /// </summary>
    public Vector2 BodyPosition => WaitsOutside ? Hidden : bodyAtSprite || cloneOf is not null ? Position : new(Position.x, Mathf.Min(Position.y + liftLevel * Lift, MaxCoordinate));

    // 見る人を絞る物は、ほかの客から消し終えるまで地図の外で待つ (先に置くと、消すまでの間ほかの人に見える)
    private bool WaitsOutside => !bodyAtSprite && state != State.Live && (onlyVisibleTo != null || hiddenFrom != null);

    private CustomNetObject(string sprite, Vector2 position, byte bodyColorId, bool bodyAtSprite)
    {
        this.bodyAtSprite = bodyAtSprite;
        Sprite = ClampSprite(sprite);
        Position = position;
        this.bodyColorId = bodyColorId;
        ChooseLift();
    }

    /// <summary>
    /// CNO を作る。出すのは決まりを満たした時 (イントロ明け 13 秒など) なので、すぐには映らない。
    /// ホストで試合中でなければ null。体は画面の外にあるが、<paramref name="bodyAtSprite"/> なら絵の所にあり、
    /// 客の画面では絵の下に <paramref name="bodyColorId"/> の色で見える。
    /// </summary>
    public static CustomNetObject Create(string sprite, Vector2 position, byte bodyColorId = ColorBlack, bool bodyAtSprite = false)
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || GameSession.Current == null || !PlayerControl.LocalPlayer) return null;
        if (all.Count >= MaxObjects)
        {
            Log.Warn(Tag, $"CNO が多すぎるので作りません ({all.Count} 体)");
            return null;
        }
        var obj = new CustomNetObject(sprite, position, bodyColorId, bodyAtSprite);
        all.Add(obj);
        return obj;
    }

    /// <summary>
    /// 生きている <paramref name="who"/> にそっくりの体を作る。絵は持たない (ChangeSprite は使えない)。出す時期の決まりは <see cref="Create"/> と同じ。
    /// 客の手元の体は who の PlayerInfo を借りるので、who が死ぬと生きている人の画面から消える。
    /// 借りた人と同じ人への変身は「変身していない」扱いになるので、後で PlayerInfo を送り直しても見た目の情報が欠けない
    /// (欠けると、キルの演出の終わりが例外で止まり、死体が通報できないまま残る)。
    /// </summary>
    public static CustomNetObject CreateClone(PlayerControl who, Vector2 position)
    {
        if (!who || who.Data == null) return null;
        var obj = Create("", position, bodyAtSprite: true);
        if (obj != null) obj.cloneOf = who;
        return obj;
    }

    private bool CloneReady => cloneOf && cloneOf.Data != null && !cloneOf.Data.IsDead && !cloneOf.Data.Disconnected;

    /// <summary>
    /// 出し終えた体を points の順に歩かせる (本編の歩きと同じ位置の電文。客の画面では足の動きと向きも付く)。点は本編と同じ細かさ (30 分の 1 秒ごと) で渡す。
    /// 取りこぼしてよい送り方で送る
    /// </summary>
    public void WalkAlong(Vector2[] points)
    {
        if (state != State.Live || !pc || points.Length == 0) return;
        var client = AmongUsClient.Instance;
        var nt = pc.NetTransform;
        // 客の側の番号は spawn の分だけ先にいる
        ushort first = (ushort)(nt.lastSequenceId + 4);
        var w = MessageWriter.Get(SendOption.None);
        w.StartMessage(5);
        w.Write(client.GameId);
        w.StartMessage(1);
        w.WritePacked(nt.NetId);
        w.Write(first);
        w.WritePacked(points.Length);
        foreach (var p in points) NetHelpers.WriteVector2(p, w);
        w.EndMessage();
        w.EndMessage();
        client.SendOrDisconnect(w);
        w.Recycle();
        Position = points[^1];
        nt.SnapTo(Position, (ushort)(first + points.Length));
    }

    // 体を cloneOf に変身させる (最初の位置も同じ包みで送る)
    private void SendCloneLook(float now)
    {
        var client = AmongUsClient.Instance;
        var nt = pc.NetTransform;
        var w = MessageWriter.Get(SendOption.Reliable);
        w.StartMessage(5);
        w.Write(client.GameId);
        if (CloneReady)
        {
            try
            {
                pc.Shapeshift(cloneOf, false);
                pc.cosmetics.currentBodySprite.BodySprite.color = Color.white;
                pc.Visible = true;
            }
            catch (Exception ex)
            {
                Log.Warn(Tag, $"手元の変身: {ex.Message}");
            }
            w.StartMessage(2);
            w.WritePacked(pc.NetId);
            w.Write((byte)RpcCalls.Shapeshift);
            w.WriteNetObject(cloneOf);
            w.Write(false);
            w.EndMessage();
        }
        nt.SnapTo(Position);
        w.StartMessage(2);
        w.WritePacked(nt.NetId);
        w.Write((byte)RpcCalls.SnapTo);
        NetHelpers.WriteVector2(Position, w);
        w.Write(nt.lastSequenceId);
        w.EndMessage();
        w.EndMessage();
        client.SendOrDisconnect(w);
        w.Recycle();
        SnapToBudget.Record();
        nextSpritePacketAt = now + SpritePacketGap;
        state = State.Sprited;
        stepAt = now + ResnapDelay;
    }

    /// <summary>この PlayerControl は CNO か。客から来た操作の対象を確かめるのに使う。</summary>
    public static bool Is(PlayerControl pc) => pc && pc.PlayerId >= MinPlayerId;

    /// <summary>
    /// この人の画面にだけ出す。出す前に呼ぶ。ほかの客には、可視化と見た目を送り終えてから消す電文を送る
    /// (可視化の前に止めると、客の手元で CNO のプレイヤーの情報の待ちが終わらず、30 秒で切れる)。
    /// ホストが見る人でなければ、ホストの手元では隠す。
    /// </summary>
    public void ShowOnlyTo(byte playerId)
    {
        if (state != State.Waiting) Log.Warn(Tag, "ShowOnlyTo は出す前に呼ぶ");
        onlyVisibleTo = playerId;
    }

    /// <summary>
    /// 条件に合う人の画面には出さない。出す前に呼ぶ。条件は出し終えた時に 1 回だけ見て、合う客にだけ消す電文を送る
    /// (先に止められない理由は <see cref="ShowOnlyTo"/> と同じ)。ホストが条件に合えば、ホストの手元では隠す。
    /// </summary>
    public void HideFrom(Func<PlayerControl, bool> who)
    {
        if (state != State.Waiting) Log.Warn(Tag, "HideFrom は出す前に呼ぶ");
        hiddenFrom = who;
    }

    /// <summary>
    /// 出した後でも、この客の画面からだけ消す。出し終える前に呼ぶと、出し終えた時に消す
    /// (先に消せない理由は <see cref="ShowOnlyTo"/> と同じ)。
    /// </summary>
    public void HideFromClient(int clientId)
    {
        if (state == State.Gone || clientId < 0 || IsHiddenFrom(clientId)) return;
        if (state != State.Live)
        {
            (hideRequests ??= new()).Add(clientId);
            return;
        }
        if (!pc) return;
        var client = AmongUsClient.Instance;
        if (!client || client.GetClient(clientId) == null) return;
        SendDespawnTo(clientId);
    }

    /// <summary>この客には消す電文を送ってある (客の手元に、この CNO の体は無い)</summary>
    public bool IsHiddenFrom(int clientId) => hiddenClients != null && hiddenClients.Contains(clientId);

    /// <summary>
    /// spawn から可視化までの待ちを延ばす。出す前に呼ぶ。可視化するまで、客の手元の体はプレイヤーの情報を持たない。
    /// 待たせている間は、ほかの CNO を出さない。
    /// </summary>
    public void DelayVisibility(float seconds)
    {
        if (state != State.Waiting) Log.Warn(Tag, "DelayVisibility は出す前に呼ぶ");
        visibilityHold = Mathf.Max(0f, seconds);
    }

    /// <summary>
    /// 出し終える時に、見た目をもう一度送る。出す前に呼ぶ。見た目の包みが 1 体につき 2 通になるので、長く残って目に付く物にだけ使う。
    /// 本編の客は、体の初期化が終わった時に可視化で借りた人の外見を付ける。客の画面が止まって可視化と最初の見た目を
    /// 同じフレームで処理すると、初期化が見た目の後に走り、その客の画面では借りた人の姿のまま残る。
    /// </summary>
    public void ResendSprite()
    {
        if (state != State.Waiting) Log.Warn(Tag, "ResendSprite は出す前に呼ぶ");
        resendSprite = true;
    }

    /// <summary>出し終えた物の見た目を、もう一度送る。客の画面が長く止まって、絵が入らずに残った時の直し。</summary>
    public void RefreshSprite()
    {
        if (state == State.Live) pendingSprite = Sprite;
    }

    /// <summary>位置の電文の宛先 (spawn する前と消した後は null)</summary>
    public CustomNetworkTransform NetTransform => pc ? pc.NetTransform : null;

    /// <summary>客の手元に体がある CNO (出している途中の物を含む)</summary>
    public static IEnumerable<CustomNetObject> Bodies
    {
        get
        {
            foreach (var obj in all)
                if (obj.state != State.Waiting && obj.state != State.Gone && obj.pc) yield return obj;
        }
    }

    public void MoveTo(Vector2 position)
    {
        if (state == State.Gone) return;
        Position = position;
        moved = true;
        // 出し終えてからもう一度見た目を送る (出す前なら、出す時の見た目が変わるだけ)
        if (ChooseLift() && state is (State.Sprited or State.Live)) pendingSprite = Sprite;
    }

    /// <summary>
    /// 地図の外に置いてある物を、次に <paramref name="position"/> へ出す用意をする。体を離す距離が変わるなら見た目を先に送り、
    /// <see cref="MoveTo"/> した時にすぐその場所へ出るようにする。
    /// </summary>
    public void PrepareAt(Vector2 position)
    {
        if (state == State.Gone || Position.y < BandBottom) return;
        if (ChooseLift(position.y) && state is (State.Sprited or State.Live)) pendingSprite = Sprite;
    }

    public void ChangeSprite(string sprite)
    {
        if (state == State.Gone) return;
        sprite = ClampSprite(sprite);
        if (sprite == Sprite && pendingSprite == null) return;
        Sprite = sprite;
        // 出す前なら、出す時の絵が変わるだけ。最初の絵を送った後 (Sprited) は、出し終えてから送り直す
        if (state is State.Sprited or State.Live) pendingSprite = sprite;
    }

    /// <summary>
    /// いくつかの CNO を同じ絵に変える。出し終えた物は、ホストの外見を 1 回書き換えて全部を変身させる 1 つの包みで送る
    /// (1 体ずつ送ると、包みの間隔のぶん全部が変わるまで時間がかかる)。まだ出していない物は、出す時の絵が変わる。
    /// 体の色と体の置き方は先頭の物で送るので、どちらも同じ物だけを渡す。
    /// </summary>
    public static void ChangeSpriteAll(IEnumerable<CustomNetObject> objs, string sprite)
    {
        sprite = ClampSprite(sprite);
        var live = new List<CustomNetObject>();
        foreach (var obj in objs)
        {
            if (obj == null || obj.state == State.Gone) continue;
            // まとめに入る物だけ 1 体ずつの送りを取り消す (同じ絵でまだ送っていない物は、そのまま送らせる)
            if (obj.state == State.Live && obj.Sprite != sprite)
            {
                obj.pendingSprite = null;
                live.Add(obj);
            }
            obj.Sprite = sprite;
        }
        if (live.Count == 0) return;
        if (pendingGroup != null)
        {
            pendingGroup.RemoveAll(live.Contains);
            // 前のまとめがまだ送られていなければ、残りは 1 体ずつの送り方へ回す
            foreach (var o in pendingGroup) if (o.state == State.Live) o.pendingSprite = o.Sprite;
            pendingGroup = null;
        }
        pendingGroup = live;
    }

    public void Despawn() => Despawn(sendToServer: true);

    private void Despawn(bool sendToServer)
    {
        if (state == State.Gone) return;
        var was = state;
        state = State.Gone;
        all.Remove(this);
        pendingGroup?.Remove(this);
        if (was == State.Waiting) return;
        try
        {
            if (pc)
            {
                uint netId = pc.NetId;
                var client = AmongUsClient.Instance;
                // 消す電文は順番待ちに入れ、まとめて送る (たくさん一度に消す時に、同じ瞬間に何十通も送らない)
                if (sendToServer && client && client.AmConnected) despawnQueue.Enqueue(netId);
                if (client) client.RemoveNetObject(pc);
                UnityEngine.Object.Destroy(pc.gameObject);
                Log.Info(Tag, $"消した netId={netId} id={playerId}");
            }
        }
        catch (Exception ex)
        {
            Log.Exception(Tag, ex);
        }
        finally
        {
            pc = null;
            usedIds.Remove(playerId);
        }
    }

    // 順番待ちの消す電文を、BatchSize 体ずつの包みで送る
    private static void SendQueuedDespawns(bool everything)
    {
        var client = AmongUsClient.Instance;
        if (!client || !client.AmConnected)
        {
            despawnQueue.Clear();
            return;
        }
        while (despawnQueue.Count > 0)
        {
            var msg = MessageWriter.Get(SendOption.Reliable);
            msg.StartMessage(5);
            msg.Write(client.GameId);
            for (int n = 0; n < BatchSize && despawnQueue.Count > 0; n++)
            {
                msg.StartMessage(5);
                msg.WritePacked(despawnQueue.Dequeue());
                msg.EndMessage();
            }
            msg.EndMessage();
            client.SendOrDisconnect(msg);
            msg.Recycle();
            if (!everything) return;
        }
    }

    private static void DespawnAll(bool sendToServer)
    {
        foreach (var obj in all.ToArray()) obj.Despawn(sendToServer);
        // 試合の終わりは毎フレームの送りが止まるので、残りをここで送り切る (送らない時は捨てる)
        if (sendToServer) SendQueuedDespawns(everything: true);
        despawnQueue.Clear();
        all.Clear();
        usedIds.Clear();
        nextId = MaxPlayerId;
        pendingGroup = null;
        introEndedAt = null;
        lastMeetingAt = float.NegativeInfinity;
        spriteTokens = SpriteBurst;
        spriteTurn = null;
        nextSpawnAt = nextSpritePacketAt = nextSnapPacketAt = nextDespawnPacketAt = nextRepairAt = 0f;
        repairing = null;
        busy = false;
        seatFixAt = float.PositiveInfinity;
        shiftKeyLost.Clear();
    }

    // ---- 客の手元の体が読む外見 ----

    // 客の手元の CNO は「変身中」で、可視化で借りた人の PlayerInfo にある変身中の外見を読む。これが消えると、会議の始まりに
    // 本編が全員の体を戻す所 (ResetForMeeting) が CNO の番で例外で止まり、その客の画面では死体が片付かず、会議の画面も出ない。
    // 消えるのは 2 つの時: PlayerInfo を受け取った時 (外見を全部入れ替える) と、借りた人が変身を解いた時。
    // そこで、CNO がある間の PlayerInfo には変身中の外見をいつも入れ (ShiftKeyPatch)、変身を解いた人の PlayerInfo は送り直す

    // 変身を解いた人と、PlayerInfo を送り直す時刻
    private static readonly Dictionary<byte, float> shiftKeyLost = new();
    // 変身の演出が終わって、客の手元で外見が外れるまで
    private const float RevertDelay = 1.5f;

    /// <summary>変身を解いた人の PlayerInfo の送り直しを待っている。この間に会議の始まりを客へ送る時は、先に届くのを待つ</summary>
    public static bool AwaitsShiftKeys => shiftKeyLost.Count > 0;

    private static bool AnyBody()
    {
        foreach (var obj in all)
            if (obj.state != State.Waiting && obj.state != State.Gone && obj.pc) return true;
        return false;
    }

    private static void ResendLostShiftKeys(float now)
    {
        if (shiftKeyLost.Count == 0 || inMeeting || AntiBlackout.IsCached || GameDataSerializePatch.DontTouch) return;
        foreach (byte id in shiftKeyLost.Where(kv => now >= kv.Value).Select(kv => kv.Key).ToArray())
        {
            shiftKeyLost.Remove(id);
            SendInfo(Players.All.FirstOrDefault(p => p && p.PlayerId == id));
        }
    }

    // 会議の始まりの直前に、送り直しを待っている人の分を送り切る
    private static void FlushLostShiftKeys()
    {
        // 今は PlayerInfo を書き出せない (中身が空になる)
        if (GameDataSerializePatch.DontTouch) return;
        foreach (byte id in shiftKeyLost.Keys.ToArray())
        {
            shiftKeyLost.Remove(id);
            var who = Players.All.FirstOrDefault(p => p && p.PlayerId == id);
            if (!who) continue;
            // 変身を解く演出の途中なら、先に解き終えさせる (後から演出が終わっても、もう外見は外れない)
            if (who.shapeshifting)
            {
                var client = AmongUsClient.Instance;
                var w = MessageWriter.Get(SendOption.Reliable);
                w.StartMessage(5);
                w.Write(client.GameId);
                w.StartMessage(2);
                w.WritePacked(who.NetId);
                w.Write((byte)RpcCalls.Shapeshift);
                w.WriteNetObject(who);
                w.Write(false);
                w.EndMessage();
                w.EndMessage();
                client.SendOrDisconnect(w);
                w.Recycle();
            }
            SendInfo(who);
        }
    }

    private static void SendInfo(PlayerControl who)
    {
        if (!who || who.Data == null || who.Data.Disconnected) return;
        var client = AmongUsClient.Instance;
        var data = who.Data;
        // ここで書き出しても、ほかの更新を配る予定は消さない
        uint dirty = data.DirtyBits;
        var w = MessageWriter.Get(SendOption.Reliable);
        GameDataSerializePatch.SerializeMessageCount++;
        try
        {
            w.StartMessage(5);
            w.Write(client.GameId);
            w.StartMessage(1);
            w.WritePacked(data.NetId);
            data.Serialize(w, false);
            w.EndMessage();
            w.EndMessage();
            client.SendOrDisconnect(w);
            Log.Info(Tag, $"変身を解いた人の PlayerInfo を送り直した id={who.PlayerId}");
        }
        finally
        {
            GameDataSerializePatch.SerializeMessageCount--;
            data.DirtyBits = dirty;
            w.Recycle();
        }
    }

    // ---- 毎フレーム ----

    private static void Update()
    {
        float now = Time.realtimeSinceStartup;
        // CNO が 1 体も無い会議でも数えておく (会議の後に作った CNO を、明けて 10 秒の間に出さないため)
        bool wasInMeeting = inMeeting;
        inMeeting = MeetingHud.Instance || ExileController.Instance;
        if (inMeeting != wasInMeeting) seatFixAt = inMeeting ? now + SeatDelay : now;
        if (GameSession.Current != null && inMeeting) lastMeetingAt = now;
        if (despawnQueue.Count > 0 && now >= nextDespawnPacketAt)
        {
            SendQueuedDespawns(everything: false);
            nextDespawnPacketAt = now + DespawnPacketGap;
        }
        if (all.Count == 0) return;
        var client = AmongUsClient.Instance;
        if (!client || !client.AmHost || GameSession.Current == null || !PlayerControl.LocalPlayer) return;

        ResendLostShiftKeys(now);
        CheckBusy(now, client);

        if (now >= seatFixAt)
        {
            seatFixAt = float.PositiveInfinity;
            foreach (var obj in all)
            {
                if (obj.state == State.Waiting || !obj.pc || obj.cloneOf is not null) continue;
                obj.pc.NetTransform.lastSequenceId += SeatSidStep;
                obj.seated = true;
            }
        }

        spriteTokens = Mathf.Min(SpriteBurst, spriteTokens + (now - spriteTokensAt) * SpriteRefill);
        spriteTokensAt = now;
        bool canSprite = now >= nextSpritePacketAt && !inMeeting && !busy && spriteTokens > (all.Exists(o => o.state is State.Waiting or State.Spawned or State.Visible) ? SpriteReserve : 0f);
        spriteTurn = canSprite ? NextSprite() : null;

        if (pendingGroup != null && canSprite)
        {
            var group = pendingGroup;
            pendingGroup = null;
            group.RemoveAll(o => o.state != State.Live || !o.pc);
            // 体を離す距離が違う物は、見た目の文字が違うので次の包みに分ける
            var rest = group.FindAll(o => o.liftLevel != group[0].liftLevel);
            group.RemoveAll(rest.Contains);
            if (group.Count > MaxShapeshiftsPerPacket)
            {
                rest.InsertRange(0, group.GetRange(MaxShapeshiftsPerPacket, group.Count - MaxShapeshiftsPerPacket));
                group = group.GetRange(0, MaxShapeshiftsPerPacket);
            }
            if (rest.Count > 0)
            {
                // 送る前に新しいまとめが来たら、ChangeSpriteAll が残りを 1 体ずつの送りへ回す
                pendingGroup = rest;
            }
            if (group.Count > 0)
            {
                try { SendSprite(now, group[0].Sprite, group[0].bodyColorId, group, first: null); }
                catch (Exception ex) { Log.Exception(Tag, ex); }
            }
        }

        // 可視化を待たせている物 (DelayVisibility) がある間は、次を出さない。回す順に任せると、後に作った物が先に回って出る
        bool spawning = false;
        foreach (var obj in all)
        {
            if (obj.state != State.Spawned || obj.visibilityHold <= 0f) continue;
            spawning = true;
            break;
        }
        // Tick の中で消えると all から抜けるので、後ろから回す
        for (int i = all.Count - 1; i >= 0; i--)
        {
            if (i >= all.Count) continue;
            var obj = all[i];
            try
            {
                obj.Tick(now, ref spawning);
            }
            catch (Exception ex)
            {
                Log.Exception(Tag, ex);
                obj.Despawn();
            }
        }

        try { Repair(now, client); }
        catch (Exception ex) { Log.Exception(Tag, ex); repairing = null; }

        // 位置は 1 つの包みに BatchSize 体まで。始める所を毎回ずらし、どの物も順に送れるようにする
        int count = all.Count;
        if (count == 0 || now < nextSnapPacketAt) return;
        int start = positionCursor % count;
        sure.Clear();
        loose.Clear();
        for (int k = 0; k < count && sure.Count + loose.Count < BatchSize; k++)
        {
            int i = (start + k) % count;
            var obj = all[i];
            if (obj.state != State.Live || !obj.pc) continue;
            if (!obj.TakePosition(now, sure.Count + loose.Count, out var option)) continue;
            (option == SendOption.Reliable ? sure : loose).Add(obj);
            positionCursor = i + 1;
        }
        if (sure.Count + loose.Count == 0) return;
        nextSnapPacketAt = now + SnapPacketGap;
        try
        {
            if (sure.Count > 0) SendSnaps(now, SendOption.Reliable, sure);
            if (loose.Count > 0) SendSnaps(now, SendOption.None, loose);
        }
        catch (Exception ex)
        {
            Log.Exception(Tag, ex);
        }
    }

    private static readonly List<CustomNetObject> sure = new(), loose = new();

    private static void CheckBusy(float now, InnerNetClient client)
    {
        if (now < busyCheckAt) return;
        busyCheckAt = now + 0.1f;
        int pending = 0, missed = 0;
        var udp = client.connection?.TryCast<Hazel.Udp.UdpConnection>();
        if (udp != null)
        {
            pending = udp.reliableDataPacketsSent?.Count ?? 0;
            missed = udp.pingsSinceAck;
        }
        bool was = busy;
        busy = pending >= BusyPending || missed >= BusyMissedPings || NetTraffic.ThisSecondBytes >= BusyBytes;
        if (busy && !was) Log.Info(Tag, $"通信が混んでいるので、新しい物を待たせます (返事待ち {pending}・返事の無い ping {missed}・この 1 秒 {NetTraffic.ThisSecondBytes} バイト)");
    }

    // 出し終えて少したった物の可視化を、客 1 人に 1 通ずつ送り直し、その後で見た目も送り直す
    private static void Repair(float now, InnerNetClient client)
    {
        if (inMeeting || busy || now < nextRepairAt) return;
        if (repairing == null)
        {
            List<CustomNetObject> due = null;
            foreach (var obj in all)
            {
                if (obj.state != State.Live || !obj.pc || now < obj.repairAt) continue;
                (due ??= new()).Add(obj);
                if (due.Count >= RepairBatch) break;
            }
            if (due == null) return;
            foreach (var obj in due) obj.repairAt = float.PositiveInfinity;
            repairTargets = Players.All.Where(p => p && !p.AmOwner && p.PlayerId < MinPlayerId && !p.isDummy).ToList();
            if (repairTargets.Count == 0) return;
            repairing = due;
            repairIndex = 0;
        }
        repairing.RemoveAll(o => o.state != State.Live || !o.pc);
        if (repairIndex < repairTargets.Count)
        {
            var target = repairTargets[repairIndex++];
            if (target && target.Data != null && !target.Data.Disconnected && target.OwnerId >= 0) SendRepair(client, target);
            nextRepairAt = now + (repairIndex < repairTargets.Count ? RepairPacketGap : RepairSpriteDelay);
            return;
        }
        foreach (var obj in repairing)
            obj.repairSprite = obj.cloneOf is null && now - obj.lastSpriteAt > RepairSpriteDelay;
        repairing = null;
        nextRepairAt = now + RepairSweepGap;
    }

    private static void SendRepair(InnerNetClient client, PlayerControl target)
    {
        var w = MessageWriter.Get(SendOption.Reliable);
        w.StartMessage(6);
        w.Write(client.GameId);
        w.WritePacked(target.OwnerId);
        int n = 0;
        foreach (var obj in repairing)
        {
            if (obj.IsHiddenFrom(target.OwnerId)) continue;
            obj.WriteVisibility(w, target);
            n++;
        }
        w.EndMessage();
        if (n > 0) client.SendOrDisconnect(w);
        w.Recycle();
    }

    // CNO の PlayerId を target の知っている人の物に差し替え、情報を読ませてから戻す
    private void WriteVisibility(MessageWriter w, PlayerControl target)
    {
        w.StartMessage(1);
        w.WritePacked(pc.NetId);
        // 分身の元の人がもういない時も、可視化はする (しないと、客がプレイヤーの情報を待ち続けて切れる)
        w.Write(CloneReady ? cloneOf.PlayerId : VisibilityIdFor(target));
        w.EndMessage();
        w.StartMessage(2);
        w.WritePacked(pc.NetId);
        w.Write((byte)RpcCalls.MurderPlayer);
        w.WriteNetObject(pc);
        w.Write((int)MurderResultFlags.FailedError);
        w.EndMessage();
        w.StartMessage(1);
        w.WritePacked(pc.NetId);
        w.Write(pc.PlayerId);
        w.EndMessage();
    }

    private static CustomNetObject NextSprite()
    {
        CustomNetObject next = null, repair = null;
        foreach (var obj in all)
        {
            if (obj.state != State.Live || !obj.pc) continue;
            if (obj.pendingSprite != null) { if (next == null || obj.lastSpriteAt < next.lastSpriteAt) next = obj; }
            else if (obj.repairSprite) repair ??= obj;
        }
        return next ?? (pendingGroup == null && spriteTokens > SpriteBurst / 2f ? repair : null);
    }

    private static void PaySprite(float now, int bytes)
    {
        nextSpritePacketAt = now + SpritePacketGap;
        spriteTokens -= bytes;
    }

    private static int positionCursor;

    private void Tick(float now, ref bool spawning)
    {
        switch (state)
        {
            case State.Waiting:
                // 出すのは 1 体ずつ。前の CNO が出し終わるまで (と決まりの間) 次は待つ
                if (spawning || !CanStartSpawn(now)) return;
                Spawn(now);
                spawning = true;
                return;
            case State.Spawned:
            case State.Visible:
            case State.Sprited:
                spawning = true;
                if (now < stepAt) return;
                if (!pc) { Despawn(); return; }
                if (state == State.Spawned) SendVisibility(now);
                else if (state == State.Visible)
                {
                    if (now < nextSpritePacketAt || inMeeting || ((busy || spriteTokens <= 0f) && now < stepAt + BusySpriteWait)) return;
                    if (cloneOf is not null) SendCloneLook(now);
                    else SendSprite(now, Sprite, bodyColorId, new[] { this }, first: this);
                }
                else
                {
                    if (resendSprite)
                    {
                        // 会議中は見た目を送れないので、明けてから送る
                        if (inMeeting) pendingSprite = Sprite;
                        else
                        {
                            if (now < nextSpritePacketAt) return;
                            SendSprite(now, Sprite, bodyColorId, new[] { this }, first: null);
                        }
                    }
                    Resnap(now);
                }
                return;
            case State.Live:
                if (!pc) { Despawn(); return; }
                if (spriteTurn == this && now >= nextSpritePacketAt) SendSprite(now, Sprite, bodyColorId, SamePending(), first: null);
                // 位置は Update の最後に、送る数を絞って回す
                return;
        }
    }

    // 同じ見た目を送り直す物は 1 つの包みにまとめる (体を離す距離が一度に変わった物など)
    private List<CustomNetObject> SamePending()
    {
        // 1 体あたりの変身の分は約 10 バイト
        // 体の数は、まとめて変える時と同じ上限まで (残りは pendingSprite のまま次の送りへ回る)
        int room = Mathf.Clamp((MaxPacketBytes - 450 - Encoding.UTF8.GetByteCount(Sprite)) / 12, 1, MaxShapeshiftsPerPacket);
        var group = new List<CustomNetObject> { this };
        foreach (var o in all)
        {
            if (group.Count >= room) break;
            if (o == this || o.state != State.Live || o.pendingSprite == null || !o.pc) continue;
            if (o.Sprite != Sprite || o.liftLevel != liftLevel || o.bodyColorId != bodyColorId || o.bodyAtSprite != bodyAtSprite) continue;
            group.Add(o);
        }
        return group;
    }

    private static bool CanStartSpawn(float now)
    {
        if (introEndedAt is not { } intro || now - intro < AfterIntro) return false;
        if (now - lastMeetingAt < AfterMeeting) return false;
        // ヴァイパーの死体が客の画面で溶け切る頃は出し始めない。溶け切る瞬間に Data の無い体 (可視化の前の CNO) がいると、
        // 客の手元の処理が例外で止まり、溶けかけの死体が通報できるまま残る
        if (Modules.DissolveKill.IsBusy) return false;
        return now >= nextSpawnAt && !busy;
    }

    // ---- 1. spawn ----

    private void Spawn(float now)
    {
        var client = AmongUsClient.Instance;
        playerId = AllocateId();
        pc = UnityEngine.Object.Instantiate(client.PlayerPrefab, Vector2.zero, Quaternion.identity);
        pc.PlayerId = playerId;
        pc.isNew = false;
        pc.notRealPlayer = true;
        pc.NetTransform.SnapTo(Hidden);
        client.NetIdCnt += 1U;

        var msg = MessageWriter.Get(SendOption.Reliable);
        msg.StartMessage(5);
        msg.Write(client.GameId);
        msg.StartMessage(4);
        client.CreateSpawnMessage(pc, -2, SpawnFlags.None).SerializeValues(msg);
        msg.EndMessage();
        if (OfficialServer.IsActive)
        {
            // PlayerControl の子 (NetTransform など) 3 つの netId を空の spawn で埋めておく
            for (uint i = 1; i <= 3; ++i)
            {
                msg.StartMessage(4);
                msg.WritePacked(2U);
                msg.WritePacked(-2);
                msg.Write((byte)SpawnFlags.None);
                msg.WritePacked(1);
                msg.WritePacked(client.NetIdCnt - i);
                msg.StartMessage(1);
                msg.EndMessage();
                msg.EndMessage();
            }
        }
        msg.EndMessage();
        client.SendOrDisconnect(msg);
        msg.Recycle();

        HideFromHostList();
        pc.cosmetics.colorBlindText.color = Color.clear;
        pc.cosmetics.currentBodySprite.BodySprite.color = Color.clear;
        state = State.Spawned;
        stepAt = now + VisibilityDelay + visibilityHold;
        Log.Info(Tag, $"出した netId={pc.NetId} id={playerId} at ({Position.x:F2}, {Position.y:F2})");
        if (Spawned != null)
        {
            try { Spawned(this); }
            catch (Exception ex) { Log.Exception(Tag, ex); }
        }
    }

    // ホストの一覧に入っていると、TOHL も本編もプレイヤーとして扱ってしまう
    private void HideFromHostList()
    {
        if (!PlayerControl.AllPlayerControls.Contains(pc)) return;
        PlayerControl.AllPlayerControls.Remove(pc);
        Players.Invalidate();
    }

    private static byte AllocateId()
    {
        for (int i = 0; i <= MaxPlayerId - MinPlayerId; i++)
        {
            byte candidate = nextId;
            nextId = nextId <= MinPlayerId ? MaxPlayerId : (byte)(nextId - 1);
            if (usedIds.Add(candidate)) return candidate;
        }
        // MaxObjects で止めるので ID が尽きることは無いはずだが、尽きたら重ねて使う (見た目が混ざるだけ)
        Log.Error(Tag, "CNO の ID が足りません");
        return nextId;
    }

    // ---- 2. 客ごとの可視化 ----

    /// <summary>
    /// 可視化で CNO の PlayerId を一時的に差し替える先の ID (target の客へ送る分)。
    /// 自分の画面で死んでいる客 (生き返った人は自分の画面では幽霊のまま) に、その客自身の ID で送ると、
    /// 客の手元で CNO のプレイヤーの情報の待ちが終わらず、30 秒で客が切れる (Timeout while waiting for other player data。
    /// 2026-11-09 実機で確認。生きている別の人の ID なら切れない)。
    /// </summary>
    public static byte VisibilityIdFor(PlayerControl target)
    {
        if (!SeenAsDead(target)) return target.PlayerId;
        foreach (var p in Players.All)
        {
            if (!p || p.PlayerId >= MinPlayerId || SeenAsDead(p) || p.Data.Disconnected) continue;
            return p.PlayerId;
        }
        return target.PlayerId;
    }

    private static bool SeenAsDead(PlayerControl p)
        => p.Data == null || p.Data.IsDead || Modules.Revive.WasRevived(p.PlayerId);

    private void SendVisibility(float now)
    {
        HideFromHostList();
        var client = AmongUsClient.Instance;
        // 送る相手は最初の回に決めて、間を空けた残りの回も同じ順で送る (途中で抜けた人がいても、ほかの客を飛ばさない)
        if (visibilitySent == 0) visibilityTargets = Players.All.Where(p => p && !p.AmOwner && p.PlayerId < MinPlayerId).ToList();
        var targets = visibilityTargets;
        // ローカルの部屋のサーバー (ホストの手元) は、まとめの包み (26) を中継しない。1 人ずつの包みで送る
        bool local = client.NetworkMode == NetworkModes.LocalGame;
        int perEnvelope = local ? 1 : VisibilityTargetsPerEnvelope;
        // 包みは 1 回に 1 通。残りは VisibilityEnvelopeGap おいて次の回に送る (同じ瞬間に何通も送らない)
        for (int start = visibilitySent; start < targets.Count && start < visibilitySent + perEnvelope; start += perEnvelope)
        {
            var stream = MessageWriter.Get(SendOption.Reliable);
            if (!local)
            {
                stream.StartMessage(26);
                stream.WritePacked(client.GameId);
            }
            foreach (var target in targets.Skip(start).Take(perEnvelope))
            {
                if (!target) continue;
                stream.StartMessage(6);
                stream.Write(client.GameId);
                stream.WritePacked(target.OwnerId);
                WriteVisibility(stream, target);
                stream.EndMessage();
            }
            if (!local) stream.EndMessage();
            client.SendOrDisconnect(stream);
            stream.Recycle();
        }
        visibilitySent += perEnvelope;
        if (visibilitySent < targets.Count)
        {
            stepAt = now + VisibilityEnvelopeGap;
            return;
        }
        visibilitySent = 0;
        Log.Info(Tag, $"可視化 netId={pc.NetId} プレイヤー={targets.Count}");
        nextSpawnAt = now + Mathf.Max(MinSpawnGap, targets.Count / VisibilityPerSecond);
        pc.CachedPlayerData = CloneReady ? cloneOf.Data : PlayerControl.LocalPlayer.Data;
        state = State.Visible;
        stepAt = now + SpriteDelay;
    }

    // ---- 3. 見た目 ----

    // ホストの外見を一瞬だけ絵の名前と体の色に書き換えて Data を送り、CNO (targets) をホストに変身させてから外見を戻す (1 つの包みで)。
    // first は初めて見た目を送る CNO (その位置も同じ包みで送る)
    private static void SendSprite(float now, string sprite, byte bodyColor, IReadOnlyList<CustomNetObject> targets, CustomNetObject first)
    {
        var client = AmongUsClient.Instance;
        var lp = PlayerControl.LocalPlayer;
        var outfit = lp.Data.Outfits[PlayerOutfitType.Default];
        string name = outfit.PlayerName, hat = outfit.HatId, skin = outfit.SkinId, pet = outfit.PetId, visor = outfit.VisorId;
        int color = outfit.ColorId;

        var w = MessageWriter.Get(SendOption.Reliable);
        try
        {
            w.StartMessage(5);
            w.Write(client.GameId);
            outfit.PlayerName = SpriteNamePrefix + (targets[0].bodyAtSprite ? sprite : Lowered(sprite, targets[0].liftLevel, NameSize(targets[0])));
            outfit.ColorId = bodyColor;
            outfit.HatId = outfit.SkinId = outfit.PetId = outfit.VisorId = "";
            w.StartMessage(1);
            w.WritePacked(lp.Data.NetId);
            SerializingSprite = true;
            try
            {
                lp.Data.Serialize(w, false);
            }
            finally
            {
                SerializingSprite = false;
            }
            w.EndMessage();
            foreach (var obj in targets)
            {
                obj.pendingSprite = null;
                obj.repairSprite = false;
                obj.lastSpriteAt = now;
                try
                {
                    obj.pc.Shapeshift(lp, false);
                }
                catch (Exception ex)
                {
                    Log.Warn(Tag, $"手元の変身: {ex.Message}");
                }
                w.StartMessage(2);
                w.WritePacked(obj.pc.NetId);
                w.Write((byte)RpcCalls.Shapeshift);
                w.WriteNetObject(lp);
                w.Write(false);
                w.EndMessage();
            }
        }
        finally
        {
            outfit.PlayerName = name;
            outfit.ColorId = color;
            outfit.HatId = hat;
            outfit.SkinId = skin;
            outfit.PetId = pet;
            outfit.VisorId = visor;
        }
        w.StartMessage(1);
        w.WritePacked(lp.Data.NetId);
        lp.Data.Serialize(w, false);
        w.EndMessage();
        if (first != null)
        {
            var nt = first.pc.NetTransform;
            nt.SnapTo(first.BodyPosition);
            w.StartMessage(2);
            w.WritePacked(nt.NetId);
            w.Write((byte)RpcCalls.SnapTo);
            NetHelpers.WriteVector2(first.BodyPosition, w);
            w.Write(nt.lastSequenceId);
            w.EndMessage();
        }
        w.EndMessage();

        PaySprite(now, w.Length);
        if (w.Length > MaxPacketBytes)
        {
            // 分割されると順番が崩れて、ホストの外見が絵のまま残りうる。送らずに捨てる (ホストの名前が長すぎる・まとめた数が多すぎる)
            Log.Error(Tag, $"見た目の包みが長すぎるので送りません ({w.Length} バイト・{targets.Count} 体)");
            w.Recycle();
            if (first != null) { first.state = State.Sprited; first.stepAt = now + ResnapDelay; }
            return;
        }
        Log.Info(Tag, $"見た目 {targets.Count} 体 netId={targets[0].pc.NetId} {w.Length} バイト");
        client.SendOrDisconnect(w);
        w.Recycle();
        if (first != null)
        {
            SnapToBudget.Record();
            first.state = State.Sprited;
            first.stepAt = now + ResnapDelay;
        }
    }

    // ---- 4. 位置 ----

    private void Resnap(float now)
    {
        state = State.Live;
        repairAt = now + RepairDelay;
        if (onlyVisibleTo is byte viewer)
        {
            int hidden = HideFromMatching(p => p.PlayerId != viewer);
            Log.Info(Tag, $"見る人だけに netId={pc.NetId} 見る人={viewer} 隠したプレイヤー={hidden}");
        }
        else if (hiddenFrom != null)
        {
            int hidden = HideFromMatching(hiddenFrom);
            Log.Info(Tag, $"一部の人には出さない netId={pc.NetId} 隠したプレイヤー={hidden}");
        }
        if (hideRequests != null)
        {
            var client = AmongUsClient.Instance;
            foreach (int clientId in hideRequests)
                if (!IsHiddenFrom(clientId) && client.GetClient(clientId) != null) SendDespawnTo(clientId);
            hideRequests = null;
        }
        // 見る人を絞った後に、絵の所へ置く
        SendSnaps(now, SendOption.Reliable, new[] { this });
        moved = false;
    }

    // この客にだけ、CNO を消す電文を送る
    private void SendDespawnTo(int clientId)
    {
        var client = AmongUsClient.Instance;
        var w = MessageWriter.Get(SendOption.Reliable);
        w.StartMessage(6);
        w.Write(client.GameId);
        w.WritePacked(clientId);
        w.StartMessage(5);
        w.WritePacked(pc.NetId);
        w.EndMessage();
        w.EndMessage();
        client.SendOrDisconnect(w);
        w.Recycle();
        (hiddenClients ??= new()).Add(clientId);
    }

    // 条件に合う客へ、その客にだけ CNO を消す電文を送る。ホストが条件に合えば手元で隠す。隠した客の数を返す
    private int HideFromMatching(Func<PlayerControl, bool> match)
    {
        if (match(PlayerControl.LocalPlayer))
        {
            pc.Visible = false;
            if (pc.cosmetics.nameText) pc.cosmetics.nameText.gameObject.SetActive(false);
        }
        int hidden = 0;
        foreach (var target in Players.All)
        {
            if (!target || target.AmOwner || target.PlayerId >= MinPlayerId) continue;
            if (target.Data == null || target.Data.Disconnected) continue;
            if (!match(target) || target.OwnerId < 0 || IsHiddenFrom(target.OwnerId)) continue;
            SendDespawnTo(target.OwnerId);
            hidden++;
        }
        return hidden;
    }

    // 今、位置を送る番なら true (送り方は option)。taken は同じ包みでもう送ると決めた数 (予算は送る時にまとめて払うので、その分も残っているか見る)
    private bool TakePosition(float now, int taken, out SendOption option)
    {
        option = SendOption.Reliable;
        if (seated)
        {
            if (!CanPay(taken)) return false;
            seated = moved = false;
            settleAt = float.PositiveInfinity;
            return true;
        }
        if (moved)
        {
            if (now - lastSnapAt < MoveSendGap || !CanPay(taken)) return false;
            // 動かしている間は取りこぼしてよい送り方で、止まったら最後の位置を確かな送り方で送り直す
            option = SendOption.None;
            moved = false;
            settleAt = now + SettleDelay;
            return true;
        }
        if (now >= settleAt && CanPay(taken))
        {
            settleAt = float.PositiveInfinity;
            return true;
        }
        return false;
    }

    private static bool CanPay(int taken) => SnapToBudget.CanSend() && SnapToBudget.HasHeadroom(taken + 1);

    // 手元は通し番号 +1、電文は +2 (客の側は spawn の時に 1 つ進んでいる)。
    // StartRpcImmediately を通すと通常モードの送信のパッチが SnapTo を数えるので、ここで包みを組んで自分で数える
    private static void SendSnaps(float now, SendOption option, IReadOnlyList<CustomNetObject> objs)
    {
        var client = AmongUsClient.Instance;
        var w = MessageWriter.Get(option);
        w.StartMessage(5);
        w.Write(client.GameId);
        foreach (var obj in objs)
        {
            var nt = obj.pc.NetTransform;
            nt.SnapTo(obj.BodyPosition, (ushort)(nt.lastSequenceId + 1U));
            w.StartMessage(2);
            w.WritePacked(nt.NetId);
            w.Write((byte)RpcCalls.SnapTo);
            NetHelpers.WriteVector2(obj.BodyPosition, w);
            w.Write((ushort)(nt.lastSequenceId + 2U));
            w.EndMessage();
            SnapToBudget.Record();
            obj.lastSnapAt = now;
        }
        w.EndMessage();
        client.SendOrDisconnect(w);
        w.Recycle();
    }

    private static float NameSize(CustomNetObject o)
    {
        var t = o.pc ? o.pc.cosmetics?.nameText : null;
        return t && t.fontSize > 0f ? t.fontSize : DefaultNameSize;
    }

    // ---- 絵の長さ ----

    private static string ClampSprite(string sprite)
    {
        sprite ??= "";
        if (Encoding.UTF8.GetByteCount(sprite) <= MaxSpriteBytes) return sprite;
        Log.Error(Tag, $"絵が長すぎるので切ります ({Encoding.UTF8.GetByteCount(sprite)} バイト)");
        var sb = new StringBuilder();
        int bytes = 0;
        foreach (var rune in sprite.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > MaxSpriteBytes) break;
            sb.Append(rune.ToString());
            bytes += rune.Utf8SequenceLength;
        }
        var s = sb.ToString();
        // タグの途中で切ると、その後ろの描き方が崩れる
        int open = s.LastIndexOf('<');
        return open >= 0 && s.IndexOf('>', open) < 0 ? s[..open] : s;
    }

    // ---- パッチ ----

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
    private static class DrivePatch
    {
        public static void Postfix()
        {
            Update();
            try { HideSpriteBodies(); }
            catch (Exception ex) { Log.Exception(Tag, ex); }
        }
    }

    // ---- TOHL の画面では、絵の CNO の体を描かない ----
    // 本編の客には体だけを消す手段が無いので、体は地図の外へ置く (Lift)。TOHL のホストと客は手元で描画を止められるので、
    // 名前の文字 (絵) 以外を毎フレーム消す。幽霊のズームで大きく引いた時 (Mira・Airship の上の端など) に地図の外の体が
    // 並んで見えたり、死体の作り直しの殺し手 (体を絵の所に置く物) が絵の下に見えたりしないようにする。
    // 分身 (CreateClone) は体そのものを見せる物なので触らない (客の手元では、名前が絵で始まらないので分かる)。
    private const float BodyRendererRefresh = 1f;
    private static readonly Dictionary<int, (Renderer[] renderers, float at)> bodyRenderers = new();
    private static readonly List<PlayerControl> spriteBodies = new();
    private static readonly HashSet<int> seenBodies = new();
    private static readonly List<int> staleBodies = new();

    private static void HideSpriteBodies()
    {
        var client = AmongUsClient.Instance;
        if (!client || client.GameState != InnerNetClient.GameStates.Started)
        {
            if (bodyRenderers.Count > 0) bodyRenderers.Clear();
            return;
        }
        spriteBodies.Clear();
        // ホストの手元の CNO は一覧から外してあるので、作った物を見る
        foreach (var obj in all)
            if (obj.pc && obj.cloneOf is null && obj.state is State.Sprited or State.Live) spriteBodies.Add(obj.pc);
        // 客の手元の CNO は一覧にいる。絵を受け取った物 (名前が絵の前の改行で始まる) だけ
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            if (!Is(pc) || client.AmHost) continue;
            var name = pc.cosmetics ? pc.cosmetics.nameText : null;
            if (name && name.text != null && name.text.StartsWith(SpriteNamePrefix, StringComparison.Ordinal)) spriteBodies.Add(pc);
        }
        if (spriteBodies.Count == 0)
        {
            if (bodyRenderers.Count > 0) bodyRenderers.Clear();
            return;
        }
        float now = Time.realtimeSinceStartup;
        seenBodies.Clear();
        foreach (var pc in spriteBodies)
        {
            int key = pc.GetInstanceID();
            seenBodies.Add(key);
            if (!bodyRenderers.TryGetValue(key, out var cached) || now >= cached.at)
            {
                // 見た目を替えると、帽子などの描き物が作り直されることがあるので、ときどき拾い直す
                cached = (pc.GetComponentsInChildren<Renderer>(true), now + BodyRendererRefresh);
                bodyRenderers[key] = cached;
            }
            var nameText = pc.cosmetics ? pc.cosmetics.nameText : null;
            var keep = nameText ? nameText.transform : null;
            foreach (var r in cached.renderers)
            {
                if (!r || !r.enabled) continue;
                // 名前の文字 (と、日本語や記号のための子の描き物) は残す
                if (keep && (r.transform == keep || r.transform.IsChildOf(keep))) continue;
                r.enabled = false;
            }
        }
        if (bodyRenderers.Count > seenBodies.Count)
        {
            staleBodies.Clear();
            foreach (var key in bodyRenderers.Keys) if (!seenBodies.Contains(key)) staleBodies.Add(key);
            foreach (var key in staleBodies) bodyRenderers.Remove(key);
        }
    }

    [HarmonyPatch]
    private static class IntroEndPatch
    {
        static System.Reflection.MethodBase TargetMethod() => TownOfHostL.Platform.IntroEndTarget.Method;
        public static void Postfix()
        {
            if (GameSession.Current != null) introEndedAt = Time.realtimeSinceStartup;
        }
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
    private static class GameEndPatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Postfix() => DespawnAll(sendToServer: true);
    }

    // 客の手元の一覧には CNO が残るので、客のキルボタンが CNO を指すことがある。
    // 通すと本編は CNO を殺そうとする (CNO の Data はホストの Data なので、ホストが死ぬ)。受け付けずに捨てる
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.CheckMurder))]
    private static class CheckMurderPatch
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl target)
        {
            if (!Is(target) && !Is(__instance)) return true;
            Log.Info(Tag, $"CNO へのキルを捨てた: {__instance?.Data?.PlayerName}");
            return false;
        }
    }

    // CNO がある間は、送る PlayerInfo に変身中の外見を足す (変身していない人でも、あって困る物ではない。
    // CNO を変身させた時点で、客の手元では借りた人の PlayerInfo に同じ物が入っている)。
    // ホストを借りた CNO は「変身していない」扱いになるので、ホストの分には要らない
    [HarmonyPatch(typeof(NetworkedPlayerInfo), nameof(NetworkedPlayerInfo.Serialize))]
    private static class ShiftKeyPatch
    {
        // 名前を本当の名前に替えるパッチの後に読む
        [HarmonyPriority(Priority.Last)]
        public static void Prefix(NetworkedPlayerInfo __instance, out bool __state)
        {
            __state = false;
            if (all.Count == 0 || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !AnyBody()) return;
            if (!PlayerControl.LocalPlayer || __instance.PlayerId == PlayerControl.LocalPlayer.PlayerId) return;
            var outfits = __instance.Outfits;
            if (outfits.ContainsKey(PlayerOutfitType.Shapeshifted) || !outfits.TryGetValue(PlayerOutfitType.Default, out var real) || real == null) return;
            outfits[PlayerOutfitType.Shapeshifted] = new NetworkedPlayerInfo.PlayerOutfit
            {
                PlayerName = real.PlayerName,
                ColorId = real.ColorId,
                HatId = "",
                SkinId = "",
                VisorId = "",
                PetId = "",
                NamePlateId = "",
            };
            __state = true;
        }

        public static void Finalizer(NetworkedPlayerInfo __instance, bool __state)
        {
            if (__state) __instance.Outfits.Remove(PlayerOutfitType.Shapeshifted);
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.Shapeshift))]
    private static class RevertedPatch
    {
        public static void Postfix(PlayerControl __instance, [HarmonyArgument(0)] PlayerControl targetPlayer, [HarmonyArgument(1)] bool animate)
        {
            if (all.Count == 0 || !AmongUsClient.Instance.AmHost || Is(__instance) || !targetPlayer) return;
            if (targetPlayer.PlayerId != __instance.PlayerId)
            {
                shiftKeyLost.Remove(__instance.PlayerId);
                return;
            }
            if (__instance.AmOwner || !AnyBody()) return;
            shiftKeyLost[__instance.PlayerId] = Time.realtimeSinceStartup + (animate ? RevertDelay : 0f);
        }
    }

    // ホストは StartMeeting を手元で呼んでから RPC を送る。RpcStartMeeting は本編の通報の処理に埋め込まれていて、
    // パッチを掛けても普通の通報では呼ばれない
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.StartMeeting))]
    private static class BeforeMeetingPatch
    {
        public static void Prefix()
        {
            if (shiftKeyLost.Count == 0 || !AmongUsClient.Instance.AmHost) return;
            try { FlushLostShiftKeys(); }
            catch (Exception ex) { Log.Exception(Tag, ex); }
        }
    }

    static CustomNetObject()
    {
        GameSession.Closed += _ => DespawnAll(sendToServer: false);
    }
}
