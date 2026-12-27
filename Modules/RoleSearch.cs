using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

/// <summary>
/// 役職を名前で引く時の、名前の揃え方と別名 (よみ・略称・当て字) の一覧。
/// /h r・/r・/sr・推測 (/bt) など、役職名を打つ所はすべて ChatCommands.FindRoles からここを通る
/// </summary>
public static class RoleSearch
{
    private static readonly Regex Tag = new("<[^>]*>", RegexOptions.Compiled);

    /// <summary>
    /// 比べるための形に揃える。色などのタグを外し、全角/半角・大文字/小文字・ひらがな/カタカナ・ヴ/バ行をまとめ、
    /// 長音・空白・記号を落とす (「すないぱー」「ｽﾅｲﾊﾟｰ」「スナイパ」→ スナイパ)
    /// </summary>
    public static string Normalize(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        text = Tag.Replace(text, "");
        try { text = text.Normalize(NormalizationForm.FormKC); }
        catch
        {
            // 正規化が使えない時は全角英数だけ半角にする
            var chars = text.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (chars[i] is >= '！' and <= '～') chars[i] = (char)(chars[i] - 0xFEE0);
            text = new string(chars);
        }
        var sb = new StringBuilder(text.Length);
        foreach (var raw in text.ToLowerInvariant())
        {
            var c = raw;
            if (c is >= 'ぁ' and <= 'ゖ') c = (char)(c + 0x60);  // ひらがな → カタカナ
            if (c is 'ー' or '〜' or '～') continue;
            if (!char.IsLetterOrDigit(c)) continue;
            sb.Append(c);
        }
        // ヴァ → バ など (ヴァンパイア・バンパイアを同じにする)
        return sb.ToString()
            .Replace("ヴァ", "バ").Replace("ヴィ", "ビ").Replace("ヴェ", "ベ").Replace("ヴォ", "ボ").Replace("ヴ", "ブ");
    }

