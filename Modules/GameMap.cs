using AmongUs.GameOptions;
using UnityEngine;

namespace TownOfHostL;

public static class GameMap
{
    public static MapNames Current
    {
        get
        {
            var gm = GameOptionsManager.Instance;
            if (gm == null) return MapNames.Skeld;
            if (gm.currentGameMode == GameModes.HideNSeek)
            {
                var hns = gm.currentHideNSeekGameOptions;
                if (hns == null) return MapNames.Skeld;
                var hmap = (MapNames)hns.MapId;
                return hmap == MapNames.Skeld && DleksMap.Pending ? MapNames.Dleks : hmap;
            }
            var normal = gm.currentNormalGameOptions;
            if (normal == null) return MapNames.Skeld;
            var map = (MapNames)normal.MapId;
            return map == MapNames.Skeld && DleksMap.Pending ? MapNames.Dleks : map;
        }
    }

    public static MapNames Base => ToBase(Current);

    public static MapNames ToBase(MapNames map) => map == MapNames.Dleks ? MapNames.Skeld : map;

    public static bool IsMirrored => Current == MapNames.Dleks;

    public static bool IsSkeld => Base == MapNames.Skeld;

    public static bool IsAirship => Current == MapNames.Airship;

    public static Vector2 Fix(Vector2 pos) => IsMirrored ? new Vector2(-pos.x, pos.y) : pos;

    public static Vector3 Fix(Vector3 pos) => IsMirrored ? new Vector3(-pos.x, pos.y, pos.z) : pos;

}
