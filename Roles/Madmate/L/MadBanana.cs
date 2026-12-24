using System.Collections.Generic;
using System.Linq;
using System.Text;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Core;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Madmate;

// マッドバナナ: タスクを決めた数こなすと、決めた本数のバナナがもらえる。ペットを撫でると、足元にバナナ (CNO) を置く。
// バナナはインポスターだけが食べられる。そばに来たインポスターは食べ始め、食べ終わるまでその場から動けない。
// 食べ終わると、そのインポスターのキルクールがずっと短くなる (重ねられる・下限あり)。
// 食べた後にはバナナの皮が残り、皮に触れた人は決めた秒数だけ足が遅くなる。
public sealed class MadBanana : RoleBase, IUsePetButton, IKillFlashSeeable, IDeathReasonSeeable
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadBanana),
            player => new MadBanana(player),
            CustomRoles.MadBanana,
            () => OptionCanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.MadL + 600,
            SetupOptionItem,
            "mbn",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );

    public MadBanana(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.ForRecompute)
    {
        tasksPerGain = OptionTasksPerGain.GetInt();
        gainCount = OptionGainCount.GetInt();
        placeCooldown = OptionPlaceCooldown.GetFloat();
        maxOnMap = OptionMaxOnMap.GetInt();
        onlyImpostorsSee = OptionVisibility.GetValue() == 0;
        eatTime = OptionEatTime.GetFloat();
        eatRange = OptionEatRange.GetFloat();
        reduce = OptionReduce.GetFloat();
        minCooldown = OptionMinCooldown.GetFloat();
        peelSpeed = OptionPeelSpeed.GetFloat();
        peelDuration = OptionPeelDuration.GetFloat();
        peelLifetime = OptionPeelLifetime.GetFloat();
        peelUses = OptionPeelUses.GetInt();
        peelHitsImpostors = OptionPeelHitsImpostors.GetBool();
        peelHitsOwner = OptionPeelHitsOwner.GetBool();
        exposeTime = OptionExposeTime.GetFloat();
        exposePlate = OptionExposePlate.GetBool();
        held = OptionInitialCount.GetInt();
        Holdings.Subscribe(CustomRoleManager.LowerOthers, GetLowerOthers);
    }

    #region 設定
    private static OptionItem OptionCanVent;
    private static OptionItem OptionInitialCount;
    private static OptionItem OptionTasksPerGain;
    private static OptionItem OptionGainCount;
    private static OptionItem OptionPlaceCooldown;
    private static OptionItem OptionMaxOnMap;
    private static OptionItem OptionVisibility;
    private static OptionItem OptionEatTime;
    private static OptionItem OptionEatRange;
    private static OptionItem OptionReduce;
    private static OptionItem OptionMinCooldown;
    private static OptionItem OptionPeelSpeed;
    private static OptionItem OptionPeelDuration;
    private static OptionItem OptionPeelLifetime;
    private static OptionItem OptionPeelUses;
    private static OptionItem OptionPeelHitsImpostors;
    private static OptionItem OptionPeelHitsOwner;
    private enum OptionName
    {
        MadBananaInitialCount,
        MadBananaTasksPerGain,
        MadBananaGainCount,
        MadBananaPlaceCooldown,
        MadBananaMaxOnMap,
        MadBananaVisibility,
        MadBananaEatTime,
        MadBananaEatRange,
        MadBananaReduce,
        MadBananaMinCooldown,
        MadBananaPeelSpeed,
        MadBananaPeelDuration,
        MadBananaPeelLifetime,
        MadBananaPeelUses,
        MadBananaPeelHitsImpostors,
        MadBananaPeelHitsOwner,
        MadBananaExposeTime,
        MadBananaExposePlate,
    }
    private static readonly string[] VisibilityNames = ["MadBananaVisible_Impostors", "MadBananaVisible_All"];

    private static int tasksPerGain;
    private static int gainCount;
    private static float placeCooldown;
    private static int maxOnMap;
    private static bool onlyImpostorsSee;
    private static float eatTime;
    private static float eatRange;
    private static float reduce;
    private static float minCooldown;
    private static float peelSpeed;
    private static float peelDuration;
    private static float peelLifetime;
    private static int peelUses;
    private static bool peelHitsImpostors;
    private static bool peelHitsOwner;
    private static float exposeTime;
    private static bool exposePlate;
    private static OptionItem OptionExposeTime;
    private static OptionItem OptionExposePlate;

    private static void SetupOptionItem()
    {
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        ObjectOptionitem.Create(RoleInfo, "MadBananaPlaceSetting", true, null);
        OptionInitialCount = IntegerOptionItem.Create(RoleInfo, OptionName.MadBananaInitialCount, new(0, 10, 1), 0, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionTasksPerGain = IntegerOptionItem.Create(RoleInfo, OptionName.MadBananaTasksPerGain, new(0, 20, 1), 2, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionGainCount = IntegerOptionItem.Create(RoleInfo, OptionName.MadBananaGainCount, new(1, 10, 1), 1, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionPlaceCooldown = FloatOptionItem.Create(RoleInfo, OptionName.MadBananaPlaceCooldown, new(0f, 120f, 2.5f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionMaxOnMap = IntegerOptionItem.Create(RoleInfo, OptionName.MadBananaMaxOnMap, new(1, 10, 1), 3, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionVisibility = StringOptionItem.Create(RoleInfo, OptionName.MadBananaVisibility, VisibilityNames, 0, false);
        // 置いた後しばらく体がバナナの色になる (0 秒で無し)。その間に会議が始まると、その会議のプレートもバナナらしい物になる
        OptionExposeTime = FloatOptionItem.Create(RoleInfo, OptionName.MadBananaExposeTime, new(0f, 60f, 1f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionExposePlate = BooleanOptionItem.Create(RoleInfo, OptionName.MadBananaExposePlate, true, false);
        ObjectOptionitem.Create(RoleInfo, "MadBananaEatSetting", true, null);
        OptionEatTime = FloatOptionItem.Create(RoleInfo, OptionName.MadBananaEatTime, new(0.5f, 15f, 0.5f), 3f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionEatRange = FloatOptionItem.Create(RoleInfo, OptionName.MadBananaEatRange, new(0.25f, 3f, 0.25f), 0.75f, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionReduce = FloatOptionItem.Create(RoleInfo, OptionName.MadBananaReduce, new(0f, 30f, 0.5f), 5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionMinCooldown = FloatOptionItem.Create(RoleInfo, OptionName.MadBananaMinCooldown, new(0f, 60f, 2.5f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        ObjectOptionitem.Create(RoleInfo, "MadBananaPeelSetting", true, null);
        OptionPeelSpeed = FloatOptionItem.Create(RoleInfo, OptionName.MadBananaPeelSpeed, new(0.05f, 0.95f, 0.05f), 0.5f, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionPeelDuration = FloatOptionItem.Create(RoleInfo, OptionName.MadBananaPeelDuration, new(1f, 30f, 0.5f), 5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionPeelLifetime = FloatOptionItem.Create(RoleInfo, OptionName.MadBananaPeelLifetime, new(0f, 300f, 5f), 60f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionPeelUses = IntegerOptionItem.Create(RoleInfo, OptionName.MadBananaPeelUses, new(1, 10, 1), 1, false)
            .SetValueFormat(OptionFormat.Players);
        OptionPeelHitsImpostors = BooleanOptionItem.Create(RoleInfo, OptionName.MadBananaPeelHitsImpostors, true, false);
        OptionPeelHitsOwner = BooleanOptionItem.Create(RoleInfo, OptionName.MadBananaPeelHitsOwner, false, false);
        Options.SetUpAddOnOptions(RoleInfo.RoleName, RoleInfo.Tab);
    }
    #endregion

    public bool CheckKillFlash(MurderInfo info) => Options.MadmateCanSeeKillFlash.GetBool();
    public bool CheckSeeDeathReason(PlayerControl seen) => Options.MadmateCanSeeDeathReason.GetBool();
    public override CustomRoles TellResults(PlayerControl player) => Options.MadTellOpt();

    private int held;
    private float lastPlacedAt = -999f;

    #region 絵 (CNO の名前の絵。組み方は Core.VectorArt)
    private const string Line = "#112", Skin = "#FD3", Shade = "#DB2", Tip = "#853";
    // 弓形の文字を太らせて、黒いふちの三日月に見せる
    private static VectorArt BananaShape() => new VectorArt()
        .Glyph(')', 0f, 0f, 0.46f, 0.86f, Line)
        .Glyph(')', 0f, 0f, 0.38f, 0.74f, Skin)
        .Glyph(')', -0.03f, 0f, 0.27f, 0.66f, "#FF9")
        .Dot(-0.17f, -0.36f, 0.14f, Line)
        .Dot(-0.17f, -0.36f, 0.08f, Tip);
    private static readonly string BananaSprite = BananaShape()
        .Bar(-0.17f, 0.38f, 0.13f, 0.13f, Line)
        .Bar(-0.17f, 0.38f, 0.08f, 0.08f, Tip)
        .Build();
    // 食べている間は、皮を両わきへめくって実を出す
    private static readonly string EatingSprite = new VectorArt()
        .Dot(0f, 0.2f, 0.72f, Line, 0.45f)
        .Dot(0f, -0.2f, 0.74f, Line, 0.5f)
        .Glyph('/', -0.2f, -0.02f, 0.34f, 0.36f, Line)
        .Glyph('\\', 0.2f, -0.02f, 0.34f, 0.36f, Line)
        .Dot(0f, 0.2f, 0.6f, "#FFD", 0.4f)
        .Dot(0.04f, 0.22f, 0.44f, "#EDA", 0.12f)
        .Dot(0f, -0.22f, 0.6f, Skin, 0.44f)
        .Glyph('/', -0.19f, -0.02f, 0.24f, 0.26f, Skin)
        .Glyph('\\', 0.19f, -0.02f, 0.24f, 0.26f, Shade)
        .Dot(-0.05f, -0.2f, 0.38f, "#FF9", 0.18f)
        .Build();
    // 上に軸、左右と手前へ垂れた 3 枚の皮
    private static readonly string PeelSprite = new VectorArt()
        .Glyph('/', -0.2f, -0.08f, 0.56f, 0.5f, Line)
        .Glyph('\\', 0.2f, -0.08f, 0.56f, 0.5f, Line)
        .Dot(0f, -0.12f, 0.62f, Line, 0.42f)
        .Bar(0f, 0.27f, 0.19f, 0.3f, Line)
        .Glyph('/', -0.19f, -0.07f, 0.44f, 0.4f, Skin)
        .Glyph('\\', 0.19f, -0.07f, 0.44f, 0.4f, Shade)
        .Dot(0f, -0.12f, 0.5f, Skin, 0.34f)
        .Bar(0f, 0.25f, 0.1f, 0.24f, Skin)
        .Bar(0f, 0.37f, 0.1f, 0.07f, Tip)
        .Build();
    #endregion

    #region バナナと皮 (ホストのみ)
    private sealed class Banana
    {
        public MadBanana Owner;
        public Vector2 Position;
        public CustomNetObject Cno;
        public bool IsPeel;
        public byte Eater = byte.MaxValue;
        public float EatEndsAt;
        public float PeelEndsAt;
        public int PeelLeft;
        public float PeelRemainAtMeeting;
    }
    private static readonly List<Banana> All = new();
    // 食べてキルクールが減った秒数 (インポスターごと)
    private static readonly Dictionary<byte, float> Reduced = new();
    // 皮で遅くなっている人と、戻す時刻
    private static readonly Dictionary<byte, float> Slipped = new();
    // 食べ終わった直後の人は、自分の皮で滑らない
    private static readonly Dictionary<byte, float> Grace = new();
    private static float lastUpdate = -1f;
    private const string EatKey = "MadBananaEat";
    private const string SlipKey = "MadBananaSlip";
    private const float PeelRange = 0.6f;
    private const float PetDelay = 0.6f;

    [GameModuleInitializer]
    public static void Init()
    {
        All.Clear();
        Reduced.Clear();
        Slipped.Clear();
        Grace.Clear();
        lastUpdate = -1f;
    }

    /// <summary>食べたインポスターのキルクールを減らす (ResetKillCooldown から呼ぶ)</summary>
    public static void AdjustKillCooldown(PlayerControl player)
    {
        if (player == null || !Reduced.TryGetValue(player.PlayerId, out var dec)) return;
        var kcd = Main.AllPlayerKillCooldown[player.PlayerId];
        Main.AllPlayerKillCooldown[player.PlayerId] = Mathf.Max(Mathf.Min(minCooldown, kcd), kcd - dec);
    }
    #endregion

    #region ペットで置く
    bool IUsePetButton.UsesPet => true;
    string IUsePetButton.PetButtonText => GetString("MadBananaPetButtonText");
    public override int? UsesRemaining => held;
    public override bool StealOneUse()
    {
        if (held <= 0) return false;
        held--;
        Utils.NotifyRoles(SpecifySeer: Player);
        return true;
    }

    private float CooldownLeft => Mathf.Max(0f, lastPlacedAt + placeCooldown - Time.time);
    private int OnMapCount => All.Count(b => b.Owner == this && !b.IsPeel);

    void IUsePetButton.OnPet()
    {
        if (held <= 0 || CooldownLeft > 0f || OnMapCount >= maxOnMap) return;
        // 撫でている間に置く (撫でる動きが見えてから、足元に出す)
        var pos = Player.GetTruePosition();
        held--;
        lastPlacedAt = Time.time;
        Utils.NotifyRoles(SpecifySeer: Player);
        After(() =>
        {
            if (!GameStates.IsInTask || !Player.IsAlive() || !Place(pos))
            {
                held++;
                lastPlacedAt = -999f;
            }
            Utils.NotifyRoles(SpecifySeer: Player);
        }, PetDelay, "MadBanana.Place");
    }

    private bool Place(Vector2 pos)
    {
        var cno = CustomNetObject.Create(BananaSprite, pos);
        if (cno == null)
        {
            Logger.Warn("バナナの絵 (CNO) を出せないので置かない", nameof(MadBanana));
            return false;
        }
        if (onlyImpostorsSee)
            cno.HideFrom(pc => !pc.Is(CustomRoleTypes.Impostor) && pc.GetRoleClass() is not MadBanana);
        All.Add(new Banana { Owner = this, Position = pos, Cno = cno });
        Logger.Info($"{Player.GetNameWithRole()} がバナナを置いた ({pos.GetShipRoomName()}・残り {held})", nameof(MadBanana));
        BeginExpose();
        return true;
    }

    public override bool OnCompleteTask()
    {
        if (tasksPerGain > 0 && Player.IsAlive() && MyTaskState.CompletedTasksCount % tasksPerGain == 0)
        {
            held += gainCount;
            Logger.Info($"{Player.GetNameWithRole()}: タスクでバナナが {gainCount} 本増えた (計 {held})", nameof(MadBanana));
            Utils.NotifyRoles(SpecifySeer: Player);
        }
        return true;
    }
    #endregion

    #region 食べる・滑る
    public override void OnFixedUpdate(PlayerControl _)
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInTask) return;
        if (exposedUntil > 0f && Time.time >= exposedUntil) EndExpose();
        if (lastUpdate == Time.fixedTime) return;
        lastUpdate = Time.fixedTime;
        UpdateAll();
    }

    private static void UpdateAll()
    {
        float now = Time.time;
        // 皮で遅くなっていた人を戻す
        foreach (var (id, until) in Slipped.ToArray())
        {
            if (now < until) continue;
            Slipped.Remove(id);
            PlayerSpeed.Remove(id, SlipKey);
            Utils.GetPlayerById(id)?.MarkDirtySettings();
            Logger.Info($"{Utils.GetPlayerById(id)?.GetNameWithRole()}: バナナの皮で遅くなっていたのが戻った", nameof(MadBanana));
        }

        foreach (var banana in All.ToArray())
        {
            if (banana.IsPeel) UpdatePeel(banana, now);
            else UpdateBanana(banana, now);
        }
    }

    private static bool CanTouch(PlayerControl pc)
        => pc != null && !CustomNetObject.Is(pc) && pc.IsAlive() && !pc.inVent && !pc.inMovingPlat && !pc.onLadder;

    private static void UpdateBanana(Banana banana, float now)
    {
        if (banana.Eater != byte.MaxValue)
        {
            var eater = Utils.GetPlayerById(banana.Eater);
            if (eater == null || !eater.IsAlive())
            {
                StopEating(banana, finished: false);
                return;
            }
            if (now >= banana.EatEndsAt) StopEating(banana, finished: true);
            return;
        }
        var pc = Main.AllAlivePlayerControls
            .Where(p => CanTouch(p) && p.Is(CustomRoleTypes.Impostor) && !All.Any(b => b.Eater == p.PlayerId))
            .Where(p => Vector2.Distance(p.GetTruePosition(), banana.Position) <= eatRange)
            .OrderBy(p => Vector2.Distance(p.GetTruePosition(), banana.Position))
            .FirstOrDefault();
        if (pc == null) return;
        banana.Eater = pc.PlayerId;
        banana.EatEndsAt = now + eatTime;
        banana.Cno?.ChangeSprite(EatingSprite);
        banana.Owner.Holdings.Freeze(pc.PlayerId, EatKey);
        pc.MarkDirtySettings();
        Utils.NotifyRoles(SpecifySeer: pc);
        Logger.Info($"{pc.GetNameWithRole()} がバナナを食べ始めた ({eatTime} 秒止まる)", nameof(MadBanana));
    }

    private static void StopEating(Banana banana, bool finished)
    {
        var eater = Utils.GetPlayerById(banana.Eater);
        var eaterId = banana.Eater;
        banana.Eater = byte.MaxValue;
        PlayerSpeed.Remove(eaterId, EatKey);
        eater?.MarkDirtySettings();
        if (!finished)
        {
            banana.Cno?.ChangeSprite(BananaSprite);
            if (eater != null) Utils.NotifyRoles(SpecifySeer: eater);
            return;
        }
        // 食べ終わった: キルクールをずっと短くし、皮を残す
        Reduced[eaterId] = (Reduced.TryGetValue(eaterId, out var v) ? v : 0f) + reduce;
        if (eater != null)
        {
            eater.ResetKillCooldown();
            eater.SyncSettings();
            Utils.NotifyRoles(SpecifySeer: eater);
        }
        Grace[eaterId] = Time.time + 1.5f;
        Logger.Info($"{eater?.GetNameWithRole()} がバナナを食べ終えた (キルクール -{Reduced[eaterId]} 秒)", nameof(MadBanana));
        TurnIntoPeel(banana);
    }

    private static void TurnIntoPeel(Banana banana)
    {
        // 見える人を変えるので、バナナの CNO は消して、皮は誰にでも見える CNO で出し直す
        banana.Cno?.Despawn();
        banana.Cno = CustomNetObject.Create(PeelSprite, banana.Position);
        banana.IsPeel = true;
        banana.PeelLeft = peelUses;
        banana.PeelEndsAt = peelLifetime > 0f ? Time.time + peelLifetime : float.MaxValue;
        if (banana.Cno == null)
        {
            // 皮の絵を出せない時は、見えない皮で滑らないように皮を残さない
            Logger.Warn("皮の絵 (CNO) を出せないので皮を残さない", nameof(MadBanana));
            All.Remove(banana);
        }
    }

    private static void UpdatePeel(Banana peel, float now)
    {
        if (now >= peel.PeelEndsAt)
        {
            RemoveBanana(peel);
            return;
        }
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (!CanTouch(pc) || Slipped.ContainsKey(pc.PlayerId)) continue;
            if (Grace.TryGetValue(pc.PlayerId, out var g) && now < g) continue;
            if (!peelHitsImpostors && (SuddenDeath.Active ? peel.Owner.Player.IsTeammate(pc) : pc.Is(CustomRoleTypes.Impostor))) continue;
            if (!peelHitsOwner && peel.Owner.Player == pc) continue;
            if (Vector2.Distance(pc.GetTruePosition(), peel.Position) > PeelRange) continue;
            Slip(peel.Owner, pc, now);
            peel.PeelLeft--;
            if (peel.PeelLeft <= 0)
            {
                RemoveBanana(peel);
                return;
            }
        }
    }

    private static void Slip(MadBanana owner, PlayerControl pc, float now)
    {
        Slipped[pc.PlayerId] = now + peelDuration;
        owner.Holdings.MultiplySpeed(pc.PlayerId, SlipKey, peelSpeed);
        pc.MarkDirtySettings();
        Utils.NotifyRoles(SpecifySeer: pc);
        Logger.Info($"{pc.GetNameWithRole()} がバナナの皮で滑った (速さ ×{peelSpeed}・{peelDuration} 秒)", nameof(MadBanana));
    }

    private static void RemoveBanana(Banana banana)
    {
        banana.Cno?.Despawn();
        banana.Cno = null;
        All.Remove(banana);
    }

    public override void OnStartMeeting()
    {
        // 会議の前に、食べている途中と滑っている途中を止める (バナナと皮は残す)
        foreach (var banana in All.Where(b => b.Eater != byte.MaxValue).ToArray())
            StopEating(banana, finished: false);
        // 会議の間は皮の時間を進めない (残りを控えて、会議明けに戻す)
        float now = Time.time;
        foreach (var peel in All.Where(b => b.IsPeel && b.PeelEndsAt != float.MaxValue))
            peel.PeelRemainAtMeeting = Mathf.Max(0f, peel.PeelEndsAt - now);
        foreach (var id in Slipped.Keys.ToArray())
        {
            PlayerSpeed.Remove(id, SlipKey);
            Utils.GetPlayerById(id)?.MarkDirtySettings();
        }
        Slipped.Clear();
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        // バナナの色の間に会議が決まったら、この会議のプレートをバナナらしい物にする。
        // 会議の画面は作る時にプレートを読むので、会議が始まる前 (通報の時) に送る
        if (exposedUntil > 0f && exposePlate && Player.Data != null && !Player.Data.Disconnected)
        {
            SendNamePlate(BananaPlate);
            plateShown = true;
            Logger.Info($"{Player.GetNameWithRole()}: バナナの色のまま会議になったので、プレートをバナナにした", nameof(MadBanana));
        }
    }

    public override void AfterMeetingTasks()
    {
        // 会議が明けたら、色とプレートを元に戻す
        if (exposedUntil > 0f || plateShown) EndExpose();
        float now = Time.time;
        foreach (var peel in All.Where(b => b.IsPeel && b.PeelEndsAt != float.MaxValue))
            peel.PeelEndsAt = now + peel.PeelRemainAtMeeting;
        lastPlacedAt = now;
    }
    #endregion

    #region バナナの色 (置いた人だと分かる弱み)
    // バナナらしいプレート (本編にバナナのプレートは無いので、黄色い果物のレモン)
    private const string BananaPlate = "nameplate_Lemon";
    private const byte BananaColor = 5; // 黄色
    private float exposedUntil = -1f;
    private bool plateShown;

    private void BeginExpose()
    {
        if (exposeTime <= 0f) return;
        exposedUntil = Time.time + exposeTime;
        // カモフラ中は色を送らない (送るとカモフラの色を上書きし、誰が置いたか以上に分かってしまう)
        if (!Camouflage.IsCamouflage) Player.RpcSetColor(BananaColor);
        Logger.Info($"{Player.GetNameWithRole()}: {exposeTime} 秒バナナの色になる", nameof(MadBanana));
    }

    private void EndExpose()
    {
        exposedUntil = -1f;
        if (!AmongUsClient.Instance.AmHost || !AmongUsClient.Instance.AmConnected || !GameStates.InGame || GameEndChecker.EndingStarted) return;
        if (Player == null || Player.Data == null || Player.Data.Disconnected) return;
        if (!Camouflage.PlayerSkins.TryGetValue(Player.PlayerId, out var outfit)) return;
        if (!Camouflage.IsCamouflage) Player.RpcSetColor((byte)outfit.ColorId);
        if (plateShown)
        {
            plateShown = false;
            SendNamePlate(string.IsNullOrEmpty(outfit.NamePlateId) ? "nameplate_NoPlate" : outfit.NamePlateId);
        }
        Logger.Info($"{Player.GetNameWithRole()}: バナナの色を元に戻した", nameof(MadBanana));
    }

    private void SendNamePlate(string plate)
    {
        Player.SetNamePlate(plate);
        CustomRpcSender.Create(name: $"RpcSetNamePlate({Player.Data.PlayerName})").AutoStartRpc(Player.NetId, (byte)RpcCalls.SetNamePlateStr)
            .Write(plate)
            .Write(Player.GetNextRpcSequenceId(RpcCalls.SetNamePlateStr))
            .EndRpc()
            .SendMessage();
    }

    public override void OnDestroy()
    {
        // 試合の途中で役職が替わった時は、色とプレートを残さない
        if (exposedUntil > 0f || plateShown) EndExpose();
    }

    /// <summary>
    /// 本編の会議の欄は、試合の途中で替えたプレートの絵を読まずに無地のまま作る。
    /// バナナのプレートの人の欄だけ、会議の画面ができた後に読み直す (MOD を入れた人の画面それぞれで)
    /// </summary>
    [HarmonyLib.HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class MeetingPlatePatch
    {
        public static void Postfix(MeetingHud __instance)
        {
            try
            {
                foreach (var pva in __instance.playerStates)
                {
                    var data = Utils.GetPlayerById(pva.PlayerId)?.Data;
                    if (data?.DefaultOutfit?.NamePlateId != BananaPlate) continue;
                    // 読み直しは着せ替えの見本の処理なので、欄のキャラの絵などを隠す。隠れた物は元に戻す
                    var shown = new List<GameObject>();
                    foreach (var t in pva.GetComponentsInChildren<Transform>(false)) shown.Add(t.gameObject);
                    pva.PreviewNameplate(BananaPlate);
                    foreach (var go in shown) if (go && !go.activeSelf) go.SetActive(true);
                }
            }
            catch (System.Exception ex) { Logger.Exception(ex, nameof(MadBanana)); }
        }
    }
    #endregion

    #region 表示
    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(held > 0 ? RoleInfo.RoleColor : Color.gray, $"[{held}]");

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || seer != Player || seen != Player) return "";
        var text = held > 0
            ? string.Format(GetString("MadBananaHeld"), held, OnMapCount, maxOnMap)
            : tasksPerGain > 0
                ? string.Format(GetString("MadBananaNext"), tasksPerGain - MyTaskState.CompletedTasksCount % tasksPerGain)
                : GetString("MadBananaNone");
        return Utils.ColorString(RoleInfo.RoleColor, text);
    }

    /// <summary>食べている人・滑った人の名前の下の字 (本人にだけ)</summary>
    private static string GetLowerOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting, bool isForHud)
    {
        seen ??= seer;
        if (isForMeeting || seer != seen) return "";
        if (All.Any(b => b.Eater == seer.PlayerId)) return Utils.ColorString(Color.yellow, GetString("MadBananaEating"));
        if (Slipped.ContainsKey(seer.PlayerId)) return Utils.ColorString(Color.yellow, GetString("MadBananaSlipped"));
        return "";
    }
    #endregion
}
