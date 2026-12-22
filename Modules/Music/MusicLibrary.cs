using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace TownOfHostL.Modules.Music;

/// <summary>流れる場面。曲の一覧 (music.json) の "scenes" にこの名前で書く</summary>
public enum MusicScene { None, Lobby, Task, Meeting, Result }

/// <summary>1 曲分の情報。中身 (音のデータ) は鳴らす時に <see cref="MusicLibrary.Open"/> で読む</summary>
public sealed class MusicTrack
{
    public string Id { get; init; }
    public string Title { get; init; }
    public string Artist { get; init; }
    /// <summary>出どころ (配布元の名前や URL)。自作の曲は空</summary>
    public string Source { get; init; }
    public MusicScene[] Scenes { get; init; }
    /// <summary>曲ごとの音量 (0〜1)。曲どうしの大きさの差を揃えるために使う</summary>
    public float Volume { get; init; }
    public string Origin { get; init; }
    internal Assembly From { get; init; }
    internal string ResourceName { get; init; }

    public override string ToString() => string.IsNullOrEmpty(Artist) ? Title : $"{Title} / {Artist}";
}

/// <summary>
/// 曲の一覧。曲は 2 か所から集める。
/// <list type="bullet">
/// <item>TOHL 本体に埋め込んだ曲 (<c>Resources/Music/</c>)。TOHL のために作った曲だけを置き、TOHL と同じ GPL-3.0 で配る。</item>
/// <item>曲のデータだけを収めた別のファイル <c>BepInEx/plugins/TownOfHost_L.Music.dll</c> (あれば)。
/// コードを持たないリソースだけのアセンブリで、TOHL とは別の著作物として、収めた曲ごとの規約で配る。
/// TOHL はそれをデータとして読むだけで、無くても動く。</item>
/// </list>
/// どちらも <c>music.json</c> に曲の一覧を持ち、曲は WAV (PCM 8/16/24 ビット・32 ビット浮動小数) で収める。
/// 曲のデータはディスクへ書き出さず、埋め込みから直接読む。
/// </summary>
public static class MusicLibrary
{
    public const string SelfMade = "TownOfHost_L";
    public const string PackFileName = "TownOfHost_L.Music.dll";
    private const string SelfPrefix = "TownOfHost_L.Resources.Music.";
    private const string PackPrefix = "TownOfHost_L.Music.";

    private static List<MusicTrack> tracks;
    private static Assembly pack;

    public static string PackPath => Path.Combine(BepInEx.Paths.PluginPath, PackFileName);
    public static bool PackLoaded => pack != null;

    public static IReadOnlyList<MusicTrack> All
    {
        get
        {
            if (tracks == null) Load();
            return tracks;
        }
    }

    public static List<MusicTrack> For(MusicScene scene)
    {
        var list = new List<MusicTrack>();
        foreach (var t in All)
            if (Array.IndexOf(t.Scenes, scene) >= 0) list.Add(t);
        return list;
    }

    /// <summary>曲の中身を読むストリーム。無ければ null</summary>
    public static Stream Open(MusicTrack track) => track?.From?.GetManifestResourceStream(track.ResourceName);

    private static void Load()
    {
        tracks = new();
        ReadList(Assembly.GetExecutingAssembly(), SelfPrefix, SelfMade);
        pack = LoadPack();
        if (pack != null) ReadList(pack, PackPrefix, PackFileName);
        Logger.Info($"曲 {tracks.Count} 曲 (同梱の曲のデータ: {(pack != null ? "あり" : "なし")})", "Music");
    }

    private static Assembly LoadPack()
    {
        var path = PackPath;
        try
        {
            if (!File.Exists(path)) return null;
            // 先に読まれていればそれを使う (BepInEx が plugins の DLL を読むことがある)
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                if (string.Equals(a.GetName().Name, Path.GetFileNameWithoutExtension(PackFileName), StringComparison.Ordinal)) return a;
            return Assembly.LoadFile(path);
        }
        catch (Exception e)
        {
            Logger.Warn($"{PackFileName} を読めませんでした: {e.GetType().Name}: {e.Message}", "Music");
            return null;
        }
    }

