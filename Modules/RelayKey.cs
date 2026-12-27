using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class RelayKey
{
    private static byte[] secret;
    private static string FilePath => Path.Combine(Application.persistentDataPath, "TownOfHost_L", "relay.key");

    private static byte[] Secret()
    {
        if (secret != null) return secret;
        try
        {
            if (File.Exists(FilePath))
            {
                var saved = Convert.FromHexString(File.ReadAllText(FilePath).Trim());
                if (saved.Length == 32) return secret = saved;
            }
        }
        catch (FormatException) { Logger.Warn("鍵のファイルが壊れているので作り直す", nameof(RelayKey)); }
        catch (Exception ex)
        {
            Logger.Warn($"鍵を読めない: {ex.Message}", nameof(RelayKey));
            return null;
        }
        var fresh = RandomNumberGenerator.GetBytes(32);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, Convert.ToHexString(fresh));
        }
        catch (Exception ex)
        {
            Logger.Warn($"鍵を残せない: {ex.Message}", nameof(RelayKey));
            return null;
        }
        return secret = fresh;
    }

    public static string Of(string friendCode)
    {
        if (string.IsNullOrWhiteSpace(friendCode) || Secret() is not { } s) return "";
        using var hmac = new HMACSHA256(s);
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(friendCode.Trim().ToLowerInvariant()))).ToLowerInvariant();
    }
}
