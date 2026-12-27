using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Roles.Ghost;

/// <summary>デーモントラッカー: 選んだ人の方向を、インポスター全員に矢印で教える</summary>
public sealed class DemonicTracker : GhostRole
{
    private readonly Dictionary<byte, byte> marked = new();
    public DemonicTracker() : base(CustomRoles.DemonicTracker, "#824880", CustomRoleTypes.Madmate, false) { }
    public override void Init()
    {
        marked.Clear();
        CustomRoleManager.MarkOthers.Add(Mark); // 役職が外れても残す: 幽霊役職は試合の間ずっと見張る (次の試合の始めにまとめて消える)
    }
    public override void OnLost(byte playerId) => Clear(playerId);
    private void Clear(byte ghostId)
    {
        if (!marked.Remove(ghostId, out var old) || marked.ContainsValue(old)) return;
        foreach (var imp in Main.AllPlayerControls)
            if (imp.GetCustomRole().IsImpostor()) TargetArrow.Remove(imp.PlayerId, old);
    }
    public override void Use(PlayerControl ghost, PlayerControl target)
    {
        Clear(ghost.PlayerId);
        marked[ghost.PlayerId] = target.PlayerId;
        foreach (var imp in Main.AllAlivePlayerControls)
        {
            if (!imp.GetCustomRole().IsImpostor() || imp.PlayerId == target.PlayerId) continue;
            TargetArrow.Add(imp.PlayerId, target.PlayerId);
            Utils.NotifyRoles(SpecifySeer: imp);
        }
        ghost.RpcResetAbilityCooldown();
    }
    private string Mark(PlayerControl seer, PlayerControl seen, bool isForMeeting)
    {
        if (isForMeeting || marked.Count == 0 || (seen != null && seen.PlayerId != seer.PlayerId) || !seer.GetCustomRole().IsImpostor()) return "";
        var arrows = TargetArrow.GetArrows(seer, marked.Values.Distinct().ToArray());
        return arrows == "" ? "" : $"<color=#824880>{arrows}</color>";
    }
}

/// <summary>デーモンクラッシャー: 決めた秒数の間、全員が情報機器を使えない</summary>
public sealed class DemonicCrusher : GhostRole
{
    private OptionItem optionTime;
    /// <summary>今、全員の情報機器を止めているか</summary>
    public static bool Active { get; private set; }
    public DemonicCrusher() : base(CustomRoles.DemonicCrusher, "#522886", CustomRoleTypes.Madmate, false) { }
    protected override void SetupOwnOptions() => optionTime = Float("DemonicCrusherAbilityTime", new(1f, 30f, 1f), 10f, OptionFormat.Seconds);
    public override void Init()
    {
        Active = false;
        CustomRoleManager.MarkOthers.Add((seer, seen, _) => Active && (seen == null || seen.PlayerId == seer.PlayerId) // 役職が外れても残す: 幽霊役職は試合の間ずっと見張る (次の試合の始めにまとめて消える)
            ? Utils.ColorString(Utils.GetRoleColor(Role), "？") : "");
    }
    public override void OnMeetingStart() => Set(false);
    private static void Set(bool on)
    {
        if (Active == on) return;
        Active = on;
        if (on && PlayerControl.LocalPlayer.IsAlive()) TownOfHostL.Modules.DeviceTimer.CloseHostDevices();
        RemoveDisableDevicesPatch.UpdateDisableDevices(force: true);
        Utils.NotifyRoles();
    }
    public override void Use(PlayerControl ghost, PlayerControl target)
    {
        ghost.RpcResetAbilityCooldown();
        if (Active) return;
        Set(true);
        _ = new LateTask(() => { if (Active) Set(false); }, optionTime.GetFloat(), "DemonicCrusher.End");
    }
}

/// <summary>デーモンベンター: 相手に一番近いベントを開いて見せる</summary>
public sealed class DemonicVenter : GhostRole
{
    public DemonicVenter() : base(CustomRoles.DemonicVenter, "#635963", CustomRoleTypes.Madmate, false) { }
    public override void Use(PlayerControl ghost, PlayerControl target)
    {
        var vents = ShipStatus.Instance?.AllVents;
        if (vents == null || vents.Count == 0) return;
        ghost.RpcResetAbilityCooldown();
        Vector2 back = ghost.GetTruePosition(), at = target.GetTruePosition();
        var vent = vents.OrderBy(v => Vector2.Distance(at, v.transform.position)).First();
        ghost.RpcSnapTo(vent.transform.position, force: true);
        _ = new LateTask(() => { if (GameStates.IsInTask && ghost != null) ghost.MyPhysics.RpcBootFromVent(vent.Id); }, 0.2f, "DemonicVenter.Boot");
        _ = new LateTask(() => { if (GameStates.IsInTask && ghost != null) ghost.RpcSnapTo(back, force: true); }, 0.6f, "DemonicVenter.Back");
    }
}

/// <summary>デーモンサポーター: 死んだ後にサボタージュを起こせる</summary>
public sealed class DemonicSupporter : GhostRole
{
    public DemonicSupporter() : base(CustomRoles.DemonicSupporter, "#351f1f", CustomRoleTypes.Madmate, false) { }
    public override RoleTypes Body => RoleTypes.ImpostorGhost;
    protected override bool HasCooldown => false;
    protected override void ApplyCooldown(PlayerControl pc) { }
    public static bool CanSabotage(PlayerControl pc) => pc != null && !pc.IsAlive() && pc.Is(CustomRoles.DemonicSupporter);
}
