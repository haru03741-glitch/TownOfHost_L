using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace TownOfHostL.Modules;

static class PngWriter
{
    static readonly uint[] Table = MakeTable();

    static uint[] MakeTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        return table;
    }

    public static byte[] FromBottomUpRgb(byte[] rgb, int width, int height)
    {
        int stride = width * 3;
        if (rgb.Length < stride * height) throw new ArgumentException($"{rgb.Length} < {stride * height}");
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal, true))
        {
            var row = new byte[stride + 1];
            row[0] = 2;
            for (int y = height - 1; y >= 0; y--)
            {
                int at = y * stride, up = y == height - 1 ? -1 : at + stride;
                for (int i = 0; i < stride; i++) row[i + 1] = (byte)(rgb[at + i] - (up < 0 ? 0 : rgb[up + i]));
                z.Write(row, 0, row.Length);
            }
        }

        using var png = new MemoryStream();
        png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height);
        head[8] = 8;
        head[9] = 2;
        Chunk(png, "IHDR", head);
        Chunk(png, "IDAT", packed.ToArray());
        Chunk(png, "IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    static void Chunk(Stream to, string name, byte[] data)
    {
        var body = new byte[data.Length + 4];
        for (int i = 0; i < 4; i++) body[i] = (byte)name[i];
        data.CopyTo(body, 4);
        uint crc = 0xFFFFFFFF;
        foreach (var b in body) crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        var num = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(num, data.Length);
        to.Write(num);
        to.Write(body);
        BinaryPrimitives.WriteUInt32BigEndian(num, crc ^ 0xFFFFFFFF);
        to.Write(num);
    }
}
