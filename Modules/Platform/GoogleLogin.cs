// Based on https://github.com/haru03741-glitch/More-Roles-Plus (src/Platform/ItchLogin.cs, GPL-3.0)
// その元は https://github.com/waffle-ful/Aeterna-End-K-not (Modules/Android/ItchLogin.cs, GPL-3.0)
// Signing in to EOS from the launcher's token follows https://github.com/All-Of-Us-Mods/AndroidUtilities AuthFix
#if ANDROID
using System;
using System.IO;
using Epic.OnlineServices;
using HarmonyLib;
using Il2CppInterop.Runtime;
using TownOfHostL.Core.Modes;
using static TownOfHostL.Translator;
using Connect = Epic.OnlineServices.Connect;

namespace TownOfHostL.Platform;

// Android 版はランチャーの中で動くので、本編の Google ログインが使えずゲスト (フレンドコード無し) になる。
// ランチャーが受け取った Google のトークンで Epic にログインし、PC と同じ正式なアカウントにする。
// ランチャーは MOD を選んで起動する共通の物なので、受け渡しの名前はランチャーの物 (MRP_*) をそのまま使う。
[PatchBundle(PatchBundles.Core)]
internal static class GoogleLogin
{
    // 本編はログインに失敗するたびに LoginWithCorrectPlatformImpl を呼び直す → 3 回で本編の流れ (Google → ゲスト) に譲る
    private const int MaxAttempts = 3;

    // ここから下のファイルと環境変数の名前は、ランチャーとの約束 (変えるとランチャー側と食い違う)
    // ランチャーが Among Us のアカウントのサイトの Google ログインで受け取った Google の ID トークン
    // (1 時間で切れる)。失敗が続いたら本編の流れへ譲る。
    private const string GoogleTokenEnv = "MRP_GOOGLE_ID_TOKEN";
    // 試合中にログインし直した時の受け渡し (ランチャーの非公開の領域・1 時間で切れるトークンだけ)
    private const string GoogleLiveFileName = "MoreRolesPlus.GoogleIdToken.live";
    // ランチャーが見張っている依頼のファイル (ゲームからはランチャーのクラスもリンクも呼べないので、書いて知らせる)
    private const string GoogleSignInRequestName = "MoreRolesPlus.GoogleSignIn.request";
    // ランチャーが Google の返事を自分で受け取れる (= 誰も押さなくても取り直せる) 時に 1
    private const string GoogleAutoEnv = "MRP_GOOGLE_AUTO";
    private const int AutoRenewSeconds = 600; // 残りがこれを切ったら自動で取り直す
    private static long googleRenewed;   // 自動で取り直しを頼んだ時の googleExp (同じ期限で何度も頼まない)
    private static float renewDeadline;  // これを過ぎても届かなければ、今までどおり知らせを出す
    private static int googleAttempts;
    private static long googleExp;       // 今のログインに使った Google のトークンの期限 (UNIX 秒・0 = Google で入っていない)
    private static long googlePrompted;  // 知らせを出した時の googleExp (同じ期限で何度も出さない)
    private static DateTime liveStamp;
    private static float nextCheck;
    private static MainMenuManager menu;
    private static bool loginFinished; // 本編の最初のログインが終わった (それまでは本編の流れに任せ、入れ直さない)

