using System.Linq;

using System.Collections.Generic;

using UnityEngine;

using AmongUs.GameOptions;



using TownOfHostL.Modules;

using TownOfHostL.Roles.Core;

using TownOfHostL.Roles.Core.Interfaces;

using static TownOfHostL.Translator;



namespace TownOfHostL.Roles.Impostor;



public sealed class Evolver : RoleBase, IImpostor, IUsePhantomButton

{

    // 役職の元: ExtremeRoles (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =

        SimpleRoleInfo.Create(
            typeof(Evolver),
            player => new Evolver(player),
            CustomRoles.Evolver,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 4700,
            SetupOptionItem,
            "ev",
            introSound: () => GetIntroSound(RoleTypes.Shapeshifter)
        );



    public Evolver(PlayerControl player)

    : base(RoleInfo, player)

    {

        HasOtherVision = OptionHasOtherVision.GetBool();

        Vision = OptionVision.GetFloat();

        ReceiveVisionEffect = OptionReceiveVisionEffect.GetBool();

        HasOtherKillCooldown = OptionHasOtherKillCooldown.GetBool();

        DefaultKillCooldown = OptionKillCooldown.GetFloat();

        PlayAnimation = OptionPlayAnimation.GetBool();

        RemoveBodyAfterEvolve = OptionRemoveBody.GetBool();

        EraseBody = OptionEraseBody.GetBool();

        EatRange = OptionEatRange.GetFloat();

        ReduceRate = OptionReduceRate.GetFloat();

        ReduceRateMultiplier = OptionReduceRateMultiplier.GetFloat();

        EvolveCooldown = OptionEvolveCooldown.GetFloat();

        EatTime = OptionEatTime.GetFloat();

        MaxEvolveCount = OptionMaxEvolveCount.GetInt();



        CurrentKillCooldown = HasOtherKillCooldown ? DefaultKillCooldown : Options.DefaultKillCooldown;

        InitialKillCooldown = CurrentKillCooldown;

        EvolveCount = 0;

        evolveCooldownTimer = 0f;

        pendingEvolve = null;

        // EatenBodies は全員の共有なので、ここでは消さない (試合の途中で誰かがエボルバーになった時に、ほかの人が食べた死体が通報できるようになる)。
        // 試合の始めは Init と OnSpawn(initialState) が空にする



        if (!RemoveBodyAfterEvolve)

            Holdings.SubscribeShared(CustomRoleManager.MarkOthers, GetMarkOthers);

    }



    public override void OnDestroy()

    {


    }



    static OptionItem OptionHasOtherVision, OptionVision, OptionReceiveVisionEffect;

    static OptionItem OptionHasOtherKillCooldown, OptionKillCooldown;

    static OptionItem OptionPlayAnimation, OptionRemoveBody, OptionEraseBody, OptionEatRange;

    static OptionItem OptionReduceRate, OptionReduceRateMultiplier;

    static OptionItem OptionEvolveCooldown, OptionEatTime, OptionMaxEvolveCount;

    static OptionItem OptionHasOtherKillRange, OptionKillRange;



    static bool HasOtherVision, ReceiveVisionEffect, HasOtherKillCooldown;

    static bool PlayAnimation, RemoveBodyAfterEvolve, EraseBody;

    static float Vision, DefaultKillCooldown, EatRange;

    static float ReduceRate, ReduceRateMultiplier, EvolveCooldown, EatTime;

    static int MaxEvolveCount;



    enum OptionName

    {

        EvolverHasOtherVision, EvolverVision, EvolverReceiveVisionEffect,

        EvolverHasOtherKillCooldown, EvolverHasOtherKillRange, EvolverKillRange,

        EvolverPlayAnimation, EvolverRemoveBody, EvolverEraseBody, EvolverEatRange,

        EvolverReduceRate, EvolverReduceRateMultiplier,

        EvolverEvolveCooldown, EvolverEatTime, EvolverMaxEvolveCount,

    }



    private static void SetupOptionItem()

    {

        OptionHasOtherVision = BooleanOptionItem.Create(RoleInfo, OptionName.EvolverHasOtherVision, false, false);

        OptionVision = FloatOptionItem.Create(RoleInfo, OptionName.EvolverVision, new(0f, 5f, 0.05f), 1.25f, false, OptionHasOtherVision)

            .SetValueFormat(OptionFormat.Multiplier);

        OptionReceiveVisionEffect = BooleanOptionItem.Create(RoleInfo, OptionName.EvolverReceiveVisionEffect, true, false, OptionHasOtherVision);



        OptionHasOtherKillCooldown = BooleanOptionItem.Create(RoleInfo, OptionName.EvolverHasOtherKillCooldown, true, false);

        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 30f, false, OptionHasOtherKillCooldown)

