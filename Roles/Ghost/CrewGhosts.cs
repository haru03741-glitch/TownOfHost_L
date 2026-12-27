using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Ghost;

/// <summary>ゴーストボタナー: 守護のボタンで緊急会議を開く (サボタージュ中は開けない)</summary>
public sealed class GhostButtoner : GhostRole
{
    private OptionItem optionCount;
    private readonly Dictionary<byte, int> used = new();
    public GhostButtoner() : base(CustomRoles.Ghostbuttoner, "#d0af4c", CustomRoleTypes.Crewmate, true) { }
    protected override void SetupOwnOptions() => optionCount = Int("GhostButtonerCount", 1, 9, 1).SetValueFormat(OptionFormat.Times);
    private int Left(byte id) => optionCount.GetInt() - used.GetValueOrDefault(id);
    public override void Init()
    {
        used.Clear();
        ShowCount(id => (Left(id), optionCount.GetInt()));
    }
    public override void OnLost(byte playerId) => used.Remove(playerId);
    public override void Use(PlayerControl ghost, PlayerControl target)
    {
        if (Left(ghost.PlayerId) <= 0 || GhostSabotage.AnyActive) return;
        if (ghost.NoCheckStartMeeting(null)) used[ghost.PlayerId] = used.GetValueOrDefault(ghost.PlayerId) + 1;
    }
}

/// <summary>ゴーストノイズセンダー: 決めた秒数の間に相手がキルされると、ノイズメーカーの音が鳴る</summary>
public sealed class GhostNoiseSender : GhostRole
{
    private OptionItem optionTime;
    private static readonly Dictionary<byte, float> until = new();
    public GhostNoiseSender() : base(CustomRoles.GhostNoiseSender, "#5aa698", CustomRoleTypes.Crewmate, false) { }
    protected override void SetupOwnOptions() => optionTime = Float("GhostNoiseSenderTime", new(1f, 180f, 1f), 7f, OptionFormat.Seconds);
    public override void Init() => until.Clear();
    public override void OnMeetingStart() => until.Clear();
    public override void Use(PlayerControl ghost, PlayerControl target)
    {
        until[target.PlayerId] = Time.time + optionTime.GetFloat();
        ghost.RpcResetAbilityCooldown();
    }
    /// <summary>キルを送る直前。音は、死ぬ時の役職がノイズメーカーの人の画面で鳴る</summary>
    public static void BeforeMurder(PlayerControl target)
    {
        if (target == null || !until.Remove(target.PlayerId, out var end) || Time.time > end) return;
        foreach (var seer in Main.AllPlayerControls)
        {
            if (seer.PlayerId == target.PlayerId || seer.GetClientId() < 0) continue;
            target.RpcSetRoleDesync(RoleTypes.Noisemaker, seer.GetClientId(), transient: true);
        }
    }
}

/// <summary>ゴーストリセッター: 相手のキルクール (設定で能力のクールも) を始めからにする</summary>
public sealed class GhostReseter : GhostRole
{
    private OptionItem optionAbility, optionCount;
    private readonly Dictionary<byte, int> used = new();
    public GhostReseter() : base(CustomRoles.GhostReseter, "#a87a71", CustomRoleTypes.Crewmate, true) { }
    protected override void SetupOwnOptions()
    {
        optionAbility = Bool("GhostReseterResetAbilityCool", true);
        optionCount = Int("GhostReseterCount", 1, 99, 2).SetValueFormat(OptionFormat.Times);
    }
    private int Left(byte id) => optionCount.GetInt() - used.GetValueOrDefault(id);
    public override void Init()
    {
        used.Clear();
        ShowCount(id => (Left(id), optionCount.GetInt()));
    }
    public override void OnLost(byte playerId) => used.Remove(playerId);
    public override void Use(PlayerControl ghost, PlayerControl target)
    {
        if (Left(ghost.PlayerId) <= 0 || !target.IsAlive()) return;
        used[ghost.PlayerId] = used.GetValueOrDefault(ghost.PlayerId) + 1;
        target.SetKillCooldown();
        if (optionAbility.GetBool()) target.RpcResetAbilityCooldown(sync: true);
        Utils.NotifyRoles(SpecifySeer: ghost);
        ghost.RpcResetAbilityCooldown();
    }
}

