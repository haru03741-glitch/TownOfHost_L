using System;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class VersionChecker
{
    public static void Check()
    {
        var amongUsVersion = Version.Parse(Application.version);
        var lowestSupportedVersion = Version.Parse(Main.LowestSupportedVersion);
        if (amongUsVersion < lowestSupportedVersion)
        {
            ErrorText.Instance.AddError(ErrorCode.UnsupportedVersion);
        }
    }
}
