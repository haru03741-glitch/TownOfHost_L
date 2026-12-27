using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;

using TownOfHostL.Core;
using TownOfHostL.Modules;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Hamo;

/// <summary>属性 1 つの定義。効き目は <see cref="HamoAddOns"/> が試合の流れの各所から呼ぶ</summary>
/// <remarks>TownOfHost-hamo (rar006/TownOfHost-hamo Roles/AddOns) から移した</remarks>
public abstract class HamoAddOn
{
    public readonly CustomRoles Role;
    public readonly AddOnInfo Info;
    /// <summary>本人に知らせずに持っている人 (属性の一覧には入らない)</summary>
    private readonly HashSet<byte> hidden = new();

    /// <summary>この試合で誰かに付いたか</summary>
    public bool InUse { get; private set; }

    /// <summary>付いても本人に知らせない属性</summary>
    protected virtual bool Unaware => false;
    protected virtual IntegerValueRule CountRule => null;
    /// <summary>陣営ごとの人数の設定を出す</summary>
    protected virtual bool ByTeam => true;

    protected HamoAddOn(CustomRoles role, AddOnGroup group, string color, string mark = null, RoleFlags flags = RoleFlags.None, string prefixKey = null)
    {
        Role = role;
        Info = new AddOnInfo(role, group, color, mark,
            setupOptions: Setup,
            onAdd: Given,
            applyGameOptions: ApplyOptions,
            flags: flags,
            prefixKey: prefixKey);
    }

    private void Setup()
    {
        SetupRoleOptions(TabGroup.Addons, Role, CountRule);
        SetupOwnOptions();
        if (ByTeam) AddOnTeamAssign.Setup(Role);
    }

    private void Given(byte playerId)
    {
        InUse = true;
        if (Unaware && PlayerState.GetByPlayerId(playerId) is { } state)
        {
            hidden.Add(playerId);
            state.RemoveSubRole(Role);
        }
        OnGiven(playerId);
    }

    public void Reset()
    {
        InUse = false;
        hidden.Clear();
        Init();
    }

    public bool Has(PlayerControl pc) => InUse && pc != null && (hidden.Contains(pc.PlayerId) || pc.Is(Role));
    public bool Has(byte playerId) => InUse && Has(Utils.GetPlayerById(playerId));
    protected IEnumerable<PlayerControl> Holders => InUse ? Main.AllPlayerControls.Where(Has).ToList() : Enumerable.Empty<PlayerControl>();

    protected void Take(byte playerId)
    {
        hidden.Remove(playerId);
        PlayerState.GetByPlayerId(playerId)?.RemoveSubRole(Role);
    }

    /// <summary>試合の途中で付ける</summary>
    protected void GiveNow(PlayerControl pc)
    {
        pc.RpcSetCustomRole(Role);
        pc.ResetKillCooldown();
        PlayerGameOptionsSender.SetDirty(pc.PlayerId);
        Utils.NotifyRoles(ForceLoop: true);
    }

    // ---- 設定 ----

    protected OptionItem Parent => CustomRoleSpawnChances[Role];
    protected OptionItem Bool(string name, bool def, OptionItem under = null) => BooleanOptionItem.Create(name, def, TabGroup.Addons, false).SetParent(under ?? Parent);
    protected OptionItem Int(string name, int min, int max, int def, OptionFormat format = OptionFormat.None, OptionItem under = null, bool zeroIsOff = false)
    {
        var o = IntegerOptionItem.Create(name, new(min, max, 1), def, TabGroup.Addons, false).SetParent(under ?? Parent).SetValueFormat(format);
        return zeroIsOff ? o.SetZeroNotation(OptionZeroNotation.Off) : o;
    }
    protected OptionItem Float(string name, FloatValueRule rule, float def, OptionFormat format, OptionItem under = null)
        => FloatOptionItem.Create(name, rule, def, TabGroup.Addons, false).SetParent(under ?? Parent).SetValueFormat(format);
    protected OptionItem Choice(string name, string[] choices, int def, OptionItem under = null)
        => StringOptionItem.Create(name, choices, def, TabGroup.Addons, false).SetParent(under ?? Parent);

    // ---- 属性ごとの中身 ----

