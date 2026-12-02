using System;
using System.IO;
using System.Text.RegularExpressions;
using HarmonyLib;
using TownOfHostL.Attributes;
using static TownOfHostL.Translator;
namespace TownOfHostL
{
    public static class BanManager
    {
        private static readonly string DENY_NAME_LIST_PATH = @"./TOHL_DATA/DenyName.txt";

        [PluginModuleInitializer]
        public static void Init()
        {
            Directory.CreateDirectory("TOHL_DATA");
            if (!File.Exists(DENY_NAME_LIST_PATH)) File.Create(DENY_NAME_LIST_PATH).Close();
        }
        public static void CheckDenyNamePlayer(InnerNet.ClientData player)
        {
            if (!AmongUsClient.Instance.AmHost) return;
            string[] kickName =
            {
                "mod",
                "toh",
                "tohy",
                "モッド",
                "もっど",
                "勧誘",
                "招待",
                "宣伝"
            };
            foreach (var line in kickName)
            {
                if (line == "") continue;
                if (Regex.IsMatch(player.PlayerName?.ToLower(), line))
                {
                    AmongUsClient.Instance.KickPlayer(player.Id, false);
                    Logger.Info($"{player.PlayerName}は名前が「{line}」に一致したためキックされました。", "Kick");
                    return;
                }
            }

            if (!Options.ApplyDenyNameList.GetBool()) return;
            try
            {
                Directory.CreateDirectory("TOHL_DATA");
                if (!File.Exists(DENY_NAME_LIST_PATH)) File.Create(DENY_NAME_LIST_PATH).Close();
                using StreamReader sr = new(DENY_NAME_LIST_PATH);
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    if (line == "") continue;
                    if (Regex.IsMatch(player.PlayerName, line))
                    {
                        AmongUsClient.Instance.KickPlayer(player.Id, false);
                        Logger.SendInGame(string.Format(GetString("Message.KickedByDenyName"), player.PlayerName, line));
                        Logger.Info($"{player.PlayerName}は名前が「{line}」に一致したためキックされました。", "Kick");
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, "CheckDenyNamePlayer");
            }
        }
        /// <summary>入ってきた人がブラックリスト (運営が Discord で決める・Modules/Blacklist) に入っていれば BAN する。設定では止められない</summary>
        public static void CheckBanPlayer(InnerNet.ClientData player)
        {
            if (!AmongUsClient.Instance.AmHost || player == null) return;
            if (Modules.Blacklist.Contains(player)) Modules.Blacklist.Ban(player);
        }
        public static bool CheckBanList(InnerNet.ClientData player) => Modules.Blacklist.Contains(player);
    }
    [HarmonyPatch(typeof(BanMenu), nameof(BanMenu.Select))]
    class BanMenuSelectPatch
    {
        public static void Postfix(BanMenu __instance, int clientId)
        {
            InnerNet.ClientData recentClient = AmongUsClient.Instance.GetRecentClient(clientId);
            if (recentClient == null) return;
            if (!BanManager.CheckBanList(recentClient)) __instance.BanButton.GetComponent<ButtonRolloverHandler>().SetEnabledColors();
        }
    }
}