using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class WebLink
{
    private const string Tag = "WebLink";
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };

    public static bool IsSecret(string text)
    {
        var t = text?.TrimStart() ?? "";
        if (t.StartsWith("/cmd ", StringComparison.OrdinalIgnoreCase))
        {
            t = t[5..].TrimStart();
            if (!t.StartsWith('/')) t = "/" + t;
        }
        var words = t.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return false;
        var head = words[0].ToLowerInvariant();
        if (head == "/link") return true;
        return head is "/title" or "/ti" or "/二つ名" && words.Length > 1 && (TitleSystem.IsCodeWord(words[1]) || TitleSystem.IsPcWord(words[1]));
    }

    public static string ForLog(string text) => IsSecret(text) ? "(非公開のコマンド)" : text;

    public static string HashOf(string fc)
    {
        fc = TitleSystem.NormalizeFriendCode(fc);
        if (fc.Length == 0) return null;
        var b = SHA256.HashData(Encoding.UTF8.GetBytes("tohl-link:" + fc));
        return Convert.ToHexString(b).ToLowerInvariant()[..32];
    }

    public static void LocalCommand(ChatCommandContext c)
        => Run(c, TitleSystem.FriendCodeOf(PlayerControl.LocalPlayer), null, msg => TitleSystem.RunOnMain(() => HostNote.Post(msg)));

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
            if (!BugReport.SendsToDeveloper) { reply(GetString("WebLink.NoServer")); return; }
            if (fc.Length == 0) { reply(GetString("Title.NoFriendCode")); return; }
            if (!Net.OfficialServer.IsConfirmed) { reply(GetString("WebLink.OfficialOnly")); return; }
            var key = RelayKey.Of(hostFc ?? fc);
            var body = JsonSerializer.Serialize(new Dictionary<string, string> { ["fc"] = fc, ["hostFc"] = hostFc ?? "", ["key"] = key });
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var res = await http.PostAsync($"{BugReport.RelayUrl}/link", content).ConfigureAwait(false);
            string error = "", code = "";
            bool linked = false;
            try
            {
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
                var r = doc.RootElement;
                if (r.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String) error = e.GetString();
                if (r.TryGetProperty("code", out var cd) && cd.ValueKind == JsonValueKind.String) code = cd.GetString();
                linked = r.TryGetProperty("linked", out var l) && l.ValueKind == JsonValueKind.True;
            }
            catch { }
            if ((int)res.StatusCode == 200 && code.Length == 8 && code.All(ch => ch < 128 && char.IsLetterOrDigit(ch)))
            {
                var text = string.Format(GetString("WebLink.Code"), code[..4] + "-" + code[4..]);
                if (linked) text += "\n" + GetString("WebLink.AlreadyLinked");
                reply(text);
                return;
            }
            reply(error switch
            {
                "too_fast" => GetString("WebLink.TooFast"),
                "key_required" => GetString("Title.KeyRequired"),
                "blocked" => GetString("WebLink.Blocked"),
                _ => GetString("Title.ServerError"),
            });
        }
        catch (Exception e)
        {
            Logger.Warn($"/link で失敗: {e.GetType().Name}", Tag);
            reply(GetString("Title.ServerError"));
        }
    }
}
