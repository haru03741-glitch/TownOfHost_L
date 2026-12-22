using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Roles.Crewmate;

// ジェミニ: 立ち止まっていると、その場に自分の分身を置く。分身はキルされると本物のように倒れ、死体が残る (通報しても会議は開かず、死体が消える)。
// 設定で、分身に自分が歩いてきた道を行き来させられる。
// 役職の元: End K not のジェミニ (立ち止まりの判定は SuperNewRoles のマグロ)
public sealed class Gemini : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Gemini),
            player => new Gemini(player),
            CustomRoles.Gemini,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewPorted + 100,
            SetupOptionItem,
            "gem",
            "#00ffff"
        );

    public Gemini(PlayerControl player)
    : base(RoleInfo, player)
    {
        stillTime = OptionStillTime.GetFloat();
        graceTime = OptionGraceTime.GetFloat();
        maxClones = OptionMaxClones.GetInt();
        walks = OptionWalks.GetBool();
        ResetClock();
    }

    private static OptionItem OptionStillTime;
    private static OptionItem OptionGraceTime;
    private static OptionItem OptionMaxClones;
    private static OptionItem OptionWalks;
    private enum OptionName
    {
        GeminiStillTime,
        GeminiGraceTime,
        GeminiMaxClones,
        GeminiWalks,
    }
    private static float stillTime;
    private static float graceTime;
    private static int maxClones;
    private static bool walks;

    // 置いた所からこれだけ離れるまで、次を置かない
    private const float RePlaceRange = 2f;
    // これより大きく動いたら歩いているとみなす
    private const float MoveThreshold = 0.01f;
    // 歩いた道を覚える点の間隔と数。1 点でこれより飛んだらテレポートなので、覚え直す
    private const float PathSpacing = 0.25f;
    private const int PathPoints = 40;
    private const float PathJump = 1.5f;
    private const float NoticeTime = 3f;
    private const float PlacedNoticeDelay = 1.5f;

    // 追加順 (上限に達したら最古から消す)
    private readonly List<DecoyClone> clones = new();
    private readonly List<Vector2> path = new();
    private float stillTimer;
    private float graceTimer;
    private bool moveStarted;
    private Vector2 lastPos;
    private Vector2? lastPlaced;
    private string notice = "";
    private int noticeSerial;

    private static void SetupOptionItem()
    {
        OptionStillTime = FloatOptionItem.Create(RoleInfo, OptionName.GeminiStillTime, new(1f, 20f, 1f), 3f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionGraceTime = FloatOptionItem.Create(RoleInfo, OptionName.GeminiGraceTime, new(0f, 60f, 1f), 5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionMaxClones = IntegerOptionItem.Create(RoleInfo, OptionName.GeminiMaxClones, new(1, 5, 1), 3, false).KeepRule()
            .SetValueFormat(OptionFormat.Pieces);
        OptionWalks = BooleanOptionItem.Create(RoleInfo, OptionName.GeminiWalks, false, false);
    }

    private void ResetClock()
    {
        stillTimer = 0f;
        graceTimer = graceTime;
        moveStarted = false;
        lastPlaced = null;
        path.Clear();
    }

    public override void OnDestroy()
    {
        foreach (var c in clones) c.Remove();
        clones.Clear();
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInTask || GameStates.InMeetingUntilRevert || !Player.IsAlive()) return;
        Vector2 now = Player.transform.position;
        // ベント・はしご・動く床の間は、歩いた道も静止も数えない
        if (Player.inVent || Player.walkingToVent || Player.onLadder || Player.inMovingPlat || TempGhost.IsGhost(Player))
        {
            path.Clear();
            stillTimer = 0f;
            lastPos = now;
            return;
        }
        bool moving = Vector2.Distance(lastPos, now) > MoveThreshold;
        lastPos = now;
        RecordPath(now);
        if (graceTimer > 0f)
        {
            graceTimer -= Time.fixedDeltaTime;
            return;
        }
        // 会議の後などに、動き出す前から数えない
        if (moving) moveStarted = true;
        if (!moveStarted) return;
        if (lastPlaced is { } at && Vector2.Distance(at, now) > RePlaceRange) lastPlaced = null;
        if (moving)
        {
            stillTimer = 0f;
            return;
        }
        stillTimer += Time.fixedDeltaTime;
        if (stillTimer < stillTime) return;
        stillTimer = 0f;
        if (lastPlaced == null) Place(now);
    }

    private void RecordPath(Vector2 now)
    {
        if (path.Count > 0)
        {
            float d = Vector2.Distance(path[^1], now);
            if (d < PathSpacing) return;
            if (d > PathJump) path.Clear();
        }
        path.Add(now);
        if (path.Count > PathPoints) path.RemoveAt(0);
    }

    private void Place(Vector2 at)
    {
        clones.RemoveAll(c => c.IsGone);
        while (clones.Count >= maxClones)
        {
            clones[0].Remove();
            clones.RemoveAt(0);
        }
        var clone = DecoyClone.Create(Player, at, walks ? new List<Vector2>(path) { at } : null);
        if (clone == null) return;
        clone.Killed = () => Notice("GeminiCloneKilled");
        clones.Add(clone);
        lastPlaced = at;
        // 分身は出た時の名前の表示を写すので、知らせは出し終える頃に出す
        _ = After(() => { if (!clone.IsGone) Notice("GeminiClonePlaced"); }, PlacedNoticeDelay, "GeminiPlaced");
    }

    private void Notice(string key)
    {
        notice = Translator.GetString(key);
        int serial = ++noticeSerial;
        Utils.NotifyRoles(SpecifySeer: Player);
        _ = After(() =>
        {
            if (serial != noticeSerial) return;
            notice = "";
            if (GameStates.IsInTask) Utils.NotifyRoles(SpecifySeer: Player);
        }, NoticeTime, "GeminiNotice");
    }

    // 分身そのものは、会議が決まった時に DecoyClone が消す
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        clones.Clear();
        notice = "";
    }

    public override void AfterMeetingTasks() => ResetClock();

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(RoleInfo.RoleColor, $"({clones.Count(c => !c.IsGone)}/{maxClones})");

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen)) return "";
        return notice.Color(RoleInfo.RoleColor);
    }
}
