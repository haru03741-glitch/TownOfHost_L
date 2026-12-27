namespace TownOfHostL.Platform;

internal static class PlatformLog
{
    const string Tag = "Platform";
    public static void Info(string text) => Logger.Info(text, Tag);
    public static void Warn(string text) => Logger.Warn(text, Tag);
}
