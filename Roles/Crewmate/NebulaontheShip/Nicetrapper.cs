using TownOfHostL.Roles.Core.Class;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Modules;
using TownOfHostL.Patches;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Roles.Crewmate;

public enum NiceTrapperTrapType { Speed, Slow, Notify }

public sealed class NiceTrapper : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(NiceTrapper),
            player => new NiceTrapper(player),
            CustomRoles.NiceTrapper,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 100300,
            SetupOptionItem,
            "nt",
            "#66ddaa"
        );

    public NiceTrapper(PlayerControl player)
        : base(RoleInfo, player)
    {
        MaxTraps = OptionMaxTraps.GetInt();
        PlaceCooldown = OptionPlaceCooldown.GetFloat();
        TrapRange = OptionTrapRange.GetFloat();
        EffectDuration = OptionEffectDuration.GetFloat();
        SpeedBoost = OptionSpeedBoost.GetFloat();
        SpeedDown = OptionSpeedDown.GetFloat();

        traps = new();
        placedCount = 0;
        cooldownTimer = PlaceCooldown;
        currentTrapType = NiceTrapperTrapType.Speed;
        trapTypeTimer = 0f;
    }

    static OptionItem OptionMaxTraps;
    static OptionItem OptionPlaceCooldown;
    static OptionItem OptionTrapRange;
    static OptionItem OptionEffectDuration;
    static OptionItem OptionSpeedBoost;
    static OptionItem OptionSpeedDown;

    static int MaxTraps;
    static float PlaceCooldown;
    static float TrapRange;
    static float EffectDuration;
    static float SpeedBoost;
    static float SpeedDown;

    enum OptionName
    {
        NiceTrapperMaxTraps,
        NiceTrapperPlaceCooldown,
        NiceTrapperTrapRange,
        NiceTrapperEffectDuration,
        NiceTrapperSpeedBoost,
        NiceTrapperSpeedDown,
    }

    static void SetupOptionItem()
    {
        OptionMaxTraps = IntegerOptionItem.Create(RoleInfo, OptionName.NiceTrapperMaxTraps,
            new(1, 10, 1), 3, false).SetValueFormat(OptionFormat.Times);
        OptionPlaceCooldown = FloatOptionItem.Create(RoleInfo, OptionName.NiceTrapperPlaceCooldown,
            new(0f, 60f, 2.5f), 15f, false).SetValueFormat(OptionFormat.Seconds);
        OptionTrapRange = FloatOptionItem.Create(RoleInfo, OptionName.NiceTrapperTrapRange,
            new(0.3f, 3f, 0.1f), 1.0f, false).SetValueFormat(OptionFormat.Multiplier);
        OptionEffectDuration = FloatOptionItem.Create(RoleInfo, OptionName.NiceTrapperEffectDuration,
            new(1f, 30f, 1f), 5f, false).SetValueFormat(OptionFormat.Seconds);
        OptionSpeedBoost = FloatOptionItem.Create(RoleInfo, OptionName.NiceTrapperSpeedBoost,
            new(1.1f, 3f, 0.1f), 1.5f, false).SetValueFormat(OptionFormat.Multiplier);
        OptionSpeedDown = FloatOptionItem.Create(RoleInfo, OptionName.NiceTrapperSpeedDown,
            new(0.1f, 0.9f, 0.1f), 0.5f, false).SetValueFormat(OptionFormat.Multiplier);
    }

    class TrapData
    {
        public TrapNetObject Obj;
        public NiceTrapperTrapType Type;
        public bool Active;
        public Vector2 Position;
        public HashSet<byte> PlayersInRange = new();
    }

    readonly List<TrapData> traps;
    int placedCount;
    float cooldownTimer;

    NiceTrapperTrapType currentTrapType;
    float trapTypeTimer;

    readonly Dictionary<byte, float> effectTimers = new();
    readonly Dictionary<byte, float> savedSpeeds = new();
    readonly List<(Vector2 pos, string colorCode)> activeNotifyArrows = new();

    public override void Add()
    {
        placedCount = 0;
        cooldownTimer = PlaceCooldown;
        currentTrapType = NiceTrapperTrapType.Speed;
        trapTypeTimer = 0f;
        traps.Clear();
        effectTimers.Clear();
        savedSpeeds.Clear();
        activeNotifyArrows.Clear();
        SetPetAction(OnPetAction);
    }

    public override void OnSpawn(bool initialState = false)
    {
        cooldownTimer = PlaceCooldown + 1.5f;
        Player.RpcResetAbilityCooldown(sync: true);
    }

    public override void OnDestroy()
    {
        DespawnAll();
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = cooldownTimer > 0f ? cooldownTimer : 0.1f;
        AURoleOptions.EngineerInVentMaxTime = 0f;
    }

    public override bool CanClickUseVentButton => false;
    public override bool OnEnterVent(PlayerPhysics physics, int ventId) => false;

    void OnPetAction()
    {
        if (!Player.IsAlive()) return;
        if (placedCount >= MaxTraps) return;
        if (cooldownTimer > 0f) return;
        if (!AmongUsClient.Instance.AmHost) return;
        PlaceTrap(Player.transform.position);
    }

    void PlaceTrap(Vector2 pos)
    {
        var data = new TrapData
        {
            Type = currentTrapType,
            Active = false,
            Position = pos,
            Obj = new TrapNetObject(pos, currentTrapType, Player, activated: false)
        };
        traps.Add(data);

        placedCount++;
        cooldownTimer = PlaceCooldown;
        Player.RpcResetAbilityCooldown(sync: true);

        Utils.NotifyRoles();
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!GameStates.IsInTask || GameStates.IsMeeting) return;

        if (!Player.IsAlive() && traps.Count > 0)
        {
            DespawnAll();
            return;
        }

        if (cooldownTimer > 0f)
        {
            cooldownTimer -= Time.fixedDeltaTime;
            if (cooldownTimer < 0f) cooldownTimer = 0f;
        }

        trapTypeTimer += Time.fixedDeltaTime;
        if (trapTypeTimer >= 3f)
        {
            trapTypeTimer = 0f;
            currentTrapType = (NiceTrapperTrapType)(((int)currentTrapType + 1) % 3);
            Utils.NotifyRoles();
        }

        foreach (var pid in effectTimers.Keys.ToArray())
        {
            effectTimers[pid] -= Time.fixedDeltaTime;
            if (effectTimers[pid] <= 0f)
            {
                RemoveEffect(pid);
                effectTimers.Remove(pid);
            }
        }

        foreach (var trap in traps.ToArray())
        {
            if (!trap.Active || trap.Obj == null) continue;

            var nowInRange = new HashSet<byte>();
            foreach (var pc in Main.AllAlivePlayerControls)
            {
                if (Vector2.Distance(pc.transform.position, trap.Position) > TrapRange) continue;
                nowInRange.Add(pc.PlayerId);
                if (!trap.PlayersInRange.Contains(pc.PlayerId))
                    TriggerTrap(trap, pc);
            }
            trap.PlayersInRange = nowInRange;
        }
    }

    void TriggerTrap(TrapData trap, PlayerControl target)
    {
        switch (trap.Type)
        {
            case NiceTrapperTrapType.Speed: ApplySpeedEffect(target, SpeedBoost); break;
            case NiceTrapperTrapType.Slow: ApplySpeedEffect(target, SpeedDown); break;
            case NiceTrapperTrapType.Notify: NotifyTrapper(trap, target); break;
        }
    }

    void ApplySpeedEffect(PlayerControl target, float multiplier)
    {
        byte id = target.PlayerId;
        if (!savedSpeeds.ContainsKey(id))
            savedSpeeds[id] = TownOfHostL.Modules.PlayerSpeed.Get(id);
        Holdings.OverrideSpeed(id, "Nicetrapper", savedSpeeds[id] * multiplier);
        target.MarkDirtySettings();
        effectTimers[id] = EffectDuration;
    }

    void RemoveEffect(byte playerId)
    {
        if (!savedSpeeds.TryGetValue(playerId, out float orig)) return;
        Holdings.RemoveSpeed(playerId, "Nicetrapper");
        Utils.GetPlayerById(playerId)?.MarkDirtySettings();
        savedSpeeds.Remove(playerId);
    }

    void NotifyTrapper(TrapData trap, PlayerControl target)
    {
        var targetPos = trap.Position;
        int colorId = target.Data.DefaultOutfit.ColorId;
        string colorCode = "#ffffff";
        if (colorId >= 0 && colorId < Palette.PlayerColors.Length)
            colorCode = "#" + ColorUtility.ToHtmlStringRGB(Palette.PlayerColors[colorId]);

        GetArrow.Add(Player.PlayerId, targetPos);
        var arrowData = (targetPos, colorCode);
        activeNotifyArrows.Add(arrowData);
        Utils.NotifyRoles(SpecifySeer: Player);

        // 役職が外れても走らせる (矢印の片付け)
        _ = new LateTask(() =>
        {
            GetArrow.Remove(Player.PlayerId, targetPos);
            activeNotifyArrows.Remove(arrowData);
            Utils.NotifyRoles(SpecifySeer: Player);
        }, 3f, "NiceTrapper.RemoveArrow", true);
    }

    public override void OnStartMeeting()
    {
        foreach (var pid in effectTimers.Keys.ToArray()) RemoveEffect(pid);
        effectTimers.Clear();
        foreach (var trap in traps) trap.PlayersInRange.Clear();
        activeNotifyArrows.Clear();
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;

        for (int i = 0; i < traps.Count; i++)
        {
            var trap = traps[i];
            var pos = trap.Position;
            var type = trap.Type;
            int idx = i;
            var old = trap.Obj;

            After(() =>
            {
                try { old?.Despawn(); } catch { }
                trap.Active = true;
                trap.Obj = new TrapNetObject(pos, type, Player, activated: true);
            }, idx * 0.6f + 1.0f, $"NiceTrapper.Activate.{idx}");
        }

        cooldownTimer = PlaceCooldown;
        Player.RpcResetAbilityCooldown(sync: true);
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        foreach (var pid in effectTimers.Keys.ToArray()) RemoveEffect(pid);
        effectTimers.Clear();
        foreach (var trap in traps) trap.PlayersInRange.Clear();
    }

    public override void OnMurderPlayerAsTarget(MurderInfo info) => DespawnAll();

    void DespawnAll()
    {
        foreach (var trap in traps.ToArray())
            try { trap.Obj?.Despawn(); } catch { }
        traps.Clear();
    }

    public override string GetMark(PlayerControl seer, PlayerControl seen = null,
        bool isForMeeting = false)
    {
        seen ??= seer;
        if (isForMeeting || !Player.IsAlive() || !Is(seer) || !Is(seen)) return "";

        var arrows = "";
        foreach (var arrowData in activeNotifyArrows.ToArray())
        {
            var arr = GetArrow.GetArrows(seer, arrowData.pos);
            if (!string.IsNullOrEmpty(arr))
                arrows += $"<color={arrowData.colorCode}>{arr}</color>";
        }
        return arrows;
    }

    public override string GetProgressText(bool comms = false)
    {
        if (!Player.IsAlive()) return "";

        string typeIcon = currentTrapType switch
        {
            NiceTrapperTrapType.Speed => "<color=#4488ff>▲</color>",
            NiceTrapperTrapType.Slow => "<color=#ff4444>▼</color>",
            NiceTrapperTrapType.Notify => "<color=#ffff00>●</color>",
            _ => "?"
        };
        return $"<color={RoleInfo.RoleColorCode}>{string.Format(GetString("NiceTrapper.Left"), MaxTraps - placedCount)}</color>{typeIcon}";
    }

}

/// <summary>ナイストラッパーの罠。通知の罠と、まだ動いていない罠は本人にだけ見せる</summary>
public sealed class TrapNetObject : PortedObject
{
    public TrapNetObject(Vector2 position, NiceTrapperTrapType type, PlayerControl owner, bool activated)
    {
        string mark = type switch
        {
            NiceTrapperTrapType.Speed => "<color=#4488ff>▲</color>",
            NiceTrapperTrapType.Slow => "<color=#ff4444>▼</color>",
            _ => "<color=#ffff00>●</color>"
        };
        bool everyone = activated && type != NiceTrapperTrapType.Notify;
        Place($"<size=300%>{mark}</size>", position, hideFrom: everyone ? null : pc => pc.PlayerId != owner.PlayerId);
    }
}
