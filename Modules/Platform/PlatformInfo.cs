namespace TownOfHostL.Platform;

/// <summary>組み立てた機種の違い (画面の操作盤などが見る)</summary>
public static class PlatformInfo
{
#if ANDROID
    /// <summary>指で触る画面か (マウスの「重ねる」やホイールが無い)</summary>
    public const bool Touch = true;
    /// <summary>
    /// IMGUI の操作盤の拡大率。スマホは画素が細かく、指で押すので大きめにする
    /// (PC の 1920 幅で 52 画素の行が、2400 幅のスマホで約 9 mm になる)
    /// </summary>
    public const float UiScale = 1.35f;
    /// <summary>操作盤の窓の高さの上限 (画面の高さに対する割合)</summary>
    public const float PanelMaxHeight = 0.82f;
#else
    public const bool Touch = false;
    public const float UiScale = 1f;
    public const float PanelMaxHeight = 0.70f;
#endif
}
