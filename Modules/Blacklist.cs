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

/// ・ホスト: 一覧に入っている人が部屋に入ったら、その場で BAN する (設定で止められない)
public static class Blacklist
{
    private const string Tag = "Blacklist";
    private const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEEpHpcFYyFhQH0nRIrOyHTY2Vkyha3qH11Q/5WTbVjbIrYqtDeNH8yU8RBfoGS43bRee1RS9yDIp2tZFX4KM7gQ==";
    private const float PollSeconds = 300f;

    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static string CachePath => Path.Combine(Environment.CurrentDirectory, "TOHL_DATA", "blacklist.dat");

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
    public static bool SelfListed => ContainsId(BugReport.LocalFriendCode()) || ContainsId(LocalPuid());

    static bool Verify(long v, string[] list, string sig)
    {
        try
        {
            if (string.IsNullOrEmpty(sig)) return false;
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
            if (sig.Length == 0)
            {
                if (!unsignedNoted) Logger.Warn($"ブラックリストに署名が付いていないので使いません ({(fromCache ? "手元の控え" : "鯖")}・{list.Length} 件)。鯖の 設定.json に BLACKLIST_SIGN_KEY が要ります", Tag);
                unsignedNoted = true;
            }
            else
            {
                if (!mismatchNoted) Logger.Warn($"ブラックリストの署名が合わないので使いません ({(fromCache ? "手元の控え" : "鯖")})。鯖の BLACKLIST_SIGN_KEY が Mod の公開鍵と対か確かめてください", Tag);
                mismatchNoted = true;
            }
            return false;
        }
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

    static void Tick(bool inMenu)
    {
        if (!loadedCache) LoadCache();
        if (Time.realtimeSinceStartup >= nextPoll)
        {
            nextPoll = Time.realtimeSinceStartup + PollSeconds;
            Fetch();
        }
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

    public static void OnGameJoined()
    {
        if (!loadedCache) LoadCache();
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost || !SelfListed) return;
        Logger.Warn("ブラックリストに入っているので、部屋を立てられません", Tag);
        AmongUsClient.Instance.ExitGame(DisconnectReasons.ExitGame);
        selfNoticeShown = false;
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
