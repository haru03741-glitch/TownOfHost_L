using UnityEngine;

namespace TownOfHostL
{
    public static class DebugModeManager
    {
        public static bool AmDebugger { get; private set; } =
#if DEBUG
    true;
#else
    false;
#endif
        public static bool IsDebugMode => AmDebugger && EnableDebugMode != null && EnableDebugMode.GetBool();

        public static OptionItem EnableDebugMode;

        public static void Auth(HashAuth auth, string input)
        {
            AmDebugger = AmDebugger || auth.CheckString(input);
        }
        public static void SetupCustomOption()
        {
            EnableDebugMode = BooleanOptionItem.Create("EnableDebugMode", false, TabGroup.ModMainSettings, true) 
                .SetColor(Color.green)
                .SetHidden(!AmDebugger)
                .RegisterUpdateValueEvent((obj, args) =>
                {
                    if (DestroyableSingleton<GameStartManager>.InstanceExists && Main.NormalOptions.NumImpostors == 0 && AmongUsClient.Instance.AmHost && !EnableDebugMode.GetBool())
                    {
                        Main.NormalOptions.NumImpostors = 1;
                    }
                });
        }
    }
}