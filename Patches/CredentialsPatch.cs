using System;
using System.Globalization;
using System.Linq;
using System.Text;
using HarmonyLib;
using TMPro;
using UnityEngine;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Templates;
using static TownOfHostL.Translator;
using TownOfHostL.Roles.Crewmate;

using TownOfHostL.Core.Modes;

namespace TownOfHostL
{
    [HarmonyPatch]
    [PatchBundle(PatchBundles.Standard)]
    public static class CredentialsPatch
    {
        public static SpriteRenderer TohLogo { get; private set; }
        /// <summary>ロゴの下のあいさつ (更新のボタンが出ている間は隠す)</summary>
        internal static TextMeshPro Greeting;

        // 自分の画面に描くだけなので、本編のかくれんぼで休んでいる間も出す
        [PatchBundle(PatchBundles.Core)]
        [HarmonyPatch(typeof(PingTracker), nameof(PingTracker.Update))]
        class PingTrackerUpdatePatch
        {
            static StringBuilder sb = new();
            /// <summary>ロビーの警告を宣言した役職。役職の登録は起動時に揃うので、最初に使う時に 1 回だけ組む</summary>
            static SimpleRoleInfo[] rolesWithLobbyWarning;
            static int warningRoleCount;
            static PingTracker aspectOwner;
            static AspectPosition aspect;
            static bool aspectSaved;
            static AspectPosition.EdgeAlignments baseAlign;
            static void Postfix(PingTracker __instance)
            {
                bool inMenu = !AmongUsClient.Instance || AmongUsClient.Instance.GameState == InnerNet.InnerNetClient.GameStates.NotJoined;
                __instance.text.alignment = inMenu ? TextAlignmentOptions.BottomRight : TextAlignmentOptions.TopRight;

                // 位置調整
                // 毎フレーム通るので、部品は PingTracker が替わった時だけ引き直す
                if (aspectOwner != __instance)
                {
                    aspectOwner = __instance; aspect = __instance.GetComponent<AspectPosition>(); pingMesh = __instance.text.GetComponent<MeshRenderer>();
                    nextBuildAt = 0f; nextAvoidAt = 0f; shiftedForButtons = false;
                }
                float now = Time.unscaledTime;
                if (aspect)
                {
                    if (!aspectSaved) { aspectSaved = true; baseAlign = aspect.Alignment; }
                    var align = inMenu ? AspectPosition.EdgeAlignments.RightBottom : baseAlign;
                    var dist = inMenu ? new Vector3(0.35f, 0.12f, 0f) : new Vector3(1.8f, 6.0f, 0f);
                    // ボタンをよけてずらした時は、ずらした距離を保つ (毎フレーム元へ戻さない)
                    var want = !inMenu && shiftedForButtons ? shiftedDist : dist;
                    if (aspect.Alignment != align || aspect.DistanceFromEdge != want)
                    {
                        aspect.Alignment = align;
                        aspect.DistanceFromEdge = want;
                        aspect.AdjustPosition();
                    }
                    // 右上の報告・辞典のボタンに字が重なる時は、字をボタンの左へずらす。測り直しは 0.25 秒ごと
                    if (!inMenu && now >= nextAvoidAt)
                    {
                        nextAvoidAt = now + 0.25f;
                        AvoidAddedButtons(__instance, dist);
                    }
                }

                // 本編は毎フレーム Ping の字を書き直すので、足す字も毎フレーム付ける。足す字の中身は設定や状態が変わった時にしか変わらないので、組み直すのは 0.25 秒ごと
                if (now >= nextBuildAt)
                {
                    nextBuildAt = now + 0.25f;
                    suffix = BuildSuffix();
                }
                __instance.text.text += suffix;
                // 年越しの最後の 10 秒と、明けた瞬間のあいさつ (画面の真ん中)
                NewYearCountdown.Tick(__instance);
            }
            static bool shiftedForButtons;
            static Vector3 shiftedDist;
            static float nextAvoidAt;
            static MeshRenderer pingMesh;
            // IL2CPP では普通の配列を渡すと写しに書かれて戻らないので、IL2CPP の配列で受ける (使い回す)
            static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> corners;
            static float shiftSign = 1f;
            static void AvoidAddedButtons(PingTracker ping, Vector3 dist)
            {
                try
                {
                    bool has = TownOfHostL.Modules.RoleDictionaryHudButton.TryGetAddedButtonsArea(out var left, out var bottom);
                    if (!has && !shiftedForButtons) return;
                    var t = ping.transform;
                    // TMP_Text.renderer は IL2CPP では古い Component.renderer に当たって例外になるので、部品から直接取る
                    var mr = pingMesh;
                    if (!mr) return;
                    var rb = mr.bounds;
                    // 字の右上の角の、字の位置からのずれ (字の中身が変わっても位置と一緒に動くので、毎フレーム測り直す)
                    float topOff = rb.max.y - t.position.y, rightOff = rb.max.x - t.position.x;
                    // 字の形 (メッシュ) は字を書き換えた後まで古いことがあるので、右上寄せの字の枠の右上の角とも比べ、大きい方を使う
                    corners ??= new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>((long)4);
                    ping.text.rectTransform.GetWorldCorners(corners);
                    topOff = Mathf.Max(topOff, corners[2].y - t.position.y);
                    rightOff = Mathf.Max(rightOff, corners[2].x - t.position.x);
                    // 本来の位置へ戻してから決める (ずらしを積み重ねない)
                    aspect.DistanceFromEdge = dist;
                    aspect.AdjustPosition();
                    shiftedForButtons = false;
                    if (!has) return;
                    var p = t.position;
                    // ボタンより下にある時と、ボタンより左で終わる時は重ならない
                    if (p.y + topOff <= bottom - 0.05f || p.x + rightOff <= left - 0.05f) return;
                    // 字はボタンの左へずらす (右寄せなので、字の右の端をボタンの左の端に合わせる)
                    float need = p.x + rightOff - (left - 0.05f);
                    // 位置を直接動かしても、端に合わせる部品 (AspectPosition) が後で元へ戻すので、端からの距離を変えて動かす。
                    // 距離を足すと左へ行くか右へ行くかは寄せる端で変わるので、動かして確かめ、逆なら向きを替える
                    aspect.DistanceFromEdge = dist + new Vector3(need * shiftSign, 0f, 0f);
                    aspect.AdjustPosition();
                    if (t.position.x > p.x - need * 0.5f)
                    {
                        shiftSign = -shiftSign;
                        aspect.DistanceFromEdge = dist + new Vector3(need * shiftSign, 0f, 0f);
                        aspect.AdjustPosition();
                    }
                    shiftedForButtons = true;
                    shiftedDist = aspect.DistanceFromEdge;
                    if (!avoidLogged) { avoidLogged = true; Logger.Info($"右上の字をボタンの左へ: 字の右 {p.x + rightOff:0.00} → {left - 0.05f:0.00} (字の上 {p.y + topOff:0.00}・ボタンの下 {bottom:0.00})", "Credentials"); }
                }
                catch (System.Exception ex)
                {
                    if (!avoidWarned) { avoidWarned = true; Logger.Warn($"右上の字をボタンからよけられない: {ex.Message}", "Credentials"); }
                }
            }
            static bool avoidWarned, avoidLogged;
            static string suffix = "";
            static float nextBuildAt;
            static string BuildSuffix()
            {
                sb.Clear();

                sb.Append("\r\n").Append(Main.credentialsText);

                // 客の間は自分の設定が部屋に効かないので、設定から出す表示は出さない
                bool asClient = TownOfHostL.Core.VanillaHideAndSeek.IsClientMode;
                if (!asClient && Options.NoGameEnd.GetBool()) sb.Append($"\r\n").Append(Utils.ColorString(Color.red, GetString("NoGameEnd")));
                if (!asClient && ModeCatalog.Current.Label is { } label) sb.Append($"\r\n").Append(Utils.ColorString(label.Color, GetString(label.Key)));
                //if (Options.IsONMode) sb.Append($"\r\n").Append(Utils.ColorString(Utils.GetRoleColor(CustomRoles.ONVillager), GetString("OneNight")));
                // 自分がホストなら MOD は入っている (本編のかくれんぼで立てた部屋では版の登録が走らないので、登録は見ない)
                // 本編のかくれんぼの部屋では、ホストが TOHL でもバージョンの確認を送らず、TOHL を入れたクライアントも MOD なしのクライアントとして動くので出さない
                bool hnsRoom = GameOptionsManager.Instance != null && GameOptionsManager.Instance.currentGameMode == AmongUs.GameOptions.GameModes.HideNSeek;
                if (!GameStates.IsModHost && !hnsRoom && !(AmongUsClient.Instance && AmongUsClient.Instance.AmHost)) sb.Append($"\r\n").Append(Utils.ColorString(Color.red, GetString("Warning.NoModHost")));
                if (DebugModeManager.IsDebugMode) sb.Append("\r\n").Append(Utils.ColorString(Color.green, "デバッグモード"));

                if (GameStates.IsLobby) sb.Append("\r\n").Append(LobbyClock.Text);
                // 年越しまでのカウントダウン (12/26 から)・元日のあいさつ
                if (NewYearCountdown.Line() is { } newYear) sb.Append("\r\n").Append(newYear);

                if (GameStates.IsLobby && !asClient)
                {
                    // 役職が宣言したロビーの警告 (SimpleRoleInfo.LobbyWarning)
                    if (rolesWithLobbyWarning == null || warningRoleCount != CustomRoleManager.AllRolesInfo.Count)
                    {
                        warningRoleCount = CustomRoleManager.AllRolesInfo.Count;
                        rolesWithLobbyWarning = CustomRoleManager.AllRolesInfo.Values.Where(info => info.LobbyWarning != null).ToArray();
                    }
                    foreach (var info in rolesWithLobbyWarning)
                    {
                        if (!info.RoleName.IsEnable() || info.LobbyWarning() is not { } key) continue;
                        sb.Append("\r\n").Append(Utils.ColorString(Color.red, GetString(key)));
                    }
                }

                return sb.ToString();
            }
        }
        [HarmonyPatch(typeof(VersionShower), nameof(VersionShower.Start))]
        [PatchBundle(PatchBundles.Core)]
        class VersionShowerStartPatch
        {
            static string[] mainManuText = {
                "11/20がLのリリース日らしい",
            };