    /// <summary>役職ごとの別名。ひらがな/カタカナや長音の違いは Normalize がまとめるので、どちらか一方だけ書けばよい</summary>
    private static readonly Dictionary<CustomRoles, string[]> Aliases = new()
    {
        // ==== バニラ ====
        [CustomRoles.EvilWatcher] = new[] { "イビウォ" },
        [CustomRoles.EvilNekomata] = new[] { "イビ猫", "イビねこ", "イビルねこまた" },
        [CustomRoles.AntiAdminer] = new[] { "アンアド", "アンチアド" },
        [CustomRoles.CursedWolf] = new[] { "じゅろう", "呪い狼", "のろいおおかみ" },
        [CustomRoles.EvilDiviner] = new[] { "イビディバ" },
        [CustomRoles.Telepathisters] = new[] { "テレパシ", "テレシス" },
        [CustomRoles.StrayWolf] = new[] { "はぐれ", "はぐれおおかみ" },
        [CustomRoles.EvilIgnition] = new[] { "イビイグ" },
        [CustomRoles.Escalationer] = new[] { "エスカレ" },
        [CustomRoles.Dollmaster] = new[] { "にんぎょうつかい", "人形" },
        [CustomRoles.MadDictator] = new[] { "マドディク" },
        [CustomRoles.MadScientist] = new[] { "マッドかがくしゃ", "マド科学" },
        [CustomRoles.MadGuesser] = new[] { "マドゲ", "マッゲ", "マドゲス" },
        [CustomRoles.TaskManager] = new[] { "タスマネ" },
        [CustomRoles.SillySheriff] = new[] { "バカシェ", "バカシェリ" },
        [CustomRoles.Nekomata] = new[] { "ねこまた" },
        [CustomRoles.Chairman] = new[] { "チェア" },
        [CustomRoles.SeeingOff] = new[] { "みおくり", "みおくりにん", "見送り" },
        [CustomRoles.Rainbow] = new[] { "にじいろ", "虹色", "虹", "レインボー", "虹色スター", "虹いろスター", "虹スター", "レインボースター", "虹色星", "にじいろ星", "虹星" },
        [CustomRoles.Sympathizer] = new[] { "きょうめいしゃ", "共鳴" },
        [CustomRoles.NiceWatcher] = new[] { "ナイウォ" },
        [CustomRoles.Elder] = new[] { "ちょうろう" },
        [CustomRoles.Hero] = new[] { "えいゆう" },
        [CustomRoles.HomeSecurityGuard] = new[] { "自宅警備", "じたくけいびいん", "自宅" },
        [CustomRoles.SwitchSheriff] = new[] { "スイシェ" },
        [CustomRoles.JSidekick] = new[] { "サイド", "sidekick" },
        [CustomRoles.LoveCutter] = new[] { "ラブカ" },
        [CustomRoles.PlatonicLover] = new[] { "純愛", "じゅんあいしゃ" },
        [CustomRoles.Totocalcio] = new[] { "トトカル", "トト" },
        [CustomRoles.AntiComplete] = new[] { "アンコン" },
        [CustomRoles.Spectre] = new[] { "ようこ" },
        [CustomRoles.SpectreFollower] = new[] { "こぎつね" },
        [CustomRoles.SpectreImmoralist] = new[] { "はいとくしゃ" },
        [CustomRoles.Stray] = new[] { "めいしゃ" },
        [CustomRoles.Sinner] = new[] { "ざいにん" },
        [CustomRoles.Crewmate] = new[] { "クルー", "船員", "crew" },
        [CustomRoles.Impostor] = new[] { "インポ", "インポス" },
        [CustomRoles.Shapeshifter] = new[] { "シェイプ", "シフター" },
        [CustomRoles.Engineer] = new[] { "エンジ" },
        [CustomRoles.Scientist] = new[] { "かがくしゃ" },
        [CustomRoles.GhostGuardianAngel] = new[] { "しゅごてんし", "天使" },
        [CustomRoles.GuardianAngel] = new[] { "しゅごてんし", "天使" },
        [CustomRoles.Noisemaker] = new[] { "ノイズ" },
        [CustomRoles.Detective] = new[] { "たんてい" },

        // ==== インポスター ====
        [CustomRoles.Sniper] = new[] { "スナ", "砂", "狙撃手", "そげきしゅ", "スナイパ" },
        [CustomRoles.BountyHunter] = new[] { "バウハン", "バウンティ" },
        [CustomRoles.FireWorks] = new[] { "花火", "はなび", "はなびしょくにん", "ファイアワークス" },
        [CustomRoles.Mafia] = new[] { "マフィ" },
        [CustomRoles.SerialKiller] = new[] { "シリキラ", "シリアルキラ" },
        [CustomRoles.ShapeMaster] = new[] { "シェイマス", "シェイプマス" },
        [CustomRoles.Vampire] = new[] { "バンプ", "吸血鬼", "きゅうけつき", "ヴァンパ" },
        [CustomRoles.Witch] = new[] { "魔女", "まじょ" },
        [CustomRoles.Warlock] = new[] { "ウォロ", "ウォーロ" },
        [CustomRoles.Mare] = new[] { "メア" },
        [CustomRoles.Puppeteer] = new[] { "パペ", "パペット" },
        [CustomRoles.TimeThief] = new[] { "タイシ", "タイムシ" },
        [CustomRoles.EvilTracker] = new[] { "イビトラ" },
        [CustomRoles.Stealth] = new[] { "ステル" },
        [CustomRoles.Insider] = new[] { "インサ" },
        [CustomRoles.EvilGuesser] = new[] { "イビゲ", "イビルゲ", "イビゲス" },
        [CustomRoles.SelfBomber] = new[] { "自爆", "じばくま" },
        [CustomRoles.CharismaStar] = new[] { "カリスマ" },
        [CustomRoles.EvilHacker] = new[] { "イビハ", "イビハカ" },
        [CustomRoles.Evilgambler] = new[] { "イビギャン", "ギャンブラー" },
        [CustomRoles.Samurai] = new[] { "さむらい" },
        [CustomRoles.HadouHo] = new[] { "はどうほう", "波動" },
        [CustomRoles.Pusher] = new[] { "突き落とし", "つきおとし", "つきおとしし" },
        [CustomRoles.Bomber] = new[] { "爆弾", "ばくだんま" },
        [CustomRoles.Tairou] = new[] { "たいろう" },
        [CustomRoles.Assassin] = new[] { "アサシ" },
        [CustomRoles.Magician] = new[] { "マジシャ" },
        [CustomRoles.Destroyer] = new[] { "デスト" },
        [CustomRoles.Whiteshark] = new[] { "ホオジロ", "サメ", "鮫" },
        [CustomRoles.ParentWolf] = new[] { "おやおおかみ" },
        [CustomRoles.ChildWolf] = new[] { "こおおかみ" },
        [CustomRoles.Confiner] = new[] { "とじこめや", "閉じ込め" },
        [CustomRoles.Kamikakushi] = new[] { "かみかくし" },
        [CustomRoles.GrimReaper] = new[] { "しにがみ" },
        [CustomRoles.DoppelGanger] = new[] { "ドッペル" },

        // ==== マッドメイト ====
        [CustomRoles.Madmate] = new[] { "マッド", "マドメ", "狂人", "きょうじん" },
        [CustomRoles.MadGuardian] = new[] { "マドガ", "マッガ", "マドガデ" },
        [CustomRoles.MadSnitch] = new[] { "マドスニ", "マッスニ" },
        [CustomRoles.MadSheriff] = new[] { "マドシェ", "マッシェ", "マドシェリ" },
        [CustomRoles.MadJester] = new[] { "マドジェス", "マッジェス" },
        [CustomRoles.SKMadmate] = new[] { "サイドキックマッド", "skマッド" },

        // ==== クルー ====
        [CustomRoles.Sheriff] = new[] { "シェ", "シェリ", "保安官", "ほあんかん" },
        [CustomRoles.Mayor] = new[] { "メイ", "市長", "しちょう" },
        [CustomRoles.Snitch] = new[] { "スニ" },
        [CustomRoles.Bait] = new[] { "ベイ" },
        [CustomRoles.Lighter] = new[] { "ライタ" },
        [CustomRoles.SabotageMaster] = new[] { "サボマス", "サボマ", "サボタージュ" },
        [CustomRoles.SpeedBooster] = new[] { "スピブ", "スピブー", "スピード" },
        [CustomRoles.Trapper] = new[] { "トラッパ" },
        [CustomRoles.Dictator] = new[] { "ディクテ" },
        [CustomRoles.Doctor] = new[] { "ドク", "医者", "いしゃ" },
        [CustomRoles.Seer] = new[] { "シア" },
        [CustomRoles.TimeManager] = new[] { "タイマネ" },
        [CustomRoles.Bakery] = new[] { "パン", "ぱんや" },
        [CustomRoles.FortuneTeller] = new[] { "占い", "うらないし", "占" },
        [CustomRoles.Psychic] = new[] { "霊媒", "れいばいし" },
        [CustomRoles.Nimrod] = new[] { "ニム" },
        [CustomRoles.NiceGuesser] = new[] { "ナイゲ", "ナイスゲ", "ナイゲス" },
        [CustomRoles.NiceHacker] = new[] { "ナイハ", "ナイハカ" },
        [CustomRoles.Sage] = new[] { "けんじゃ" },
        [CustomRoles.MeetingSheriff] = new[] { "ミーシェ", "ミテシェ", "会議シェリフ" },
        [CustomRoles.Balancer] = new[] { "てんびん" },
        [CustomRoles.VillageChief] = new[] { "そんちょう" },
        [CustomRoles.Guardian] = new[] { "しゅごしゃ" },
        [CustomRoles.Walkure] = new[] { "ワルキュ" },
        [CustomRoles.SheriffHadouHo] = new[] { "波動シェ", "はどうほうシェリフ" },
        [CustomRoles.Fanatic] = new[] { "もうしんしゃ" },
        [CustomRoles.Onmyoji] = new[] { "おんみょうじ" },
        [CustomRoles.Shikigami] = new[] { "しきがみ" },
        [CustomRoles.Amanojaku] = new[] { "あまのじゃく" },

        // ==== 第三陣営 ====
        [CustomRoles.Jester] = new[] { "ジェス", "てるてる" },
        [CustomRoles.Opportunist] = new[] { "オポ", "オポチュ" },
        [CustomRoles.Terrorist] = new[] { "テロ" },
        [CustomRoles.Executioner] = new[] { "エクスキュ", "処刑人", "しょけいにん" },
        [CustomRoles.Arsonist] = new[] { "アーソ", "放火魔", "ほうかま" },
        [CustomRoles.Egoist] = new[] { "エゴ" },
        [CustomRoles.Jackal] = new[] { "ジャッカ", "ジャカル" },
        [CustomRoles.SchrodingerCat] = new[] { "シュレ", "シュレ猫", "シュレねこ" },
        [CustomRoles.Workaholic] = new[] { "ワカホリ", "ワーカホ" },
        [CustomRoles.DarkHide] = new[] { "ダクハイ", "ダーハイ" },
        [CustomRoles.Lawyer] = new[] { "べんごし" },
        [CustomRoles.Pursuer] = new[] { "ついせきしゃ" },
        [CustomRoles.God] = new[] { "かみ", "ゴッド" },
        [CustomRoles.Ogre] = new[] { "おに", "オーガ" },
        [CustomRoles.Pirate] = new[] { "かいぞく" },
        [CustomRoles.PlagueDoctor] = new[] { "ペスト" },
        [CustomRoles.PavlovDog] = new[] { "パブ犬" },
        [CustomRoles.King] = new[] { "くんりんしゃ" },
        [CustomRoles.Sacrificer] = new[] { "さくりふぁいさー", "ぎせい" },
        [CustomRoles.TimeBomber] = new[] { "じげんばくだんま", "ばくだん" },
        [CustomRoles.LighthouseKeeper] = new[] { "とうだいもり", "とうだい" },
        [CustomRoles.Gambler] = new[] { "ぎゃんぶらー", "かけ" },
        [CustomRoles.Drifter] = new[] { "ひょうりゅうしゃ", "ひょうりゅう" },
        [CustomRoles.Null] = new[] { "ぬる" },
        [CustomRoles.RaccoonParent] = new[] { "あらいぐま" },
        [CustomRoles.RaccoonChild] = new[] { "あらいぐまのこ" },
        [CustomRoles.BountyGuesser] = new[] { "ばうんてぃげっさー", "ばうげ" },
        [CustomRoles.Autocrat] = new[] { "どくさいしゃ" },
        [CustomRoles.Strawdoll] = new[] { "わらにんぎょう", "藁" },
        [CustomRoles.WolfBoy] = new[] { "おおかみしょうねん" },
        [CustomRoles.Amnesiac] = new[] { "きおくそうしつしゃ", "記憶喪失" },

        // ==== 属性 ====
        [CustomRoles.LastImpostor] = new[] { "ラスイン", "ラストイン" },
        [CustomRoles.LastNeutral] = new[] { "ラスニュ" },
        [CustomRoles.CompleteCrew] = new[] { "コンクル", "コンプクルー" },
        [CustomRoles.Lovers] = new[] { "恋人", "こいびと", "ラバ" },
        [CustomRoles.Workhorse] = new[] { "ワクホ" },
        [CustomRoles.TieBreaker] = new[] { "タイブレ" },
        [CustomRoles.PlusVote] = new[] { "プラボ" },
        [CustomRoles.Revenger] = new[] { "リベ" },
        [CustomRoles.Sunglasses] = new[] { "グラサン" },
        [CustomRoles.Archenemy] = new[] { "しゅくてき" },
        [CustomRoles.MechanicalDeafness] = new[] { "きかいおんち" },
        [CustomRoles.Bipolar] = new[] { "そうきょくせい" },
    };

