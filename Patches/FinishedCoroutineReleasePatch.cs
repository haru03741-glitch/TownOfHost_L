using System.Collections;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using HarmonyLib;

namespace TownOfHostL.Patches
{
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(Il2CppManagedEnumerator), MethodType.Constructor, typeof(IEnumerator))]
    internal static class FinishedCoroutineReleasePatch
    {
        private static bool logged;

        public static void Prefix(ref IEnumerator __0)
        {
            if (__0 is null or ReleasingEnumerator) return;
            __0 = new ReleasingEnumerator(__0);
        }

        private sealed class ReleasingEnumerator : IEnumerator
        {
            private IEnumerator inner;

            public ReleasingEnumerator(IEnumerator inner) => this.inner = inner;

            public object Current => inner?.Current;

            public bool MoveNext()
            {
                if (inner == null) return false;

                try
                {
                    if (inner.MoveNext()) return true;
                }
                catch
                {
                    inner = null;
                    throw;
                }

                inner = null;

                if (!logged)
                {
                    logged = true;
                    Logger.Info("first finished coroutine released", "CoroutineRelease");
                }

                return false;
            }

            public void Reset() => inner?.Reset();
        }
    }
}
