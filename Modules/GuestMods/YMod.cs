using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules.GuestMods;

/// TownOfHost-Y の形 (役職クラスは人ごとに 1 つ・SimpleRoleInfo で登録)
public sealed class YMod : GuestMod
{
    private readonly Type roleBase, killerFace, murderInfo;
    private readonly IDictionary infos;
    private readonly Dictionary<string, MethodInfo> hooks = new();

    public YMod(string id, int index, Type[] types) : base(id, index, types)
    {
        roleBase = T("RoleBase"); killerFace = T("IKiller"); murderInfo = T("MurderInfo");
        infos = Map("CustomRoleManager.AllRolesInfo");
    }
    protected override Type ReasonEnum => T("CustomDeathReason");
    protected override string StatesPath => "PlayerState.allPlayerStates";
    protected override string ReasonName => "DeathReason";
    public override string Text(string key) => (string)Call(Static("Translator", "GetString", typeof(string)), null, key);

    public override IEnumerable<string> AllNames => infos.Keys.Cast<object>().Select(r => r.ToString()).Where(Selectable);

    protected override Shape ShapeOf(string name)
    {
        var info = infos[Role(name)] ?? throw new ArgumentException("役職がありません");
        var based = (Func<RoleTypes>)Take(info, "BaseRoleType");
        var kind = Enum.Parse<CustomRoleTypes>(Take(info, "CustomRoleType").ToString());
        bool killer = killerFace.IsAssignableFrom((Type)Take(info, "ClassType"));
        var count = Take(info, "CountType").ToString();
        return new(based(), kind, (string)Take(info, "RoleColorCode"), (bool)Take(info, "IsDesyncImpostor"), killer,
            kind == CustomRoleTypes.Neutral && killer && count is not ("Crew" or "None" or "OutOfGame"),
            p =>
            {
                Map("CustomRoleManager.AllActiveRoles").Remove(p.PlayerId); // 前の役職の生成が途中で落ちていると、登録だけ残っている
                return new Instance(this, p, ((Delegate)Take(info, "CreateInstance")).DynamicInvoke(p));
            });
    }

    protected override void StartMatch()
    {
        foreach (var p in new[] { "Main.AllPlayerKillCooldown", "Main.AllPlayerSpeed", "Main.AllPlayerNames", "Main.PlayerColors", "Main.LastNotifyNames", "Main.AfterMeetingDeathPlayers", "Main.clientIdList", "Main.CheckShapeshift", "Main.ShapeshiftTarget" }) Fresh(p);
        Set("Main.RealOptionsData", Activator.CreateInstance(T("OptionBackupData"), GameOptionsManager.Instance.CurrentGameOptions));
        Set("Main.DefaultCrewmateVision", Main.DefaultCrewmateVision);
        Set("Main.DefaultImpostorVision", Main.DefaultImpostorVision);
        T("GameModuleInitializerAttribute").BaseType.GetMethod("InitializeAll", Any).Invoke(null, null);
        foreach (var pc in Main.AllPlayerControls)
        {
            Call(Static("PlayerState", "Create", typeof(byte)), null, pc.PlayerId);
            Map("Main.AllPlayerNames")[pc.PlayerId] = pc.Data.PlayerName;
            Map("Main.PlayerColors")[pc.PlayerId] = (UnityEngine.Color32)Palette.PlayerColors[pc.Data.DefaultOutfit.ColorId];
        }
        Set("MeetingStates.FirstMeeting", true);
        foreach (var p in new[] { "CannotReportList", "CannotReportByDeadBodyList", "DontReportMarkList" }) if (T("ReportDeadBodyPatch").GetField(p, Any) != null) Fresh("ReportDeadBodyPatch." + p);
        FillSettings();
    }
    protected override void MirrorFlags()
    {
        Set("GameStates.InGame", GameStates.InGame);
        Set("GameStates.AlreadyDied", GameStates.AlreadyDied);
        Set("Main.introDestroyed", Main.introDestroyed);
        Set("MeetingStates.FirstMeeting", MeetingStates.FirstMeeting);
    }
    protected override void SetRole(object state, byte id, CustomRoles role)
        => state.GetType().GetMethod("SetMainRole", Any).Invoke(state, new[] { Role(StandIn(role)), (object)true });

    public override void Tick(float seconds)
    {
        Call(Static("LateTask", "Update", typeof(float)), null, seconds);
        foreach (Delegate d in ((IEnumerable)Get("CustomRoleManager.OnFixedUpdateOthers")).Cast<Delegate>().ToArray())
            foreach (var pc in Main.AllPlayerControls) d.DynamicInvoke(pc);
    }
    public override void EndMatch()
    {
        ((IList)Get("LateTask.Tasks")).Clear();
        Set("GameStates.InGame", false);
        Map("CustomRoleManager.AllActiveRoles").Clear();
    }

