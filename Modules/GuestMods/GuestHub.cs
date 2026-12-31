using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AmongUs.GameOptions;
using HarmonyLib;
using TownOfHostL.Attributes;
using TownOfHostL.Core.Win;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules.GuestMods;

/// 読み込んだ MOD と L の間。試合の外では、MOD の処理を 1 つも走らせない。
public static class GuestHub
{
    public static readonly List<GuestMod> Mods = new();
    public static readonly Dictionary<string, int> Errors = new();
    private static readonly List<(Action Do, float At, string Name)> later = new();

    public static bool Live => AmongUsClient.Instance && AmongUsClient.Instance.AmHost && GameStates.InGame && !GameEndChecker.EndingStarted;

    public static void Said(string text) => Logger.Info(text, "GuestMods");

    public static void Failed(string where, Exception e)
    {
        e = GuestLoader.Unwrap(e);
        var key = where + ": " + e.GetType().Name;
        Errors[key] = Errors.GetValueOrDefault(key) + 1;
        if (Errors[key] <= 3) Logger.Error($"{where}: {e}", "GuestMods");
    }

    public static void After(Action action, float seconds, string name) => later.Add((action, Time.time + seconds, name));
    public static void Tick(PlayerControl player)
    {
        if (!player.AmOwner || !Live) return;
        for (int i = 0; i < later.Count; i++)
        {
            var (act, at, name) = later[i];
            if (Time.time < at) continue;
            later.RemoveAt(i--);
            try { act(); } catch (Exception e) { Failed("LateTask " + name, e); }
        }
        foreach (var mod in Mods)
        {
            if (!mod.Started) continue;
            try { mod.Mirror(); mod.Tick(Time.fixedDeltaTime); mod.PullWinner(); } catch (Exception e) { Failed(mod.Id + ".Tick", e); }
        }
    }

    public static void EndMatch()
    {
        later.Clear();
        foreach (var mod in Mods)
        {
            if (!mod.Started) continue;
            mod.Started = false;
            try { mod.EndMatch(); } catch (Exception e) { Failed(mod.Id + ".EndMatch", e); }
            Said($"{mod.Id}: 試合の片付け。断った出口: {string.Join(", ", GuestExits.Calls.Select(c => c.Key + "=" + c.Value))}");
        }
        if (Errors.Count > 0) Said("例外: " + string.Join(", ", Errors.Select(e => e.Key + " x" + e.Value)));
        Errors.Clear();
        GuestExits.Calls.Clear();
    }

    public static bool PassesGuards(PlayerControl killer, PlayerControl target)
    {
        var info = new MurderInfo(killer, target, killer, target);
        return CustomRoleManager.CheckGuards(info, out var guardian) && !CustomRoleManager.ResolveGuard(info, guardian) && info.CanKill;
    }

    /// 選んだ役職を L に足す。L の「ゲームの中でパックを足す」時と同じ順で登録する
    public static void Register(IEnumerable<string> keys)
    {
        int count = 0;
        foreach (var key in keys)
        {
            var at = key.IndexOf(':');
            var mod = Mods.FirstOrDefault(m => m.Id == key[..at]);
            if (mod == null) { Said(key + ": その MOD は読んでいません"); continue; }
            try { mod.Register(key[(at + 1)..]); count++; } catch (Exception e) { Failed("登録 " + key, e); }
        }
        if (count == 0) return;
                TownOfHostL.Core.RoleCatalog.Build();
        Packs.RefreshOptions();
        Said($"役職を {count} 個足しました: " + string.Join(", ", Mods.SelectMany(m => m.Mine.Keys).Select(r => $"{r.Key()}={Utils.GetRoleName(r)}")));
    }

    /// L の訳の中に無い「MOD の ID:名前」を、その MOD の訳で答える
    public static string Text(string key)
    {
        foreach (var mod in Mods)
        {
            if (!key.StartsWith(mod.Id + ":", StringComparison.Ordinal)) continue;
            try { return mod.Text(key[(mod.Id.Length + 1)..]); } catch (Exception e) { Failed("訳 " + key, e); return null; }
        }
        return null;
    }
}

