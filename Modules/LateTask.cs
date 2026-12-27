using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TownOfHostL.Core;
using TownOfHostL.Core.Modes;
using UnityEngine;

namespace TownOfHostL
{
    [Flags]
    public enum LateTaskUntil
    {
        RoleGone = 0,
        Meeting = 1 << 0,
        Death = 1 << 1,
    }

    public partial class LateTask
    {
        public string name;
        public float timer;
        public Action action;
        private readonly GameSession owner;
        private readonly Roles.Core.RoleBase role;
        private readonly LateTaskUntil until;
        private readonly int meetingSerial;
        private readonly string callerFile;
        private readonly int callerLine;
        private bool done;

        public static List<LateTask> Tasks = new();
        private static readonly Predicate<LateTask> isDone = static task => task.done;

        public bool Run(float deltaTime)
        {
            timer -= deltaTime;
            if (timer <= 0)
            {
                if (DiscardReason() is { } reason)
                {
                    if (name != "") Log.Info("LateTask", $"\"{name}\" は{reason}ので捨てる");
                    return true;
                }
                action();
                return true;
            }
            return false;
        }
        private string DiscardReason()
        {
            if (role == null) return null;
            if (role.IsGone) return "役職が外れた";
            if ((until & LateTaskUntil.Meeting) != 0 && MeetingStates.Serial != meetingSerial) return "会議が始まった";
            if ((until & LateTaskUntil.Death) != 0 && !role.Player.IsAlive()) return "持ち主が死んでいる";
            return null;
        }
        public void Cancel() => done = true;
        public LateTask(Action action, float time, string name = "No Name Task", bool outlivesSession = false,
            [CallerFilePath] string callerFile = "", [CallerLineNumber] int callerLine = 0)
        {
            this.callerFile = callerFile;
            this.callerLine = callerLine;
            this.action = action;
            this.timer = time;
            this.name = name;
            owner = outlivesSession ? null : GameSession.Current;
            Tasks.Add(this);
#if DEBUG
            if (name != "")
                Log.Info("LateTask", $"\"{name}\" is created");
#endif
        }
        internal LateTask(Action action, float time, string name, Roles.Core.RoleBase role, LateTaskUntil until, string callerFile, int callerLine)
            : this(action, time, name, false, callerFile, callerLine)
        {
            this.role = role;
            this.until = until;
            meetingSerial = MeetingStates.Serial;
        }
        public static void Update(float deltaTime)
        {
            if (Tasks.Count == 0) return;
            bool anyDone = false;
            int existing = Tasks.Count;
            for (int i = 0; i < Tasks.Count; i++)
            {
                var task = Tasks[i];
                if (task.done) continue;
                if (task.owner is { IsClosed: true })
                {
                    if (task.name != "")
                        Log.Info("LateTask", $"\"{task.name}\" は試合 #{task.owner.Id} が閉じたので捨てる");
                    task.done = anyDone = true;
                    continue;
                }
                try
                {
                    if (task.Run(i < existing ? deltaTime : 0f))
                    {
#if DEBUG
                        if (task.name != "")
                            Log.Info("LateTask", $"\"{task.name}\" is finished");
#endif
                        task.done = anyDone = true;
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error($"{ex.GetType()}: {ex.Message}  in \"{task.name}\" (made at {Path.GetFileName(task.callerFile)}:{task.callerLine})\n{ex.StackTrace}", "LateTask.Error", false);
                    task.done = anyDone = true;
                }
            }
            if (anyDone) Tasks.RemoveAll(isDone);
        }

        [PatchBundle(PatchBundles.Core)]
        [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
        private static class DrivePatch
        {
            public static void Prefix() => Update(Time.deltaTime);
        }
    }
}