/// <summary>ゴーストルーモア: 選んだ相手が次の会議で生きていれば、その役職を全員に知らせる (1 回だけ)</summary>
public sealed class GhostRumour : GhostRole
{
    private readonly Dictionary<byte, byte> targets = new();
    private readonly HashSet<byte> done = new();
    public GhostRumour() : base(CustomRoles.GhostRumour, "#707cab", CustomRoleTypes.Crewmate, true) { }
    public override void Init() { targets.Clear(); done.Clear(); }
    public override void OnLost(byte playerId) { targets.Remove(playerId); done.Remove(playerId); }
    public override void Use(PlayerControl ghost, PlayerControl target)
    {
        ghost.RpcResetAbilityCooldown();
        if (!done.Contains(ghost.PlayerId)) targets.TryAdd(ghost.PlayerId, target.PlayerId);
    }
    public override void OnMeetingStart()
    {
        var told = new HashSet<byte>();
        var text = "";
        foreach (var (ghost, id) in targets)
        {
            var target = Utils.GetPlayerById(id);
            if (target == null || !target.IsAlive()) continue;
            done.Add(ghost);
            if (!told.Add(id)) continue;
            var role = target.GetCustomRole();
            text += string.Format(GetString("GhostRumourAbilityMeg"), Utils.ColorString(Utils.GetRoleColor(role), Utils.GetRoleName(role)));
        }
        targets.Clear();
        if (text != "") RoleHooks.MeetingStartMessages.Add((byte.MaxValue, text, $"<color=#707cab>{GetString("GhostRumourAbilityTitle")}</color>"));
    }
}

/// <summary>ゴーストフラッドライター: 決めた秒数の間、相手の視界を広げる</summary>
public sealed class GhostFloodlight : GhostRole
{
    private static OptionItem optionVision, optionTime;
    private static readonly Dictionary<byte, float> until = new();
    public GhostFloodlight() : base(CustomRoles.GhostFloodlight, "#66f3ff", CustomRoleTypes.Crewmate, true) { }
    protected override void SetupOwnOptions()
    {
        optionVision = Float("GhostFloodlightVision", new(0.25f, 5f, 0.25f), 2f, OptionFormat.Multiplier);
        optionTime = Float("GhostFloodlightDuration", new(1f, 60f, 0.5f), 10f, OptionFormat.Seconds);
    }
    public override void Init() => until.Clear();
    public override void OnMeetingStart() => until.Clear();
    public override void Use(PlayerControl ghost, PlayerControl target)
    {
        if (!target.IsAlive()) return;
        var id = target.PlayerId;
        var end = until[id] = Time.time + optionTime.GetFloat();
        target.MarkDirtySettings();
        ghost.RpcResetAbilityCooldown();
        _ = new LateTask(() =>
        {
            // その間にもう一度照らされていたら、後の方の終わりに任せる
            if (!until.TryGetValue(id, out var now) || now > end) return;
            until.Remove(id);
            Utils.GetPlayerById(id)?.MarkDirtySettings();
        }, optionTime.GetFloat(), "GhostFloodlight.End");
    }
    public static void ApplyVision(PlayerControl pc, IGameOptions opt)
    {
        if (until.Count == 0 || !until.ContainsKey(pc.PlayerId)) return;
        opt.SetFloat(FloatOptionNames.CrewLightMod, optionVision.GetFloat());
        opt.SetFloat(FloatOptionNames.ImpostorLightMod, optionVision.GetFloat());
    }
}

/// <summary>ゴーストサボタージュ: 起きているサボタージュを直す</summary>
public sealed class GhostSaboteur : GhostRole
{
    private OptionItem optionCount, optionReactor, optionLights, optionComms, optionHeli;
    private readonly Dictionary<byte, int> used = new();
    public GhostSaboteur() : base(CustomRoles.GhostSaboteur, "#00ffcc", CustomRoleTypes.Crewmate, true) { }
    protected override void SetupOwnOptions()
    {
        optionCount = Int("GhostSaboteurCount", 1, 99, 2).SetValueFormat(OptionFormat.Times);
        optionReactor = Bool("GhostSaboteurFixReactor", true);
        optionLights = Bool("GhostSaboteurFixElectrical", true);
        optionComms = Bool("GhostSaboteurFixComms", true);
        optionHeli = Bool("GhostSaboteurFixHeli", true);
    }
    private int Left(byte id) => optionCount.GetInt() - used.GetValueOrDefault(id);
    public override void Init()
    {
        used.Clear();
        ShowCount(id => (Left(id), optionCount.GetInt()));
    }
    public override void OnLost(byte playerId) => used.Remove(playerId);
    public override void Use(PlayerControl ghost, PlayerControl target)
    {
        if (Left(ghost.PlayerId) <= 0) return;
        bool fixedAny = (optionReactor.GetBool() && (GhostSabotage.Fix(SystemTypes.Reactor) | GhostSabotage.Fix(SystemTypes.Laboratory) | GhostSabotage.Fix(SystemTypes.LifeSupp)))
            | (optionLights.GetBool() && GhostSabotage.Fix(SystemTypes.Electrical))
            | (optionComms.GetBool() && GhostSabotage.Fix(SystemTypes.Comms))
            | (optionHeli.GetBool() && GhostSabotage.Fix(SystemTypes.HeliSabotage));
        if (!fixedAny) return;
        used[ghost.PlayerId] = used.GetValueOrDefault(ghost.PlayerId) + 1;
        Utils.NotifyRoles(SpecifySeer: ghost);
        ghost.RpcResetAbilityCooldown();
    }
}

