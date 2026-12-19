namespace TownOfHostL.Platform;

/// <summary>Platform の部品が書くログの出口 (部品を他の mod へ持っていく時は、ここだけをその mod のログへつなぎ直す)</summary>
internal static class PlatformLog
{
    const string Tag = "Platform";
    public static void Info(string text) => Logger.Info(text, Tag);
    public static void Warn(string text) => Logger.Warn(text, Tag);
}
