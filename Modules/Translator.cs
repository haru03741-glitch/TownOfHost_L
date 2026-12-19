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
        /// <summary>訳を読み直す。読めなかったファイルの説明を返す</summary>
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
                LoadCustom(t, map, id);
                System.Threading.Volatile.Write(ref t.Langs[id], map);
                return map;
            }
        }

        // 内蔵の訳。Debug ビルドでは、ビルドした場所にあるソースの訳を重ねる
        static Dictionary<string, string> LoadBuiltin(Tables t, int id, bool addKeys)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            var code = LangFile.CodeOf(id);
            using (var stream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream($"TownOfHost_L.Resources.Lang.{code}.jsonc"))
            {
                if (stream != null)
                {
                    using var reader = new StreamReader(stream, Encoding.UTF8);
                    Merge(t, map, reader.ReadToEnd(), $"{code}.jsonc", addKeys);
                }
            }
#if DEBUG
            MergeFile(t, map, Path.Combine(LangWatcher.SourceDir, code + ".jsonc"), addKeys);
#endif
            return map;
        }

        // 遊ぶ人が置いた訳。.jsonc が .dat より優先
        static void LoadCustom(Tables t, Dictionary<string, string> map, int id)
        {
            LoadDat(t, map, (SupportedLangs)id);
            MergeFile(t, map, $"./{LANGUAGE_FOLDER_NAME}/{LangFile.CodeOf(id)}.jsonc", false);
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
                // 崩れたファイルは丸ごと使わず、残りの訳で続ける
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

        /// <summary>どの言語でも訳さずそのまま出す文字を登録する</summary>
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
        {
            // 名前の組み立てなどで頻繁に呼ばれる。見つかった時は文字列を余計に作らない
            string res = null;
            var t = tables;
            // 訳のある時は 1 回引くだけで済ませる
            bool found = Lang(t, (int)langId) is { } map && map.TryGetValue(str, out res);
            if (!found)
            {
                found = t.Keys.Contains(str);
                // その言語の訳が無い時は英語を出す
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
            var CurrentLanguage = TranslationController.Instance.currentLanguage.languageID;
            var lang = CurrentLanguage;
            if (Main.ForceJapanese.Value && Main.JapaneseRoleName.Value)
                lang = SupportedLangs.Japanese;
            else if (CurrentLanguage == SupportedLangs.Japanese && !Main.JapaneseRoleName.Value)
                lang = SupportedLangs.English;

            return GetString(str, lang);
        }
        // 以前からの形 (1 行に「キー:訳」) の翻訳ファイル
        static void LoadDat(Tables t, Dictionary<string, string> map, SupportedLangs lang)
        {
            string path = $"./{LANGUAGE_FOLDER_NAME}/{lang}.dat";
            if (!File.Exists(path)) return;
            Logger.Info($"カスタム翻訳ファイル「{lang}.dat」を読み込み", "LoadCustomTranslation");
            try
            {
                foreach (var text in File.ReadLines(path, Encoding.UTF8))
                {
                    int colon = text.IndexOf(':');
                    if (colon < 0 || colon == text.Length - 1 || text[colon + 1] == ':') continue;
                    var key = text.Substring(0, colon);
                    if (!t.Keys.Contains(key))
                    {
                        Logger.Warn($"「{key}」は有効なキーではありません。", "LoadCustomTranslation");
                        continue;
                    }
                    map[key] = text.Substring(colon + 1).Replace("\\n", "\n").Replace("\\r", "\r");
                }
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

    /// <summary>翻訳ファイルが保存されたら、ゲームを動かしたまま読み直す</summary>
    public static class LangWatcher
    {
        const int DelayMs = 300; // 保存の途中で読まないように待つ
        static readonly List<FileSystemWatcher> watchers = new();
        static long changedAt; // 0 = 変更なし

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
            if (ours) System.Threading.Interlocked.Exchange(ref changedAt, Environment.TickCount64);
        }

        /// <summary>毎フレーム呼ぶ。変わっていなければ何もしない</summary>
        public static void Poll()
        {
            var at = System.Threading.Interlocked.Read(ref changedAt);
            if (at == 0 || Environment.TickCount64 - at < DelayMs) return;
            if (System.Threading.Interlocked.CompareExchange(ref changedAt, 0, at) != at) return;
            Reload();
        }

        public static void Reload()
        {
            var errors = Translator.LoadLangs();
            if (errors.Count == 0) Logger.SendInGame("Reloaded Custom Translation File");
            foreach (var error in errors.Take(3)) Logger.SendInGame(error);
        }
    }
}
