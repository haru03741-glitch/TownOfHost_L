using TownOfHostL.Modules;
using System;
using System.Collections.Generic;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL
{
    static partial class DoubleTrigger
    {
        sealed class Pending
        {
            public byte Target;
            public float Timer;
            public Action SingleAction;
        }

        static readonly HashSet<byte> players = new();
        static readonly Dictionary<byte, Pending> pending = new();

        static float Window => Options.DoubleTriggerThreshold?.GetFloat() ?? 1f;

        [GameModuleInitializer]
        public static void Init()
        {
            players.Clear();
            pending.Clear();
        }
        public static void AddDoubleTrigger(this PlayerControl killer) => players.Add(killer.PlayerId);
        public static void Forget(byte playerId)
        {
            players.Remove(playerId);
            pending.Remove(playerId);
        }
        public static bool CanDoubleTrigger(this PlayerControl killer) => players.Contains(killer.PlayerId);

        public static bool IsDoubleTriggerPendingFor(this PlayerControl killer, PlayerControl target)
            => pending.TryGetValue(killer.PlayerId, out var p) && p.Target == target.PlayerId;

        public static bool CheckDoubleTrigger(this PlayerControl killer, PlayerControl target, Action firstAction)
        {
            if (pending.TryGetValue(killer.PlayerId, out var p))
            {
                if (p.Target != target.PlayerId) return false;
                Logger.Info($"{killer.name} DoDoubleAction", "DoubleTrigger");
                pending.Remove(killer.PlayerId);
                return true;
            }
            Begin(killer, target, firstAction);
            return false;
        }

        public static bool OnCheckMurderAsKiller(MurderInfo info)
        {
            var (killer, target) = info.AttemptTuple;
            if (!killer.CanDoubleTrigger()) return false;
            if (killer.RoleAs<IDoubleTrigger>() is not IDoubleTrigger role || !role.CheckAction) return false;

            if (pending.Remove(killer.PlayerId, out var p))
            {
                var first = Utils.GetPlayerById(p.Target) ?? target;
                Logger.Info($"{killer.name} DoDoubleAction to {first.name} [{Window - p.Timer}s]", "DoubleTrigger");
                info.DoKill = role.DoubleAction(killer, first);
            }
            else
            {
                Begin(killer, target, () => role.SingleAction(killer, target));
                info.DoKill = false;
            }
            return true;
        }

        static void Begin(PlayerControl killer, PlayerControl target, Action singleAction)
        {
            CheckMurderPatch.TimeSinceLastKill.Remove(killer.PlayerId);
            pending[killer.PlayerId] = new Pending { Target = target.PlayerId, Timer = Window, SingleAction = singleAction };
        }

        public static byte RunningSingleActionFor { get; private set; } = byte.MaxValue;

        public static void OnFixedUpdate(PlayerControl player)
        {
            if (pending.Count == 0) return;
            if (!GameStates.IsInTask)
            {
                pending.Clear();
                return;
            }

            if (!pending.TryGetValue(player.PlayerId, out var p)) return;
            p.Timer -= Time.fixedDeltaTime;
            if (p.Timer > 0) return;
            Logger.Info($"{player.name} DoSingleAction", "DoubleTrigger");
            pending.Remove(player.PlayerId);
            RunningSingleActionFor = player.PlayerId;
            try { p.SingleAction(); }
            finally { RunningSingleActionFor = byte.MaxValue; }
        }
    }
}
