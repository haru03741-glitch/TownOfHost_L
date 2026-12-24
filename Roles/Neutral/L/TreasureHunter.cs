using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Core;
using TownOfHostL.Core.Win;
using TownOfHostL.Modules;
using TownOfHostL.Modules.SpawnEditor;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

// 宝探し: マップに隠れた宝を探して、決めた数を集める (キルはできない)。ファントムのボタンを押すと、宝の方向の矢印が少しの間だけ名前の下に出る。
// 宝に近づくと、自分の画面にだけ宝箱が見え、そばに立っていると掘り出せる。
public sealed class TreasureHunter : RoleBase, IKiller, IUsePhantomButton, IAdditionalWinner, ISoloWinner
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(TreasureHunter),
            player => new TreasureHunter(player),
            CustomRoles.TreasureHunter,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuL + 800,
            SetupOptionItem,
            "trh",
            "#e6b422",
            isDesyncImpostor: true,
            introSound: () => GetIntroSound(RoleTypes.Crewmate)
        );

    public TreasureHunter(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.False)
    {
        slots = new Slot[OptionAtOnce.GetInt()];
        for (int i = 0; i < slots.Length; i++) slots[i] = new Slot();
    }

    #region 設定
    private static OptionItem OptionGoal, OptionAtOnce, OptionPerTurn, OptionMoveEachMeeting;
    private static OptionItem OptionCooldown, OptionArrowTime, OptionArrowUses, OptionArrowTarget, OptionArrowExtra;
    private static OptionItem OptionSeeRange, OptionDigRange, OptionDigTime;
    private static OptionItem OptionWinMode, OptionCanVent, OptionImpostorVision;
    private enum OptionName
    {
        TreasureHunterGoal,
        TreasureHunterAtOnce,
        TreasureHunterPerTurn,
        TreasureHunterMoveEachMeeting,
        TreasureHunterCooldown,
        TreasureHunterArrowTime,
        TreasureHunterArrowUses,
        TreasureHunterArrowTarget,
        TreasureHunterArrowExtra,
        TreasureHunterSeeRange,
        TreasureHunterDigRange,
        TreasureHunterDigTime,
        TreasureHunterWinMode,
    }
    private static readonly string[] ArrowTargets = { "TreasureHunterArrowTarget.Nearest", "TreasureHunterArrowTarget.All" };
    private static readonly string[] ArrowExtras = { "TreasureHunterArrowExtra.None", "TreasureHunterArrowExtra.Distance", "TreasureHunterArrowExtra.Room" };
    private const int ExtraDistance = 1, ExtraRoom = 2;
    private static readonly string[] WinModes = { "TreasureHunterWinMode.TakeOver", "TreasureHunterWinMode.Solo", "TreasureHunterWinMode.Share" };
    private const int WinTakeOver = 0, WinSolo = 1, WinShare = 2;

    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 15);
        OptionGoal = IntegerOptionItem.Create(RoleInfo, OptionName.TreasureHunterGoal, new(1, 30, 1), 3, false).KeepRule()
            .SetValueFormat(OptionFormat.Pieces);
        OptionAtOnce = IntegerOptionItem.Create(RoleInfo, OptionName.TreasureHunterAtOnce, new(1, 5, 1), 1, false).KeepRule()
            .SetValueFormat(OptionFormat.Pieces);
        // 0 = いくつでも
        OptionPerTurn = IntegerOptionItem.Create(RoleInfo, OptionName.TreasureHunterPerTurn, new(0, 15, 1), 1, false)
            .SetValueFormat(OptionFormat.Pieces)
            .SetZeroNotation(OptionZeroNotation.Infinity);
        OptionMoveEachMeeting = BooleanOptionItem.Create(RoleInfo, OptionName.TreasureHunterMoveEachMeeting, false, false);

        OptionCooldown = FloatOptionItem.Create(RoleInfo, OptionName.TreasureHunterCooldown, new(0f, 180f, 0.5f), 15f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionArrowTime = FloatOptionItem.Create(RoleInfo, OptionName.TreasureHunterArrowTime, new(0.5f, 30f, 0.5f), 1.5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        // 0 = 何回でも
        OptionArrowUses = IntegerOptionItem.Create(RoleInfo, OptionName.TreasureHunterArrowUses, new(0, 30, 1), 0, false)
            .SetValueFormat(OptionFormat.Times)
            .SetZeroNotation(OptionZeroNotation.Infinity);
        OptionArrowTarget = StringOptionItem.Create(RoleInfo, OptionName.TreasureHunterArrowTarget, ArrowTargets, 0, false);
        OptionArrowExtra = StringOptionItem.Create(RoleInfo, OptionName.TreasureHunterArrowExtra, ArrowExtras, 0, false);

        // 0 = 見えない
        OptionSeeRange = FloatOptionItem.Create(RoleInfo, OptionName.TreasureHunterSeeRange, new(0f, 20f, 0.5f), 3f, false)
            .SetValueFormat(OptionFormat.Multiplier)
            .SetZeroNotation(OptionZeroNotation.Off);
        OptionDigRange = FloatOptionItem.Create(RoleInfo, OptionName.TreasureHunterDigRange, new(0.5f, 3f, 0.25f), 1f, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionDigTime = FloatOptionItem.Create(RoleInfo, OptionName.TreasureHunterDigTime, new(0f, 30f, 0.5f), 2f, false)
            .SetValueFormat(OptionFormat.Seconds);

        OptionWinMode = StringOptionItem.Create(RoleInfo, OptionName.TreasureHunterWinMode, WinModes, WinTakeOver, false);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        OptionImpostorVision = BooleanOptionItem.Create(RoleInfo, GeneralOption.ImpostorVision, false, false);
    }
    #endregion

    #region 宝の場所
    private sealed class Slot
    {
        public bool Active;
        public Vector2 Position;
        /// <summary>そばに立っている秒数</summary>
        public float Digging;
        /// <summary>本人の画面の宝箱。初めて見える時まで出さない (CNO は部屋全体で数に限りがある)</summary>
        public OwnerMark Mark;
        public bool Shown;
    }

    // 次の宝は、自分とほかの宝からこれより離れた所に出す
    private const float MinGap = 8f;
    private const float RefillGap = 1f;
    private static readonly string Chest = new VectorArt()
        .Bar(0f, -0.1f, 0.74f, 0.42f, "#210").Bar(0f, -0.11f, 0.64f, 0.32f, "#853")
        .Bar(0f, 0.16f, 0.74f, 0.24f, "#210").Bar(0f, 0.16f, 0.64f, 0.15f, "#B74")
        .Bar(0f, 0.04f, 0.74f, 0.07f, "#FC3").Bar(0f, 0f, 0.17f, 0.2f, "#210").Bar(0f, 0f, 0.12f, 0.15f, "#FD5").Build();

    private readonly Slot[] slots;
    private readonly List<Vector2> usedSpots = new();
    private int found, foundThisTurn, arrowsThisTurn;
    private float nextRefillAt;
    private bool Done => found >= OptionGoal.GetInt();
    private int ActiveCount => slots.Count(s => s.Active);

    private bool TurnFull => OptionPerTurn.GetInt() > 0 && foundThisTurn >= OptionPerTurn.GetInt();

    /// <summary>空いた枠に宝を隠す。集める残りと、このターンに見つけられる残りより多くは出さない</summary>
    private void Refill()
    {
        if (Time.time < nextRefillAt) return;
        nextRefillAt = Time.time + RefillGap;
        var want = Mathf.Min(slots.Length, OptionGoal.GetInt() - found);
        if (OptionPerTurn.GetInt() > 0) want = Mathf.Min(want, OptionPerTurn.GetInt() - foundThisTurn);
        for (int have = ActiveCount; have < want; have++)
        {
            if (!TryPickSpot(out var spot)) return;
            var slot = slots.First(s => !s.Active);
            slot.Active = true;
            slot.Position = spot;
            slot.Digging = 0f;
            Logger.Info($"{Player.GetNameWithRole()} の宝: {spot} ({spot.GetShipRoomName()})", nameof(TreasureHunter));
        }
    }

    private bool TryPickSpot(out Vector2 spot)
    {
        spot = default;
        var pool = new List<Vector2>();
        if (RandomSpawn.ForCurrentMap() is { } map) pool.AddRange(map.Positions.Values);
        if (ShipStatus.Instance) foreach (var vent in ShipStatus.Instance.AllVents) if (vent) pool.Add(vent.transform.position);
        if (pool.Count == 0) return false;

        var me = Player.GetTruePosition();
        float Gap(Vector2 p) => slots.Where(s => s.Active).Select(s => Vector2.Distance(s.Position, p)).Append(Vector2.Distance(me, p)).Min();
        var fresh = pool.Where(p => usedSpots.All(u => Vector2.Distance(u, p) > 1f)).ToList();
        if (fresh.Count == 0)
        {
            usedSpots.Clear();
            fresh = pool;
        }
        var far = fresh.Where(p => Gap(p) >= MinGap).ToList();
        // 離れた所が無い時は、残りで一番遠い所
        var raw = far.Count > 0 ? far[IRandom.Instance.Next(far.Count)] : fresh.OrderByDescending(Gap).First();
        usedSpots.Add(raw);
        // 壁や物に重なる所なら、歩いて行ける所へずらす。無ければこの場所は使わず、次の見直しで選び直す
        return TohlSpawnEditor.TrySnap(raw, out spot);
    }

    private void Hide(Slot slot)
    {
        if (!slot.Shown) return;
        slot.Shown = false;
        slot.Mark.Park(Player);
    }

    private void UpdateMark(Slot slot, float distance)
    {
        var range = OptionSeeRange.GetFloat();
        // 境目で出たり消えたりしないよう、消す方を少し遠くする
        bool show = range > 0f && distance <= (slot.Shown ? range + 0.5f : range);
        if (!show) { Hide(slot); return; }
        slot.Mark ??= new OwnerMark(Chest);
        slot.Mark.SetSprite(Chest);
        slot.Mark.Set(Player, slot.Position);
        slot.Shown = true;
    }
    #endregion

    public override void OnFixedUpdate(PlayerControl _)
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInTask || GameStates.InMeetingWindow || GameStates.Intro) return;
        if (!Player.IsAlive() || Done)
        {
            foreach (var s in slots) Hide(s);
            return;
        }
        if (!MyState.HasSpawned) return;
        Refill();

        var me = Player.GetTruePosition();
        bool canDig = !Player.inVent && !Player.inMovingPlat && !Player.onLadder;
        foreach (var slot in slots)
        {
            if (!slot.Active) continue;
            var distance = Vector2.Distance(me, slot.Position);
            UpdateMark(slot, distance);
            if (!canDig || distance > OptionDigRange.GetFloat())
            {
                if (slot.Digging <= 0f) continue;
                slot.Digging = 0f;
                Utils.NotifyRoles(SpecifySeer: Player);
                continue;
            }
            bool started = slot.Digging <= 0f;
            slot.Digging += Time.fixedDeltaTime;
            if (slot.Digging >= OptionDigTime.GetFloat())
            {
                Found(slot);
                return;
            }
            if (started) Utils.NotifyRoles(SpecifySeer: Player);
        }
    }

    private void Found(Slot slot)
    {
        slot.Active = false;
        slot.Digging = 0f;
        Hide(slot);
        found++;
        foundThisTurn++;
        StopArrow();
        RPC.PlaySound(Player.PlayerId, Sounds.TaskComplete);
        Logger.Info($"{Player.GetNameWithRole()} が宝を見つけた ({found}/{OptionGoal.GetInt()})", nameof(TreasureHunter));
        Utils.AddGameLog(nameof(TreasureHunter), string.Format(GetString("TreasureHunterLog"), Player.ColoredName(), found, OptionGoal.GetInt()));
        if (Done && OptionWinMode.GetValue() == WinSolo)
        {
            CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.TreasureHunter, Player.PlayerId);
            return;
        }
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override void OnStartMeeting()
    {
        StopArrow();
        foundThisTurn = arrowsThisTurn = 0;
        foreach (var slot in slots)
        {
            slot.Digging = 0f;
            Hide(slot);
            if (OptionMoveEachMeeting.GetBool()) slot.Active = false;
        }
    }

    public override void OnDestroy()
    {
        StopArrow();
        foreach (var slot in slots) slot.Mark?.Set(null, null);
    }

    #region 矢印 (ファントムのボタン)
    private readonly List<Vector3> arrows = new();
    private string arrowExtra = "";
    private int arrowSerial;

    private bool HasArrowUse => OptionArrowUses.GetInt() == 0 || arrowsThisTurn < OptionArrowUses.GetInt();

    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = false;
        ResetCooldown = false;
        if (!Player.IsAlive() || Done || !HasArrowUse || ActiveCount == 0) return;
        ResetCooldown = true;
        arrowsThisTurn++;
        ShowArrow();
    }

    private void ShowArrow()
    {
        StopArrow();
        var me = Player.GetTruePosition();
        var targets = slots.Where(s => s.Active).OrderBy(s => Vector2.Distance(me, s.Position)).ToList();
        if (OptionArrowTarget.GetValue() == 0) targets = targets.Take(1).ToList();
        foreach (var t in targets)
        {
            arrows.Add(t.Position);
            GetArrow.Add(Player.PlayerId, t.Position);
        }
        // 距離と部屋は、一番近い宝の分を押した時の値で出す
        arrowExtra = OptionArrowExtra.GetValue() switch
        {
            ExtraDistance => string.Format(GetString("TreasureHunterDistance"), Mathf.RoundToInt(Vector2.Distance(me, targets[0].Position))),
            ExtraRoom => targets[0].Position.GetShipRoomName(),
            _ => "",
        };
        // 向きが決まる前の「・」(すぐそばの印) を見せないよう、先に向きを出してから名前を送る
        GetArrow.OnFixedUpdate(Player);
        Utils.NotifyRoles(SpecifySeer: Player);
        int serial = ++arrowSerial;
        _ = After(() => { if (arrowSerial == serial) StopArrow(); }, OptionArrowTime.GetFloat(), "TreasureHunter.Arrow");
    }

    private void StopArrow()
    {
        if (arrows.Count == 0) return;
        foreach (var at in arrows) GetArrow.Remove(Player.PlayerId, at);
        arrows.Clear();
        arrowExtra = "";
        if (Player) Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = OptionCooldown.GetFloat();
        opt.SetVision(OptionImpostorVision.GetBool());
    }
    public override string GetAbilityButtonText() => GetString("TreasureHunterButtonText");
    #endregion

    #region キルボタン (使わない)
    public bool CanKill => false;
    public bool IsKiller => false;
    public bool CanUseKillButton() => false;
    public float CalculateKillCooldown() => 999f;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => OptionCanVent.GetBool();
    #endregion

    #region 勝ち
    private bool Achieved => Done && Player.IsAlive();
    public bool CheckWin(ref CustomRoles winnerRole)
        => Achieved && CustomWinnerHolder.WinnerTeam != CustomWinner.Default && !CustomWinnerHolder.WinnerIds.Contains(Player.PlayerId);
    public SoloWinTier SoloWinTier => SoloWinTier.Survival;
    public bool CheckSoloWin(WinnerResolver.Context ctx, out CustomWinner winner)
    {
        winner = CustomWinner.TreasureHunter;
        return OptionWinMode.GetValue() == WinTakeOver && Achieved;
    }
    #endregion

    #region 表示
    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(Player.IsAlive() ? RoleInfo.RoleColor : Color.gray, Done ? "(✓)" : $"({found}/{OptionGoal.GetInt()})");

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen) || !Player.IsAlive()) return "";
        string text;
        if (Done) text = OptionWinMode.GetValue() == WinSolo ? "" : GetString("TreasureHunterSurvive");
        else if (slots.Any(s => s.Active && s.Digging > 0f)) text = GetString("TreasureHunterDigging");
        else if (arrows.Count > 0) text = $"{GetArrow.GetArrows(seer, arrows.ToArray())} {arrowExtra}".TrimEnd();
        else text = TurnFull ? GetString("TreasureHunterTurnFull") : "";
        return text == "" ? "" : Utils.ColorString(RoleInfo.RoleColor, text);
    }

    public override int? UsesRemaining => OptionArrowUses.GetInt() == 0 ? null : Mathf.Max(0, OptionArrowUses.GetInt() - arrowsThisTurn);
    public override bool UsesOnKillButton => false;
    public override bool StealOneUse()
    {
        if (OptionArrowUses.GetInt() == 0 || !HasArrowUse) return false;
        arrowsThisTurn++;
        return true;
    }
    #endregion
}
