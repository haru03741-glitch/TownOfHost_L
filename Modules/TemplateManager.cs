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
        // 今のモードに無い設定 (かくれんぼの会議など) は - にする
        private static string Room(AmongUs.GameOptions.Int32OptionNames name) => GameOptionsManager.Instance.CurrentGameOptions.TryGetInt(name, out var v) ? v.ToString() : "-";
        private static string Room(AmongUs.GameOptions.FloatOptionNames name) => GameOptionsManager.Instance.CurrentGameOptions.TryGetFloat(name, out var v) ? v.ToString() : "-";
        private static Dictionary<string, Func<string>> _replaceDictionary = new()
        {
            ["RoomCode"] = () => InnerNet.GameCode.IntToGameName(AmongUsClient.Instance.GameId),
            ["PlayerName"] = () => DataManager.Player.Customization.Name,
            ["AmongUsVersion"] = () => UnityEngine.Application.version,
            ["ModVersion"] = () => Main.PluginVersion,
            ["Map"] = () => (int)GameMap.Current < Constants.MapNames.Length ? Constants.MapNames[(int)GameMap.Current] : "",
            ["NumEmergencyMeetings"] = () => Room(AmongUs.GameOptions.Int32OptionNames.NumEmergencyMeetings),
            ["EmergencyCooldown"] = () => Room(AmongUs.GameOptions.Int32OptionNames.EmergencyCooldown),
            ["DiscussionTime"] = () => Room(AmongUs.GameOptions.Int32OptionNames.DiscussionTime),
            ["VotingTime"] = () => Room(AmongUs.GameOptions.Int32OptionNames.VotingTime),
            ["PlayerSpeedMod"] = () => Room(AmongUs.GameOptions.FloatOptionNames.PlayerSpeedMod),
            ["CrewLightMod"] = () => Room(AmongUs.GameOptions.FloatOptionNames.CrewLightMod),
            ["ImpostorLightMod"] = () => Room(AmongUs.GameOptions.FloatOptionNames.ImpostorLightMod),
            ["KillCooldown"] = () => Room(AmongUs.GameOptions.FloatOptionNames.KillCooldown),
            ["NumCommonTasks"] = () => Room(AmongUs.GameOptions.Int32OptionNames.NumCommonTasks),
            ["NumLongTasks"] = () => Room(AmongUs.GameOptions.Int32OptionNames.NumLongTasks),
            ["NumShortTasks"] = () => Room(AmongUs.GameOptions.Int32OptionNames.NumShortTasks),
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