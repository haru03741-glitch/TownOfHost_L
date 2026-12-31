using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace TownOfHostL.Modules;

public static class PackSign
{
    private static readonly string[] Keys = { };

    public static bool Required => Keys.Length > 0;

    private static string Message(string id, string version, string sha, IEnumerable<KeyValuePair<string, int>> slots)
        => $"TOHL-PACK-1\n{id}\n{version}\n{sha}\n{string.Join(",", slots.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => $"{s.Key}={s.Value}"))}";

    public static bool Verify(string id, string version, string sha, IEnumerable<KeyValuePair<string, int>> slots, string signature)
    {
        if (!Required) return true;
        if (string.IsNullOrEmpty(signature)) return false;
        var data = Encoding.UTF8.GetBytes(Message(id, version, sha, slots));
        foreach (var key in Keys)
        {
            try
            {
                using var ec = ECDsa.Create();
                ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _);
                if (ec.VerifyData(data, Convert.FromBase64String(signature), HashAlgorithmName.SHA256)) return true;
            }
            catch (Exception e) { Logger.Warn($"{id} の署名を確かめられません: {e.Message}", "Packs"); }
        }
        return false;
    }
}
