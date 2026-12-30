using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
    /// 送らずに、生きている時の見え方だけを戻す (会議の後の配り直しが表から引く)。客の画面は変えていないので画面の表は書かない

namespace TownOfHostL.Modules;

/// 画面の表: 見る人の画面に今ある target の役職を、幽霊・一時の見え方 (暗転対策の身代わり・溶かしの Viper など) も含めて覚える。
public static class RoleView
{
    private static readonly Dictionary<(byte seer, byte target), RoleTypes> living = new();
    private static readonly Dictionary<(byte seer, byte target), RoleTypes> onScreen = new();

    [GameModuleInitializer]
    public static void Init()
    {
        living.Clear();
        onScreen.Clear();
        masking.Clear();
    }

    internal static void Record(PlayerControl seer, PlayerControl target, RoleTypes role)
        => Note(seer, target, role, transient: false);

    internal static void Note(PlayerControl seer, PlayerControl target, RoleTypes role, bool transient, bool keepsCooldown = false)
    {
        if (seer == null || target == null) return;
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || AmongUsClient.Instance.GameState != AmongUsClient.GameStates.Started) return;
        onScreen[(seer.PlayerId, target.PlayerId)] = role;
        if (seer.PlayerId == target.PlayerId && !keepsCooldown) AbilityCooldownClock.Clear(target.PlayerId);
        if (RoleManager.IsGhostRole(role)) return;
        SeekerBody.OnRoleSent(target, seer);
        if (transient) return;
        living[(seer.PlayerId, target.PlayerId)] = role;
    }

    internal static void RestoreLiving(PlayerControl seer, PlayerControl target, RoleTypes role)
    {
        if (seer == null || target == null || RoleManager.IsGhostRole(role)) return;
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || AmongUsClient.Instance.GameState != AmongUsClient.GameStates.Started) return;
        living[(seer.PlayerId, target.PlayerId)] = role;
    }

    internal static void RecordByClientId(int clientId, PlayerControl target, RoleTypes role)
        => NoteByClientId(clientId, target, role, transient: false);

    internal static void NoteByClientId(int clientId, PlayerControl target, RoleTypes role, bool transient)
    {
        foreach (var seer in Main.AllPlayerControls)
            if (seer.GetClientId() == clientId) { Note(seer, target, role, transient); return; }
    }

    internal static void Unknown(PlayerControl seer, PlayerControl target)
    {
        if (target == null) return;
        if (seer != null) { onScreen.Remove((seer.PlayerId, target.PlayerId)); return; }
        foreach (var pc in Main.AllPlayerControls) onScreen.Remove((pc.PlayerId, target.PlayerId));
    }

    internal static void OnDied(PlayerControl target)
    {
        Unknown(null, target);
        if (target != null) IntroRolePage.OnDied(target);
    }

    public static bool TryGetOnScreen(PlayerControl seer, PlayerControl target, out RoleTypes role)
    {
        if (seer.AmOwner)
        {
            var current = target.Data != null ? target.Data.Role : null;
            role = current != null ? current.Role : default;
            return current != null;
        }
        return onScreen.TryGetValue((seer.PlayerId, target.PlayerId), out role);
    }

    public static RoleTypes Screen(PlayerControl target, PlayerControl seer)
        => TryGetOnScreen(seer, target, out var role) ? role : Living(target, seer);

    internal static void RecordForAll(PlayerControl target, RoleTypes role)
    {
        foreach (var seer in Main.AllPlayerControls) Record(seer, target, role);
    }

    public static void Forget(byte playerId)
    {
        if (living.Count == 0) return;
        var stale = new List<(byte, byte)>();
        foreach (var key in living.Keys)
            if (key.seer == playerId || key.target == playerId) stale.Add(key);
        foreach (var key in stale) living.Remove(key);
    }

    public static bool TryGet(PlayerControl seer, PlayerControl target, out RoleTypes role)
        => living.TryGetValue((seer.PlayerId, target.PlayerId), out role);

    public static RoleTypes Living(PlayerControl target, PlayerControl seer)
        => TryGet(seer, target, out var role) ? role : Default(target, seer);

    public static RoleTypes SelfRole(PlayerControl pc)
    {
        if (pc.GetRoleClass()?.CurrentSelfRole is RoleTypes current) return GavelAbility.View(pc, current);
        var role = pc.GetScreenRole();
        return role.GetRoleInfo()?.BaseRoleType?.Invoke() ?? role.GetRoleTypes();
    }

    public static RoleTypes Default(PlayerControl target, PlayerControl seer)
    {
        if (target.PlayerId == seer.PlayerId)
            return IsDead(target) ? Ghost(target, seer) : SelfRole(target);
        if (IsDead(target)) return Ghost(target, seer);

        bool team = Teammates(seer, target);
        var targetBase = SelfRole(target);
        if (IsDesync(seer)) return team ? RoleTypes.Impostor : targetBase == RoleTypes.Noisemaker ? RoleTypes.Noisemaker : RoleTypes.Scientist;
        if (IsDesync(target)) return team ? RoleTypes.Impostor : RoleTypes.Crewmate;
        if (team) return RoleTypes.Impostor;
        if (IsKillerRole(targetBase)) return IsKillerRole(SelfRole(seer)) ? RoleTypes.Scientist : RoleTypes.Crewmate;
        return targetBase;
    }

    public static RoleTypes Ghost(PlayerControl target, PlayerControl seer)
    {
        bool targetIsKiller = target.RoleAs<IKiller>() is IKiller targetKiller
            && (seer.PlayerId != target.PlayerId || !(targetKiller.GhostDoesTasks || CrewWithTasks(target)));
        bool seerIsKiller = seer.RoleAs<IKiller>() is IKiller;
        if (seer.PlayerId == target.PlayerId ? targetIsKiller : !seerIsKiller && target.Is(CustomRoleTypes.Impostor))
            return RoleTypes.ImpostorGhost;
        return RoleTypes.CrewmateGhost;
    }

    static bool CrewWithTasks(PlayerControl pc)
        => pc.Is(CustomRoleTypes.Crewmate) && pc.GetRoleClass() is { } role && role.HasTasks != HasTask.False;

    public static bool IsDesync(PlayerControl pc) => SuddenDeath.Active || pc.GetScreenRole().GetRoleInfo()?.IsDesyncImpostor == true;

    private static bool IsDead(PlayerControl pc) => PlayerState.GetByPlayerId(pc.PlayerId)?.IsDead ?? !pc.IsAlive();

    public static bool IsKillerRole(RoleTypes role)
        => role is RoleTypes.Impostor or RoleTypes.Shapeshifter or RoleTypes.Phantom or RoleTypes.Viper;

    private static bool Teammates(PlayerControl a, PlayerControl b)
    {
        if (SuddenDeath.Active) return SuddenDeath.SameTeam(a.PlayerId, b.PlayerId);
        var type = a.GetCountTypes();
        if (type is CountTypes.Crew or CountTypes.None or CountTypes.OutOfGame || type != b.GetCountTypes()) return false;
        if (Roles.AddOns.Hamo.HamoAddOns.OneWolf.Separates(a, b)) return false;
        if (type == CountTypes.Impostor && (!(InImpostorTeam(a) && InImpostorTeam(b)) || IsNeutralDesync(a) || IsNeutralDesync(b))) return false;
        return IsKillerRole(SelfRole(a)) && IsKillerRole(SelfRole(b));
    }
    private static bool IsNeutralDesync(PlayerControl pc)
    {
        var role = pc.GetCustomRole();
        return role.IsNeutral() && role.GetRoleInfo()?.IsDesyncImpostor == true;
    }

    private static bool InImpostorTeam(PlayerControl pc)
    {
        var role = pc.GetCustomRole();
        return role.IsImpostor() || role.JoinsImpostorTeam();
    }

    public static void Send(PlayerControl target, PlayerControl seer, RoleTypes role, bool transient = false)
    {
        if (target == null || seer == null || seer.Data == null || seer.Data.Disconnected) return;
        int clientId = seer.GetClientId();
        if (clientId == -1) return;
        role = ApplyMask(target, seer, role, ref transient);
        target.RpcSetRoleDesync(role, clientId, transient);
    }

    /// 暗転対策がまとめて送る身代わり (WriteSetRole) は、追放の時の画面の頭数のための物なので通さない
    internal static RoleTypes ApplyMask(PlayerControl target, PlayerControl seer, RoleTypes role, ref bool transient)
    {
        if (target.PlayerId == seer.PlayerId || !IsKillerRole(role) || !masking.TryGetValue(seer.PlayerId, out var mask)) return role;
        if (!seer.IsAlive())
        {
            masking.Remove(seer.PlayerId);
            return role;
        }
        mask.Remember(target.PlayerId, role);
        if (!transient) RestoreLiving(seer, target, role);
        transient = true;
        return RoleTypes.Scientist;
    }

    public static bool IsMasking(PlayerControl seer) => seer != null && seer.IsAlive() && masking.ContainsKey(seer.PlayerId);

    private static readonly Dictionary<byte, KillerMask> masking = new();

    /// インポスターのほか、キルの後の暗転対策が頭数のためにインポスターに見せたジャッカルなど (次の会議の後まで戻らない) も含む。
    public sealed class KillerMask
    {
        private readonly Dictionary<byte, RoleTypes> before = new();
        private int serial;
        private float lastToggleAt = float.NegativeInfinity;
        private const float ToggleInterval = 1f;

        public bool TryToggle()
        {
            float now = UnityEngine.Time.unscaledTime;
            if (now - lastToggleAt < ToggleInterval) return false;
            lastToggleAt = now;
            return true;
        }

        public void Hide(PlayerControl seer, bool includeHost)
        {
            if (seer == null || (seer.AmOwner && !includeHost)) return;
            if (before.Count == 0) serial = MeetingStates.Serial;
            masking[seer.PlayerId] = this;
            foreach (var pc in Main.AllAlivePlayerControls)
            {
                if (pc.PlayerId == seer.PlayerId || before.ContainsKey(pc.PlayerId)) continue;
                bool known = TryGetOnScreen(seer, pc, out var onScreen);
                if (!(known ? IsKillerRole(onScreen) : pc.GetCustomRole().IsImpostor())) continue;
                before[pc.PlayerId] = known ? onScreen : pc.GetCustomRole().GetRoleTypes();
                Send(pc, seer, RoleTypes.Scientist, transient: true);
            }
        }

        /// 隠した人を戻す。会議をまたいでいなければ隠す前の役職 (暗転対策の身代わりもそのまま) へ、
        /// またいだら (暗転対策が身代わりを戻している) 生きている時の見え方へ
        public void Restore(PlayerControl seer)
        {
            Unregister();
            bool sameDay = serial == MeetingStates.Serial;
            foreach (var (id, role) in before)
            {
                var pc = Utils.GetPlayerById(id);
                if (seer == null || pc == null || !pc.IsAlive() || pc.Data.Disconnected) continue;
                Send(pc, seer, sameDay ? role : Living(pc, seer), transient: sameDay);
            }
            before.Clear();
        }

        public void Clear()
        {
            Unregister();
            before.Clear();
        }

        internal void Remember(byte targetId, RoleTypes role) => before[targetId] = role;

        private void Unregister()
        {
            foreach (var (seerId, mask) in masking.ToArray())
                if (mask == this) masking.Remove(seerId);
        }
    }

    public static bool SendIfChanged(PlayerControl target, PlayerControl seer, RoleTypes role)
    {
        if (target == null || seer == null) return false;
        if (target.PlayerId == seer.PlayerId) role = GavelAbility.View(target, role);
        if (TryGetOnScreen(seer, target, out var current) && current == role)
        {
            RestoreLiving(seer, target, role);
            return false;
        }
        Send(target, seer, role);
        return true;
    }

    public static void ApplyBasisChange(PlayerControl player, RoleTypes? selfRole = null)
    {
        if (player == null) return;
        foreach (var seer in Main.AllPlayerControls)
        {
            Send(player, seer, seer.PlayerId == player.PlayerId && selfRole.HasValue ? selfRole.Value : Default(player, seer));
            if (seer.PlayerId != player.PlayerId) Send(seer, player, Default(seer, player));
        }
    }

    public static void SendKillerRole(PlayerControl target, RoleTypes killerRole)
    {
        if (target == null) return;
        foreach (var seer in Main.AllPlayerControls)
        {
            var role = killerRole;
            if (seer.PlayerId != target.PlayerId && IsDesync(seer) && !seer.AmOwner)
            {
                var rule = Default(target, seer);
                if (rule != RoleTypes.Impostor) role = rule;
            }
            Send(target, seer, role);
        }
    }

    public static void ApplyToEveryone(PlayerControl player)
    {
        if (player == null) return;
        foreach (var seer in Main.AllPlayerControls) Send(player, seer, Default(player, seer));
    }

    public static void Replay(PlayerControl target)
    {
        foreach (var seer in Main.AllPlayerControls)
        {
            try { Send(target, seer, Living(target, seer)); }
            catch (System.Exception ex) { Logger.Exception(ex, "RoleView"); }
        }
    }
}
