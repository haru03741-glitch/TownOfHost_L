using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

// 灯台守: ベント (設定でペット) で灯をともす。ともしている間は自分の視界が広がり (停電も無視できる)、
// 光の届く所にいるクルーの視界も広がる。光の中でキルが起きると、キルした人への矢印か名前で知らせる。
public sealed class LighthouseKeeper : RoleBase, IUsePetButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(LighthouseKeeper),
            player => new LighthouseKeeper(player),
            CustomRoles.LighthouseKeeper,
            () => OptionUsePet?.GetBool() == true ? RoleTypes.Crewmate : RoleTypes.Engineer,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewL + 400,
            SetupOptionItem,
            "lhk",
            "#ffe066",
            introSound: () => GetIntroSound(RoleTypes.Crewmate)
        );

    public LighthouseKeeper(PlayerControl player)
    : base(RoleInfo, player)
    {
        uses = OptionUses.GetInt();
        Holdings.Subscribe(CustomRoleManager.OnMurderPlayerOthers, OnMurderOthers);
        Holdings.Subscribe(CustomRoleManager.LowerOthers, GetLowerTextOthers);
    }

    private static OptionItem OptionCooldown;
    private static OptionItem OptionDuration;
    private static OptionItem OptionUses;
    private static OptionItem OptionTasksPerUse;
    private static OptionItem OptionUsePet;
    private static OptionItem OptionSelfVision;
    private static OptionItem OptionIgnoreLightsOut;
    private static OptionItem OptionRadius;
    private static OptionItem OptionNearVision;
    private static OptionItem OptionKillAlert;
    private static OptionItem OptionArrowSeconds;
    private static OptionItem OptionShowLight;

    private enum OptionName
    {
        LighthouseDuration,
        LighthouseUses,
        LighthouseTasksPerUse,
        LighthouseUsePet,
        LighthouseSelfVision,
        LighthouseIgnoreLightsOut,
        LighthouseRadius,
        LighthouseNearVision,
        LighthouseKillAlert,
        LighthouseArrowSeconds,
        LighthouseShowLight,
    }

    /// <summary>光の中のキルの知らせ方: 知らせない / キルした人への矢印 / キルした人の名前 / 両方</summary>
    private static readonly string[] AlertModes = { "LighthouseAlert.Off", "LighthouseAlert.Arrow", "LighthouseAlert.Name", "LighthouseAlert.Both" };

    private static void SetupOptionItem()
    {
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0f, 120f, 2.5f), 25f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionDuration = FloatOptionItem.Create(RoleInfo, OptionName.LighthouseDuration, new(2f, 60f, 1f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionUses = IntegerOptionItem.Create(RoleInfo, OptionName.LighthouseUses, new(0, 20, 1), 3, false)
            .SetValueFormat(OptionFormat.Times);
        OptionTasksPerUse = IntegerOptionItem.Create(RoleInfo, OptionName.LighthouseTasksPerUse, new(0, 10, 1), 2, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionUsePet = BooleanOptionItem.Create(RoleInfo, OptionName.LighthouseUsePet, false, false);
        OptionSelfVision = FloatOptionItem.Create(RoleInfo, OptionName.LighthouseSelfVision, new(0.25f, 5f, 0.25f), 2f, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionIgnoreLightsOut = BooleanOptionItem.Create(RoleInfo, OptionName.LighthouseIgnoreLightsOut, true, false);
        OptionRadius = FloatOptionItem.Create(RoleInfo, OptionName.LighthouseRadius, new(0.5f, 10f, 0.5f), 3f, false)
            .SetValueFormat(OptionFormat.Multiplier);
        // 0 = 周りの人の視界は変えない
        OptionNearVision = FloatOptionItem.Create(RoleInfo, OptionName.LighthouseNearVision, new(0f, 3f, 0.25f), 1.5f, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionKillAlert = StringOptionItem.Create(RoleInfo, OptionName.LighthouseKillAlert, AlertModes, 1, false);
        OptionArrowSeconds = FloatOptionItem.Create(RoleInfo, OptionName.LighthouseArrowSeconds, new(1f, 30f, 1f), 8f, false, OptionKillAlert)
            .SetValueFormat(OptionFormat.Seconds);
        // ともした時の光のドット絵と、ほかの人の名前の下の印 (灯台守が光っている・自分が光の中にいる)
        OptionShowLight = BooleanOptionItem.Create(RoleInfo, OptionName.LighthouseShowLight, true, false);
    }

    private int uses;
    private float litLeft;
    private float petReadyAt;
    private float scanTimer;
    private int shownSecond = -1;
    private string alertText = "";
    private float alertLeft;
    private readonly HashSet<byte> arrowTargets = new();
    // ベントから押し出してからともすまでの間 (Busker と同じ考え)
    private const float AfterBootDelay = 0.6f;

    /// <summary>今ともっている灯台守の光の中にいて、視界が広がっている人</summary>
    private static readonly HashSet<byte> NearLit = new();
    private static float nearVisionMul = 1f;
    [GameModuleInitializer]
    public static void Init() => NearLit.Clear();

    private bool IsLit => litLeft > 0f;

    // ---------------------------------------------------------------- 発動
    bool IUsePetButton.UsesPet => OptionUsePet.GetBool();
    string IUsePetButton.PetButtonText => GetString("LighthouseButtonText");
    void IUsePetButton.OnPet()
    {
        if (Time.realtimeSinceStartup < petReadyAt) return;
        if (TryLight()) petReadyAt = Time.realtimeSinceStartup + OptionDuration.GetFloat() + OptionCooldown.GetFloat();
    }

    public override bool OnEnterVent(PlayerPhysics physics, int ventId)
    {
        if (OptionUsePet.GetBool() || uses <= 0 || IsLit) return true;
        physics.RpcBootFromVent(ventId);
        _ = new LateTask(() => TryLight(), AfterBootDelay, "Lighthouse_Light");
        return false;
    }

    private bool TryLight()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || uses <= 0 || IsLit || !GameStates.IsInTask) return false;
        uses--;
        litLeft = OptionDuration.GetFloat();
        nearVisionMul = OptionNearVision.GetFloat();
        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} が灯をともした (残り {uses})", nameof(LighthouseKeeper));
        Player.MarkDirtySettings();
        if (OptionShowLight.GetBool())
        {
            TownOfHostL.Core.RoleFx.Light(Player.transform.position);
            Utils.NotifyRoles(ForceLoop: true);
        }
        else Utils.NotifyRoles(SpecifySeer: Player);
        return true;
    }

    private void PutOut()
    {
        litLeft = 0f;
        shownSecond = -1;
        UpdateNear(clear: true);
        Player.RpcResetAbilityCooldown(sync: true);
        Player.MarkDirtySettings();
        Utils.NotifyRoles(ForceLoop: OptionShowLight.GetBool(), SpecifySeer: OptionShowLight.GetBool() ? null : Player);
    }

    public override void OnFixedUpdate(PlayerControl _)
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInTask) return;
        float dt = Time.fixedDeltaTime;
        if (alertLeft > 0f && (alertLeft -= dt) <= 0f)
        {
            alertText = "";
            foreach (var id in arrowTargets) TargetArrow.Remove(Player.PlayerId, id);
            arrowTargets.Clear();
            Utils.NotifyRoles(SpecifySeer: Player);
        }
        if (!IsLit) return;
        if (!Player.IsAlive()) { PutOut(); return; }
        litLeft -= dt;
        if (litLeft <= 0f) { PutOut(); return; }
        int sec = Mathf.CeilToInt(litLeft);
        if (sec != shownSecond) { shownSecond = sec; Utils.NotifyRoles(SpecifySeer: Player); }
        if ((scanTimer -= dt) <= 0f)
        {
            scanTimer = 0.25f;
            UpdateNear(clear: false);
        }
    }

    /// <summary>光の中にいるクルー視界の人を数え直し、入った人・出た人の視界を送り直す</summary>
    private void UpdateNear(bool clear)
    {
        if (OptionNearVision.GetFloat() <= 0f) return;
        var now = new HashSet<byte>();
        if (!clear)
        {
            var radius = OptionRadius.GetFloat();
            foreach (var pc in Main.AllAlivePlayerControls)
            {
                if (pc.PlayerId == Player.PlayerId) continue;
                if (Vector2.Distance(pc.transform.position, Player.transform.position) <= radius) now.Add(pc.PlayerId);
            }
        }
        // 灯台守が何人いても光の中の人は 1 つの組で持つ (同時にともすのはまれなので、重なった時は後から数えた方に合わせる)
        foreach (var id in NearLit.Where(id => !now.Contains(id)).ToArray())
        {
            NearLit.Remove(id);
            var gone = Utils.GetPlayerById(id);
            gone?.MarkDirtySettings();
            if (gone != null && OptionShowLight.GetBool()) Utils.NotifyRoles(SpecifySeer: gone);
        }
        foreach (var id in now.Where(id => !NearLit.Contains(id)))
        {
            NearLit.Add(id);
            var came = Utils.GetPlayerById(id);
            came?.MarkDirtySettings();
            if (came != null && OptionShowLight.GetBool()) Utils.NotifyRoles(SpecifySeer: came);
        }
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (IsLit) PutOut();
        alertLeft = 0f;
        alertText = "";
        foreach (var id in arrowTargets) TargetArrow.Remove(Player.PlayerId, id);
        arrowTargets.Clear();
    }

    // ---------------------------------------------------------------- 視界
    public override void ApplyGameOptions(IGameOptions opt)
    {
        if (!OptionUsePet.GetBool())
        {
            AURoleOptions.EngineerCooldown = uses > 0 ? OptionCooldown.GetFloat() : 255f;
            AURoleOptions.EngineerInVentMaxTime = 1f;
        }
        if (!IsLit) return;
        var vision = Main.DefaultCrewmateVision * OptionSelfVision.GetFloat();
        // 停電の間は本編がクルーの視界を絞るので、その分を戻す (ライターと同じ考え)
        if (OptionIgnoreLightsOut.GetBool() && Utils.IsActive(SystemTypes.Electrical)) vision *= 5f;
        opt.SetFloat(FloatOptionNames.CrewLightMod, vision);
    }

    /// <summary>光の中にいる人の視界を広げる (PlayerGameOptionsSender から全員の分で呼ぶ)</summary>
    public static void ApplyGameOptionsByOther(byte id, IGameOptions opt)
    {
        if (NearLit.Count == 0 || !NearLit.Contains(id)) return;
        var now = opt.GetFloat(FloatOptionNames.CrewLightMod);
        opt.SetFloat(FloatOptionNames.CrewLightMod, Mathf.Max(now, Main.DefaultCrewmateVision * nearVisionMul));
    }

    // ---------------------------------------------------------------- 光の中のキル
    private void OnMurderOthers(MurderInfo info)
    {
        if (!IsLit || !Player.IsAlive() || info.IsSuicide || OptionKillAlert.GetValue() == 0) return;
        var (killer, target) = info.AttemptTuple;
        if (killer == null || target == null || killer.PlayerId == Player.PlayerId) return;
        if (Vector2.Distance(target.transform.position, Player.transform.position) > OptionRadius.GetFloat()) return;
        var mode = OptionKillAlert.GetValue();
        alertLeft = OptionArrowSeconds.GetFloat();
        if (mode is 1 or 3)
        {
            TargetArrow.Add(Player.PlayerId, killer.PlayerId);
            arrowTargets.Add(killer.PlayerId);
        }
        alertText = mode is 2 or 3
            ? string.Format(GetString("LighthouseSawKiller"), Utils.ColorString(Palette.PlayerColors[killer.Data.DefaultOutfit.ColorId], killer.GetRealName()))
            : GetString("LighthouseSawKill");
        TownOfHostL.Core.RoleFx.KillAlert(target.transform.position, Player.PlayerId);
        Logger.Info($"灯台守の光の中でキル: {killer.GetNameWithRole().RemoveHtmlTags()} → {target.GetNameWithRole().RemoveHtmlTags()}", nameof(LighthouseKeeper));
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    // ---------------------------------------------------------------- 回数・表示
    public override bool OnCompleteTask()
    {
        var per = OptionTasksPerUse.GetInt();
        if (per > 0 && Player.IsAlive() && MyTaskState.CompletedTasksCount % per == 0)
        {
            uses++;
            if (uses == 1 && !OptionUsePet.GetBool()) Player.RpcResetAbilityCooldown(sync: true);
            else Player.MarkDirtySettings();
        }
        return true;
    }

    public override int? UsesRemaining => uses;
    public override bool StealOneUse()
    {
        if (uses <= 0) return false;
        uses--;
        // 0 回になった時は、255 秒の待ち時間が届いてから数え直す (数え直さないと、客の手元で使えるままのボタンが残る)
        if (uses == 0 && !OptionUsePet.GetBool()) Player.RpcResetAbilityCooldown(sync: true);
        else Player.MarkDirtySettings();
        return true;
    }
    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(uses > 0 ? RoleInfo.RoleColor : Color.gray, $"[{uses}]");
    public override string GetAbilityButtonText() => GetString("LighthouseButtonText");

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen)) return "";
        var parts = new List<string>();
        if (IsLit) parts.Add(string.Format(GetString("LighthouseLit"), Mathf.CeilToInt(litLeft)));
        if (alertLeft > 0f && alertText.Length > 0) parts.Add(alertText);
        if (parts.Count == 0) return "";
        var text = string.Join("  ", parts);
        return isForHud ? $"<color={RoleInfo.RoleColorCode}>{text}</color>" : $"<size=60%><color={RoleInfo.RoleColorCode}>{text}</color></size>";
    }

    /// <summary>ともしている間: ほかの人から見た灯台守の名前の下に印、光の中にいる人の自分の名前の下に「灯台の光の中」</summary>
    private string GetLowerTextOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting, bool isForHud)
    {
        seen ??= seer;
        if (isForMeeting || !IsLit || !OptionShowLight.GetBool() || seer == null || seen == null || Is(seer)) return "";
        string text;
        if (Is(seen)) text = GetString("LighthouseSeenLit");
        else if (seen.PlayerId == seer.PlayerId && NearLit.Contains(seer.PlayerId)) text = GetString("LighthouseInLight");
        else return "";
        return isForHud ? $"<color={RoleInfo.RoleColorCode}>{text}</color>" : $"<size=60%><color={RoleInfo.RoleColorCode}>{text}</color></size>";
    }

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen) || arrowTargets.Count == 0) return "";
        return Utils.ColorString(RoleInfo.RoleColor, TargetArrow.GetArrows(Player, arrowTargets.ToArray()));
    }
}