/// <summary>守護天使: 決めた秒数の間、相手をキルから守る</summary>
public sealed class GhostGuardianAngel : GhostRole
{
    private OptionItem optionTime;
    private readonly Dictionary<byte, (float until, byte owner)> guarding = new();
    public GhostGuardianAngel() : base(CustomRoles.GhostGuardianAngel, "#7cc0fc", CustomRoleTypes.Crewmate, true, 27.5f) { }
    protected override void SetupOwnOptions() => optionTime = Float("GuardianAngelGuardTime", new(0.5f, 180f, 0.5f), 5f, OptionFormat.Seconds);
    public override void Init()
    {
        guarding.Clear();
        CustomRoleManager.AddKillGuard(50, Guard);
    }
    public override void OnMeetingStart() => guarding.Clear();
    public override void Use(PlayerControl ghost, PlayerControl target)
    {
        if (!target.IsAlive()) return;
        guarding[target.PlayerId] = (Time.time + optionTime.GetFloat(), ghost.PlayerId);
        ghost.RpcResetAbilityCooldown();
    }
    private bool Guard(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;
        if (!guarding.TryGetValue(target.PlayerId, out var guard) || Time.time > guard.until) return false;
        if (info.KillPower > 1 || killer.GetCustomRole().IsDirectKillRole()) return false;
        guarding.Remove(target.PlayerId);
        info.GuardPower = 1;
        Utils.AddGameLog("GuardianAngel", $"{target.ColoredName()}:  {string.Format(GetString("GuardMaster.Guard"), $"{killer.ColoredName()}({guard.owner.ColoredName()})")}");
        return true;
    }
}

/// <summary>インフルエンサー: 本編の幽霊の役職そのもの</summary>
public sealed class GhostInfluencer : GhostRole
{
    public GhostInfluencer() : base(CustomRoles.GhostInfluencer, "#8cffff", CustomRoleTypes.Crewmate, true, 27.5f) { }
    public override RoleTypes Body => RoleTypes.SpiritGuide;
    protected override void ApplyCooldown(PlayerControl pc) => AURoleOptions.SpiritGuideCooldownSeconds = Mathf.Max(0.1f, Cooldown(pc));
}

/// <summary>アシスティングエンジェル: 初めに選んだ人が勝てば自分も勝つ。その人を守ったり、ほかの人の場所を教えたりする</summary>
public sealed class AsistingAngel : GhostRole
{
    private OptionItem optionAddCooldown, optionGuardTime, optionLimitDay;
    private byte ownerId, assistId;
    private int uses, day;
    private float guardUntil;
    private Vector3? place;

    public AsistingAngel() : base(CustomRoles.AsistingAngel, "#8da0b6", CustomRoleTypes.Crewmate, false,
        flags: RoleFlags.TasksNotCountedForWin | RoleFlags.NoTeamWin) { }
    protected override IntegerValueRule CountRule => new(1, 1, 1);
    protected override void SetupOwnOptions()
    {
        optionAddCooldown = Float("AsistingAngelAddClowDown", new(0f, 30f, 0.5f), 5f, OptionFormat.Seconds);
        optionGuardTime = Float("AsistingAngelGuardtime", new(1f, 30f, 1f), 5f, OptionFormat.Seconds);
        optionLimitDay = Int("AsistingAngelLimitDay", 0, 5, 3);
    }
    public override bool Suits(PlayerControl pc) => pc.Is(CustomRoleTypes.Crewmate) || pc.Is(CustomRoleTypes.Neutral);
    public override void Init()
    {
        ownerId = assistId = byte.MaxValue;
        uses = day = 0;
        guardUntil = 0f;
        place = null;
        CustomRoleManager.AddKillGuard(40, Guard);
        CustomRoleManager.MarkOthers.Add(Mark); // 役職が外れても残す: 幽霊役職は試合の間ずっと見張る (次の試合の始めにまとめて消える)
    }
    public override void OnLost(byte playerId) => ownerId = assistId = byte.MaxValue;
    private PlayerControl Owner => Main.AllPlayerControls.FirstOrDefault(Has);
    private bool TooLate => assistId == byte.MaxValue && day > optionLimitDay.GetInt();
    protected override float Cooldown(PlayerControl pc)
        => TooLate ? 255f : base.Cooldown(pc) + (assistId == byte.MaxValue ? 0f : optionAddCooldown.GetFloat() * uses);