public static class GuestReset
{
    [GameModuleInitializer]
    public static void Reset() => GuestHub.EndMatch();
}

/// 試合の片付け。役職を捨てる時に、MOD の後で走る処理も捨てる
[HarmonyPatch(typeof(CustomRoleManager), nameof(CustomRoleManager.Dispose))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
internal static class GuestEndPatch
{
    public static void Postfix() { if (GuestHub.Mods.Count > 0) GuestHub.EndMatch(); }
}

/// 読み込んだ MOD 1 つ。系統ごとの違い (Y 系・EHR 系) は下の型が持つ
public abstract class GuestMod
{
    protected const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    public readonly string Id;
    public readonly int Index;
    public readonly Type[] Types;
    public readonly Dictionary<CustomRoles, string> Mine = new();
    public bool Started;
    protected readonly Type RoleEnum;

    protected GuestMod(string id, int index, Type[] types)
    {
        Id = id; Index = index; Types = types;
        RoleEnum = types.First(t => t.Name == "CustomRoles" && t.IsEnum);
    }

    public static GuestMod Create(string id, int index, Type[] types)
        => types.Any(t => t.Name == "SimpleRoleInfo") ? new YMod(id, index, types) : new EhrMod(id, index, types);

    // ---- 値の出し入れ (名前で引いて覚える) ----
    private readonly Dictionary<string, MemberInfo> members = new();
    protected Type T(string name) => Types.First(t => t.Name == name && t.DeclaringType == null);
    private MemberInfo Member(string path)
    {
        if (members.TryGetValue(path, out var m)) return m;
        var at = path.IndexOf('.');
        var type = T(path[..at]);
        m = (MemberInfo)type.GetField(path[(at + 1)..], Any) ?? type.GetProperty(path[(at + 1)..], Any);
        return members[path] = m ?? throw new MissingMemberException(Id, path);
    }
    protected object Get(string path) => Member(path) is FieldInfo f ? f.GetValue(null) : ((PropertyInfo)Member(path)).GetValue(null);
    protected void Set(string path, object value) { if (Member(path) is FieldInfo f) f.SetValue(null, value); else ((PropertyInfo)Member(path)).SetValue(null, value); }
    protected void Fresh(string path)
    {
        // 作り直せない表 (readonly) は、中身を空にする
        if (Member(path) is FieldInfo { IsInitOnly: true } fixedField) { var on = fixedField.GetValue(null); on.GetType().GetMethod("Clear", Type.EmptyTypes).Invoke(on, null); return; } var t = Member(path) is FieldInfo f ? f.FieldType : ((PropertyInfo)Member(path)).PropertyType; Set(path, Activator.CreateInstance(t)); }
    protected IDictionary Map(string path) => (IDictionary)Get(path);
    protected static void Put(object on, string name, object value)
    {
        var type = on.GetType();
        if (type.GetField(name, Any) is { } f) f.SetValue(on, value);
        else if (type.GetProperty(name, Any) is { CanWrite: true } p) p.SetValue(on, value);
    }
    protected static object Take(object on, string name) => on.GetType().GetField(name, Any)?.GetValue(on) ?? on.GetType().GetProperty(name, Any)?.GetValue(on);

    public object Role(string name) => Enum.Parse(RoleEnum, name);
    public string NameOf(int role) => Enum.GetName(RoleEnum, Enum.ToObject(RoleEnum, role)) ?? role.ToString();
    public CustomRoles? ToHub(int role)
    {
        var name = NameOf(role);
        foreach (var (hub, mine) in Mine) if (mine == name) return hub;
        return RoleIds.TryParse(name.Replace("EndKnot", "").Replace("EHR", ""), true, out var own) ? own : null;
    }
    protected abstract Type ReasonEnum { get; }
    public CustomDeathReason ReasonOf(int reason) => Enum.TryParse<CustomDeathReason>(Enum.GetName(ReasonEnum, Enum.ToObject(ReasonEnum, reason)), out var own) ? own : CustomDeathReason.Kill;
    private object ToGuest(CustomDeathReason reason) => Enum.TryParse(ReasonEnum, reason.Key(), out var own) ? own : Enum.Parse(ReasonEnum, "Kill");

    // ---- 登録 ----
    protected sealed record Shape(RoleTypes Base, CustomRoleTypes Team, string Color, bool Desync, bool Killer, bool NeutralKiller, Func<PlayerControl, GuestInstance> Create);
    protected abstract Shape ShapeOf(string name);
    /// 登録できる役職の名前の全部
    public abstract IEnumerable<string> AllNames { get; }
    public abstract string Text(string key);

    public void Register(string name)
    {
        var shape = ShapeOf(name);
        var role = RoleIds.Add(Id, name);
        if (Mine.ContainsKey(role)) return;
        SimpleRoleInfo info = null;
        var side = shape.NeutralKiller ? Factions.Add(Id, name, true) : (CountTypes?)null;
        info = SimpleRoleInfo.Create(typeof(GuestRole),
            p => shape.Team == CustomRoleTypes.Impostor ? new GuestImpostor(info, p, this, shape.Create) : shape.Killer ? new GuestKiller(info, p, this, shape.Create) : new GuestRole(info, p, this, shape.Create),
            role, () => shape.Base, shape.Team, 90000000 + (int)role * 100, null, Id + name, shape.Color, shape.Desync,
            countType: side, flags: shape.NeutralKiller ? RoleFlags.NeutralKiller | RoleFlags.CountedAsKiller : RoleFlags.None,
            killingFaction: side is { } mine ? new KillingFaction(mine, (CustomWinner)role, 500 + Mine.Count, new[] { role }) : null);
        Mine[role] = name;
    }

    // ---- 試合 ----
    public void Start()
    {
        if (Started) return;
        Started = true;
        mirrored.Clear();
        StartMatch();
        Mirror();
        GuestHub.Said($"{Id}: 試合の用意ができました");
    }
    protected abstract void StartMatch();
    public abstract void Tick(float seconds);
    public abstract void EndMatch();

    private readonly Dictionary<byte, (CustomRoles, bool, CustomDeathReason)> mirrored = new();
    /// L の役職と生死を、MOD 側の PlayerState へ写す
    public void Mirror()
    {
        MirrorFlags();
        bool changed = false;
        foreach (var (id, state) in PlayerState.AllPlayerStates)
        {
            var now = (state.GetNowMainRole(), state.IsDead, state.DeathReason);
            if (mirrored.TryGetValue(id, out var old) && old == now) continue;
            var guest = Map(StatesPath)[id];
            if (guest == null) continue;
            if (!mirrored.ContainsKey(id) || old.Item1 != now.Item1) SetRole(guest, id, now.Item1);
            Put(guest, "IsDead", now.IsDead);
            Put(guest, ReasonName, now.DeathReason == CustomDeathReason.etc ? Enum.Parse(ReasonEnum, "etc") : ToGuest(now.DeathReason));
            Put(guest, "RealKiller", state.RealKiller);
            mirrored[id] = now;
            changed = true;
        }
        if (changed) PlayersChanged();
    }
    protected abstract string StatesPath { get; }
    protected abstract string ReasonName { get; }
    protected abstract void MirrorFlags();
    protected abstract void SetRole(object guestState, byte id, CustomRoles role);
    protected virtual void PlayersChanged() { }
    /// キルボタンが押せるまでの残り。負の秒数は「今のクールの頭から」
    public virtual void KillTimerSet(byte id, float seconds) { }

    /// よその役職を、この MOD では何に見せるか
    protected string StandIn(CustomRoles role) => Mine.TryGetValue(role, out var mine) ? mine
        : TownOfHostL.Core.RoleCatalog.Get(role).Team switch
        {
            CustomRoleTypes.Impostor => "Impostor",
            CustomRoleTypes.Madmate => "Madmate",
            CustomRoleTypes.Neutral => TownOfHostL.Core.RoleCatalog.Get(role).Has(RoleFlags.NeutralKiller) ? "Jackal" : "Opportunist",
            _ => "Crewmate",
        };

    // ---- MOD → L ----
    private float baseSpeed;
    protected void FillSettings()
    {
        baseSpeed = Main.RealOptionsData.GetFloat(FloatOptionNames.PlayerSpeedMod);
        foreach (var pc in Main.AllPlayerControls)
        {
            Map("Main.AllPlayerSpeed")[pc.PlayerId] = baseSpeed;
            Map("Main.AllPlayerKillCooldown")[pc.PlayerId] = Options.DefaultKillCooldown;
        }
    }
    public void PullSettings(PlayerControl player)
    {
        if (!Started) return;
        var id = player.PlayerId;
        if (Mine.ContainsKey(player.GetCustomRole()) && Map("Main.AllPlayerKillCooldown")[id] is float cooldown) Main.AllPlayerKillCooldown[id] = cooldown;
        var key = "guest:" + Id;
        if (Map("Main.AllPlayerSpeed")[id] is float speed && !Mathf.Approximately(speed, baseSpeed)) PlayerSpeed.Override(id, key, speed);
        else PlayerSpeed.Remove(id, key);
    }
    public void PullDeathReason(PlayerControl target)
    {
        if (!Started || Map(StatesPath)[target.PlayerId] is not { } guest || PlayerState.GetByPlayerId(target.PlayerId) is not { DeathReason: CustomDeathReason.etc } state) return;
        var reason = Take(guest, ReasonName);
        if (reason.ToString() != "etc") state.DeathReason = ReasonOf(Convert.ToInt32(reason));
    }
    public void PullWinner()
    {
        var team = Get("CustomWinnerHolder.WinnerTeam");
        if (team.ToString() == "Default") return;
        var ids = ((IEnumerable)Get("CustomWinnerHolder.WinnerIds")).Cast<byte>().ToArray();
        var name = team.ToString();
        var winner = Mine.FirstOrDefault(m => m.Value == name || m.Value == NameOf(Convert.ToInt32(team))) is { Value: not null } own ? (CustomWinner)own.Key
            : Enum.TryParse<CustomWinner>(name, out var same) ? same : CustomWinner.None;
        GuestHub.Said($"{Id}: 勝ち {name} → {winner.Key()} ({string.Join(",", ids)})");
        CustomWinnerHolder.ResetAndSetWinner(winner);
        foreach (var id in ids) CustomWinnerHolder.WinnerIds.Add(id);
        T("CustomWinnerHolder").GetMethod("Reset", Any).Invoke(null, null);
    }

    protected MethodInfo Static(string type, string name, params Type[] first)
        => T(type).GetMethods(Any).First(m => m.IsStatic && m.Name == name && m.GetParameters() is { } p && p.Length >= first.Length && !first.Where((t, i) => p[i].ParameterType != t).Any());
    /// その MOD で選べる役職か (出る確率の設定がある)。設定を組んでいない役職は、その MOD でも使えない
    protected bool Selectable(string name) => Map("Options.CustomRoleSpawnChances").Contains(Role(name));
    /// 引数の数は MOD の版で違うので、足りない分は初期値で埋め、余る分は渡さない
    protected static object Call(MethodInfo m, object on, params object[] args)
    {
        var p = m.GetParameters();
        if (args.Length > p.Length) args = args.Take(p.Length).ToArray();
        if (args.Length < p.Length) args = args.Concat(p.Skip(args.Length).Select(x => x.DefaultValue)).ToArray();
        return m.Invoke(on, args);
    }
}
