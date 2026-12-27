using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL
{
    [HarmonyPatch]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    public class ModUpdater
    {
        internal static readonly string URL = "https://api.github.com/repos/haru03741-glitch/TownOfHost_L";
        public static bool hasUpdate = false;
        public static bool isBroken = false;
        public static bool isChecked = false;
        public static Version latestVersion = null;
        public static string latestTitle = null;
        public static string downloadUrl = null;
        public static GenericPopup InfoPopup;

        [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.Start)), HarmonyPostfix, HarmonyPriority(Priority.LowerThanNormal)]
        public static void StartPostfix()
        {
            DeleteOldDLL();
            Modules.PackageSync.OnMenuStart();
            InfoPopup = UnityEngine.Object.Instantiate(Twitch.TwitchManager.Instance.TwitchPopup);
            InfoPopup.name = "InfoPopup";
            InfoPopup.TextAreaTMP.GetComponent<RectTransform>().sizeDelta = new(2.5f, 2f);
#if ANDROID
            // スマホではランチャーが目録から更新を配る。ここで落とすと PC 用の DLL でランチャーの置いた物を上書きしてしまう
            isChecked = true;
#endif
            // 手元の版は、公開中の版で上書きしないように問い合わせない
            if (Main.IsPrivateBuild && Main.BetaBuildURL.Value == "") isChecked = true;
            // 問い合わせはメインスレッドで待たず、終わったらメニューの LateUpdate で読んでボタンへ反映する
            if (!isChecked && checkTask == null)
            {
                // 設定と本編の値はメインスレッドで読んでから渡す (問い合わせはスレッドプールで動く)
                checkBetaUrl = Main.BetaBuildURL.Value;
                checkPlatform = Constants.GetPlatformType();
                isChecked = true;
                string url = checkBetaUrl != "" ? checkBetaUrl : URL + "/releases/latest";
                checkTask = Task.Run(() => FetchRelease(url));
            }
            if (checkTask == null) ShowUpdateButton();
        }
        // 裏のスレッドでは文字列を取ってくるだけにする。JSON を読む Newtonsoft は本編の il2cpp の物で、
        // il2cpp に登録されていないスレッドで il2cpp の物を作ると、そこで GC が走った時にゲームが落ちる
        // ("Fatal error in GC: Collecting from unknown thread")。Unity の物・ログ・翻訳もメインスレッドで触る
        private static Task<(string Body, string Error)> checkTask;
        private static string checkBetaUrl;
        private static Platforms checkPlatform;
        private static Task<bool> downloadTask;
        private static string downloadError;

        [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.LateUpdate)), HarmonyPostfix]
        public static void LateUpdatePostfix()
        {
            Modules.PackageSync.OnMenuUpdate();
            PulseUpdateButton();
            if (downloadTask is { IsCompleted: true })
            {
                bool ok = downloadTask.Status == TaskStatus.RanToCompletion && downloadTask.Result;
                downloadTask = null;
                if (packageError != null) Logger.Warn($"BepInEx 一式を更新できませんでした。\n{packageError}", "DownloadDLL");
                try { Modules.PackageSync.Finish(packageResult); }
                catch (Exception ex) { Logger.Error(ex.ToString(), "PackageSync"); }
                if (!ok) Logger.Error($"ダウンロードに失敗しました。\n{downloadError}", "DownloadDLL", false);
                ShowPopup(GetString(ok ? "updateRestart" : "updateManually"), true);
            }
            if (checkTask is not { IsCompleted: true }) return;
            var (body, error) = checkTask.Status == TaskStatus.RanToCompletion ? checkTask.Result : (null, checkTask.Exception?.ToString());
            checkTask = null;
            CheckRelease(body, error, checkBetaUrl != "", checkPlatform);
            ShowUpdateButton();
        }
        internal static void ShowUpdateButton()
        {
            var button = MainMenuManagerPatch.UpdateButton;
            if (Templates.SimpleButton.IsNullOrDestroyed(button)) return;
            button.Button.gameObject.SetActive(hasUpdate);
            button.Label.SetText($"<b>{string.Format(GetString("ModUpdate.Button"), $"<color=#fff27a>{latestTitle}</color>")}</b>\n<size=58%><color=#e8fff0>{GetString("ModUpdate.Sub")}</color></size>");
        }
#if DEBUG
        /// <summary>試験用: 更新があることにしてボタンを出す (DevBridge の showupdate)</summary>
        public static void DebugShowUpdate(string title)
        {
            hasUpdate = true;
            latestTitle = title;
            ShowUpdateButton();
        }
#endif
        /// <summary>更新のボタンを少しだけ大きくしたり戻したりして、目に入るようにする</summary>
        private static void PulseUpdateButton()
        {
            var button = MainMenuManagerPatch.UpdateButton;
            bool shown = !Templates.SimpleButton.IsNullOrDestroyed(button) && button.Button.gameObject.activeSelf;
            // 同じ場所のあいさつは、ボタンが出ている間だけ隠す
            if (CredentialsPatch.Greeting && CredentialsPatch.Greeting.gameObject.activeSelf == shown) CredentialsPatch.Greeting.gameObject.SetActive(!shown);
            if (!shown) return;
            float s = 1f + 0.035f * Mathf.Sin(Time.time * 3.2f);
            button.Button.transform.localScale = new Vector3(s, s, 1f);
        }
        // スレッドプールで動く。管理コードだけを使う (il2cpp・Unity・ログ・翻訳は触らない)
        internal static async Task<(string Body, string Error)> FetchRelease(string url)
        {
            try
            {
                // GitHub に届かない時に、更新の有無が決まらないまま長く待たないよう短く切る
                using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(5) };
                client.DefaultRequestHeaders.Add("User-Agent", "TownOfHost Updater");
                using var response = await client.GetAsync(new Uri(url), HttpCompletionOption.ResponseContentRead).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode || response.Content == null) return (null, $"ステータスコード: {response.StatusCode}");
                return (await response.Content.ReadAsStringAsync().ConfigureAwait(false), null);
            }
            catch (Exception ex)
            {
                return (null, ex.ToString());
            }
        }

        // メインスレッドで、取ってきた中身を読む
        internal static bool CheckRelease(string result, string error, bool beta, Platforms platform)
        {
            if (result == null)
            {
                isBroken = true;
                Logger.Error($"リリースのチェックに失敗しました。\n{error}", "CheckRelease", false);
                return false;
            }
            try
            {
                JObject data = JObject.Parse(result);
                if (beta)
                {
                    latestTitle = data["name"].ToString();
                    downloadUrl = data["url"].ToString();
                    hasUpdate = latestTitle != ThisAssembly.Git.Commit;
                }
                else
                {
                    latestVersion = new(data["tag_name"]?.ToString().TrimStart('v'));
                    latestTitle = $"v{latestVersion}";
                    JArray assets = data["assets"].Cast<JArray>();
                    for (int i = 0; i < assets.Count; i++)
                    {
                        if (assets[i]["name"].ToString() == "TownOfHost_L-Steam.dll" && platform == Platforms.StandaloneSteamPC)
                        {
                            downloadUrl = assets[i]["browser_download_url"].ToString();
                            break;
                        }
                        if (assets[i]["name"].ToString() == "TownOfHost_L-Epic.dll" && platform == Platforms.StandaloneEpicPC)
                        {
                            downloadUrl = assets[i]["browser_download_url"].ToString();
                            break;
                        }
                        if (assets[i]["name"].ToString() is "TownOfHost_L.dll" || assets[i]["name"].ToString() == $"TownOfHost_L-v{latestVersion}.dll")
                            downloadUrl = assets[i]["browser_download_url"].ToString();
                    }
                    hasUpdate = latestVersion.CompareTo(Main.version) > 0;
                }
                if (downloadUrl == null)
                {
                    Logger.Error("ダウンロードURLを取得できませんでした。", "CheckRelease");
                    return false;
                }
                isChecked = true;
                isBroken = false;
            }
            catch (Exception ex)
            {
                isBroken = true;
                Logger.Error($"リリースのチェックに失敗しました。\n{ex}", "CheckRelease", false);
                return false;
            }
            return true;
        }
        public static void StartUpdate(string url)
        {
            ShowPopup(GetString("updatePleaseWait"));
            // ダウンロードは裏のスレッドで、終わりの知らせはメニューの LateUpdate で出す
            string current = Assembly.GetExecutingAssembly().Location;
            string version = latestVersion?.ToString();
            // BepInEx 一式も新しいバージョンの物に揃える。揃えられなくても、次の起動でやり直す
            bool sync = checkBetaUrl == "" && version != null && Modules.PackageSync.Supported(out _);
#if DEBUG
            sync = false;
#endif
            downloadTask ??= Task.Run(async () =>
            {
                if (!await DownloadDLL(url, current).ConfigureAwait(false)) return false;
                if (sync)
                {
                    try { packageResult = await Modules.PackageSync.SyncAsync(version, null).ConfigureAwait(false); }
                    catch (Exception ex) { packageError = ex.ToString(); }
                }
                return true;
            });
        }
        private static Modules.PackageSync.Result packageResult;
        private static string packageError;
        public static void DeleteOldDLL()
        {
            try
            {
                foreach (var path in Directory.EnumerateFiles(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "*.bak"))
                {
                    Logger.Info($"{Path.GetFileName(path)}を削除", "DeleteOldDLL");
                    File.Delete(path);
                }
            }
            catch
            {
                Logger.Error("削除に失敗しました", "DeleteOldDLL");
            }
            return;
        }
        // スレッドプールで動く。管理コードだけを使う
        private static async Task<bool> DownloadDLL(string url, string current)
        {
            string path = Path.Combine(Path.GetDirectoryName(current), "TownOfHost_L.dll");
            string tempPath = path + ".download", backup = current + ".bak";
            try
            {
                using HttpClient client = new();
                using var response = await client.GetAsync(url).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    // 途中で切れた時に壊れた DLL が plugins に残らないよう、別名に書き終えてから置き換える
                    using (var content = response.Content)
                    using (var stream = content.ReadAsStream())
                    using (var file = new FileStream(tempPath, FileMode.Create, FileAccess.Write))
                    {
                        stream.CopyTo(file);
                    }
                    // 動いている DLL は、新しい物を取り終えてから退避する (取れなかった時に MOD の無い状態で残さない)
                    File.Move(current, backup, true);
                    try { File.Move(tempPath, path, true); }
                    catch
                    {
                        File.Move(backup, current);
                        throw;
                    }
                    return true;
                }
                downloadError = $"ステータスコード: {response.StatusCode}";
            }
            catch (Exception ex)
            {
                downloadError = ex.ToString();
                try { File.Delete(tempPath); } catch { }
            }
            return false;
        }
        // 更新の知らせの最中は重ねない
        public static bool CanShowNotice => downloadTask == null && InfoPopup && !InfoPopup.gameObject.activeSelf;
        // 運営からのお知らせ: 下のボタンを「閉じる」にして、押したら小窓を消す
        public static void ShowNotice(string message) => ShowNotice(message, GetString("Notice.Close"), null);
        // 下のボタンの字と押した時の動きを選べる知らせ (動きが無ければ閉じるだけ)
        public static void ShowNotice(string message, string buttonText, Action onClick)
        {
            ShowPopup(message);
            var button = InfoPopup != null ? InfoPopup.transform.FindChild("ExitGame") : null;
            if (button == null) return;
            button.gameObject.SetActive(true);
            var tr = button.GetComponentInChildren<TextTranslatorTMP>();
            if (tr != null)
            {
                tr.enabled = false;
                var tmp = tr.GetComponent<TMPro.TMP_Text>();
                if (tmp != null) tmp.text = buttonText;
            }
            var pb = button.GetComponent<PassiveButton>();
            pb.OnClick = new();
            pb.OnClick.AddListener(onClick ?? (Action)CloseNotice);
        }
        public static void CloseNotice()
        {
            if (InfoPopup != null) InfoPopup.Close();
        }
        private static void ShowPopup(string message, bool showButton = false)
        {
            if (InfoPopup != null)
            {
                InfoPopup.Show(message);
                var button = InfoPopup.transform.FindChild("ExitGame");
                if (button != null)
                {
                    button.gameObject.SetActive(showButton);
                    var translator = button.GetComponentInChildren<TextTranslatorTMP>();
                    translator.enabled = true;
                    translator.TargetText = StringNames.QuitLabel;
                    translator.ResetText();
                    button.GetComponent<PassiveButton>().OnClick = new();
                    button.GetComponent<PassiveButton>().OnClick.AddListener((Action)(() =>
                    {
                        Application.OpenURL("https://github.com/haru03741-glitch/TownOfHost_L/releases/latest");
                        Application.Quit();
                    }));
                }
            }
        }
    }
}