    public override void OnMeetingStart()
    {
        guardUntil = 0f;
        if (assistId == byte.MaxValue && Owner != null) day++;
        ClearPlace();
    }
    private void ClearPlace()
    {
        if (place is { } old && assistId != byte.MaxValue) GetArrow.Remove(assistId, old);
        place = null;
    }
    public override void Use(PlayerControl ghost, PlayerControl target)
    {
        if (TooLate) return;
        if (assistId == byte.MaxValue)
        {
            ownerId = ghost.PlayerId;
            assistId = target.PlayerId;
            Logger.Info($"{ghost.GetNameWithRole()} => {target.GetNameWithRole()}", "AsistingAngel");
        }
        else
        {
            uses++;
            ghost.MarkDirtySettings();
            var assist = Utils.GetPlayerById(assistId);
            if (assist == null || !assist.IsAlive()) { ghost.RpcResetAbilityCooldown(sync: true); return; }
            if (target.PlayerId == assistId) guardUntil = Time.time + optionGuardTime.GetFloat();
            else
            {
                ClearPlace();
                place = target.transform.position;
                GetArrow.Add(assistId, place.Value);
            }
        }
        ghost.RpcResetAbilityCooldown(sync: true);
        Utils.NotifyRoles(SpecifySeer: target);
        Utils.NotifyRoles(SpecifySeer: ghost);
    }
    private bool Guard(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;
        if (target.PlayerId != assistId || Time.time > guardUntil) return false;
        if (info.KillPower > 1 || killer.GetCustomRole().IsDirectKillRole()) return false;
        info.GuardPower = 1;
        Utils.AddGameLog("AsistingAngel", $"{target.ColoredName()}:  {string.Format(GetString("GuardMaster.Guard"), killer.ColoredName())}");
        return true;
    }
    private string Mark(PlayerControl seer, PlayerControl seen, bool isForMeeting)
    {
        seen ??= seer;
        if (assistId == byte.MaxValue)
            return seer.PlayerId == seen.PlayerId && Has(seer) && !TooLate ? $"<color=#8da0d6> ({day}/{optionLimitDay.GetInt()})</color>" : "";
        const string mark = "<color=#8da0b6>＠</color>";
        if (seer.PlayerId != seen.PlayerId) return !seer.IsAlive() && (seen.PlayerId == assistId || Has(seen)) ? mark : "";
        if (seer.PlayerId == assistId && place is { } to && !isForMeeting) return $"{mark}<color=#8da0b6>{GetArrow.GetArrows(seer, to)}</color>";
        return seer.PlayerId == assistId || Has(seer) ? mark : "";
    }
    /// <summary>ほかの勝ち負けが決まった後: 選んだ人が勝っていれば勝ち、それ以外は負け</summary>
    public void CheckWin()
    {
        var owner = Owner;
        if (owner == null) return;
        var assist = ownerId == owner.PlayerId ? Utils.GetPlayerById(assistId) : null;
        if (assist != null && !CustomWinnerHolder.CantWinPlayerIds.Contains(assistId)
            && (CustomWinnerHolder.WinnerIds.Contains(assistId) || CustomWinnerHolder.WinnerRoles.Contains(assist.GetCustomRole())))
        {
            CustomWinnerHolder.CantWinPlayerIds.Remove(owner.PlayerId);
            CustomWinnerHolder.WinnerIds.Add(owner.PlayerId);
            CustomWinnerHolder.AdditionalWinnerRoles.Add(Role);
        }
        else
        {
            CustomWinnerHolder.WinnerIds.Remove(owner.PlayerId);
            CustomWinnerHolder.CantWinPlayerIds.Add(owner.PlayerId);
        }
    }
}
