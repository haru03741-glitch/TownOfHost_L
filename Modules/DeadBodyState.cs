namespace TownOfHostL.Modules;

public static class DeadBodyState
{
    public static bool IsDissolved(DeadBody body)
    {
        if (body == null) return false;
        var viper = body.TryCast<ViperDeadBody>();
        return viper != null && viper.maxDissolveTime > 0f && viper.dissolveCurrentTime <= 0f;
    }

    public static bool IsPresent(DeadBody body) => body != null && !IsDissolved(body);
}
