using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TownOfHostL.Roles.Core;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL;

public static class TargetDeadArrow
{
    private static HashSet<DeadBody> DeadBodyList = new();
    private static HashSet<byte> SeerList = new();
    private static Dictionary<ArrowInfo, string> TargetArrows = new();

    [GameModuleInitializer]
    public static void Init()
    {
        DeadBodyList.Clear();
        SeerList.Clear();
        TargetArrows.Clear();
    }

    private static bool UsesArrows(RoleBase role) => role is IDeadBodyArrowSeer seer && seer.UsesDeadBodyArrows;

    public static void UpdateDeadBody()
    {
        DeadBody[] AllBody = UnityEngine.Object.FindObjectsOfType<DeadBody>();
        DeadBody targetBody = null;

        foreach (var body in AllBody)
        {
            if (!DeadBodyList.Contains(body) && TownOfHostL.Modules.DeadBodyState.IsPresent(body))
            {
                DeadBodyList.Add(body);
                targetBody = body;
                Logger.Info($"DeadBodyList.Add({body.ParentId})", "TargetDeadArrow");
                break;
            }
        }

        if (SeerList.Count != 0)
        {
            foreach (var seerId in SeerList)
            {
                TargetArrowAdd(seerId, targetBody);
            }
        }
    }

    public static void AddSeer(byte playerId)
    {
        SeerList.Add(playerId);
        Logger.Info($"SeerList.Add({playerId})", "TargetDeadArrow");

        if (DeadBodyList.Count != 0)
        {
            foreach (var target in DeadBodyList)
            {
                TargetArrowAdd(playerId, target);
            }
        }
    }

    public static string GetDeadBodiesArrow(PlayerControl seer, PlayerControl target)
    {
        if (seer != target || !UsesArrows(seer.GetRoleClass())) return string.Empty;
        var arrows = string.Empty;
        foreach (var targetBody in DeadBodyList)
        {
            var arrow = TargetArrowGetArrows(seer, targetBody);
            arrows += arrow;
        }
        return arrows.Length == 0 ? string.Empty : Utils.ColorString(Palette.CrewmateBlue, arrows);
    }

    public static void RemoveBodiesOf(byte parentId)
    {
        DeadBodyList.RemoveWhere(b => b == null || b.ParentId == parentId);
        foreach (var key in TargetArrows.Keys.Where(k => k.To == null || k.To.ParentId == parentId).ToArray())
            TargetArrows.Remove(key);
    }

    public static void OnStartMeeting()
    {
        DeadBodyList.Clear();
        if (SeerList.Count != 0)
        {
            foreach (var seerId in SeerList)
            {
                TargetArrowRemoveAllTarget(seerId);
                Logger.Info($"TargetArrowRemoveAllTarget({seerId});", "TargetDeadArrow");
            }
        }
    }

    class ArrowInfo
    {
        public byte From;
        public DeadBody To;
        public ArrowInfo(byte from, DeadBody to)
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

    public static void TargetArrowAdd(byte seer, DeadBody target)
    {
        var arrowInfo = new ArrowInfo(seer, target);
        if (!TargetArrows.Any(a => a.Key.Equals(arrowInfo)))
            TargetArrows[arrowInfo] = "・";

        Logger.Info($"TargetArrowAdd({seer}, targetBody)", "TargetDeadArrow");
    }
    public static void TargetArrowRemoveAllTarget(byte seer)
    {
        var removeList = new List<ArrowInfo>(TargetArrows.Keys.Where(k => k.From == seer));
        foreach (var arrowInfo in removeList)
        {
            TargetArrows.Remove(arrowInfo);
        }
    }
    public static string TargetArrowGetArrows(PlayerControl seer, DeadBody target)
    {
        var arrows = "";
        foreach (var arrowInfo in TargetArrows.Keys.Where(ai => ai.From == seer.PlayerId && ai.To == target))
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
            var target = arrowInfo.To;
            if (seerIsDead || target == null || TownOfHostL.Modules.DeadBodyState.IsDissolved(target))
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