    protected virtual void SetupOwnOptions() { }
    protected virtual void Init() { }
    protected virtual void OnGiven(byte playerId) { }
    protected virtual void ApplyOptions(PlayerControl pc, IGameOptions opt) { }
    /// <summary>付けてよい人か</summary>
    protected virtual bool CanHave(PlayerControl pc) => true;
    public bool Suits(PlayerControl pc) => CanHave(pc);
    public virtual void OnReport(PlayerControl reporter, NetworkedPlayerInfo body) { }
    public virtual void OnMeetingStart() { }
    public virtual void AfterMeeting(int endedDay) { }
    public virtual void OnTask(PlayerControl pc) { }
    public virtual void OnAliveChanged() { }
    public virtual void CheckWin(GameOverReason reason) { }

    public virtual void Assign(List<PlayerControl> players)
    {
        var count = Role.GetRealCount();
        if (count <= 0) return;
        var list = players.Where(pc => pc != null && !Has(pc) && CanHave(pc)).ToList();
        if (!AddOnTeamAssign.TryChoose(Role, list, count, out var chosen)) chosen = LAddOnAssign.Pick(Role, list, _ => true);
        if (chosen.Count < MinimumHolders) return;
        foreach (var pc in chosen) LAddOnAssign.Give(pc, Role, true);
    }
    protected virtual int MinimumHolders => 1;

    // ---- よく使う判定 ----

    protected static bool IsWinner(PlayerControl pc)
        => !CustomWinnerHolder.CantWinPlayerIds.Contains(pc.PlayerId)
           && (CustomWinnerHolder.WinnerIds.Contains(pc.PlayerId) || CustomWinnerHolder.WinnerRoles.Contains(pc.GetCustomRole()));
    protected void Win(PlayerControl pc)
    {
        CustomWinnerHolder.CantWinPlayerIds.Remove(pc.PlayerId);
        if (IsWinner(pc)) return;
        CustomWinnerHolder.WinnerIds.Add(pc.PlayerId);
        CustomWinnerHolder.AdditionalWinnerRoles.Add(Role);
        Logger.Info($"{pc.GetNameWithRole()} は {Role} で追加勝利", nameof(HamoAddOn));
    }
    protected static void Lose(PlayerControl pc)
    {
        CustomWinnerHolder.WinnerIds.Remove(pc.PlayerId);
        CustomWinnerHolder.CantWinPlayerIds.Add(pc.PlayerId);
    }

    protected static bool IsKiller(PlayerControl pc) => pc.Is(CustomRoleTypes.Impostor) || pc.GetRoleClass() is IKiller { CanKill: true };
    protected static bool IsImpostorSide(PlayerControl pc) => pc.Is(CustomRoleTypes.Impostor) || pc.Is(CustomRoleTypes.Madmate);
    protected string Colored(string text) => Utils.ColorString(Utils.GetRoleColor(Role), text);
    protected string Title => Colored(Utils.GetRoleName(Role));
    protected void Announce(string text, byte to = byte.MaxValue) => RoleHooks.MeetingStartMessages.Add((to, text, Title));
    /// <summary>もう試合の途中か (始めの配りの後)</summary>
    protected static bool Playing => Main.introDestroyed && GameStates.IsInGame;

    /// <summary>「%roletype% に割り当てる」のような、陣営ごとのスイッチ 4 つ</summary>
    protected Dictionary<CustomRoleTypes, OptionItem> TeamSwitches() => TeamSwitches(Parent);
    public static Dictionary<CustomRoleTypes, OptionItem> TeamSwitches(OptionItem parent)
    {
        var made = new Dictionary<CustomRoleTypes, OptionItem>();
        foreach (var (team, key, color) in new[]
        {
            (CustomRoleTypes.Impostor, "TeamImpostor", Palette.ImpostorRed), (CustomRoleTypes.Madmate, "Madmate", Palette.ImpostorRed),
            (CustomRoleTypes.Crewmate, "TeamCrewmate", Palette.CrewmateBlue), (CustomRoleTypes.Neutral, "Neutral", Palette.AcceptedGreen),
        })
        {
            var o = BooleanOptionItem.Create("AssingroleType", true, TabGroup.Addons, false).SetParent(parent).SetKeyName($"Assing{team}");
            o.ReplacementDictionary = new() { { "%roletype%", Utils.ColorString(color, Translator.GetString(key)) } };
            made[team] = o;
        }
        return made;
    }
    /// <summary>スイッチが全部切れている時は、どの陣営でもよい</summary>
    public static bool AllowsTeam(Dictionary<CustomRoleTypes, OptionItem> switches, PlayerControl pc)
        => switches.Values.All(o => !o.GetBool()) || (switches.TryGetValue(pc.GetCustomRole().GetCustomRoleTypes(), out var on) && on.GetBool());
}
