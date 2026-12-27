namespace TownOfHostL.Roles.Ghost;

/// <summary>ホストの側からサボタージュを直す</summary>
public static class GhostSabotage
{
    private static readonly SystemTypes[] Types =
        { SystemTypes.Reactor, SystemTypes.Laboratory, SystemTypes.LifeSupp, SystemTypes.HeliSabotage, SystemTypes.Electrical, SystemTypes.Comms };

    public static bool AnyActive => System.Array.Exists(Types, Utils.IsActive);

    /// <summary>起きていれば直して true</summary>
    public static bool Fix(SystemTypes type)
    {
        var ship = ShipStatus.Instance;
        if (ship == null || !ship.Systems.ContainsKey(type) || !Utils.IsActive(type)) return false;
        switch (type)
        {
            case SystemTypes.Electrical:
                var lights = ship.Systems[type].TryCast<SwitchSystem>();
                if (lights == null) return false;
                lights.ActualSwitches = lights.ExpectedSwitches;
                lights.IsDirty = true;
                break;
            case SystemTypes.Comms when ship.Systems[type].TryCast<HqHudSystemType>() != null:
            case SystemTypes.HeliSabotage:
                ship.RpcUpdateSystem(type, 16);
                ship.RpcUpdateSystem(type, 17);
                break;
            case SystemTypes.Comms:
                ship.RpcUpdateSystem(type, 0);
                break;
            default:
                ship.RpcUpdateSystem(type, 16);
                break;
        }
        return true;
    }
}
