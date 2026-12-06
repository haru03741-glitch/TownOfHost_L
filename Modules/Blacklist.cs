using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HarmonyLib;
using InnerNet;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// TOHL のブラックリスト。中身は運営が Discord の bot の /blacklist でだけ決める (ホストの手元で足したり消したりはできない)。
/// ・報告の鯖 (GET /blacklist) から、フレンドコード・PUID のハッシュの一覧と、運営の鍵の署名を引く。
///   署名の合わない一覧は使わない (手元の控え TOHL_DATA/blacklist.dat を書き換えても効かない。消しても起動のたびに引き直す)
/// ・ホスト: 一覧に入っている人が部屋に入ったら、その場で BAN する (設定で止められない)
/// ・自分が一覧に入っていたら: TOHL で部屋を作れない (立てた部屋はすぐ抜ける)。報告の鯖の機能 (報告・二つ名・ランキング) も鯖が断る
/// </summary>
public static class Blacklist
{
    private const string Tag = "Blacklist";
    // 運営の鍵 (報告の鯖の BLACKLIST_SIGN_KEY) の公開鍵。これで署名を確かめる
    private const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEEpHpcFYyFhQH0nRIrOyHTY2Vkyha3qH11Q/5WTbVjbIrYqtDeNH8yU8RBfoGS43bRee1RS9yDIp2tZFX4KM7gQ==";
    private const float PollSeconds = 300f;

    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static string CachePath => Path.Combine(Environment.CurrentDirectory, "TOHL_DATA", "blacklist.dat");

    /// <summary>今使っている一覧 (別のスレッドから丸ごと差し替える)</summary>
    static volatile HashSet<string> hashes = new();
    static long version = -1;
    static bool loadedCache, fetching, selfNoticeShown, unsignedNoted, mismatchNoted;
    static float nextPoll;
    static volatile bool changed;

