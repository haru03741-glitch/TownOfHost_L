using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using TownOfHostL.SettingsUI;

namespace TownOfHostL.Modules;

/// <summary>
/// ランダムプリセット: 試合が終わってロビーに戻るたびに、保存したプリセットの中からくじ引きで 1 つ読み込む。
/// くじに入れない物は名前で覚える (後から保存した物は、何もしなくてもくじに入る)。TOHL_DATA/randompreset.txt に残す
/// </summary>
public static class RandomPreset
{
    private const string Tag = "RandomPreset";
    static readonly string ConfigPath = Path.GetFullPath("./TOHL_DATA/randompreset.txt");
    static readonly HashSet<string> excluded = new();
    static bool loaded, enabled, pending;

    public static bool Enabled { get { Load(); return enabled; } set { Load(); enabled = value; Save(); } }
    public static bool Includes(string name) { Load(); return !excluded.Contains(name); }
    public static void Toggle(string name)
    {
        Load();
        if (!excluded.Remove(name)) excluded.Add(name);
        Save();
    }

    static void Load()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            if (!File.Exists(ConfigPath)) return;
            foreach (var line in File.ReadAllLines(ConfigPath))
            {
                var kv = line.Split('=', 2);
                if (kv.Length != 2) continue;
                if (kv[0] == "on") enabled = kv[1].Trim() == "1";
                if (kv[0] == "skip") excluded.Add(kv[1].Trim());
            }
        }
        catch (Exception e) { Logger.Warn($"ランダムプリセットの設定を読めません: {e.Message}", Tag); }
    }
    static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));
            File.WriteAllLines(ConfigPath, excluded.Where(PresetStore.Exists).Select(x => "skip=" + x).Prepend($"on={(enabled ? 1 : 0)}"));
        }
        catch (Exception e) { Logger.Warn($"ランダムプリセットの設定を残せません: {e.Message}", Tag); }
    }

    /// <summary>くじ引きで 1 つ読み込む。結果の文を返す</summary>
    public static string Draw()
    {
        var names = PresetStore.Names().Where(Includes).ToList();
        if (names.Count == 0) return Translator.GetString("RandomPreset.None");
        // 2 つ以上あれば、今と同じ物は続けて選ばない
        if (names.Count > 1) names.RemoveAll(PresetStore.Matches);
        if (names.Count == 0) return Translator.GetString("RandomPreset.None");
        return PresetStore.Load(names[IRandom.Instance.Next(names.Count)]);
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class GameEndPatch
    {
        public static void Postfix()
        {
            if (AmongUsClient.Instance && AmongUsClient.Instance.AmHost && Enabled) pending = true;
        }
    }

    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    static class LobbyPatch
    {
        public static void Postfix()
        {
            if (!pending) return;
            pending = false;
            // おまかせの「毎試合選び直す」(2.5 秒後) より先に読み込む。両方 ON なら、くじのプリセットの上で役職だけ選び直す
            _ = new LateTask(() =>
            {
                try
                {
                    if (!Enabled || !SettingsPages.HostCanEdit()) return;
                    Utils.SendMessage(Draw(), PlayerControl.LocalPlayer.PlayerId, Translator.GetString("RandomPreset.Title"));
                }
                catch (Exception e) { Logger.Exception(e, Tag); }
            }, 2f, "RandomPreset.Draw");
        }
    }
}
