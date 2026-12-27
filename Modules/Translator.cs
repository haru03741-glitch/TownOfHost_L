using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TownOfHostL.Attributes;
using TownOfHostL.Modules;

namespace TownOfHostL
{
    public static class Translator
    {
        /// <summary>ゲームの言語が日本語か (鯖から来る文の日本語・英語を選ぶ時など)</summary>
        public static bool IsJapanese()
        {
            try { return CurrentLangId() == SupportedLangs.Japanese; }
            catch { return true; }
        }

        // 主スレッドで最後に見たゲームの言語
        static volatile int lastLangId = (int)SupportedLangs.English;
        /// <summary>
        /// ゲームの言語。通信の続き (await の後) などの裏のスレッドでは il2cpp の物に触ると GC で落ちることがあるので、
        /// 主スレッドで最後に見た言語を返す
        /// </summary>
#if DEBUG
        /// <summary>Web の書き出し (WebExport) の間だけ使う言語</summary>
        internal static SupportedLangs? ForcedLang;
#endif
        static SupportedLangs CurrentLangId()
        {
            if (Logger.MainThreadId >= 0 && Environment.CurrentManagedThreadId != Logger.MainThreadId)
                return (SupportedLangs)lastLangId;
#if DEBUG
            if (ForcedLang is SupportedLangs forced) return forced;
#endif
            var id = TranslationController.InstanceExists && TranslationController.Instance.currentLanguage != null ? TranslationController.Instance.currentLanguage.languageID : SupportedLangs.English;
            lastLangId = (int)id;
            return id;
        }

        public const string LANGUAGE_FOLDER_NAME = "Language";

        // 言語ごとの訳。英語と日本語 (キーの一覧を兼ねる) は最初に、ほかの言語は初めて引いた時に読む
        sealed class Tables
        {
            public readonly Dictionary<string, string>[] Langs = new Dictionary<string, string>[LangFile.Languages.Max(l => l.Id) + 1];
            public readonly HashSet<string> Keys = new(StringComparer.Ordinal);
            public readonly List<string> Errors = new();
            // 遊ぶ人が書き換えた文の、元の文 (言語 → キー → 元の文。元が無い言語なら null)
            public readonly Dictionary<string, string>[] Originals = new Dictionary<string, string>[LangFile.Languages.Max(l => l.Id) + 1];
            // 使えなかった文 (キー, 理由)
            public readonly List<(string Key, Modules.LangGuard.Reason Why, SupportedLangs Lang)> Refused = new();
        }
        static volatile Tables tables;
        static readonly object loadLock = new();
        // どの言語でもそのまま出す文字 (声の名前など)
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> literals = new();

        /// <summary>読み直すたびに増える。訳から作った物を覚えておく所が、作り直すきっかけに使う</summary>
        public static int Revision { get; private set; }

        [PluginModuleInitializer]
        public static void Init()
        {
            Logger.Info("Language Dictionary Initialize...", "Translator");
            LoadLangs();
            LangWatcher.Start();
            Logger.Info("Language Dictionary Initialize Finished", "Translator");
        }
        public static List<string> LoadLangs()
        {
            if (!Directory.Exists(LANGUAGE_FOLDER_NAME)) Directory.CreateDirectory(LANGUAGE_FOLDER_NAME);
            lock (loadLock)
            {
                var next = new Tables();
                // 遊ぶ人のファイルのキーが有効かは両方の内蔵の訳が揃ってから決まるので、重ねるのは後
                var ja = LoadBuiltin(next, (int)SupportedLangs.Japanese, true);
                var en = LoadBuiltin(next, (int)SupportedLangs.English, true);
                LoadCustom(next, ja, (int)SupportedLangs.Japanese);
                LoadCustom(next, en, (int)SupportedLangs.English);
                next.Langs[(int)SupportedLangs.Japanese] = ja;
                next.Langs[(int)SupportedLangs.English] = en;
                // 前に引いていた言語も、ここで読み直す (書き間違いをすぐ知らせるため)
                if (tables is { } prev)
                    for (int id = 0; id < next.Langs.Length; id++)
                        if (prev.Langs[id] != null) Lang(next, id);
                tables = next;
                Revision++;
                LangWatcher.RefusedChanged = true;
                return next.Errors;
            }
        }