    private MethodInfo Hook(string name, bool killer) => hooks.TryGetValue(name, out var m) ? m : hooks[name] = (killer ? killerFace : roleBase).GetMethod(name, Any) ?? throw new MissingMethodException(Id, name);

    private sealed class Instance : GuestInstance
    {
        private readonly YMod mod; private readonly PlayerControl me; private readonly object role; private readonly bool killer;
        public Instance(YMod mod, PlayerControl me, object role) { this.mod = mod; this.me = me; this.role = role; killer = mod.killerFace.IsInstanceOfType(role); }
        private object Hook(string name, params object[] args) => Call(mod.Hook(name, false), role, args);
        private object KHook(string name, params object[] args) => Call(mod.Hook(name, true), role, args);
        private object Info(MurderInfo i)
        {
            var g = Activator.CreateInstance(mod.murderInfo, i.AttemptKiller, i.AttemptTarget, i.AppearanceKiller, i.AppearanceTarget);
            Put(g, "CanKill", i.CanKill); Put(g, "DoKill", i.DoKill); Put(g, "IsAccident", i.IsAccident);
            return g;
        }
        private static void Back(object g, MurderInfo i) { i.CanKill = (bool)Take(g, "CanKill"); i.DoKill = (bool)Take(g, "DoKill"); }

        public override void Add() => Hook("Add");
        public override void Remove() { if (Take(role, "Player") != null) Hook("Dispose"); }
        public override void FixedUpdate(PlayerControl p) => Hook("OnFixedUpdate", p);
        public override void ApplyOptions(IGameOptions opt) { Call(mod.Static("AURoleOptions", "SetOpt", typeof(IGameOptions)), null, opt); Hook("ApplyGameOptions", opt); }
        public override bool CanUseKillButton => killer && (bool)KHook("CanUseKillButton");
        public override bool CanVent => killer && (bool)KHook("CanUseImpostorVentButton");
        public override bool CanSabotage => killer && (bool)KHook("CanUseSabotageButton");
        public override float KillCooldown
        {
            get
            {
                var value = killer ? (float)KHook("CalculateKillCooldown") : base.KillCooldown;
                mod.Map("Main.AllPlayerKillCooldown")[me.PlayerId] = value;
                return value;
            }
        }
        public override bool CheckKill(MurderInfo info)
        {
            var g = Info(info);
            KHook("OnCheckMurderAsKiller", g);
            Back(g, info);
            return info.CanKill && info.DoKill;
        }
        public override void Killed(MurderInfo info) { if (killer) KHook("OnMurderPlayerAsKiller", Info(info)); }
        public override bool Attacked(MurderInfo info)
        {
            var g = Info(info);
            var ok = (bool)Hook("OnCheckMurderAsTarget", g);
            Back(g, info);
            return ok;
        }
        public override void Died(MurderInfo info) => Hook("OnMurderPlayerAsTarget", Info(info));
        public override bool CheckShapeshift(PlayerControl target, ref bool animate)
        {
            var args = new object[] { target, animate };
            var ok = (bool)mod.Hook("OnCheckShapeshift", false).Invoke(role, args);
            animate = (bool)args[1];
            return ok;
        }
        public override void Shapeshifted(PlayerControl target) => Hook("OnShapeshift", target);
        public override bool CheckVanish(ref float killCooldown, ref bool resetAbility)
        {
            var args = new object[] { killCooldown, resetAbility };
            var ok = (bool)mod.Hook("OnCheckVanish", false).Invoke(role, args);
            (killCooldown, resetAbility) = ((float)args[0], (bool)args[1]);
            return ok;
        }
        public override bool EnterVent(PlayerPhysics physics, int vent) => (bool)Hook("OnEnterVent", physics, vent);
        public override void Report(PlayerControl reporter, NetworkedPlayerInfo target) => Hook("OnReportDeadBody", reporter, target);
        public override void MeetingStart() => Hook("OnStartMeeting");
        public override void AfterMeeting() => Hook("AfterMeetingTasks");
        public override bool TaskDone(PlayerControl p) => (bool)Hook("OnCompleteTask");
        public override bool Vote(PlayerControl target) => (bool)Hook("CheckVoteAsVoter", target);
        public override string Progress(bool comms) => (string)Hook("GetProgressText", comms);
        public override string Mark(PlayerControl a, PlayerControl b, bool m) => (string)Hook("GetMark", a, b, m);
        public override string Lower(PlayerControl a, PlayerControl b, bool m, bool h) => (string)Hook("GetLowerText", a, b, m, h);
        public override string Suffix(PlayerControl a, PlayerControl b, bool m) => (string)Hook("GetSuffix", a, b, m);
    }
}
