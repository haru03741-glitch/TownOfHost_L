using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace TownOfHostL.Modules;

internal sealed class RemoteZip : IDisposable
{
    private readonly ZipArchive zip;

    private RemoteZip(Stream source) => zip = new ZipArchive(source, ZipArchiveMode.Read);

    public static RemoteZip Open(HttpClient http, string url)
    {
        var source = RangeStream.Open(http, url);
        return source == null ? null : new RemoteZip(source);
    }

    public byte[] Read(string name, long maxBytes)
    {
        var entry = zip.GetEntry(name);
        if (entry == null) return null;
        if (entry.Length > maxBytes) throw new InvalidDataException($"{name}: 大きすぎる ({entry.Length})");
        using var from = entry.Open();
        using var to = new MemoryStream((int)entry.Length);
        from.CopyTo(to);
        if (to.Length != entry.Length) throw new InvalidDataException($"{name}: 途中で切れている ({to.Length}/{entry.Length})");
        return to.ToArray();
    }

    public void Dispose() => zip.Dispose();

    private sealed class RangeStream : Stream
    {
        private const int BlockSize = 256 * 1024;
        private readonly HttpClient http;
        private readonly Dictionary<long, byte[]> blocks = new();
        private string url;
        private long length;

        private RangeStream(HttpClient http, string url) { this.http = http; this.url = url; }

        public static Stream Open(HttpClient http, string url)
        {
            var s = new RangeStream(http, url);
            using var res = s.Get(0);
            if (res.StatusCode == HttpStatusCode.NotFound) return null;
            res.EnsureSuccessStatusCode();
            var first = Body(res);
            if (res.StatusCode != HttpStatusCode.PartialContent) return new MemoryStream(first, false);
            s.length = res.Content.Headers.ContentRange?.Length ?? throw new InvalidDataException("大きさが分からない");
            s.url = res.RequestMessage?.RequestUri?.ToString() ?? url;
            s.blocks[0] = first;
            return s;
        }

        private HttpResponseMessage Get(long block)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Range = new RangeHeaderValue(block * BlockSize, (block + 1) * BlockSize - 1);
            return http.SendAsync(req).GetAwaiter().GetResult();
        }

        private static byte[] Body(HttpResponseMessage res) => res.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();

        private byte[] Block(long index)
        {
            if (blocks.TryGetValue(index, out var had)) return had;
            using var res = Get(index);
            if (res.StatusCode != HttpStatusCode.PartialContent) throw new HttpRequestException($"一部だけ受け取れない ({(int)res.StatusCode})");
            var data = Body(res);
            if (data.Length != Math.Min(BlockSize, length - index * BlockSize)) throw new InvalidDataException("受け取った大きさが違う");
            return blocks[index] = data;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (Position >= length || count <= 0) return 0;
            var block = Block(Position / BlockSize);
            int at = (int)(Position % BlockSize), n = Math.Min(count, block.Length - at);
            Buffer.BlockCopy(block, at, buffer, offset, n);
            Position += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin)
            => Position = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => Position + offset, _ => length + offset };

        public override long Position { get; set; }
        public override long Length => length;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