        static Dictionary<string, string> Lang(Tables t, int id)
        {
            if ((uint)id >= (uint)t.Langs.Length) return null;
            var map = System.Threading.Volatile.Read(ref t.Langs[id]);
            if (map != null) return map;
            lock (loadLock)
            {
                if (t.Langs[id] != null) return t.Langs[id];
                map = LoadBuiltin(t, id, false);
                int before = t.Refused.Count;
                LoadCustom(t, map, id);
                if (t.Refused.Count > before) LangWatcher.RefusedChanged = true;
                System.Threading.Volatile.Write(ref t.Langs[id], map);
                return map;
            }
        }

        // 内蔵の訳。Debug ビルドでは、ビルドした場所にあるソースの訳を重ねる
        static Dictionary<string, string> LoadBuiltin(Tables t, int id, bool addKeys)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            var code = LangFile.CodeOf(id);
            foreach (var (key, value) in Modules.EmbeddedText.Lang(code))
            {
                if (addKeys) t.Keys.Add(key);
                map[key] = value;
            }
#if DEBUG
            MergeFile(t, map, Path.Combine(LangWatcher.SourceDir, code + ".jsonc"), addKeys);
#endif
            Modules.Packs.ApplyTexts(map, code);
            if (id == (int)SupportedLangs.Japanese) Modules.Addons.ApplyTexts(map);
            return map;
        }

        static void LoadCustom(Tables t, Dictionary<string, string> map, int id)
        {
            var custom = new Dictionary<string, string>(StringComparer.Ordinal);
            LoadDat(t, custom, (SupportedLangs)id);
            MergeFile(t, custom, CustomPath(id), false);
            if (custom.Count == 0) return;
            var originals = t.Originals[id] = new Dictionary<string, string>(StringComparer.Ordinal);
            // 日本語と英語を読んでいる途中は、まだ表に入っていないので map が日本語・英語そのもの
            var ja = t.Langs[(int)SupportedLangs.Japanese];
            var en = t.Langs[(int)SupportedLangs.English];
            foreach (var (key, value) in custom)
            {
                map.TryGetValue(key, out var own);
                var olds = new List<string>();
                if (own != null) olds.Add(own);
                if (ja != null && ja != map && OriginalIn(t, ja, (int)SupportedLangs.Japanese, key) is { } j) olds.Add(j);
                if (en != null && en != map && OriginalIn(t, en, (int)SupportedLangs.English, key) is { } e) olds.Add(e);
                var text = value;
                if (text == own) continue;
                if (!LangGuard.Check(key, olds, ref text, out var why)) { t.Refused.Add((key, why, (SupportedLangs)id)); continue; }
                originals[key] = own;
                map[key] = text;
            }
        }
        static string OriginalIn(Tables t, Dictionary<string, string> map, int id, string key)
            => t.Originals[id] is { } o && o.TryGetValue(key, out var s) ? s : map.GetValueOrDefault(key);

        static string CustomPath(int id) => $"./{LANGUAGE_FOLDER_NAME}/{LangFile.CodeOf(id)}.jsonc";

        // 使わなかった文を記録し、部屋に入った時に出す知らせを返す (無ければ null)
        internal static string RefusedNotice()
        {
            var t = tables;
            if (t.Refused.Count == 0) return null;
            foreach (var (key, why, _) in t.Refused.Take(20)) Logger.Warn($"書き換えた文「{key}」は使いません: {why}", "LangGuard");
            Logger.Warn($"使わなかった文は {t.Refused.Count} 個です", "LangGuard");
            return string.Format(GetString("LangGuard.Notice"), t.Refused.Count,
                string.Join("\n", t.Refused.Take(5).Select(r => $"・{r.Key}: {r.Why}")) + (t.Refused.Count > 5 ? "\n…" : ""));
        }

        // ---- 設定画面の「文の書き換え」 ----

        /// <summary>書き換える言語 (画面に出ている言語)</summary>
        public static SupportedLangs EditLang => Main.ForceJapanese.Value ? SupportedLangs.Japanese : CurrentLangId();
        public static IEnumerable<string> AllKeys => tables.Keys;
        public static IReadOnlyList<(string Key, Modules.LangGuard.Reason Why, SupportedLangs Lang)> Refused => tables.Refused;
        /// <summary>書き換えてあるキー</summary>
        public static IEnumerable<string> ChangedKeys(SupportedLangs lang) { Lang(tables, (int)lang); return tables.Originals[(int)lang]?.Keys ?? Enumerable.Empty<string>(); }
        public static bool IsChanged(string key, SupportedLangs lang) => tables.Originals[(int)lang]?.ContainsKey(key) == true;
        /// <summary>元の文 (書き換える前)</summary>
        public static string Original(string key, SupportedLangs lang)
        {
            var t = tables;
            var map = Lang(t, (int)lang);
            return (map == null ? null : OriginalIn(t, map, (int)lang, key))
                ?? OriginalIn(t, t.Langs[(int)SupportedLangs.English], (int)SupportedLangs.English, key)
                ?? OriginalIn(t, t.Langs[(int)SupportedLangs.Japanese], (int)SupportedLangs.Japanese, key) ?? "";
        }

