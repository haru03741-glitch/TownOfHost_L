using System.Collections.Generic;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

// 役職の名前の五十音の行 (hamo風の設定画面の見出し)
internal static class RoleRows
{
    private const int Other = 10, New = -1;
    private static readonly string[] Heads = { "あ", "か", "さ", "た", "な", "は", "ま", "や", "ら", "わ" };
    private static readonly string[] Colors = { "#ff8a80", "#ffb74d", "#fff176", "#aed581", "#4db6ac", "#4fc3f7", "#7986cb", "#ba68c8", "#f06292", "#a1887f", "#b0bec5" };
    private static readonly string[] Kana =
    {
        "あいうえおぁぃぅぇぉゔ", "かきくけこがぎぐげご", "さしすせそざじずぜぞ", "たちつてとだぢづでどっ", "なにぬねの",
        "はひふへほばびぶべぼぱぴぷぺぽ", "まみむめも", "やゆよゃゅょ", "らりるれろ", "わをん",
    };

    // 漢字や英字で始まる役職の行
    private static readonly Dictionary<CustomRoles, int> Kanji = new()
    {
        [CustomRoles.FortuneTeller] = 0, [CustomRoles.Ogre] = 0, [CustomRoles.Gang] = 0, [CustomRoles.TheFirstLittlePig] = 0,
        [CustomRoles.OneWolf] = 0, [CustomRoles.Onmyoji] = 0, [CustomRoles.EarnestWolf] = 0, [CustomRoles.VillainWolf] = 0,
        [CustomRoles.WolfBoy] = 0, [CustomRoles.Turncoat] = 0, [CustomRoles.Fool] = 0, [CustomRoles.Vega] = 0, [CustomRoles.Amanojaku] = 0,
        [CustomRoles.Signaler] = 0, [CustomRoles.HASMimic] = 0, [CustomRoles.ParentWolf] = 0, [CustomRoles.Stamper] = 0,
        [CustomRoles.MovieDirector] = 0,
        [CustomRoles.Scientist] = 1, [CustomRoles.God] = 1, [CustomRoles.Pirate] = 1, [CustomRoles.Sage] = 1, [CustomRoles.LonelyWolf] = 1,
        [CustomRoles.BlackCat] = 1, [CustomRoles.Milkman] = 1, [CustomRoles.MemoryRestorer] = 1, [CustomRoles.HASFox] = 1, [CustomRoles.King] = 1,
        [CustomRoles.Amnesiac] = 1, [CustomRoles.Observer] = 1, [CustomRoles.Apprentice] = 1, [CustomRoles.Locksmith] = 1, [CustomRoles.Coroner] = 1,
        [CustomRoles.Duelist] = 1, [CustomRoles.Emptiness] = 1, [CustomRoles.PhantomThief] = 1, [CustomRoles.Abuser] = 1,
        [CustomRoles.Comorbidity] = 1, [CustomRoles.MechanicalDeafness] = 1, [CustomRoles.Kamikakushi] = 1, [CustomRoles.ChildWolf] = 1,
        [CustomRoles.Archivist] = 1, [CustomRoles.GoPlayer] = 1, [CustomRoles.Notary] = 1, [CustomRoles.OneLove] = 1,
        [CustomRoles.SelfBomber] = 2, [CustomRoles.GuardianAngel] = 2, [CustomRoles.Psychic] = 2, [CustomRoles.Samurai] = 2,
        [CustomRoles.VillageChief] = 2, [CustomRoles.Guardian] = 2, [CustomRoles.Shikigami] = 2, [CustomRoles.TheThirdLittlePig] = 2,
        [CustomRoles.Inspector] = 2, [CustomRoles.Jizo] = 2, [CustomRoles.Suicider] = 2, [CustomRoles.GrimReaper] = 2, [CustomRoles.Archenemy] = 2,
        [CustomRoles.Bipolar] = 2, [CustomRoles.GhostGuardianAngel] = 2, [CustomRoles.TimeBomber] = 2,
        [CustomRoles.Detective] = 3, [CustomRoles.Pursuer] = 3, [CustomRoles.President] = 3, [CustomRoles.Pusher] = 3, [CustomRoles.Tairou] = 3,
        [CustomRoles.Balancer] = 3, [CustomRoles.Tama] = 3, [CustomRoles.Autocrat] = 3, [CustomRoles.LighthouseKeeper] = 3,
        [CustomRoles.Confiner] = 3, [CustomRoles.PoisonTaster] = 3, [CustomRoles.Witness] = 3, [CustomRoles.TreasureHunter] = 3,
        [CustomRoles.Faction] = 3,
        [CustomRoles.Nue] = 4, [CustomRoles.TheSecondLittlePig] = 4, [CustomRoles.Truant] = 4, [CustomRoles.Thief] = 4,
        [CustomRoles.FireWorks] = 5, [CustomRoles.Lawyer] = 5, [CustomRoles.SheriffHadouHo] = 5, [CustomRoles.Altair] = 5, [CustomRoles.HadouHo] = 5,
        [CustomRoles.Bomber] = 5, [CustomRoles.JackalHadouHo] = 5, [CustomRoles.StepBomber] = 5, [CustomRoles.LoversBreaker] = 5,
        [CustomRoles.Victim] = 5, [CustomRoles.Twins] = 5, [CustomRoles.Stargazer] = 5, [CustomRoles.Drifter] = 5, [CustomRoles.RunningMate] = 5,
        [CustomRoles.Pacifist] = 5,
        [CustomRoles.Fanatic] = 6, [CustomRoles.Conjurer] = 6, [CustomRoles.MagicalGirl] = 6, [CustomRoles.ShrineMaiden] = 6,
        [CustomRoles.Informant] = 6, [CustomRoles.Triplets] = 6, [CustomRoles.Waymarker] = 6, [CustomRoles.StrayCat] = 6,
        [CustomRoles.Fox] = 7, [CustomRoles.Snowman] = 7,
        [CustomRoles.Medium] = 8,
        [CustomRoles.Strawdoll] = 9,
        [CustomRoles.Hero] = 0, [CustomRoles.Sympathizer] = 1, [CustomRoles.SpectreFollower] = 1, [CustomRoles.CursedWolf] = 2,
        [CustomRoles.HomeSecurityGuard] = 2, [CustomRoles.PlatonicLover] = 2, [CustomRoles.Sinner] = 2, [CustomRoles.Elder] = 3,
        [CustomRoles.Mourner] = 3, [CustomRoles.Dollmaster] = 4, [CustomRoles.Nekomata] = 4, [CustomRoles.SpectreImmoralist] = 5,
        [CustomRoles.SeeingOff] = 6, [CustomRoles.Stray] = 6, [CustomRoles.Spectre] = 7,
    };

    public static int Of(CustomRoles role, string title)
    {
        if (role.IsNewRole()) return New;
        if (string.IsNullOrEmpty(title)) return Other;
        char c = title[0];
        if (c is >= 'A' and <= 'Z' or >= 'a' and <= 'z') return Latin(c);
        if (c is >= 'ァ' and <= 'ヴ') c = (char)(c - 'ァ' + 'ぁ');
        for (int i = 0; i < Kana.Length; i++)
            if (Kana[i].IndexOf(c) >= 0) return i;
        return Kanji.TryGetValue(role, out int row) ? row : Other;
    }

    // 英字の名前 (英語の表示) は頭の字ごとに分ける
    private static int Latin(char c) => 100 + char.ToUpperInvariant(c);

    public static string Name(int row) =>
        row == New ? "NEW" : row >= 100 ? ((char)(row - 100)).ToString() : row < Heads.Length ? Heads[row] + "行" : Translator.GetString("MenuStyle.OtherRow");

    public static Color Color(int row) =>
        TownOfHostL.Platform.HtmlColor.TryParse(row == New ? "#ffd54f" : Colors[row >= 100 ? (row - 100) % 10 : row], out var c) ? c : UnityEngine.Color.white;
}
