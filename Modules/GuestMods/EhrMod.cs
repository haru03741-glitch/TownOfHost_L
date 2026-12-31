using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules.GuestMods;

/// Endless Host Roles と、その系統の形 (PlayerState.Role に役職クラス・値は CustomRolesHelper の関数で引く)
public sealed class EhrMod : GuestMod
{
    private readonly Type roleBase;
    private readonly Dictionary<string, MethodInfo> hooks = new();

    public EhrMod(string id, int index, Type[] types) : base(id, index, types) => roleBase = T("RoleBase");

    protected override Type ReasonEnum => T("PlayerState").GetNestedType("DeathReason");
    protected override string StatesPath => "Main.PlayerStates";
    protected override string ReasonName => "deathReason";
    public override string Text(string key) => (string)Call(Static("Translator", "GetString", typeof(string)), null, key);
    private object Of(string question, object role, params object[] more) => Call(Static("CustomRolesHelper", question, RoleEnum), null, new[] { role }.Concat(more).ToArray());

    public override IEnumerable<string> AllNames
    {
        get
        {
            var classes = Types.Where(t => !t.IsAbstract && t.IsSubclassOf(roleBase)).Select(t => t.Name).ToHashSet();
            return Enum.GetNames(RoleEnum).Where(n => classes.Contains(n) && Selectable(n) && !(bool)Of("IsForOtherGameMode", Role(n)));
        }
    }

    protected override Shape ShapeOf(string name)
    {
        var role = Role(name);
        var kind = Of("GetCustomRoleTypes", role).ToString();
        var team = Enum.TryParse<CustomRoleTypes>(kind, out var same) ? same : CustomRoleTypes.Neutral; // Coven は L に無いので第三陣営
        var own = (RoleTypes)Of("GetDYRole", role);
        bool desync = own != RoleTypes.GuardianAngel && team != CustomRoleTypes.Impostor;
        var based = desync ? own : (RoleTypes)Of("GetRoleTypes", role);
        bool killer = based is RoleTypes.Impostor or RoleTypes.Shapeshifter or RoleTypes.Phantom or RoleTypes.Viper;
        var color = Map("Main.RoleColors").Contains(role) ? (UnityEngine.Color)Map("Main.RoleColors")[role] : UnityEngine.Color.white;
        return new(based, team, "#" + UnityEngine.ColorUtility.ToHtmlStringRGB(color), desync, killer,
            team == CustomRoleTypes.Neutral && Of("GetCountTypes", role).ToString() is not ("Crew" or "None" or "OutOfGame"),
            p => new Instance(this, p, Of("GetRoleClass", role)));
    }

    // 試合のたびに作り直す表 (その MOD では試合開始のパッチがしている)
    private static readonly string[] perMatch =
    {
        "PlayerStates", "AbilityUseLimit", "AllPlayerKillCooldown", "AllPlayerSpeed", "KillTimers", "SleuthMsgs", "SuperStarDead", "KilledDiseased", "KilledAntidote", "BaitAlive",
        "DontCancelVoteList", "LastEnteredVent", "LastEnteredVentLocation", "AfterMeetingDeathPlayers", "ResetCamPlayerList", "CheckShapeshift", "ShapeshiftTarget",
        "ShapeshiftIsAnimated", "LoversPlayers", "DiedThisRound", "GuesserGuessed", "GuesserGuessedMeeting", "AllPlayerNames", "PlayerColors", "LastNotifyNames",
    };

