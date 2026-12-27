using System;
using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using UnityEngine;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.Ghost;

/// <summary>死んだ人に付く幽霊役職 1 つの定義。守護のボタンを能力に使う</summary>
/// <remarks>TownOfHost-hamo (rar006/TownOfHost-hamo Roles/Ghost) から移した</remarks>
public abstract class GhostRole
{
    public readonly CustomRoles Role;
    public readonly AddOnInfo Info;
    /// <summary>付けられる陣営</summary>
    private readonly CustomRoleTypes team;
    private readonly float defaultCooldown;
    private readonly bool canBeMadmate;
    private OptionItem optionCooldown, optionMadmate;

    /// <summary>幽霊になった時の本編の役職 (ふつうは守護天使)</summary>
    public virtual RoleTypes Body => RoleTypes.GuardianAngel;
    /// <summary>守護のボタンを使わない役職は設定に出さない</summary>
    protected virtual bool HasCooldown => true;
    protected virtual IntegerValueRule CountRule => null;

    protected GhostRole(CustomRoles role, string color, CustomRoleTypes team, bool canBeMadmate, float cooldown = 25f, RoleFlags flags = RoleFlags.None)
    {
        Role = role;
        this.team = team;
        this.canBeMadmate = canBeMadmate;
        defaultCooldown = cooldown;
        Info = new AddOnInfo(role, AddOnGroup.Ghost, color,
            setupOptions: SetupOptions,
            applyGameOptions: (pc, _) => { if (!pc.IsAlive()) ApplyCooldown(pc); },
            flags: flags | RoleFlags.FirstWriteAddOn);
    }

    protected virtual void ApplyCooldown(PlayerControl pc) => AURoleOptions.GuardianAngelCooldown = Mathf.Max(0.1f, Cooldown(pc));

    protected virtual float Cooldown(PlayerControl pc) => optionCooldown?.GetFloat() ?? 25f;

    private void SetupOptions()
    {
        SetupRoleOptions(TabGroup.GhostRoles, Role, CountRule);
        if (HasCooldown)
            optionCooldown = FloatOptionItem.Create("Cooldown", new(0f, 180f, 0.5f), defaultCooldown, TabGroup.GhostRoles, false)
                .SetParent(Parent).SetValueFormat(OptionFormat.Seconds);
        SetupOwnOptions();
        if (canBeMadmate) optionMadmate = Bool("AssgingMadmate", false);
    }

    protected virtual void SetupOwnOptions() { }

    protected OptionItem Parent => CustomRoleSpawnChances[Role];
    protected OptionItem Bool(string name, bool def) => BooleanOptionItem.Create(name, def, TabGroup.GhostRoles, false).SetParent(Parent);
    protected OptionItem Int(string name, int min, int max, int def)
        => IntegerOptionItem.Create(name, new(min, max, 1), def, TabGroup.GhostRoles, false).SetParent(Parent);
    protected OptionItem Float(string name, FloatValueRule rule, float def, OptionFormat format)
        => FloatOptionItem.Create(name, rule, def, TabGroup.GhostRoles, false).SetParent(Parent).SetValueFormat(format);

    /// <summary>死んだ人に付けてよいか (陣営だけを見る)</summary>
    public virtual bool Suits(PlayerControl pc)
        => pc.Is(team) || (optionMadmate?.GetBool() == true && pc.Is(CustomRoleTypes.Madmate));

    /// <summary>試合の始め (*Others への登録もここ)</summary>
    public virtual void Init() { }
    public virtual void OnMeetingStart() { }
    /// <summary>生き返って幽霊役職が外れた時</summary>
    public virtual void OnLost(byte playerId) { }

    /// <summary>守護のボタンを押した時</summary>
    public virtual void Use(PlayerControl ghost, PlayerControl target) { }

    protected bool Has(PlayerControl pc) => pc != null && pc.Is(Role);

    /// <summary>自分の名前の横にだけ出す残り回数</summary>
    protected void ShowCount(Func<byte, (int left, int max)> count)
        => CustomRoleManager.MarkOthers.Add((seer, seen, _) => // 役職が外れても残す: 幽霊役職は試合の間ずっと見張る (次の試合の始めにまとめて消える)
        {
            if ((seen != null && seen.PlayerId != seer.PlayerId) || !Has(seer)) return "";
            var (left, max) = count(seer.PlayerId);
            return Utils.ColorString(Utils.GetRoleColor(Role), $" ({left}/{max})");
        });
}