    private static void ReadList(Assembly from, string prefix, string origin)
    {
        using var stream = from.GetManifestResourceStream(prefix + "music.json");
        if (stream == null) return;
        try
        {
            using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (!doc.RootElement.TryGetProperty("tracks", out var list) || list.ValueKind != JsonValueKind.Array) return;
            foreach (var e in list.EnumerateArray())
            {
                var file = Str(e, "file");
                if (string.IsNullOrEmpty(file)) continue;
                var resource = prefix + file;
                if (Array.IndexOf(from.GetManifestResourceNames(), resource) < 0)
                {
                    Logger.Warn($"{origin}: 一覧にある {file} が入っていません", "Music");
                    continue;
                }
                var scenes = new List<MusicScene>();
                if (e.TryGetProperty("scenes", out var sc) && sc.ValueKind == JsonValueKind.Array)
                    foreach (var s in sc.EnumerateArray())
                        if (Enum.TryParse<MusicScene>(s.GetString(), true, out var scene) && scene != MusicScene.None) scenes.Add(scene);
                float volume = e.TryGetProperty("volume", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : 1f;
                tracks.Add(new MusicTrack
                {
                    Id = Str(e, "id") ?? Path.GetFileNameWithoutExtension(file),
                    Title = Str(e, "title") ?? file,
                    Artist = Str(e, "artist") ?? "",
                    Source = Str(e, "source") ?? "",
                    Scenes = scenes.ToArray(),
                    Volume = Math.Clamp(volume, 0f, 1f),
                    Origin = origin,
                    From = from,
                    ResourceName = resource,
                });
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"{origin}: music.json を読めませんでした: {ex.Message}", "Music");
        }
    }

    private static string Str(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>WAV を Unity に渡せる形 (-1〜1 の float・チャンネルを交互に並べた物) にする。Unity の物に触れないので、裏のスレッドで呼べる</summary>
public static class WavDecoder
{
    public sealed class Pcm
    {
        public float[] Samples;
        public int Channels;
        public int Rate;
        public int Frames => Samples.Length / Channels;
    }

    public static Pcm Decode(Stream stream)
    {
        using var r = new BinaryReader(stream);
        if (new string(r.ReadChars(4)) != "RIFF") throw new InvalidDataException("RIFF ではありません");
        r.ReadInt32();
        if (new string(r.ReadChars(4)) != "WAVE") throw new InvalidDataException("WAVE ではありません");
        int format = 0, channels = 0, rate = 0, bits = 0, block = 0;
        while (true)
        {
            var id = new string(r.ReadChars(4));
            int size = r.ReadInt32();
            if (id == "fmt ")
            {
                format = r.ReadUInt16();
                channels = r.ReadInt16();
                rate = r.ReadInt32();
                r.ReadInt32();
                block = r.ReadUInt16();
                bits = r.ReadInt16();
                // WAVE_FORMAT_EXTENSIBLE は中の形の番号を読む
                if (format == 0xFFFE)
                {
                    r.ReadInt16(); r.ReadInt16(); r.ReadInt32();
                    format = r.ReadUInt16();
                    r.ReadBytes(14);
                    if (size > 40) r.ReadBytes(size - 40);
                }
                else if (size > 16) r.ReadBytes(size - 16);
            }
            else if (id == "data")
            {
                if (channels <= 0 || rate <= 0) throw new InvalidDataException("fmt が data より後にあります");
                var bytes = r.ReadBytes(size);
                return new Pcm { Samples = format == 0x11 ? FromAdpcm(bytes, channels, block) : ToFloat(bytes, format, bits), Channels = channels, Rate = rate };
            }
            else r.ReadBytes(size + (size & 1));
        }
    }

    private static readonly int[] AdpcmMove = { -1, -1, -1, -1, 2, 4, 6, 8 };
    private static readonly int[] AdpcmStep =
    {
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143,
        157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552,
        1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487,
        12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
    };

    // IMA ADPCM (4 ビット・大きさは 16 ビットの 1/4)。かたまりごとに、チャンネルの頭 (最初の値と刻み) の後へ 4 バイト (8 標本) ずつ交互に並ぶ
    private static float[] FromAdpcm(byte[] b, int channels, int block)
    {
        if (block <= 4 * channels) throw new InvalidDataException("ADPCM のかたまりの大きさがおかしい");
        int per = (block - 4 * channels) * 2 / channels + 1;
        int full = b.Length / block, rest = b.Length % block;
        int last = rest > 4 * channels ? (rest - 4 * channels) / (4 * channels) * 8 + 1 : 0;
        var f = new float[(full * per + last) * channels];
        for (int n = 0; n < full + (last > 0 ? 1 : 0); n++)
        {
            int at = n * block, start = n * per, count = n < full ? per : last;
            for (int c = 0; c < channels; c++)
            {
                int head = at + 4 * c;
                int value = (short)(b[head] | b[head + 1] << 8), step = Math.Min((int)b[head + 2], 88);
                f[start * channels + c] = value / 32768f;
                for (int i = 0; i < count - 1; i++)
                {
                    int code = b[at + 4 * channels + i / 8 * 4 * channels + 4 * c + i % 8 / 2] >> (i & 1) * 4 & 15;
                    int size = AdpcmStep[step], diff = size >> 3;
                    if ((code & 1) != 0) diff += size >> 2;
                    if ((code & 2) != 0) diff += size >> 1;
                    if ((code & 4) != 0) diff += size;
                    value = Math.Clamp((code & 8) != 0 ? value - diff : value + diff, short.MinValue, short.MaxValue);
                    step = Math.Clamp(step + AdpcmMove[code & 7], 0, 88);
                    f[(start + 1 + i) * channels + c] = value / 32768f;
                }
            }
        }
        return f;
    }

    private static float[] ToFloat(byte[] b, int format, int bits)
    {
        if (format == 3 && bits == 32)
        {
            var f = new float[b.Length / 4];
            Buffer.BlockCopy(b, 0, f, 0, f.Length * 4);
            return f;
        }
        if (format != 1) throw new InvalidDataException($"読めない形です (形 {format}・{bits} ビット)");
        switch (bits)
        {
            case 8:
                {
                    var f = new float[b.Length];
                    for (int i = 0; i < f.Length; i++) f[i] = (b[i] - 128) / 128f;
                    return f;
                }
            case 16:
                {
                    var f = new float[b.Length / 2];
                    for (int i = 0; i < f.Length; i++) f[i] = (short)(b[2 * i] | b[2 * i + 1] << 8) / 32768f;
                    return f;
                }
            case 24:
                {
                    var f = new float[b.Length / 3];
                    for (int i = 0; i < f.Length; i++) f[i] = ((b[3 * i] << 8 | b[3 * i + 1] << 16 | b[3 * i + 2] << 24) >> 8) / 8388608f;
                    return f;
                }
        }
        throw new InvalidDataException($"読めないビット数です ({bits})");
    }
}