            static TextMeshPro SpecialEventText { get => Greeting; set => Greeting = value; }
            static void Postfix(VersionShower __instance)
            {
                TMPTemplate.SetBase(__instance.text);
                Main.credentialsText = $"<color={Main.ModColor}>{Main.ModName}</color> v{Main.PluginVersion}";
                if (Main.IsPrerelease)
                {
                    Main.credentialsText += $"{Main.PluginSubVersion}";

                    if (!Main.PluginVersionName.IsNullOrWhiteSpace())
                    {
                        Main.credentialsText += $"\r\n<#F39C12>{Main.PluginVersionName}</color>";
                    }
                }
#if DEBUG
                Main.credentialsText += $"\r\n<color={Main.ModColor}>{ThisAssembly.Git.Branch}({ThisAssembly.Git.Commit})</color>";
#endif
                var credentials = TMPTemplate.Create(
                    "TOHCredentialsText",
                    Main.credentialsText.Replace("\r\n", "  "),
                    fontSize: 1.6f,
                    alignment: TextAlignmentOptions.Left,
                    setActive: true);
                credentials.rectTransform.pivot = new Vector2(0f, 0.5f);
                credentials.rectTransform.sizeDelta = new Vector2(8f, 0.3f);
                credentials.transform.position = new Vector3(-1.45f, -2.87f, -2f);

                ErrorText.Create(__instance.text);
                if (Main.hasArgumentException && ErrorText.Instance != null)
                {
                    ErrorText.Instance.AddError(ErrorCode.Main_DictionaryError);
                }

                VersionChecker.Check();
                if (OptionItem.KeyDuplicated)
                {
                    ErrorText.Instance.AddError(ErrorCode.OptionKeyDuplicate);
                }

                if (SpecialEventText == null && TohLogo != null)
                {
                    SpecialEventText = TMPTemplate.Create(
                        "SpecialEventText",
                        "",
                        Color.white,
                        alignment: TextAlignmentOptions.Center,
                        parent: TohLogo.transform);
                    SpecialEventText.name = "SpecialEventText";
                    SpecialEventText.fontSizeMin = 3f;
                    SpecialEventText.alignment = TextAlignmentOptions.Center;
                    SpecialEventText.transform.localPosition = new Vector3(0f, -0.87f, 0f);
                }
                if (SpecialEventText != null)
                {
                    SpecialEventText.enabled = TitleLogoPatch.amongUsLogo != null;
                    SpecialEventText.gameObject.SetActive(true);
                }
                if (Main.IsValentine)
                {
                    SpecialEventText.text = "♥happy Valentine♥";
                    if (CultureInfo.CurrentCulture.Name == "ja-JP")
                        SpecialEventText.text += "<size=60%>\n<color=#b58428>チョコレート屋が\n一年ぶりに帰ってきた！</size></color>";
                    SpecialEventText.color = Utils.GetRoleColor(CustomRoles.Lovers);
                }
                else if (Main.IsWhiteDay)
                {
                    SpecialEventText.text = "♥happy WhiteDay♥";
                    if (CultureInfo.CurrentCulture.Name == "ja-JP")
                        SpecialEventText.text += "<size=60%>\n<color=#b58428>チョコレート屋でお返しを。</size></color>";
                    SpecialEventText.color = Utils.GetRoleColor(CustomRoles.Lovers);
                }
                else if (Main.IsAprilFool)
                {
                    SpecialEventText.text = "★happy Halloween★<size=60%>\n本日限定：ジャック・オー・ランタン復刻登場！</size>";
                    SpecialEventText.color = Utils.GetRoleColor(CustomRoles.JackOLantern);
                }
                else if (Main.IsInitialRelease)
                {
                    SpecialEventText.color = Color.yellow;
                    SpecialEventText.text = $"Happy Birthday to {Main.ModName}!";
                }
                else if (Main.IsHalloween)
                {
                    SpecialEventText.text = "★happy Halloween★";
                    if (CultureInfo.CurrentCulture.Name == "ja-JP")
                        SpecialEventText.text += "<size=60%>\n期間限定：ジャック・オー・ランタン登場！</size>";
                    SpecialEventText.color = Utils.GetRoleColor(CustomRoles.JackOLantern);
                }
                else if (Main.IsChristmas)
                {
                    SpecialEventText.color = Color.yellow;
                    SpecialEventText.text = "★Merry Christmas★";
                    if (CultureInfo.CurrentCulture.Name == "ja-JP")
                        SpecialEventText.text += "<size=60%>\n新インポスター、アドミニスター登場！</size>";
                }
                else if (Modules.WinterEffects.IsNewYear)
                {
                    var today = DateTime.Today;
                    bool soon = today.Month == 12;
                    SpecialEventText.color = Color.yellow;
                    SpecialEventText.text = $"★{GetString(soon ? "Home.NewYearSoon" : "Home.NewYear")}★\n<size=55%>{(soon ? string.Format(GetString("Home.NewYearDays"), today.Year + 1, (new DateTime(today.Year + 1, 1, 1) - today).Days) : GetString("Home.NewYearSub"))}</size>";
                }
                else if (CultureInfo.CurrentCulture.Name == "ja-JP")
                {
                    var num = IRandom.Instance.Next(mainManuText.Length);
                    SpecialEventText.text = $"★TOH-Lへようこそ！★\n<size=55%>{mainManuText[num]}</size>";
                    SpecialEventText.color = Color.yellow;
                }
                SpecialEventText.fontSize = SpecialEventText.fontSizeMax = 2.6f;
            }
        }