        /// <summary>文を書き換えて Language/言語.jsonc へ保存する。text が null なら元に戻す。できなければ理由を返す</summary>
        public static string SetCustom(string key, string text, SupportedLangs lang)
        {
            var original = Original(key, lang);
            if (text != null)
            {
                if (string.IsNullOrWhiteSpace(text)) return GetString("LangGuard.Empty");
                var olds = new[] { original, Original(key, SupportedLangs.Japanese), Original(key, SupportedLangs.English) }.Where(s => s.Length > 0).ToList();
                if (!LangGuard.Check(key, olds, ref text, out var why)) return why.ToString();
                if (text == original) text = null;
            }
            return Save(lang, new() { [key] = text });
        }
        /// <summary>使えなかった文を、まとめて元に戻す</summary>
        public static string DropRefused()
        {
            string error = null;
            foreach (var group in tables.Refused.GroupBy(r => r.Lang).ToList())
                error ??= Save(group.Key, group.Select(r => r.Key).Distinct().ToDictionary(k => k, _ => (string)null));
            return error;
        }
        // 文 (null は元に戻す) をファイルへ書いて読み直す
        static string Save(SupportedLangs lang, Dictionary<string, string> texts)
        {
            try
            {
                Directory.CreateDirectory(LANGUAGE_FOLDER_NAME);
                var path = CustomPath((int)lang);
                var file = File.Exists(path) ? LangFile.Parse(File.ReadAllText(path, Encoding.UTF8)) : new LangFile();
                file.Entries.RemoveAll(e => texts.ContainsKey(e.Key));
                var dat = DatKeys(lang);
                foreach (var (key, value) in texts)
                {
                    // 前からの形のファイル (.dat) に書いてある文は消さず、元の文で上書きする
                    var text = value ?? (dat.Contains(key) ? Original(key, lang) : null);
                    if (text != null) file.Entries.Add(new LangFile.Entry { Key = key, Value = text });
                }
                File.WriteAllText(path + ".tmp", file.Write(), new UTF8Encoding(false));
                File.Move(path + ".tmp", path, true);
            }
            catch (LangFile.FormatError ex) { return $"{LangFile.CodeOf((int)lang)}.jsonc {ex.Message}"; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
            LangWatcher.SkipOwnSave();
            LoadLangs();
            return null;
        }
        static HashSet<string> DatKeys(SupportedLangs lang)
        {
            var path = $"./{LANGUAGE_FOLDER_NAME}/{lang}.dat";
            return File.Exists(path) ? File.ReadLines(path, Encoding.UTF8).Where(l => l.IndexOf(':') > 0).Select(l => l[..l.IndexOf(':')]).ToHashSet() : new();
        }

        static void MergeFile(Tables t, Dictionary<string, string> map, string path, bool addKeys)
        {
            try
            {
                if (!File.Exists(path)) return;
                Merge(t, map, File.ReadAllText(path, Encoding.UTF8), Path.GetFileName(path), addKeys);
                Logger.Info($"翻訳ファイル「{path}」を読み込み", "Translator");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                t.Errors.Add($"{Path.GetFileName(path)}: {ex.Message}");
                Logger.Warn($"翻訳ファイル「{path}」を開けません: {ex.Message}", "Translator");
            }
        }

        static void Merge(Tables t, Dictionary<string, string> map, string text, string name, bool addKeys)
        {
            LangFile file;
            try { file = LangFile.Parse(text); }
            catch (LangFile.FormatError ex)
            {
                t.Errors.Add($"{name} {ex.Message}");
                Logger.Warn($"翻訳ファイル「{name}」を読めません。{ex.Message}", "Translator");
                return;
            }
            int unknown = 0;
            string firstUnknown = null;
            foreach (var entry in file.Entries)
            {
                if (addKeys) t.Keys.Add(entry.Key);
                else if (!t.Keys.Contains(entry.Key))
                {
                    unknown++;
                    firstUnknown ??= entry.Key;
                    continue;
                }
                if (entry.Value.Length > 0) map[entry.Key] = entry.Value;
            }
            if (unknown > 0) Logger.Warn($"翻訳ファイル「{name}」に有効でないキーが {unknown} 個あります (「{firstUnknown}」など)", "Translator");
        }

        public static void AddLiteral(string text)
        {
            if (!HasString(text)) literals[text] = text;
        }

        public static string GetString(string s, Dictionary<string, string> replacementDic = null)
        {
            var langId = CurrentLangId();
            if (Main.ForceJapanese.Value) langId = SupportedLangs.Japanese;
            string str = GetString(s, langId);
            if (replacementDic != null)
                foreach (var rd in replacementDic)
                {
                    str = str.Replace(rd.Key, rd.Value);
                }
            return str;
        }

        public static bool HasString(string str) => tables is { } t && (t.Keys.Contains(str) || literals.ContainsKey(str));

        public static string GetString(string str, SupportedLangs langId)
            => RoleSet.NameMark(str) is { } mark ? Look(str, langId) + mark : Look(str, langId);

        private static string Look(string str, SupportedLangs langId)
        {
            // 名前の組み立てなどで頻繁に呼ばれる。見つかった時は文字列を余計に作らない
            string res = null;
            str = RoleSet.TextKey(str);
            var t = tables;
            // 訳のある時は 1 回引くだけで済ませる
            bool found = Lang(t, (int)langId) is { } map && map.TryGetValue(str, out res);
            if (!found)
            {
                found = t.Keys.Contains(str);
                if (found) res = $"*{(t.Langs[(int)SupportedLangs.English].TryGetValue(str, out var en) ? en : "")}";
                else if (literals.TryGetValue(str, out res)) return res;
            }
            if (langId == SupportedLangs.Japanese)
            {
                if (Main.IsValentine || Main.IsWhiteDay)
                {
                    res = str switch
                    {
                        "Bakery" => "チョコレート屋",
                        "NBakery" => "(第三)覚醒チョコ屋",
                        "BakeryInfo" => "みんなにチョコレートを配ろう",
                        "BakeryInfoLong" => "生存中、会議はじめにチョコレート屋についてのコメントが流れる。レアコメントあり。\n低確率(設定)で試合途中、第三陣営に変化する。",

                        "PanAliveMessageTitle" => "【チョコ屋生存中】",
                        "PanAlive" =>  "\nチョコレート屋が誰かにチョコを渡しました。\nㅤ",
                        "PanAlive1" => "\nチョコレート屋はチョコを溶かすのに夢中に。\nㅤ",
                        "PanAlive2" => Main.IsValentine ? "\nチョコレート屋はバレンタインで大繁盛。\nㅤ" : "\nチョコレート屋はホワイトデーで大繁盛。\nㅤ",
                        "PanAlive3" => "\nチョコレート屋が板チョコ落として割った。\nㅤ",
                        "PanAlive4" => "\nチョコレート屋はちょこっとおっちょこちょい\nㅤ",
                        "PanAlive5" => Main.IsValentine ? "\nチョコレート屋はバレンタインで大繁盛。\nㅤ" : "\nチョコレート屋はホワイトデーで大繁盛。\nㅤ",
                        "PanAlive6" => Main.IsValentine ? "\nチョコレート屋はバレンタインで大繁盛。\nㅤ" : "\nチョコレート屋はホワイトデーで大繁盛。\nㅤ",
                        "PanAlive7" => "\nﾊｲﾊﾟｰﾁｮｺﾚｰﾄﾄﾘﾌﾟﾙﾝﾙﾝﾗｯｷｰﾊﾋﾟﾈｽ!!!!\nㅤ",
                        "PanAlive8" => "\nチョコレート屋が板チョコ落として割った。\nㅤ",
                        "PanAlive9" => "\nチョコレート屋はチョコを溶かすのに夢中に。\nㅤ",
                        "PanAlive10" => "\nチョコレート屋はちょこっとおっちょこちょい\nㅤ",
                        "PanAlive11" => "\nチョコレート屋は新商品の開発に熱が入る。\nㅤ",
                        "PanAlive12" => "\nチョコレート屋は新商品の開発に熱が入る。\nㅤ",
                        "PanAlive13" => "\nチョコレート屋はチョコを溶かすのに夢中に。\nㅤ",
                        "PanAlive14" => Main.IsValentine ? "\nチョコレート屋はバレンタインで大繁盛。\nㅤ" : "\nチョコレート屋はホワイトデーで大繁盛。\nㅤ",
                        "PanAlive15" => "\nチョコレート屋が板チョコ落として割った。\nㅤ",
                        "PanAlive16" => "\nチョコレート屋はちょこっとおっちょこちょい\nㅤ",
                        "PanAlive17" => Main.IsValentine ? "\nチョコレート屋はバレンタインで大繁盛。\nㅤ" : "\nチョコレート屋はホワイトデーで大繁盛。\nㅤ",
                        "PanAlive18" => Main.IsValentine ? "\nチョコレート屋はバレンタインで大繁盛。\nㅤ" : "\nチョコレート屋はホワイトデーで大繁盛。\nㅤ",
                        "PanAlive19" => "\nﾊｲﾊﾟｰﾁｮｺﾚｰﾄﾄﾘﾌﾟﾙﾝﾙﾝﾗｯｷｰﾊﾋﾟﾈｽ!!!!\nㅤ",
                        "PanAlive20" => "\nチョコレート屋が板チョコ落として割った。\nㅤ",
                        "PanAlive21" => "\nチョコレート屋はチョコを溶かすのに夢中に。\nㅤ",
                        "PanAlive22" => "\nチョコレート屋はちょこっとおっちょこちょい\nㅤ",
                        "PanAlive23" => "\nチョコレート屋は新商品の開発に熱が入る。\nㅤ",
                        "PanAlive24" => "\nチョコレート屋も恋するんだよ、、？\nㅤ大好きな{0}に、本命チョコを。\nㅤ",
                        "PanAlive25" => "\nチョコレート屋も恋するんだよ、、？\nㅤ大好きな{0}に、本命チョコを。\nㅤ",

                        "BakeryChange" => "\nチョコレート屋が覚醒し、ㅤㅤㅤㅤㅤㅤㅤ\nㅤ毒入りチョコレートを開発した。\n次ターン以降、覚醒チョコ屋を追放しないと\nㅤ貰った人は毒が回って死亡してしまう。\nㅤ",
                        "BakeryChangeNow" => "\nチョコレート屋が覚醒し、ㅤㅤㅤㅤㅤㅤㅤ\nㅤ毒入りチョコレートを渡した。\n覚醒チョコ屋を追放しないと\nㅤ貰った人は毒が回って死亡してしまう。\nㅤ",
                        "BakeryChangeNONE" => "\nチョコレート屋は覚醒したにも関わらず\nこのターンの毒入りチョコ作りに失敗した。\nㅤ",

                        _ => res
                    };
                }
                else if (false)
                {
                    res = str switch
                    {
                        "Bakery" => "おにぎり屋",
                        "NBakery" => "(第三)覚醒おにぎり屋",
                        "BakeryInfo" => "みんなにおにぎりを配ろう",
                        "BakeryInfoLong" => "生存中、会議はじめにおにぎり屋についてのコメントが流れる。レアコメントあり。\n低確率(設定)で試合途中、第三陣営に変化する。",
                        "DeathReason.Poisoning" => "激辛死",

                        "PanAliveMessageTitle" => "【おにぎり屋生存中】",
                        "PanAlive"  => "\nおにぎり屋が誰かにおにぎりを渡しました。\nㅤ",
                        "PanAlive1" => "\nおにぎり屋はおにぎりを握るのに夢中に。\nㅤ",
                        "PanAlive2" => "\nおにぎり屋は梅入りおにぎりを渡しました。\nㅤ",
                        "PanAlive3" => "\nおにぎり屋はツナマヨにぎりを渡しました。\nㅤ",
                        "PanAlive4" => "\nおにぎり屋は鮭入りおにぎりを渡しました。\nㅤ",
                        "PanAlive5" => "\nおにぎり屋は昆布おにぎりを渡しました。\nㅤ",
                        "PanAlive6" => "\nおにぎり屋はエビマヨにぎりを渡しました。\nㅤ",
                        "PanAlive7" => "\nﾊｲﾊﾟｰｵﾆｷﾞﾘﾔｻﾝﾄﾘﾌﾟﾙﾝﾙﾝﾗｯｷｰﾊﾋﾟﾈｽ!!!!\nㅤ",
                        "PanAlive8" => "\nおにぎり屋はたらこおにぎりを渡しました。\nㅤ",
                        "PanAlive9" => "\nおにぎり屋は誰かに塩にぎりを渡しました。\nㅤ",
                        "PanAlive10" => "\nおにぎり屋はいくらおにぎりを渡しました。\nㅤ",
                        "PanAlive11" => "\nおにぎり屋は明太子おにぎりを渡しました。\nㅤ",
                        "PanAlive12" => "\nおにぎり屋はおかかおにぎりを渡しました。\nㅤ",
                        "PanAlive13" => "\nおにぎり屋は鶏唐おにぎりを渡しました。\nㅤ",
                        "PanAlive14" => "\nおにぎり屋は焼肉おにぎりを渡しました。\nㅤ",
                        "PanAlive15" => "\nおにぎり屋はねぎとろにぎりを渡しました。\nㅤ",
                        "PanAlive16" => "\nおにぎり屋はしらすおにぎりを渡しました。\nㅤ",
                        "PanAlive17" => "\nﾊｲﾊﾟｰｵﾆｷﾞﾘﾔｻﾝﾄﾘﾌﾟﾙﾝﾙﾝﾗｯｷｰﾊﾋﾟﾈｽ!!!!\nㅤ",
                        "PanAlive18" => "\nおにぎり屋はのり佃煮にぎりを渡しました。\nㅤ",
                        "PanAlive19" => "\nおにぎり屋はエビ天にぎりを渡しました。\nㅤ",
                        "PanAlive20" => "\nおにぎり屋は高菜おにぎりを渡しました。\nㅤ",
                        "PanAlive21" => "\nおにぎり屋は角煮おにぎりを渡しました。\nㅤ",
                        "PanAlive22" => "\nおにぎり屋はおにぎりよりおむすび派。\nㅤ",
                        "PanAlive23" => "\nおにぎり屋はおにぎりよりお寿司派。\nㅤ",
                        "PanAlive24" => "\nおにぎり屋は{0}におにぎり投げた。\nㅤ",
                        "PanAlive25" => "\nおにぎり屋は{0}におにぎり投げた。\nㅤ",

                        "BakeryChange" => "\nおにぎり屋が覚醒し、ㅤㅤㅤㅤㅤㅤㅤ\nㅤ激辛おにぎりを開発した。\n次ターン以降、覚醒おにぎり屋を追放しないと\nㅤ貰った人はあまりの辛さに死亡してしまう。\nㅤ",
                        "BakeryChangeNow" => "\nおにぎり屋が覚醒し、ㅤㅤㅤㅤㅤㅤㅤ\nㅤ激辛おにぎりを渡した。\n覚醒おにぎり屋を追放しないと\nㅤ貰った人はあまりの辛さに死亡してしまう。\nㅤ",
                        "BakeryChangeNONE" => "\nおにぎり屋は覚醒したにも関わらず\nこのターンの激辛おにぎり作りに失敗した。\nㅤ",

                        _ => res
                    };
                }
            }
            if (!found) //translateMapsにない場合、StringNamesにあれば取得する
            {
                vanillaNames ??= BuildVanillaNames();
                if (vanillaNames.TryGetValue(str, out var stringName)) res = GetString(stringName);
            }
            return res ?? $"<INVALID:{str}>";
        }
        // 本編の StringNames を名前から引く表。列挙の全要素を名前にするのは重いので、初めて要る時に 1 回だけ作る
        static System.Collections.Generic.Dictionary<string, StringNames> vanillaNames;
        static System.Collections.Generic.Dictionary<string, StringNames> BuildVanillaNames()
        {
            var map = new System.Collections.Generic.Dictionary<string, StringNames>();
            foreach (var v in EnumHelper.GetAllValues<StringNames>()) map.TryAdd(v.ToString(), v);
            return map;
        }
        // 本編の文字は言語が変わらない限り同じ。ボタンの文字などで毎フレーム引かれるので、言語ごとに覚えておく
        static readonly System.Collections.Generic.Dictionary<StringNames, string> vanillaStrings = new();
        static SupportedLangs vanillaStringsLang = (SupportedLangs)(-1);
        public static string GetString(StringNames stringName)
        {
            var tc = DestroyableSingleton<TranslationController>.Instance;
#if DEBUG
            // Web の書き出しをメニューの前に走らせた時は、本編の文字がまだ引けない
            if (ForcedLang != null && (tc == null || tc.currentLanguage == null)) return VanillaFallback(stringName);
#endif
            var lang = tc.currentLanguage.languageID;
            if (lang != vanillaStringsLang)
            {
                vanillaStrings.Clear();
                vanillaStringsLang = lang;
            }
            if (vanillaStrings.TryGetValue(stringName, out var text)) return text;
            text = tc.GetString(stringName, new Il2CppReferenceArray<Il2CppSystem.Object>((long)0));
            // 翻訳が引けなかった印 (STRMISS) は覚えず、次に引き直す
            if (text != null && !text.StartsWith("STRMISS", StringComparison.Ordinal)) vanillaStrings[stringName] = text;
            return text;
        }
#if DEBUG
        /// <summary>本編の文字が引けない時に使う日本語 (Web の書き出しに出てくる物だけ)</summary>
        internal static readonly System.Collections.Generic.Dictionary<string, string> VanillaJa = new();
        static string VanillaFallback(StringNames n)
        {
            WebMissing.Add(n.ToString());
            return VanillaJa.TryGetValue(n.ToString(), out var t) ? t : n.ToString();
        }
        internal static readonly System.Collections.Generic.HashSet<string> WebMissing = new();
#endif
        public static string GetRoleString(string str)
        {
            return GetString(str, RoleNameLang);
        }
        /// <summary>役職の名前を出す言語</summary>
        public static SupportedLangs RoleNameLang
        {
            get
            {
                var lang = CurrentLangId();
                if (Main.ForceJapanese.Value && Main.JapaneseRoleName.Value) return SupportedLangs.Japanese;
                return lang == SupportedLangs.Japanese && !Main.JapaneseRoleName.Value ? SupportedLangs.English : lang;
            }
        }
        // 以前からの形 (1 行に「キー:訳」) の翻訳ファイル
        static void LoadDat(Tables t, Dictionary<string, string> map, SupportedLangs lang)
        {
            string path = $"./{LANGUAGE_FOLDER_NAME}/{lang}.dat";
            if (!File.Exists(path)) return;
            Logger.Info($"カスタム翻訳ファイル「{lang}.dat」を読み込み", "LoadCustomTranslation");
            int unknown = 0;
            try
            {
                foreach (var text in File.ReadLines(path, Encoding.UTF8))
                {
                    int colon = text.IndexOf(':');
                    if (colon < 0 || colon == text.Length - 1 || text[colon + 1] == ':') continue;
                    var key = text.Substring(0, colon);
                    if (!t.Keys.Contains(key))
                    {
                        unknown++;
                        continue;
                    }
                    map[key] = text.Substring(colon + 1).Replace("\\n", "\n").Replace("\\r", "\r");
                }
                if (unknown > 0) Logger.Warn($"「{lang}.dat」に、今の版には無いキーが {unknown} 個あります", "LoadCustomTranslation");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                t.Errors.Add($"{lang}.dat: {ex.Message}");
                Logger.Warn($"カスタム翻訳ファイル「{lang}.dat」を開けません: {ex.Message}", "LoadCustomTranslation");
            }
        }

        /// <summary>
        /// 今の言語の訳を Language/export_言語.jsonc へ書き出す (名前を 言語.jsonc に変えて直すと、その訳が使われる)。
        /// まだ訳の無い物は Language/todo_言語.jsonc へ、日本語と英語を添えて書き出す
        /// </summary>
        public static void ExportCustomTranslation()
        {
            LoadLangs();
            var t = tables;
            var lang = TranslationController.Instance.currentLanguage.languageID;
            var code = LangFile.CodeOf((int)lang);
            var map = Lang(t, (int)lang);
            if (code == null || map == null) return;
            var master = t.Langs[(int)SupportedLangs.Japanese];
            var english = t.Langs[(int)SupportedLangs.English];
            var export = new LangFile();
            var todo = new LangFile();
            todo.Head.Add($"// \"\" の中に訳を書き、ファイル名を {code}.jsonc に変えると、その訳が使われる");
            todo.Head.Add($"// Fill in the \"\" and rename this file to {code}.jsonc to use your translation in game.");
            foreach (var key in t.Keys)
            {
                if (map.TryGetValue(key, out var text))
                {
                    export.Entries.Add(new LangFile.Entry { Key = key, Value = text });
                    continue;
                }
                bool hasJa = master.TryGetValue(key, out var ja), hasEn = english.TryGetValue(key, out var en);
                if (!hasJa && !hasEn) continue;
                todo.Entries.Add(LangFile.TodoEntry(key, ja, en));
            }
            File.WriteAllText($"./{LANGUAGE_FOLDER_NAME}/export_{code}.jsonc", export.Write());
            File.WriteAllText($"./{LANGUAGE_FOLDER_NAME}/todo_{code}.jsonc", todo.Write());
        }
    }

