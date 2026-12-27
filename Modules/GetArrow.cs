using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TownOfHostL
{
    public static class GetArrow
    {
        class ArrowInfo
        {
            public byte From;
            public Vector3 To;
            public ArrowInfo(byte from, Vector3 to)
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
        static readonly Dictionary<byte, float> LastUpdateTime = new();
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
        [Attributes.GameModuleInitializer]
        public static void Init()
        {
            TargetArrows.Clear();
            LastUpdateTime.Clear();
        }
        public static void Add(byte seer, Vector3 position)
        {
            var arrowInfo = new ArrowInfo(seer, position);
            if (!TargetArrows.Any(a => a.Key.Equals(arrowInfo)))
                TargetArrows[arrowInfo] = "・";
        }
        public static void Remove(byte seer, Vector3 position)
        {
            var arrowInfo = new ArrowInfo(seer, position);
            var removeList = new List<ArrowInfo>(TargetArrows.Keys.Where(k => k.Equals(arrowInfo)));
            foreach (var arrow in removeList)
            {
                TargetArrows.Remove(arrow);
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
        public static string GetArrows(PlayerControl seer, params Vector3[] position)
        {
            var arrows = "";
            foreach (var arrowInfo in TargetArrows.Keys.Where(ai => ai.From == seer.PlayerId && position.Contains(ai.To)))
            {
                arrows += TargetArrows[arrowInfo];
            }
            return arrows;
        }
        public static void OnFixedUpdate(PlayerControl seer)
        {
            if (!GameStates.IsInTask) return;
            if (TargetArrows.Count == 0) return;
            float updateInterval = 0.2f;
            if (true
                && LastUpdateTime.TryGetValue(seer.PlayerId, out var lastUpdate)
                && Time.time - lastUpdate < updateInterval) return;
            LastUpdateTime[seer.PlayerId] = Time.time;
            var seerId = seer.PlayerId;
            var seerIsDead = !seer.IsAlive();
            var arrowList = new List<ArrowInfo>();
            foreach (var key in TargetArrows.Keys)
            {
                if (key.From == seerId) arrowList.Add(key);
            }
            if (arrowList.Count == 0) return;
            var update = false;
            foreach (var arrowInfo in arrowList)
            {
                var position = arrowInfo.To;
                position.z = 0;
                var seerpos = seer.transform.position;
                seerpos.z = 0;
                var dir = position - seerpos;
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