        [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.Start))]
        [PatchBundle(PatchBundles.Core)]
        class TitleLogoPatch
        {
            public static GameObject amongUsLogo;

            [HarmonyPriority(Priority.VeryHigh)]
            static void Postfix(MainMenuManager __instance)
            {
                amongUsLogo = GameObject.Find("LOGO-AU");

                var rightpanel = __instance.gameModeButtons.transform.parent;
                var logoObject = new GameObject("titleLogo_TOH");
                var logoTransform = logoObject.transform;
                TohLogo = logoObject.AddComponent<SpriteRenderer>();
                logoTransform.parent = rightpanel;
                logoTransform.localPosition = new(0f, 0.346f, 1f);
                TohLogo.sprite = Utils.LoadSprite("TownOfHost_L.Resources.TownOfHostL-Logo.png", 485f);
                Modules.WinterEffects.OnMainMenu(__instance);
            }
        }
        [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
        [PatchBundle(PatchBundles.Standard)]
        class ModManagerLateUpdatePatch
        {
            public static void Prefix(ModManager __instance)
            {
                CheckMurderPatch.Update();
                // 1 つが投げても残りは止めない (切断の直後は送信が投げることがある)
                try { TownOfHostL.Core.NotifyRolesQueue.Flush(); }
                catch (System.Exception ex) { Logger.Exception(ex, "ModManagerLateUpdate"); }
                // まとめた名前は、名前の通知の直後・変身などの名前の直接の送信より前に流す (後の送信を古い名前で上書きしない)
                try { NameRpcBatcher.Flush(); }
                catch (System.Exception ex) { Logger.Exception(ex, "ModManagerLateUpdate"); }
                try { Modules.IntroRolePage.Tick(); }
                catch (System.Exception ex) { Logger.Exception(ex, "IntroRolePage.Tick"); }
                try { Modules.Net.OutfitSync.Tick(); }
                catch (System.Exception ex) { Logger.Exception(ex, "ModManagerLateUpdate"); }
                try { Modules.DeathBurst.Tick(); }
                catch (System.Exception ex) { Logger.Exception(ex, "ModManagerLateUpdate"); }
            }
        }
        // 名前の送信をまとめた物を、通常モードの仕組みが休んでいる間 (本編のかくれんぼのロビーの名前の整え) に流す。
        // 通常モードでは上の ModManagerLateUpdatePatch が決まった順で流す
        [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
        [PatchBundle(PatchBundles.Host)]
        class NameFlushPatch
        {
            public static void Prefix()
            {
                if (PatchBundleSet.StandardLive) return;
                try { NameRpcBatcher.Flush(); }
                catch (System.Exception ex) { Logger.Exception(ex, "ModManagerLateUpdate"); }
            }
        }
        // 設定の保存の予約を書く。自分の手元だけの事なので、本編のかくれんぼの間も客の間も動かす
        [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
        [PatchBundle(PatchBundles.Core)]
        class OptionSaveTickPatch
        {
            public static void Prefix()
            {
                try { OptionSaver.Tick(); }
                catch (System.Exception ex) { Logger.Exception(ex, "ModManagerLateUpdate"); }
            }
        }
        // MOD の印も自分の画面に描くだけなので、本編のかくれんぼで休んでいる間も出す
        [PatchBundle(PatchBundles.Core)]
        [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
        class ModStampPatch
        {
            public static void Prefix(ModManager __instance) => __instance.ShowModStamp();
            public static void Postfix(ModManager __instance)
            {
                __instance.ModStamp.transform.position = AspectPosition.ComputeWorldPosition(
                    __instance.localCamera, AspectPosition.EdgeAlignments.RightTop,
                    new Vector3(0.4f, 1.6f, __instance.localCamera.nearClipPlane + 0.1f));
            }
        }
    }
}