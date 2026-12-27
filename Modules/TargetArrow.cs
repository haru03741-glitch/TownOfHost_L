using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Attributes;
using UnityEngine;

namespace TownOfHostL
{
    public static partial class TargetArrow
    {
        class ArrowInfo
        {
            public byte From;
            public byte To;
            public ArrowInfo(byte from, byte to)
            {
                From = from;
                To = to;
            }
            public bool Equals(ArrowInfo obj)
            {
                return From == obj.From && To == obj.To;
            }
            public override string ToString()
            {
                return $"(From:{From} To:{To})";
            }
        }

        static Dictionary<ArrowInfo, string> TargetArrows = new();
        static readonly string[] Arrows = {
            "↑",
            "↗",
            "→",
            "↘",
            "↓",
            "↙",
            "←",
            "↖",
            "・"
        };

        [GameModuleInitializer]
        public static void Init()
        {
            TargetArrows.Clear();
        }
        public static void Add(byte seer, byte target)
        {
            var arrowInfo = new ArrowInfo(seer, target);
            if (!TargetArrows.Any(a => a.Key.Equals(arrowInfo)))
                TargetArrows[arrowInfo] = "・";
        }
        public static void Remove(byte seer, byte target)
        {
            var arrowInfo = new ArrowInfo(seer, target);
            var removeList = new List<ArrowInfo>(TargetArrows.Keys.Where(k => k.Equals(arrowInfo)));
            foreach (var a in removeList)
            {
                TargetArrows.Remove(a);
            }
        }
        public static void RemoveAllTarget(byte seer)
        {
            var removeList = new List<ArrowInfo>(TargetArrows.Keys.Where(k => k.From == seer));
            foreach (var arrowInfo in removeList)
            {
                TargetArrows.Remove(arrowInfo);
            }
        }
        public static string GetArrows(PlayerControl seer, params byte[] targets)
        {
            return GetArrows(seer.PlayerId, targets);
        }
        public static string GetArrows(byte seerId, params byte[] targets)
        {
            var arrows = "";
            foreach (var arrowInfo in TargetArrows.Keys.Where(ai => ai.From == seerId && targets.Contains(ai.To)))
            {
                arrows += TargetArrows[arrowInfo];
            }
            return arrows;
        }
        public static void OnFixedUpdate(PlayerControl seer)
        {
            if (!GameStates.IsInTask) return;

            var seerId = seer.PlayerId;
            var seerIsDead = !seer.IsAlive();

            if (TargetArrows.Count == 0) return;
            List<ArrowInfo> arrowList = null;
            foreach (var a in TargetArrows.Keys)
                if (a.From == seerId) (arrowList ??= new()).Add(a);
            if (arrowList == null) return;

            var update = false;
            foreach (var arrowInfo in arrowList)
            {
                var targetId = arrowInfo.To;
                var target = Utils.GetPlayerById(targetId);
                if (seerIsDead || !target.IsAlive())
                {
                    TargetArrows.Remove(arrowInfo);
                    update = true;
                    continue;
                }
                var dir = target.transform.position - seer.transform.position;
                int index;
                if (dir.magnitude < 2)
                {
                    index = 8;
                }
                else
                {
                    var angle = Vector3.SignedAngle(Vector3.down, dir, Vector3.back) + 180 + 22.5;
                    index = ((int)(angle / 45)) % 8;
                }
                var arrow = Arrows[index];
                if (TargetArrows[arrowInfo] != arrow)
                {
                    TargetArrows[arrowInfo] = arrow;
                    update = true;
                }
            }
            if (update)
            {
                Utils.NotifyRoles(SpecifySeer: seer);
            }
        }
    }
}