    protected override void StartMatch()
    {
        Set("GameStates.InGame", true);
        IndexPlayers();
        foreach (var n in perMatch) Fresh("Main." + n);
        Set("Main.RealOptionsData", Activator.CreateInstance(T("OptionBackupData"), GameOptionsManager.Instance.CurrentGameOptions));
        Set("Main.DefaultCrewmateVision", Main.DefaultCrewmateVision);
        Set("Main.DefaultImpostorVision", Main.DefaultImpostorVision);
        foreach (var r in (IEnumerable)Get("Main.AllRoleClasses"))
            try { roleBase.GetMethod("Init", Any).Invoke(r, null); } catch (Exception e) { GuestHub.Failed($"{Id}.{r.GetType().Name}.Init", e); }
        Call(Static("NameNotifyManager", "Reset"), null);
        Call(Static("CustomWinnerHolder", "Reset"), null);
        foreach (var pc in Main.AllPlayerControls)
        {
            Map("Main.PlayerStates")[pc.PlayerId] = Activator.CreateInstance(T("PlayerState"), pc.PlayerId);
            Map("Main.AllPlayerNames")[pc.PlayerId] = pc.Data.PlayerName;
            Map("Main.PlayerColors")[pc.PlayerId] = (UnityEngine.Color32)Palette.PlayerColors[pc.Data.DefaultOutfit.ColorId];
        }
        FillSettings();
        Fresh("Camouflage.PlayerSkins");
        Fresh("ReportDeadBodyPatch.CanReport");
        foreach (var pc in Main.AllPlayerControls)
        {
            Map("Main.KillTimers")[pc.PlayerId] = 10f;
            Map("ReportDeadBodyPatch.CanReport")[pc.PlayerId] = true;
            var o = pc.Data.DefaultOutfit;
            Map("Camouflage.PlayerSkins")[pc.PlayerId] = new NetworkedPlayerInfo.PlayerOutfit { PlayerName = pc.Data.PlayerName, ColorId = o.ColorId, HatId = o.HatId, SkinId = o.SkinId, VisorId = o.VisorId, PetId = o.PetId, NamePlateId = o.NamePlateId };
        }
        RoleMap.Clear();
    }

    // 「誰の画面で、誰が何の役職に見えるか」の表 (その MOD では役職を配る時に作る)
    private IDictionary RoleMap => (IDictionary)T("StartGameHostPatch").GetNestedType("RpcSetRoleReplacer", Any).GetField("RoleMap", Any).GetValue(null);
    private void MapRole(byte id, object role, CustomRoles hub)
    {
        var map = RoleMap;
        var value = map.GetType().GetGenericArguments()[1];
        var info = hub.GetRoleInfo();
        var own = info?.BaseRoleType() ?? RoleTypes.Crewmate;
        foreach (var seer in Main.AllPlayerControls)
            map[(seer.PlayerId, id)] = Activator.CreateInstance(value, seer.PlayerId == id || info is not { IsDesyncImpostor: true } ? own : RoleTypes.Scientist, role);
    }
    public override void KillTimerSet(byte id, float seconds) => Map("Main.KillTimers")[id] = seconds < 0f ? (float)(Map("Main.AllPlayerKillCooldown")[id] ?? 0f) : seconds;
    protected override void MirrorFlags()
    {
        Set("GameStates.InGame", GameStates.InGame);
        Set("GameStates.AlreadyDied", GameStates.AlreadyDied);
        Set("Main.IntroDestroyed", Main.introDestroyed);
        Set("MeetingStates.FirstMeeting", MeetingStates.FirstMeeting);
        Set("IntroCutsceneDestroyPatch.PreventKill", false);
    }
    protected override void SetRole(object state, byte id, CustomRoles role)
    {
        var name = StandIn(role);
        var subs = (IList)Take(state, "SubRoles");
        subs.Clear();
        if (name == "Madmate") { subs.Add(Role("Madmate")); name = "Crewmate"; } // この系統の Madmate は属性
        Put(state, "MainRole", Role(name));
        Put(state, "countTypes", Of("GetCountTypes", Role(name)));
        MapRole(id, Role(name), role);
    }
    protected override void PlayersChanged()
    {
        IndexPlayers();
        Call(Static("Main", "ForceRebuildCachesPlayerControls"), null);
    }
    // 新しい EHR は、番号からプレイヤーを引く表を別に持つ
    private void IndexPlayers() => T("Utils").GetMethod("UpdatePlayerIdCache", Any)?.Invoke(null, null);

    public override void Tick(float seconds)
    {
        Call(Static("NameNotifyManager", "OnFixedUpdate"), null);
        var timers = (Dictionary<byte, float>)Get("Main.KillTimers");
        foreach (var pc in Main.AllPlayerControls)
            if (!pc.inVent && timers.TryGetValue(pc.PlayerId, out var left) && left > 0f) timers[pc.PlayerId] = left - seconds;
    }
    public override void EndMatch() => Set("GameStates.InGame", false);

    private MethodInfo Hook(string name) => hooks.TryGetValue(name, out var m) ? m : hooks[name] = roleBase.GetMethod(name, Any) ?? throw new MissingMethodException(Id, name);

