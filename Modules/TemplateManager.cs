using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AmongUs.Data;
using HarmonyLib;
using TownOfHostL.Attributes;
using static TownOfHostL.Translator;

namespace TownOfHostL
{
    public static class TemplateManager
    {
        private static readonly string TEMPLATE_FILE_PATH = "./TOHL_DATA/template.txt";
        private static Dictionary<string, Func<string>> _replaceDictionary = new()
        {
            ["RoomCode"] = () => InnerNet.GameCode.IntToGameName(AmongUsClient.Instance.GameId),
            ["PlayerName"] = () => DataManager.Player.Customization.Name,
            ["AmongUsVersion"] = () => UnityEngine.Application.version,
            ["ModVersion"] = () => Main.PluginVersion,
            ["Map"] = () => (int)GameMap.Current < Constants.MapNames.Length ? Constants.MapNames[(int)GameMap.Current] : "",
            ["NumEmergencyMeetings"] = () => Main.NormalOptions.NumEmergencyMeetings.ToString(),
            ["EmergencyCooldown"] = () => Main.NormalOptions.EmergencyCooldown.ToString(),
            ["DiscussionTime"] = () => Main.NormalOptions.DiscussionTime.ToString(),
            ["VotingTime"] = () => Main.NormalOptions.VotingTime.ToString(),
            ["PlayerSpeedMod"] = () => Main.NormalOptions.PlayerSpeedMod.ToString(),
            ["CrewLightMod"] = () => Main.NormalOptions.CrewLightMod.ToString(),
            ["ImpostorLightMod"] = () => Main.NormalOptions.ImpostorLightMod.ToString(),
            ["KillCooldown"] = () => Main.NormalOptions.KillCooldown.ToString(),
            ["NumCommonTasks"] = () => Main.NormalOptions.NumCommonTasks.ToString(),
            ["NumLongTasks"] = () => Main.NormalOptions.NumLongTasks.ToString(),
            ["NumShortTasks"] = () => Main.NormalOptions.NumShortTasks.ToString(),
            ["Date"] = () => DateTime.Now.ToShortDateString(),
            ["Time"] = () => DateTime.Now.ToShortTimeString(),
        };

        [PluginModuleInitializer]
        public static void Init()
        {
            CreateIfNotExists();
        }

        public static void CreateIfNotExists()
        {
            if (!File.Exists(TEMPLATE_FILE_PATH))
            {
                try
                {
                    if (!Directory.Exists(@"TOHL_DATA")) Directory.CreateDirectory(@"TOHL_DATA");
                    if (File.Exists(@"./template.txt"))
                    {
                        File.Move(@"./template.txt", TEMPLATE_FILE_PATH);
                    }
                    else
                    {
                        Logger.Info("Among Us.exeと同じフォルダにtemplate.txtが見つかりませんでした。新規作成します。", "TemplateManager");
                        File.WriteAllText(TEMPLATE_FILE_PATH, "test:This is template text.\\nLine breaks are also possible.\ntest:これは定型文です。\\n改行も可能です。");
                    }
                }
                catch (Exception ex)
                {
                    Logger.Exception(ex, "TemplateManager");
                }
            }
        }

        public static void SendTemplate(string str = "", byte playerId = 0xff, bool noErr = false)
        {
            CreateIfNotExists();
            using StreamReader sr = new(TEMPLATE_FILE_PATH, Encoding.GetEncoding("UTF-8"));
            string text;
            string[] tmp = Array.Empty<string>();
            List<string> sendList = new();
            HashSet<string> tags = new();
            while ((text = sr.ReadLine()) != null)
            {
                tmp = text.Split(":");
                if (tmp.Length > 1 && tmp[1] != "")
                {
                    tags.Add(tmp[0]);
                    if (tmp[0].ToLower() == str.ToLower()) sendList.Add(tmp.Skip(1).Join(delimiter: ":").Replace("\\n", "\n"));
                }
            }
            if (sendList.Count == 0 && !noErr)
            {
                if (playerId == 0xff)
                    Modules.HostNote.Post(string.Format(GetString("Message.TemplateNotFoundHost"), str, tags.Join(delimiter: ", ")));
                else Utils.SendMessageAutoSplit(string.Format(GetString("Message.TemplateNotFoundClient"), str), true, sendTo: playerId);
            }
            else for (int i = 0; i < sendList.Count; i++) Utils.SendMessageAutoSplit(ApplyReplaceDictionary(sendList[i]), true, sendTo: playerId);
        }

        /// <summary>その名前の定型文 (置き換え済み・無ければ空)</summary>
        public static List<string> GetTemplates(string str)
        {
            var list = new List<string>();
            try
            {
                if (!File.Exists(TEMPLATE_FILE_PATH)) return list;
                foreach (var line in File.ReadAllLines(TEMPLATE_FILE_PATH, Encoding.UTF8))
                {
                    var tmp = line.Split(":");
                    if (tmp.Length > 1 && tmp[1] != "" && tmp[0].Equals(str, StringComparison.OrdinalIgnoreCase))
                        list.Add(ApplyReplaceDictionary(tmp.Skip(1).Join(delimiter: ":").Replace("\\n", "\n")));
                }
            }
            catch (Exception ex) { Logger.Exception(ex, "TemplateManager"); }
            return list;
        }

        private static string ApplyReplaceDictionary(string text)
        {
            foreach (var kvp in _replaceDictionary)
            {
                text = Regex.Replace(text, "{{" + kvp.Key + "}}", kvp.Value.Invoke() ?? "", RegexOptions.IgnoreCase);
            }
            return text;
        }
    }
}