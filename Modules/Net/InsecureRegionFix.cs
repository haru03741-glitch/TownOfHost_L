using System;
using System.Linq;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace TownOfHostL.Modules.Net;

// 地域の一覧にある http の地域を https に直す。
// 本編 (2026.12.1〜) は http の通信を許さず ("Insecure connection not allowed")、http の地域を選んでいると
// コードで部屋に入る時の最初の問い合わせで例外が出て、どの鯖の部屋にも入れなくなる。
// 地域の保存 (regionInfo.json) は本編と他の Mod で共用なので、前の MRP などが書いた
// 「http://〜 の 443 番」が残って選ばれていることがある。443 番は https で話す口なので https に直し、
// それ以外の番号の http の地域が選ばれていたら、公式のアジアへ移す (その地域へはもうつながらない)
public static class InsecureRegionFix
{
    const string Tag = "InsecureRegionFix";

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(ServerManager), nameof(ServerManager.LoadServers))]
    static class LoadServersPatch
    {
        public static void Postfix(ServerManager __instance) => Run(__instance);
    }

    // 起動の早いうち (パッチを当てる前) に一覧が読まれていた時のために、メニューでも見る
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.Start))]
    static class MenuPatch
    {
        public static void Postfix() => Run(ServerManager.Instance);
    }

    static bool IsInsecure(string url) => url != null && url.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
    static string ToHttps(string url) => IsInsecure(url) ? "https://" + url.Substring("http://".Length) : url;

    public static void Run(ServerManager sm)
    {
        if (sm == null) return;
        try
        {
            var current = sm.CurrentRegion;
            string currentName = current?.Name;
            bool currentBroken = false;
            IRegionInfo replaceCurrent = null;

            foreach (var region in sm.AvailableRegions.ToArray())
            {
                if (region == null) continue;
                var servers = region.Servers;
                if (servers == null || servers.Length == 0) continue;
                bool insecure = IsInsecure(region.PingServer);
                bool fixable = true;
                foreach (var s in servers)
                {
                    if (s == null || !IsInsecure(s.Ip)) continue;
                    insecure = true;
                    if (s.Port != 443) fixable = false;
                }
                if (!insecure) continue;

                if (!fixable)
                {
                    Logger.Warn($"http の地域 {region.Name} はもう使えない (本編が http を許さない)", Tag);
                    if (region.Name == currentName) currentBroken = true;
                    continue;
                }

                var fixedServers = new Il2CppReferenceArray<ServerInfo>((long)servers.Length);
                for (int i = 0; i < servers.Length; i++)
                {
                    var s = servers[i];
                    fixedServers[i] = new ServerInfo(s.Name, ToHttps(s.Ip), s.Port, s.UseDtls);
                }
                var replaced = new StaticHttpRegionInfo(region.Name, region.TranslateName, ToHttps(region.PingServer), fixedServers).Cast<IRegionInfo>();
                sm.AddOrUpdateRegion(replaced);
                Logger.Info($"地域 {region.Name} を https に直しました ({region.PingServer} → {replaced.PingServer})", Tag);
                if (region.Name == currentName) replaceCurrent = replaced;
            }

            if (replaceCurrent != null)
                sm.SetRegion(replaceCurrent);
            else if (currentBroken)
            {
                IRegionInfo asia = null, official = null;
                foreach (var r in sm.AvailableRegions)
                {
                    if (r == null || IsInsecure(r.PingServer)) continue;
                    string ping = r.PingServer ?? "";
                    if (ping.Contains("matchmaker-as.among.us")) asia = r;
                    else if (official == null && ping.Contains("among.us")) official = r;
                }
                var back = asia ?? official;
                if (back != null)
                {
                    sm.SetRegion(back);
                    Logger.Info($"使えない http の地域 {currentName} から {back.Name} へ移しました", Tag);
                }
            }
        }
        catch (Exception e) { Logger.Warn($"地域を直せない: {e.Message}", Tag); }
    }
}