    public static class LangWatcher
    {
        const int DelayMs = 300; // 保存の途中で読まないように待つ
        static readonly List<FileSystemWatcher> watchers = new();
        static long changedAt; // 0 = 変更なし
        static long skipUntil; // 自分で保存した分では読み直さない

        /// <summary>部屋に入った時にホストのチャットへ出す知らせ (使わなかった文がある時)</summary>
        static string notice;
        public static bool RefusedChanged;
        public static void SkipOwnSave() => System.Threading.Interlocked.Exchange(ref skipUntil, Environment.TickCount64 + 1500);

#if DEBUG
        // Debug ビルドは、ビルドした場所の翻訳ファイルをそのまま使う (訳を直すのにビルドが要らない)
        public static readonly string SourceDir = System.Reflection.Assembly.GetExecutingAssembly()
            .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false).Cast<System.Reflection.AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "LangSourceDir")?.Value ?? "";
#endif

        public static void Start()
        {
            Watch(Path.GetFullPath(Translator.LANGUAGE_FOLDER_NAME));
#if DEBUG
            Watch(SourceDir);
#endif
        }

        static void Watch(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                var watcher = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName };
                // 裏のスレッドで呼ばれるので、印を付けるだけにする
                watcher.Changed += (_, e) => Mark(e.Name);
                watcher.Created += (_, e) => Mark(e.Name);
                watcher.Deleted += (_, e) => Mark(e.Name);
                watcher.Renamed += (_, e) => { Mark(e.Name); Mark(e.OldName); };
                watcher.EnableRaisingEvents = true;
                watchers.Add(watcher);
            }
            catch (Exception ex)
            {
                Logger.Warn($"翻訳フォルダ「{dir}」を見張れません: {ex.Message}", "Translator");
            }
        }

        static void Mark(string name)
        {
            var file = Path.GetFileNameWithoutExtension(name ?? "");
            var ext = Path.GetExtension(name ?? "");
            bool ours = ext == ".jsonc" ? LangFile.Languages.Any(l => l.Code == file)
                : ext == ".dat" && Enum.TryParse<SupportedLangs>(file, true, out _);
            if (ours && Environment.TickCount64 > System.Threading.Interlocked.Read(ref skipUntil)) System.Threading.Interlocked.Exchange(ref changedAt, Environment.TickCount64);
        }

        /// <summary>毎フレーム呼ぶ。変わっていなければ何もしない</summary>
        public static void Poll()
        {
            if (RefusedChanged) { RefusedChanged = false; notice = Translator.RefusedNotice(); }
            if (notice != null && LobbyBehaviour.Instance && AmongUsClient.Instance && AmongUsClient.Instance.AmHost && PlayerControl.LocalPlayer)
            {
                HostNote.Post(notice);
                notice = null;
            }
            var at = System.Threading.Interlocked.Read(ref changedAt);
            if (at == 0 || Environment.TickCount64 - at < DelayMs) return;
            if (System.Threading.Interlocked.CompareExchange(ref changedAt, 0, at) != at) return;
            Reload();
        }

        static string shownErrors = "";
        /// <summary>
        /// 翻訳を読み直す。ファイルが変わって自動で読み直した時は、うまくいったら画面には何も出さない
        /// (赤い知らせなので、保存のたびに出るとエラーに見える)。byKey = F5+T で自分で読み直した時だけ、読めたことも出す
        /// </summary>
        public static void Reload(bool byKey = false)
        {
            var errors = Translator.LoadLangs();
            Logger.Info($"翻訳を読み直しました (読めない物 {errors.Count} 個)", "Translator");
            if (byKey && errors.Count == 0) Logger.SendInGame(Translator.GetString("LangReloaded"));
            // 同じエラーは、直すまで 1 回だけ出す
            var all = string.Join("\n", errors);
            if (!byKey && all == shownErrors) return;
            shownErrors = all;
            foreach (var error in errors.Take(3)) Logger.SendInGame(error);
        }
    }
}
