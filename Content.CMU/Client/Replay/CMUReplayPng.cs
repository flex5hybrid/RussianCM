using System;
using System.IO;
using System.IO.Compression;
using SixLabors.ImageSharp;

namespace Content.Client.CMU14.Replay;

/// <summary>
/// Lossless RGB for the opaque game viewport. The stock content API exposes BMP output
/// but no raw pixel reader or PNG compression settings. Reuse its packed rows and use
/// one fast deflate pass with a fixed Up filter on the recording worker.
/// </summary>
internal sealed class CMUReplayPng
{
    private static readonly uint[] Crc = CreateCrcTable();
    private readonly MemoryStream _bitmap = new();
    private readonly MemoryStream _output = new();
    private byte[] _row = Array.Empty<byte>();

    private static uint[] CreateCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            var c = i;
            for (var j = 0; j < 8; j++)
                c = (c >> 1) ^ ((c & 1) == 0 ? 0u : 0xEDB88320u);
            table[i] = c;
        }
        return table;
    }

    private void Number(uint n)
    {
        _output.WriteByte((byte) (n >> 24));
        _output.WriteByte((byte) (n >> 16));
        _output.WriteByte((byte) (n >> 8));
        _output.WriteByte((byte) n);
    }

    private int Begin(uint type)
    {
        var start = (int) _output.Position;
        Number(0);
        Number(type);
        return start;
    }

    private void End(int start)
    {
        var end = (int) _output.Position;
        _output.Position = start;
        Number((uint) (end - start - 8));
        _output.Position = end;
        var data = _output.GetBuffer();
        var crc = uint.MaxValue;
        for (var i = start + 4; i < end; i++)
            crc = Crc[(crc ^ data[i]) & 255] ^ (crc >> 8);
        Number(~crc);
    }

    // One instance per worker. Only the returned immutable frame escapes into the ring.
    internal byte[] Encode(Image image)
    {
        var w = image.Width;
        var h = image.Height;
        var stride = (w * 3 + 3) & ~3;
        _bitmap.SetLength(0);
        _output.SetLength(0);
        if (_bitmap.Capacity < 54 + h * stride)
            _bitmap.Capacity = 54 + h * stride;
        image.SaveAsBmp(_bitmap);
        var bmp = _bitmap.GetBuffer();
        if (_bitmap.Length != 54 + h * stride || BitConverter.ToInt32(bmp, 10) != 54 ||
            BitConverter.ToInt32(bmp, 22) != h || bmp[28] != 24 || BitConverter.ToInt32(bmp, 30) != 0)
        {
            // Different BMP layout in a later engine release.
            image.SaveAsPng(_output);
            return _output.ToArray();
        }

        Number(0x89504E47);
        Number(0x0D0A1A0A);
        var header = Begin(0x49484452); // IHDR
        Number((uint) w);
        Number((uint) h);
        Number(0x08020000); // 8-bit RGB
        _output.WriteByte(0);
        End(header);

        var pixels = Begin(0x49444154); // IDAT
        _output.WriteByte(0x78);
        _output.WriteByte(0x01);
        if (_row.Length != 1 + 3 * w)
            _row = new byte[1 + 3 * w];
        var row = _row;
        ulong a = 1;
        ulong b = 0;
        using (var deflate = new DeflateStream(_output, CompressionLevel.Fastest, true))
        {
            for (var y = h - 1; y >= 0; y--)
            {
                row[0] = 2; // PNG Up, useful for repeated scanlines in pixel art
                a += row[0];
                b += a;
                var p = 54 + y * stride;
                for (var i = 1; i < row.Length; i += 3)
                {
                    // Bottom-up BGR to top-down RGB, accumulating the zlib Adler-32.
                    var r = row[i] = unchecked((byte) (bmp[p + 2] - (y == h - 1 ? 0 : bmp[p + stride + 2])));
                    var g = row[i + 1] = unchecked((byte) (bmp[p + 1] - (y == h - 1 ? 0 : bmp[p + stride + 1])));
                    var blue = row[i + 2] = unchecked((byte) (bmp[p] - (y == h - 1 ? 0 : bmp[p + stride])));
                    b += 3 * a + (uint) (3 * r + 2 * g + blue);
                    a += (uint) (r + g + blue);
                    p += 3;
                }
                a %= 65521;
                b %= 65521;
                deflate.Write(row, 0, row.Length);
            }
        }
        Number((uint) (b << 16 | a));
        End(pixels);
        End(Begin(0x49454E44)); // IEND
        return _output.ToArray();
    }
}