            .SetValueFormat(OptionFormat.Seconds);



        OptionHasOtherKillRange = BooleanOptionItem.Create(RoleInfo, OptionName.EvolverHasOtherKillRange, false, false);

        OptionKillRange = StringOptionItem.Create(RoleInfo, OptionName.EvolverKillRange,

            new[] { "Short", "Middle", "Long" }, 1, false, OptionHasOtherKillRange);



        OptionPlayAnimation = BooleanOptionItem.Create(RoleInfo, OptionName.EvolverPlayAnimation, true, false);

        OptionRemoveBody = BooleanOptionItem.Create(RoleInfo, OptionName.EvolverRemoveBody, false, false);

        OptionEraseBody = BooleanOptionItem.Create(RoleInfo, OptionName.EvolverEraseBody, true, false);

        OptionEatRange = FloatOptionItem.Create(RoleInfo, OptionName.EvolverEatRange, new(0.5f, 5f, 0.25f), 1.5f, false)

            .SetValueFormat(OptionFormat.Multiplier);



        OptionReduceRate = FloatOptionItem.Create(RoleInfo, OptionName.EvolverReduceRate, new(0f, 90f, 1f), 10f, false)

            .SetValueFormat(OptionFormat.Percent);

        OptionReduceRateMultiplier = FloatOptionItem.Create(RoleInfo, OptionName.EvolverReduceRateMultiplier, new(1f, 3f, 0.1f), 1.5f, false)

            .SetValueFormat(OptionFormat.Multiplier);

        OptionEvolveCooldown = FloatOptionItem.Create(RoleInfo, OptionName.EvolverEvolveCooldown, new(0f, 120f, 1f), 20f, false)

            .SetValueFormat(OptionFormat.Seconds);

        OptionEatTime = FloatOptionItem.Create(RoleInfo, OptionName.EvolverEatTime, new(0.5f, 30f, 0.5f), 3f, false)

            .SetValueFormat(OptionFormat.Seconds);

        OptionMaxEvolveCount = IntegerOptionItem.Create(RoleInfo, OptionName.EvolverMaxEvolveCount, new(0, 15, 1), 5, false)