    private sealed class Instance : GuestInstance
    {
        private readonly EhrMod mod; private readonly PlayerControl me; private readonly object role;
        public Instance(EhrMod mod, PlayerControl me, object role)
        {
            this.mod = mod; this.me = me; this.role = role;
            Put(mod.Map("Main.PlayerStates")[me.PlayerId], "Role", role);
        }
        private object Hook(string name, params object[] args) => Call(mod.Hook(name), role, args);

        public override void Add() => Hook("Add", me.PlayerId);
        public override void Remove() => Hook("Remove", me.PlayerId);
        public override void FixedUpdate(PlayerControl p) { Hook("OnFixedUpdate", p); Hook("OnCheckPlayerPosition", p); Hook("OnGlobalFixedUpdate", p, false); }
        public override void ApplyOptions(IGameOptions opt) { Call(mod.Static("AURoleOptions", "SetOpt", typeof(IGameOptions)), null, opt); Hook("ApplyGameOptions", opt, me.PlayerId); }
        public override bool CanUseKillButton => (bool)Hook("CanUseKillButton", me);
        public override bool CanVent => (bool)Hook("CanUseImpostorVentButton", me);
        public override bool CanSabotage => (bool)Hook("CanUseSabotage", me);
        public override float KillCooldown { get { Hook("SetKillCooldown", me.PlayerId); return (float)mod.Map("Main.AllPlayerKillCooldown")[me.PlayerId]; } }
        public override bool CheckKill(MurderInfo info) => (bool)Hook("OnCheckMurder", info.AttemptKiller, info.AttemptTarget);
        public override void Killed(MurderInfo info) { if (!info.IsSuicide) Hook("OnMurder", info.AttemptKiller, info.AttemptTarget); }
        public override bool Attacked(MurderInfo info) => (bool)Hook("OnCheckMurderAsTarget", info.AttemptKiller, info.AttemptTarget, false);
        public override bool CheckShapeshift(PlayerControl target, ref bool animate) 
        {
            bool on = target.PlayerId != me.PlayerId;
            mod.Map("Main.CheckShapeshift")[me.PlayerId] = on;
            mod.Map("Main.ShapeshiftTarget")[me.PlayerId] = target.PlayerId;
            return (bool)Hook("OnShapeshift", me, target, on);
        }
        public override bool CheckVanish(ref float killCooldown, ref bool resetAbility) => (bool)Hook("OnVanish", me);
        public override bool UsesPet => role.GetType().GetMethod("OnPet", Any).DeclaringType != mod.roleBase && (bool)Call(mod.T("OptionItem").GetMethod("GetBool", Type.EmptyTypes), mod.Get("Options.UsePets"));
        public override void Pet() => Hook("OnPet", me);
        public override bool EnterVent(PlayerPhysics physics, int id)
        {
            foreach (var vent in ShipStatus.Instance.AllVents) if (vent.Id == id) { mod.Map("Main.LastEnteredVent")[me.PlayerId] = vent; Hook("OnEnterVent", me, vent); break; }
            return true;
        }
        public override void Report(PlayerControl reporter, NetworkedPlayerInfo target) => Hook("OnReportDeadBody");
        public override void AfterMeeting() => Hook("AfterMeetingTasks");
        public override bool TaskDone(PlayerControl p) { var t = p.GetPlayerTaskState(); Hook("OnTaskComplete", p, t.CompletedTasksCount, t.AllTasksCount); return true; }
        public override bool Vote(PlayerControl target) => !(bool)Hook("OnVote", me, target);
        public override string Progress(bool comms)
        {
            // 新しい EHR は、渡された StringBuilder へ書き足す形
            if (mod.Hook("GetProgressText").ReturnType != typeof(void)) return (string)Hook("GetProgressText", me.PlayerId, comms);
            var text = new System.Text.StringBuilder();
            Hook("GetProgressText", me.PlayerId, comms, text);
            return text.ToString();
        }
        public override string Suffix(PlayerControl a, PlayerControl b, bool m) => (string)Hook("GetSuffix", a, b, false, m);
        public override string Lower(PlayerControl a, PlayerControl b, bool m, bool hud)
        {
            if (m || a.PlayerId != b.PlayerId) return "";
            var args = new object[] { a, null };
            return (bool)mod.Static("NameNotifyManager", "GetNameNotify").Invoke(null, args) ? (string)args[1] : "";
        }
    }
}
