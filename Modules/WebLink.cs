using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// サイト (toh-l.nkzk.win) のアカウントと Among Us を結ぶ。サイトで出したコードをロビーで /link コード と打つ。
/// ・TOHL を入れた人は自分で鯖へ送り、入れていない人はホストが代わりに送る (二つ名と同じ確かめ方)
/// ・打ったことが他の人やログに残らないよう、ログ・入力の履歴に書かない (IsSecret)。コマンドは押し出しの対象 (Hidden)
/// ・結んだ人の試合の履歴は、役職の勝ち負けと一緒に送る (RoleStatsUpload。フレンドコードはハッシュにして送る)
/// </summary>
public static class WebLink
{
    private const string Tag = "WebLink";
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };

    /// <summary>/link (/cmd link も) の書き込みか。ログ・入力の履歴に残さない時に使う</summary>
    public static bool IsSecret(string text)
    {
        var t = text?.TrimStart() ?? "";
        if (t.StartsWith("/cmd ", StringComparison.OrdinalIgnoreCase))
        {
            t = t[5..].TrimStart();
            if (!t.StartsWith('/')) t = "/" + t;
        }
        return t.Equals("/link", StringComparison.OrdinalIgnoreCase) || t.StartsWith("/link ", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>ログに書く時の文。/link は中身を伏せる</summary>
    public static string ForLog(string text) => IsSecret(text) ? "(非公開のコマンド)" : text;

    /// <summary>試合の履歴でアカウントを探すための、フレンドコードのハッシュ (鯖の linkHash と同じ)</summary>
    public static string HashOf(string fc)
    {
        fc = TitleSystem.NormalizeFriendCode(fc);
        if (fc.Length == 0) return null;
        var b = SHA256.HashData(Encoding.UTF8.GetBytes("tohl-link:" + fc));
        return Convert.ToHexString(b).ToLowerInvariant()[..32];
    }

    /// <summary>TOHL を入れた人 (ホストも) が自分で打った時</summary>
    public static void LocalCommand(ChatCommandContext c)
        => Run(c, TitleSystem.FriendCodeOf(PlayerControl.LocalPlayer), null, msg => TitleSystem.RunOnMain(() => HostNote.Post(msg)));

    /// <summary>TOHL を入れていない人が打った時 (ホストが代わりに送り、返事はその人にだけ)</summary>
    public static void RemoteCommand(ChatCommandContext c)
    {
        var to = c.Player.PlayerId;
        Run(c, TitleSystem.FriendCodeOf(c.Player), TitleSystem.NormalizeFriendCode(BugReport.LocalFriendCode()),
            msg => TitleSystem.RunOnMain(() => Utils.SendMessageAutoSplit(msg, true, GetString("WebLink.Header"), sendTo: to)));
    }

    static async void Run(ChatCommandContext c, string fc, string hostFc, Action<string> reply)
    {
        try
        {
            var code = c.Args.Length > 1 ? c.Args[1].Trim() : "";
            if (!BugReport.SendsToDeveloper) { reply(GetString("WebLink.NoServer")); return; }
            if (code.Length == 0) { reply(GetString("WebLink.Usage")); return; }
            if (fc.Length == 0) { reply(GetString("Title.NoFriendCode")); return; }
            var key = RelayKey.Of(hostFc ?? fc);
            var body = JsonSerializer.Serialize(new Dictionary<string, string> { ["fc"] = fc, ["hostFc"] = hostFc ?? "", ["key"] = key, ["code"] = code });
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var res = await http.PostAsync($"{BugReport.RelayUrl}/link", content).ConfigureAwait(false);
            string error = "", name = "";
            try
            {
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
                if (doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String) error = e.GetString();
                if (doc.RootElement.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) name = n.GetString();
            }
            catch { }
            if ((int)res.StatusCode == 200)
            {
                // 名前は人が付けた物なので、装飾を混ぜられないよう逃がす
                reply(string.Format(GetString("WebLink.Done"), ChatPushOut.Escape(name)));
                return;
            }
            reply(error switch
            {
                "bad_code" => GetString("WebLink.BadCode"),
                "too_fast" => GetString("WebLink.TooFast"),
                "key_required" => GetString("Title.KeyRequired"),
                "blocked" => GetString("WebLink.Blocked"),
                _ => GetString("Title.ServerError"),
            });
        }
        catch (Exception e)
        {
            // コードはログに書かない
            Logger.Warn($"/link で失敗: {e.GetType().Name}", Tag);
            reply(GetString("Title.ServerError"));
        }
    }
}