            .SetZeroNotation(OptionZeroNotation.Infinity);

    }



    float CurrentKillCooldown;

    float InitialKillCooldown;

    int EvolveCount;

    float evolveCooldownTimer;

    float lastAppliedKillCooldown = -1f;



    public float CalculateKillCooldown() => Mathf.Max(CurrentKillCooldown, 0.01f);

    public bool CanUseKillButton() => Player.IsAlive();

    public bool CanKill => Player.IsAlive();

    public bool IsKiller => true;

    public bool CanUseSabotageButton() => true;

    public bool CanUseImpostorVentButton() => true;



    bool IUsePhantomButton.IsPhantomRole => true;

    bool IUsePhantomButton.IsresetAfterKill => false;



    public override void OnSpawn(bool initialState = false)

    {

        if (initialState)

        {

            EvolveCount = 0;

            evolveCooldownTimer = EvolveCooldown;

            pendingEvolve = null;

            EatenBodies.Clear();

            CurrentKillCooldown = HasOtherKillCooldown ? DefaultKillCooldown : Options.DefaultKillCooldown;

            InitialKillCooldown = CurrentKillCooldown;



            (this as IUsePhantomButton).Init(Player);

            IUsePhantomButton.IPPlayerKillCooldown[Player.PlayerId] = 0f;

            Player.RpcResetAbilityCooldown(sync: true);



            Player.SetKillCooldown(CurrentKillCooldown, ForceProtect: true);

            Player.SyncSettings();

        }

        else

        {

            SyncPhantomCooldown();

        }

    }



    public override void ApplyGameOptions(IGameOptions opt)

    {

        float phantomCd;

        if (pendingEvolve != null)

            phantomCd = Mathf.Max(0.1f, pendingEvolve.Required - pendingEvolve.Elapsed);

        else if (evolveCooldownTimer > 0f)

            phantomCd = evolveCooldownTimer;

        else

            phantomCd = EvolveCooldown > 0f ? EvolveCooldown : 0.1f;

        AURoleOptions.PhantomCooldown = phantomCd;



        if (HasOtherVision)

        {

            var v = Mathf.Clamp(Vision, 0f, 5f);

            opt.SetFloat(FloatOptionNames.ImpostorLightMod, v);

            opt.SetFloat(FloatOptionNames.CrewLightMod, v);

            if (ReceiveVisionEffect && Utils.IsActive(SystemTypes.Electrical))

                opt.SetFloat(FloatOptionNames.ImpostorLightMod, v / 5f);

        }

        if (OptionHasOtherKillRange != null && OptionHasOtherKillRange.GetBool())

            opt.SetInt(Int32OptionNames.KillDistance, Mathf.Clamp(OptionKillRange.GetValue(), 0, 2));

    }



    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)

    {

        if (!AmongUsClient.Instance.AmHost)

        {

            ResetCooldown = false;

            return;

        }



        if (pendingEvolve != null || !CanEvolveNow())

        {

            ResetCooldown = false;

            return;

        }

        var body = GetNearestEatableBody();

        if (body == null)

        {

            ResetCooldown = false;

            return;

        }



        BeginEvolve(body.ParentId, body.TruePosition);

        Player.SyncSettings();

        ResetCooldown = true;

    }



    sealed class PendingEvolveInfo

    {

        public byte BodyId;

        public Vector2 BodyPos;

        public float Elapsed;

        public float Required;

        public PendingEvolveInfo(byte id, Vector2 pos, float req)

        { BodyId = id; BodyPos = pos; Required = req; Elapsed = 0f; }

    }

    PendingEvolveInfo pendingEvolve;



    static readonly HashSet<byte> EatenBodies = new();



    [Attributes.GameModuleInitializer]

    public static void Init() => EatenBodies.Clear();



    bool CanEvolveNow()

        => Player.IsAlive()

        && pendingEvolve == null

        && evolveCooldownTimer <= 0f

        && (MaxEvolveCount <= 0 || EvolveCount < MaxEvolveCount);



    DeadBodyInfo GetNearestEatableBody()

    {

        DeadBodyInfo nearest = null;

        var myPos = Player.GetTruePosition();

        foreach (var db in Object.FindObjectsOfType<DeadBody>())

        {

            var id = db.ParentId;

            if (EatenBodies.Contains(id)) continue;

            // 溶け切ったヴァイパーの死体は、客の画面にはもう無い
            if (DeadBodyState.IsDissolved(db)) continue;

            var pos = (Vector2)db.TruePosition;

            var dist = Vector2.Distance(myPos, pos);

            if (dist > EatRange) continue;

            if (nearest == null || dist < nearest.Distance)

                nearest = new DeadBodyInfo(id, pos, dist);

        }

        return nearest;

    }



    sealed class DeadBodyInfo

    {

        public byte ParentId; public Vector2 TruePosition; public float Distance;

        public DeadBodyInfo(byte id, Vector2 pos, float d) { ParentId = id; TruePosition = pos; Distance = d; }

    }



    void BeginEvolve(byte bodyId, Vector2 bodyPos)

    {

        pendingEvolve = new PendingEvolveInfo(bodyId, bodyPos, Mathf.Max(0.5f, EatTime));

        Utils.NotifyRoles(SpecifySeer: Player);

    }



    bool IsWithinBodyRange()

        => pendingEvolve != null

        && Vector2.Distance(Player.GetTruePosition(), pendingEvolve.BodyPos) <= EatRange;



    bool BodyStillExists(byte bodyId)

        => Object.FindObjectsOfType<DeadBody>().Any(b => b.ParentId == bodyId && DeadBodyState.IsPresent(b))

        && !EatenBodies.Contains(bodyId);



    void CancelEvolve(bool syncButton = true)

    {

        if (pendingEvolve == null) return;

        pendingEvolve = null;

        if (syncButton)

            SyncPhantomCooldown();

        Utils.NotifyRoles(SpecifySeer: Player);

    }



    void ApplyKillCooldown(bool delay)

    {

        if (!Player.IsAlive()) return;

        if (Mathf.Approximately(lastAppliedKillCooldown, CurrentKillCooldown)) return;

        lastAppliedKillCooldown = CurrentKillCooldown;

        Player.SetKillCooldown(CurrentKillCooldown, ForceProtect: true, delay: delay);

        Player.SyncSettings();

    }



    void SyncPhantomCooldown()

    {

        if (!AmongUsClient.Instance.AmHost) return;

        if (!Player.IsAlive()) return;

        Player.RpcResetAbilityCooldown(sync: true);

    }



    void CompleteEvolve()

    {

        var bodyId = pendingEvolve.BodyId;

        pendingEvolve = null;



        float thisRate = ReduceRate * Mathf.Pow(ReduceRateMultiplier, EvolveCount);

        thisRate = Mathf.Clamp(thisRate, 0f, 100f);



        float before = CurrentKillCooldown;

        CurrentKillCooldown = Mathf.Clamp(

            CurrentKillCooldown * (1f - thisRate / 100f),

            0.1f, InitialKillCooldown);

        EvolveCount++;

        evolveCooldownTimer = EvolveCooldown;



        Logger.Info($"進化{EvolveCount}回目: KillCool {before:0.0} → {CurrentKillCooldown:0.0} (減少率 {thisRate:0.0}%)", "Evolver");

        Utils.AddGameLog("Evolver", string.Format(GetString("EvolverEvolveLog"),

            Player.ColoredName(), EvolveCount, CurrentKillCooldown.ToString("0.0")));



        if (PlayAnimation) PlayEvolveAnimation();



        EatenBodies.Add(bodyId);

        // 食べた死体そのものも消す (食べた印は、覆いの下の死体の通報を止めるために残す)

        if (EraseBody) DeadBodyEraser.Erase(bodyId);
        // 毒見役の死体だったら、食べた自分に毒が回る
        TownOfHostL.Roles.Crewmate.PoisonTaster.OnEaten(bodyId, Player);



        SyncPhantomCooldown();



        RPC.PlaySound(Player.PlayerId, Sounds.TaskComplete);

        Utils.NotifyRoles(SpecifySeer: Player);

    }



    void PlayEvolveAnimation()

    {

        if (!AmongUsClient.Instance.AmHost) return;

        var dummy = Main.AllPlayerControls

            .Where(pc => pc != null && pc.PlayerId != Player.PlayerId)

            .FirstOrDefault() ?? Player;



        Player.RpcShapeshift(dummy, true);

        Player.RpcShapeshift(Player, true);


    }



    public override void OnFixedUpdate(PlayerControl player)

    {

        if (!AmongUsClient.Instance.AmHost) return;



        if (evolveCooldownTimer > 0f)

            evolveCooldownTimer = Mathf.Max(0f, evolveCooldownTimer - Time.fixedDeltaTime);



        if (pendingEvolve == null) return;



        if (!Player.IsAlive()) { CancelEvolve(); return; }

        if (!BodyStillExists(pendingEvolve.BodyId)) { CancelEvolve(); return; }

        if (!IsWithinBodyRange()) { CancelEvolve(); return; }



        pendingEvolve.Elapsed += Time.fixedDeltaTime;

        if (pendingEvolve.Elapsed >= pendingEvolve.Required)

            CompleteEvolve();

    }



    public override bool CancelReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target, ref DontReportReason reason)

    {

        if (target == null) return false;

        if (EatenBodies.Contains(target.PlayerId))

        {

            reason = DontReportReason.Eat;

            return true;

        }

        return false;

    }



    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)

        => CancelEvolve();



    public override void OnStartMeeting()

        => CancelEvolve();



    public override void AfterMeetingTasks()

    {

        pendingEvolve = null;

        EatenBodies.Clear();

        if (!Player.IsAlive()) return;



        lastAppliedKillCooldown = -1f;

        ApplyKillCooldown(delay: true);



        // ★ 会議後は常に EvolveCooldown でリセット（キルクールと同じ挙動）

        //    タイマー残量にかかわらず上書きし、即捕食できないようにする

        evolveCooldownTimer = EvolveCooldown;

        SyncPhantomCooldown();

    }



    public static string GetMarkOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)

    {

        seen ??= seer;

        if (!isForMeeting) return "";

        if (EatenBodies.Contains(seen.PlayerId))

            return $"<color=#6f4204>×</color>";

        return "";

    }



    public override string GetAbilityButtonText() => GetString("EvolverAbilityText");

    public override string GetProgressText(bool comms = false)

    {

        var max = MaxEvolveCount > 0 ? MaxEvolveCount.ToString() : "∞";

        return $" <color={RoleInfo.RoleColorCode}>({EvolveCount}/{max}) {CurrentKillCooldown:0.0}s</color>";

    }



    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null,

        bool isForMeeting = false, bool isForHud = false)

    {

        seen ??= seer;

        if (seen != seer || !Is(seer)) return "";

        if (pendingEvolve != null && !isForMeeting)

        {

            var remain = Mathf.Max(0f, pendingEvolve.Required - pendingEvolve.Elapsed);

            return $"<size=80%><color={RoleInfo.RoleColorCode}>{string.Format(GetString("EvolverEating"), remain.ToString("0.0"))}</color></size>";

        }

        return "";

    }

}