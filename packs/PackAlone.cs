using System;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace TohlPackAlone;

[BepInPlugin("tohl.pack." + Id, "TOH-L Pack " + Id, "1.0.0")]
[BepInIncompatibility("6bc9fc19-1629-412a-989d-acf4e12140ff")]
[BepInProcess("Among Us.exe")]
public sealed class PackAlonePlugin : BasePlugin
{
#if PACK_L
    private const string Id = "L";
#elif PACK_Pko
    private const string Id = "Pko";
#elif PACK_HM
    private const string Id = "HM";
#elif PACK_Zero
    private const string Id = "Zero";
#elif PACK_UI
    private const string Id = "UI";
#elif PACK_UIHM
    private const string Id = "UIHM";
#elif PACK_UIK
    private const string Id = "UIK";
#elif PACK_ANIM
    private const string Id = "ANIM";
#else
    private const string Id = "Basic";
#endif
    private const string Shown = "TOHL.PackAlone";
    private static bool done;

    public override void Load()
    {
        Log.LogWarning("TownOfHost_L.dll がありません。パックだけでは動きません");
        if (AppDomain.CurrentDomain.GetData(Shown) != null) return;
        AppDomain.CurrentDomain.SetData(Shown, Id);
        new Harmony("tohl.pack." + Id).Patch(AccessTools.Method(typeof(MainMenuManager), nameof(MainMenuManager.LateUpdate)),
            postfix: new HarmonyMethod(typeof(PackAlonePlugin), nameof(Warn)));
    }

    private static void Warn()
    {
        if (done || !DestroyableSingleton<Twitch.TwitchManager>.InstanceExists) return;
        done = true;
        var popup = UnityEngine.Object.Instantiate(DestroyableSingleton<Twitch.TwitchManager>.Instance.TwitchPopup);
        popup.name = "TohlPackAlone";
        popup.TextAreaTMP.GetComponent<UnityEngine.RectTransform>().sizeDelta = new(2.5f, 2f);
        popup.Show("<size=150%>TOH-L本体のdllがないと\nうまく動作しません。</size>");
    }
}
