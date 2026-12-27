using System;

namespace TownOfHostL.Modules.Net;

public static class OfficialServer
{
    public static bool IsActive
    {
        get
        {
            try
            {
                if (AmongUsClient.Instance == null || AmongUsClient.Instance.NetworkMode != NetworkModes.OnlineGame) return false;
                return IsOfficialRegion;
            }
            catch
            {
                return true;
            }
        }
    }

    public static bool IsConfirmed
    {
        get
        {
            try
            {
                if (AmongUsClient.Instance == null || AmongUsClient.Instance.NetworkMode != NetworkModes.OnlineGame || !AmongUsClient.Instance.AmConnected) return false;
                var ping = ServerManager.Instance?.CurrentRegion?.PingServer;
                return !string.IsNullOrEmpty(ping) && ping.EndsWith("among.us", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
    }

    public static bool IsOfficialRegion
    {
        get
        {
            try
            {
                var region = ServerManager.Instance?.CurrentRegion;
                if (region == null) return true;
                var ping = region.PingServer;
                return string.IsNullOrEmpty(ping) || ping.EndsWith("among.us", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return true;
            }
        }
    }
}
