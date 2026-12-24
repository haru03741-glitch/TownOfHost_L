using System.IO;
using System.IO.Compression;
using System.Reflection;

namespace TownOfHostL.Modules;

/// <summary>
/// DLL に埋めた資料 (訳・表・効果音) を開く。ビルドで gzip にした物 (名前 + ".gz"・TownOfHost.csproj の TohlPackText) を先に見て、
/// 無ければ元の名前を開く。無ければ null
/// </summary>
public static class EmbeddedText
{
    public static Stream Open(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        var gz = asm.GetManifestResourceStream(name + ".gz");
        if (gz != null) return new GZipStream(gz, CompressionMode.Decompress);
        return asm.GetManifestResourceStream(name);
    }
}