    private static long NowSec => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    // ID トークン (JWT) の中身の exp だけを読む。署名は Epic が確かめるのでここでは見ない
    private static long TokenExp(string token)
    {
        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3) return 0;
            string b = parts[1].Replace('-', '+').Replace('_', '/');
            b = b.PadRight(b.Length + (4 - b.Length % 4) % 4, '=');
            string json = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(b));
            int i = json.IndexOf("\"exp\"", StringComparison.Ordinal);
            if (i < 0) return 0;
            i = json.IndexOf(':', i) + 1;
            while (i < json.Length && json[i] == ' ') i++;
            int j = i;
            while (j < json.Length && char.IsDigit(json[j])) j++;
            return long.TryParse(json.Substring(i, j - i), out var exp) ? exp : 0;
        }
        catch { return 0; }
    }

    private static string LivePath => string.IsNullOrEmpty(PrivateDir) ? null : Path.Combine(PrivateDir, GoogleLiveFileName);

    private static string ReadLive()
    {
        try
        {
            var path = LivePath;
            return path != null && File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch { return null; }
    }

    // 環境変数 (起動の時) と試合中の受け渡しのうち、期限の遅い方。切れかけ (60 秒未満) は使わない
    private static string ReadGoogleToken(out long exp)
    {
        string best = null; exp = 0;
        foreach (var t in new[] { Environment.GetEnvironmentVariable(GoogleTokenEnv), ReadLive() })
        {
            if (string.IsNullOrWhiteSpace(t)) continue;
            long e = TokenExp(t.Trim());
            if (e > exp) { exp = e; best = t.Trim(); }
        }
        if (best == null || exp - NowSec < 60) { exp = 0; return null; }
        return best;
    }

    private static bool InMatchOrLobby =>
        AmongUsClient.Instance && AmongUsClient.Instance.GameState != InnerNet.InnerNetClient.GameStates.NotJoined;

    // メニューの LateUpdate から。5 秒に 1 回だけ見る
    internal static void Tick()
    {
        if (!loginFinished || UnityEngine.Time.unscaledTime < nextCheck) return;
        nextCheck = UnityEngine.Time.unscaledTime + 5f;
        if (InMatchOrLobby) return; // 試合や部屋の中では入れ直さない・知らせない (次の部屋探しの前で間に合う)
        var path = LivePath;
        var stamp = path != null && File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
        if (stamp != liveStamp)
        {
            liveStamp = stamp;
            ReadGoogleToken(out var exp);
            if (exp > googleExp + 60)
            {
                // 本編は 1 時間でログインが切れても入れ直さないので、新しいトークンで本編のログインをもう一度走らせる
                Logger.Info("google: fresh token arrived, signing in again", "Login");
                googleAttempts = 0;
                ModUpdater.CloseNotice();
                EOSManager.Instance?.LoginWithCorrectPlatform();
                return;
            }
        }
        if (googleExp == 0) return; // Google で入っていない (ゲスト) 時は期限を知らせない
        long left = googleExp - NowSec;
        if (left <= AutoRenewSeconds && googleRenewed != googleExp && menu && Environment.GetEnvironmentVariable(GoogleAutoEnv) == "1")
        {
            googleRenewed = googleExp;
            renewDeadline = UnityEngine.Time.unscaledTime + 30f;
            Logger.Info($"google: sign-in expires in {left} s, renewing without a tap", "Login");
            RequestSignIn("auto");
            return;
        }
        if (UnityEngine.Time.unscaledTime < renewDeadline) return;
        if (left > 300 || googlePrompted == googleExp || !menu || !ModUpdater.CanShowNotice) return;
        googlePrompted = googleExp;
        Logger.Info($"google: sign-in expires in {left} s, asking to sign in again", "Login");
        ModUpdater.ShowNotice(GetString(left > 0 ? "GoogleLogin.Expiring" : "GoogleLogin.Expired"),
            GetString("GoogleLogin.SignIn"), () => { RequestSignIn(); ModUpdater.CloseNotice(); });
    }

    // "auto" = 画面を出さずに取り直せる時だけ・"1" = 押された (だめならアカウントの選択を出す)
    private static void RequestSignIn(string how = "1")
    {
        try
        {
            if (string.IsNullOrEmpty(PrivateDir)) return;
            var path = Path.Combine(PrivateDir, GoogleSignInRequestName);
            File.WriteAllText(path + ".tmp", how);
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception e) { Logger.Warn("google: could not ask for a sign-in: " + e.Message, "Login"); }
    }

    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.Start))]
    private static class MenuPatch
    {
        public static void Postfix(MainMenuManager __instance) { menu = __instance; googlePrompted = 0; }
    }

    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.LateUpdate))]
    private static class MenuTickPatch
    {
        public static void Postfix() => Tick();
    }

    // ランチャーの非公開の領域
    private static string PrivateDir => Environment.GetEnvironmentVariable("FUSION_APP_DATA_DIR");

    // interop の ConnectInterface.Login(ref LoginOptions) は箱詰めの構造体を開かずにヘッダのポインタを渡し、
    // 実機で落ちる。開いた値のポインタで直接呼ぶ。
    private static unsafe void InvokeConnectLogin(Connect.ConnectInterface connect, Connect.LoginOptions opts, Connect.OnLoginCallback cb)
    {
        var fi = typeof(Connect.ConnectInterface).GetField("NativeMethodInfoPtr_Login_Public_Void_byref_LoginOptions_Object_OnLoginCallback_0",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        if (fi == null) throw new InvalidOperationException("Connect.Login native method pointer not found in interop");
        var method = (IntPtr)fi.GetValue(null);
        IntPtr* args = stackalloc IntPtr[3];
        args[0] = IL2CPP.il2cpp_object_unbox(IL2CPP.Il2CppObjectBaseToPtrNotNull(opts));
        args[1] = IntPtr.Zero;
        args[2] = IL2CPP.Il2CppObjectBaseToPtr(cb);
        IntPtr exc = IntPtr.Zero;
        IL2CPP.il2cpp_runtime_invoke(method, IL2CPP.Il2CppObjectBaseToPtrNotNull(connect), (void**)args, ref exc);
        Il2CppException.RaiseExceptionIfNecessary(exc);
    }

    [HarmonyPatch(typeof(EOSManager), nameof(EOSManager.LoginWithCorrectPlatformImpl))]
    private static class LoginPatch
    {
        public static bool Prefix(EOSManager __instance, [HarmonyArgument(0)] Connect.OnLoginCallback successCallbackIn)
        {
            var google = ReadGoogleToken(out var exp);
            if (google == null) { Logger.Warn("google: no token → vanilla login", "Login"); return true; }
            if (++googleAttempts > MaxAttempts) { Logger.Warn($"google: login failed {MaxAttempts} times → vanilla login (guest)", "Login"); return true; }
            try
            {
                Login(__instance, successCallbackIn, google);
                googleExp = exp;
                var live = LivePath;
                liveStamp = live != null && File.Exists(live) ? File.GetLastWriteTimeUtc(live) : default;
                Logger.Info($"google: Connect.Login issued ({exp - NowSec} s left)", "Login");
                return false;
            }
            catch (Exception e) { Logger.Error("google: Connect.Login threw, falling back: " + e, "Login"); return true; }
        }
    }

    private static void Login(EOSManager eos, Connect.OnLoginCallback callback, string token)
    {
        // Il2CppSystem.Nullable<T>(T) のコンストラクタは箱詰めの値型を参照として扱って中身を壊すので、
        // value / hasValue を直接書く。value の getter も壊れた物を返すので読み戻さない。
        var cred = new Connect.Credentials();
        cred._Token_k__BackingField = new Utf8String(token);
        cred._Type_k__BackingField = ExternalCredentialType.GoogleIdToken;
        var nullable = new Il2CppSystem.Nullable<Connect.Credentials>();
        nullable.value = cred;
        nullable.hasValue = true;
        var opts = new Connect.LoginOptions();
        opts._Credentials_k__BackingField = nullable;
        // Google の ID トークンでは表示名 (UserLoginInfo) が要る。中身はアカウントを作る時の仮の名前で、遊ぶ時の名前とは別。
        var info = new Connect.UserLoginInfo();
        info._DisplayName_k__BackingField = new Utf8String("Player");
        var infoNullable = new Il2CppSystem.Nullable<Connect.UserLoginInfo>();
        infoNullable.value = info;
        infoNullable.hasValue = true;
        opts._UserLoginInfo_k__BackingField = infoNullable;
        InvokeConnectLogin(eos.PlatformInterface.GetConnectInterface(), opts, callback);
        Modules.AccountSleep.WakeForAccountLogin();
    }

    [HarmonyPatch(typeof(EOSManager), nameof(EOSManager.EndFinalPartsOfLoginFlowFullAccount))]
    private static class FullAccountPatch
    {
        public static void Postfix() { googleAttempts = 0; loginFinished = true; Logger.Info("login: full account", "Login"); }
    }

    [HarmonyPatch(typeof(EOSManager), nameof(EOSManager.EndFinalPartsOfLoginFlowTempAccount))]
    private static class TempAccountPatch
    {
        public static void Postfix() { loginFinished = true; Logger.Warn("login: guest account", "Login"); }
    }
}
#endif