    public static string Hash(string id) => string.IsNullOrWhiteSpace(id) ? "" :
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("tohl-bl:" + id.Trim().ToLowerInvariant()))).ToLowerInvariant();

    public static bool ContainsId(string id) => !string.IsNullOrWhiteSpace(id) && hashes.Contains(Hash(id));
    public static bool Contains(ClientData client) => client != null && (ContainsId(client.FriendCode) || ContainsId(client.ProductUserId));

    static string LocalPuid()
    {
        try { return EOSManager.Instance?.ProductUserId ?? ""; } catch { return ""; }
    }
    /// <summary>自分が一覧に入っているか</summary>
    public static bool SelfListed => ContainsId(BugReport.LocalFriendCode()) || ContainsId(LocalPuid());

    // =====================================================================
    //  署名を確かめて使う
    // =====================================================================
    static bool Verify(long v, string[] list, string sig)
    {
        try
        {
            if (string.IsNullOrEmpty(sig)) return false;
            // BepInEx の .NET には鍵の形を読む部品 (System.Formats.Asn1) が無いので、公開鍵の点 (末尾の X・Y 各 32 バイト) を直に渡す
            var spki = Convert.FromBase64String(PublicKey);
            using var ec = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = spki[^64..^32], Y = spki[^32..] },
            });
            var msg = Encoding.UTF8.GetBytes($"tohl-bl|{v}|{string.Join(",", list)}");
            return ec.VerifyData(msg, Convert.FromBase64String(sig), HashAlgorithmName.SHA256);
        }
        catch (Exception e)
        {
            Logger.Warn($"ブラックリストの署名を確かめられない: {e.GetType().Name} {e.Message}", Tag);
            return false;
        }
    }

    /// <summary>{v, h, sig} の JSON を読み、署名が合って今のより新しければ使う</summary>
    static bool Apply(string jsonText, bool fromCache)
    {
        using var doc = JsonDocument.Parse(jsonText);
        var root = doc.RootElement;
        long v = root.TryGetProperty("v", out var ve) && ve.TryGetInt64(out var vv) ? vv : -1;
        var list = root.TryGetProperty("h", out var he) && he.ValueKind == JsonValueKind.Array
            ? he.EnumerateArray().Select(x => x.GetString() ?? "").ToArray() : Array.Empty<string>();
        var sig = root.TryGetProperty("sig", out var se) ? se.GetString() ?? "" : "";
        if (!Verify(v, list, sig))
        {
            // 鯖に署名の鍵 (BLACKLIST_SIGN_KEY) が無い時は署名が空で来る。5 分ごとに同じ警告を出さないよう、起動ごとに 1 回だけ書く
            if (sig.Length == 0)
            {
                if (!unsignedNoted) Logger.Warn($"ブラックリストに署名が付いていないので使いません ({(fromCache ? "手元の控え" : "鯖")}・{list.Length} 件)。鯖の 設定.json に BLACKLIST_SIGN_KEY が要ります", Tag);
                unsignedNoted = true;
            }
            else
            {
                // 鯖の鍵と Mod の公開鍵が対でない時も、5 分ごとに同じ警告を出さない
                if (!mismatchNoted) Logger.Warn($"ブラックリストの署名が合わないので使いません ({(fromCache ? "手元の控え" : "鯖")})。鯖の BLACKLIST_SIGN_KEY が Mod の公開鍵と対か確かめてください", Tag);
                mismatchNoted = true;
            }
            return false;
        }
        // 古い一覧に戻さない (控えを古い物に差し替えられても効かないように)
        if (v < version) return false;
        version = v;
        hashes = new HashSet<string>(list);
        changed = true;
        if (!fromCache)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CachePath));
                File.WriteAllText(CachePath, jsonText);
            }
            catch (Exception e) { Logger.Warn($"ブラックリストの控えを書けない: {e.Message}", Tag); }
        }
        Logger.Info($"ブラックリストを読みました: {list.Length} 件 (版 {v}・{(fromCache ? "手元の控え" : "鯖")})", Tag);
        return true;
    }

    static void LoadCache()
    {
        loadedCache = true;
        try { if (File.Exists(CachePath)) Apply(File.ReadAllText(CachePath), true); }
        catch (Exception e) { Logger.Warn($"ブラックリストの控えを読めない: {e.Message}", Tag); }
    }

    static async void Fetch()
    {
        if (fetching || !BugReport.SendsToDeveloper) return;
        fetching = true;
        try
        {
            using var res = await http.GetAsync(BugReport.RelayUrl + "/blacklist").ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return;
            Apply(await res.Content.ReadAsStringAsync().ConfigureAwait(false), false);
        }
        catch (Exception e) { Logger.Warn($"ブラックリストを引けない: {e.Message}", Tag); }
        finally { fetching = false; }
    }

    // =====================================================================
    //  見回り (メニューでも部屋の中でも)
    // =====================================================================
    static void Tick(bool inMenu)
    {
        if (!loadedCache) LoadCache();
        if (Time.realtimeSinceStartup >= nextPoll)
        {
            nextPoll = Time.realtimeSinceStartup + PollSeconds;
            Fetch();
        }
        // 自分が入っている時: メニューで 1 回知らせる
        if (inMenu && !selfNoticeShown && SelfListed && ModUpdater.CanShowNotice)
        {
            selfNoticeShown = true;
            ModUpdater.ShowNotice(GetString("Blacklist.SelfNotice"));
        }
        if (!inMenu && changed && AmongUsClient.Instance && AmongUsClient.Instance.AmHost)
        {
            changed = false;
            KickListedPlayers();
        }
    }

    /// <summary>部屋にいる人のうち、一覧に入っている人を BAN する (一覧が新しくなった時)</summary>
    static void KickListedPlayers()
    {
        foreach (var client in AmongUsClient.Instance.allClients)
        {
            if (client == null || client.Id == AmongUsClient.Instance.ClientId) continue;
            if (Contains(client)) Ban(client);
        }
    }

    public static void Ban(ClientData client)
    {
        AmongUsClient.Instance.KickPlayer(client.Id, true);
        Logger.SendInGame(string.Format(GetString("Message.BanedByBanList"), client.PlayerName));
        Logger.Info($"{client.PlayerName} はブラックリストに入っているので BAN しました", Tag);
    }

    /// <summary>部屋に入った (立てた) 時。自分が一覧に入っていて、ホストなら部屋を抜ける</summary>
    public static void OnGameJoined()
    {
        if (!loadedCache) LoadCache();
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !SelfListed) return;
        Logger.Warn("ブラックリストに入っているので、部屋を立てられません", Tag);
        AmongUsClient.Instance.ExitGame(DisconnectReasons.ExitGame);
        selfNoticeShown = false; // メニューへ戻ったら、もう一度知らせる
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.LateUpdate))]
    static class MenuPatch
    {
        public static void Postfix()
        {
            try { Tick(inMenu: true); }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    static class HudPatch
    {
        public static void Postfix()
        {
            try { Tick(inMenu: false); }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }
}
