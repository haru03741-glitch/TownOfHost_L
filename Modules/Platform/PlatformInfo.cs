namespace TownOfHostL.Platform;

public static class PlatformInfo
{
#if ANDROID
    public const bool Touch = true;
    public const float UiScale = 1.35f;
    public const float PanelMaxHeight = 0.82f;
#else
    public const bool Touch = false;
    public const float UiScale = 1f;
    public const float PanelMaxHeight = 0.70f;
#endif
}
