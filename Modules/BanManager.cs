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
        private static readonly string BAN_LIST_PATH = @"./TOHL_DATA/BanList.txt";

        [PluginModuleInitializer]
        public static void Init()
        {
            Directory.CreateDirectory("TOHL_DATA");
            if (!File.Exists(DENY_NAME_LIST_PATH)) File.Create(DENY_NAME_LIST_PATH).Close();
            if (!File.Exists(BAN_LIST_PATH)) File.Create(BAN_LIST_PATH).Close();
        }
        /// <summary>ホストが BAN した人を手元の BAN リスト (TOHL_DATA/BanList.txt) に書く</summary>
        public static void AddBanPlayer(InnerNet.ClientData player, bool cheat = false)
        {
            if (!AmongUsClient.Instance.AmHost || player == null) return;
            if (CheckLocalBanList(player)) return;
            var addName = cheat ? " (Cheat)" : "";
            if (!string.IsNullOrEmpty(player.FriendCode)) File.AppendAllText(BAN_LIST_PATH, $"{player.FriendCode},{player.PlayerName}{addName}\n");
            if (cheat && !string.IsNullOrEmpty(player.ProductUserId)) File.AppendAllText(BAN_LIST_PATH, $"{player.ProductUserId},{player.PlayerName}{addName}\n");
            Logger.SendInGame(string.Format(GetString("Message.AddedPlayerToBanList"), player.PlayerName));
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
        /// <summary>入ってきた人が、ブラックリスト (運営が決める・Modules/Blacklist) か手元の BAN リスト (設定で止められる) に入っていれば BAN する</summary>
        public static void CheckBanPlayer(InnerNet.ClientData player)
        {
            if (!AmongUsClient.Instance.AmHost || player == null) return;
            if (Modules.Blacklist.Contains(player)) { Modules.Blacklist.Ban(player); return; }
            if (!Options.ApplyBanList.GetBool() || !CheckLocalBanList(player)) return;
            AmongUsClient.Instance.KickPlayer(player.Id, true);
            Logger.SendInGame(string.Format(GetString("Message.BanedByLocalBanList"), player.PlayerName));
            Logger.Info($"{player.PlayerName}は過去にBAN済みのためBANされました。", "BAN");
        }
        public static bool CheckBanList(InnerNet.ClientData player) => Modules.Blacklist.Contains(player) || CheckLocalBanList(player);
        /// <summary>手元の BAN リストに入っているか (フレンドコードか PUID)</summary>
        public static bool CheckLocalBanList(InnerNet.ClientData player)
        {
            if (player == null) return false;
            try
            {
                Directory.CreateDirectory("TOHL_DATA");
                if (!File.Exists(BAN_LIST_PATH)) File.Create(BAN_LIST_PATH).Close();
                foreach (var line in File.ReadLines(BAN_LIST_PATH))
                {
                    if (line == "") continue;
                    var id = line.Split(',')[0];
                    if (!string.IsNullOrEmpty(player.FriendCode) && player.FriendCode == id) return true;
                    if (!string.IsNullOrEmpty(player.ProductUserId) && player.ProductUserId == id) return true;
                }
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, "CheckBanList");
            }
            return false;
        }
    }
    [HarmonyPatch(typeof(BanMenu), nameof(BanMenu.Select))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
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