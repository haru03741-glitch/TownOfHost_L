using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace TownOfHostL.Modules;

/// <summary>
/// 一覧にあるパックが、管理者の署名した物かを確かめる。一覧と DLL は同じサーバーから届くので、
/// 中身の sha256 だけではサーバーごと差し替えられた時に分からない。秘密鍵はサーバーに置かず、管理者の PC で署名する (tools/sign-pack.ps1)。
/// </summary>
public static class PackSign
{
    /// <summary>使える公開鍵 (ECDSA P-256・SubjectPublicKeyInfo の base64)。鍵を替える時は、新旧を並べておく。空の間は署名を見ない</summary>
    private static readonly string[] Keys = { };

    public static bool Required => Keys.Length > 0;

    /// <summary>署名する文。tools/sign-pack.ps1 と同じ形にする</summary>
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
