using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

// 設定画面のアイコンに使う本編の絵 (役職のアイコン・能力のボタン・歯車など) を、絵の名前で引く。
// 読み込まれている絵をメインメニューで 1 回なめて、要る物だけを控える (星など、部屋に入ると片付けられる絵があるため)。本編の絵なので、DLL に素材は増えない。
// 見つからない絵は null を返す (使う側は絵なしで組む)
internal static class VanillaArt
{
    public const string Impostor = "ICON-Impostor", Shapeshifter = "ICON-ShapeshifterS", Phantom = "ICON-PhantomS", Viper = "ICON-ViperS",
        Engineer = "ICON-EngineerS", Scientist = "ICON-ScientistS", Angel = "ICON-GuardianAngelS", Tracker = "ICON-TrackerS",
        Noisemaker = "ICON-NoisemakerS", Detective = "ICON-DetectiveS", Judge = "ICON-JudgeS", Camera = "ICON-SpiritGuideS",
        Runner = "ICON-PLAYb", Crowd = "ICON-FriendList", Heart = "ICON-Friend", Clock = "ICON-RecentPlayers", Block = "ICON-Block",
        Copy = "ICON-CopyCode", Cog = "SettingsCog", Sabotage = "sabotage", Report = "report", Admin = "mapAdmin", Ghost = "haunt",
        Star = "UI_Currency_Star", Turn = "icon-invert", Mouse = "icon-mouse", Lobby = "ICON-Lobby",
        CheckBox = "BUTTON-CheckboxInactive", CheckBoxOver = "BUTTON-CheckboxHighlight", CheckMark = "IMAGE-CheckMark",
        PresetCore = "IMAGE-WithoutRolesActive", PresetRoles = "IMAGE-WithRolesActive";

    private static readonly HashSet<string> Wanted = new(StringComparer.Ordinal)
    {
        Impostor, Shapeshifter, Phantom, Viper, Engineer, Scientist, Angel, Tracker, Noisemaker, Detective, Judge, Camera, Runner, Crowd,
        Heart, Clock, Block, Copy, Cog, Sabotage, Report, Admin, Ghost, Star, Turn, Mouse, Lobby, CheckBox, CheckBoxOver, CheckMark, PresetCore, PresetRoles,
    };

    // 元から色の付いた絵 (役職の色を掛けると濁るので、白のまま出す)
    private static readonly HashSet<string> Painted = new(StringComparer.Ordinal) { Runner, Heart, Block, Sabotage, Report, Admin, Ghost, Star };

    private static readonly Dictionary<string, Sprite> Found = new(StringComparer.Ordinal);
    private static bool _scanned;

    public static bool IsPainted(string name) => name != null && Painted.Contains(name);

    public static Sprite Get(string name)
    {
        if (name == null) return null;
        if (Found.TryGetValue(name, out var s) && s) return s;
        if (_scanned) return null;
        Scan();
        return Found.TryGetValue(name, out s) && s ? s : null;
    }

    // メインメニューと、設定画面を開いた時に呼ぶ: 足りない絵 (まだ見つかっていない・捨てられた) があれば探し直す
    public static void Prepare()
    {
        foreach (var name in Wanted)
            if (!Found.TryGetValue(name, out var s) || !s) { Scan(); return; }
    }

    private static void Scan()
    {
        _scanned = true;
        var sw = Stopwatch.StartNew();
        int n = 0;
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<Sprite>()))
        {
            n++;
            string name = o ? o.name : null;
            if (name == null || !Wanted.Contains(name) || Found.TryGetValue(name, out var have) && have) continue;
            var sp = o.TryCast<Sprite>();
            if (!sp) continue;
            // シーンの切り替えで絵が捨てられないようにする
            sp.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            if (sp.texture) sp.texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            Found[name] = sp;
        }
        int live = 0;
        foreach (var s in Found.Values) if (s) live++;
        Logger.Info($"本編の絵 {live}/{Wanted.Count} 枚 ({n} 枚の中から・{sw.ElapsedMilliseconds}ms)", "VanillaArt");
    }

    // w × h の中に収めたアイコン (色の付いた絵は白のまま・暗くする時だけ薄める)。絵が無ければ null
    public static Picture Icon(string name, float size, Color color, float alpha = 1f)
    {
        var sp = Get(name);
        if (!sp) return null;
        var c = IsPainted(name) ? Color.white : color;
        c.a = alpha;
        return new Picture(sp, size, size) { Fit = true, Color = c };
    }
}