    private static Dictionary<CustomRoles, string[]> normalizedAliases;

    public static IEnumerable<string> NormalizedAliases(CustomRoles role)
    {
        normalizedAliases ??= Aliases.ToDictionary(kv => kv.Key, kv => kv.Value.Select(Normalize).Where(a => a.Length > 0).ToArray());
        return normalizedAliases.TryGetValue(role, out var list) ? list : Array.Empty<string>();
    }

    /// <summary>
    /// 候補 (役職と、その名前の一覧) から入力に当たる物を探す。
    /// 1. どれかの名前・別名・短縮名と揃えた形で完全一致 → 2. 前方一致 → 3. 表示名・内部名の部分一致 の順に見て、
    /// 最初に当たった段の物をすべて返す
    /// </summary>
    public static List<CustomRoles> Find(string input, IEnumerable<(CustomRoles role, IEnumerable<string> names, IEnumerable<string> shortNames)> candidates)
    {
        var result = new List<CustomRoles>();
        var key = Normalize(input?.Trim());
        if (key.Length == 0) return result;

        var list = candidates.Select(c =>
        {
            var names = c.names.Select(Normalize).Where(n => n.Length > 0).Distinct().ToArray();
            var shorts = c.shortNames.Select(Normalize).Concat(NormalizedAliases(c.role)).Where(n => n.Length > 0).Distinct().ToArray();
            return (c.role, names, shorts);
        }).ToList();

        void Tier(Func<(CustomRoles role, string[] names, string[] shorts), bool> hit)
        {
            if (result.Count > 0) return;
            foreach (var c in list)
                if (hit(c) && !result.Contains(c.role)) result.Add(c.role);
        }
        Tier(c => c.names.Contains(key) || c.shorts.Contains(key));
        Tier(c => c.names.Any(n => n.StartsWith(key, StringComparison.Ordinal)) || c.shorts.Any(n => n.StartsWith(key, StringComparison.Ordinal)));
        Tier(c => c.names.Any(n => n.Contains(key, StringComparison.Ordinal)));
        return result;
    }
}
