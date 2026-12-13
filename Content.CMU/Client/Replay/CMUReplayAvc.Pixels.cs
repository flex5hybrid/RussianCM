using System;
using System.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client.CMU14.Replay;

internal sealed partial class CMUReplayAvc
{
    // Stock content exposes no raw row span. Use the supported uncompressed BMP writer
    // as a reusable pixel transfer buffer. No bitmap is retained in the replay ring.
    private void ConvertPixels(Image image, bool packed)
    {
        if (image.Width != (packed ? _width / 2 : _width) || image.Height != _height)
            throw new InvalidDataException();
        _bitmap.SetLength(0);
        var capacity = 128 + image.Width * image.Height * 4;
        if (_bitmap.Capacity < capacity)
            _bitmap.Capacity = capacity;
        image.SaveAsBmp(_bitmap);
        var bgr = _bitmap.GetBuffer();
        var offset = BitConverter.ToInt32(bgr, 10);
        var pixel = bgr[28] / 8;
        var pitch = (image.Width * pixel + 3) & ~3;
        if (pixel is not (3 or 4) || BitConverter.ToInt32(bgr, 22) != _height ||
            offset + _height * pitch != _bitmap.Length)
            throw new InvalidDataException();
        // BT.601 limited range, chroma averaged across all four source pixels.
        for (var y = 0; y < _height; y += 2)
        {
            var a = offset + (_height - 1 - y) * pitch;
            var p = y * _stride;
            var q = _area + y / 2 * (_stride / 2);
            if (packed)
            {
                for (var x = 0; x < _width; x += 2, a += pixel, p += 2, q++)
                {
                    _source[p] = bgr[a + 2];
                    _source[p + 1] = bgr[a + 1];
                    _source[p + _stride] = bgr[a - pitch + 2];
                    _source[p + _stride + 1] = bgr[a - pitch + 1];
                    _source[q] = bgr[a];
                    _source[q + _area / 4] = bgr[a - pitch];
                }
                continue;
            }
            for (var x = 0; x < _width; x += 2, a += pixel * 2, p += 2, q++)
            {
                var b = a + pixel;
                var c = a - pitch;
                var d = c + pixel;
                _source[p] = Luma(bgr, a);
                _source[p + 1] = Luma(bgr, b);
                _source[p + _stride] = Luma(bgr, c);
                _source[p + _stride + 1] = Luma(bgr, d);
                var blue = bgr[a] + bgr[b] + bgr[c] + bgr[d];
                var green = bgr[a + 1] + bgr[b + 1] + bgr[c + 1] + bgr[d + 1];
                var red = bgr[a + 2] + bgr[b + 2] + bgr[c + 2] + bgr[d + 2];
                _source[q] = (byte) (128 + ((112 * blue - 74 * green - 38 * red + 512) >> 10));
                _source[q + _area / 4] = (byte) (128 + ((112 * red - 94 * green - 18 * blue + 512) >> 10));
            }
        }
        if (_stride == _width && _height == _rows)
            return;
        Pad(0, _width, _height, _stride, _rows);
        Pad(_area, _width / 2, _height / 2, _stride / 2, _rows / 2);
        Pad(_area + _area / 4, _width / 2, _height / 2, _stride / 2, _rows / 2);
    }

    private static byte Luma(byte[] bgr, int p) =>
        (byte) (16 + ((25 * bgr[p] + 129 * bgr[p + 1] + 66 * bgr[p + 2] + 128) >> 8));

    private void Pad(int start, int w, int h, int stride, int rows)
    {
        if (stride != w)
        {
            for (var y = 0; y < h; y++)
            {
                var p = start + y * stride + w;
                Array.Fill(_source, _source[p - 1], p, stride - w);
            }
        }
        for (var y = h; y < rows; y++)
            Array.Copy(_source, start + (h - 1) * stride, _source, start + y * stride, stride);
    }

    private static byte Clamp(int component) => (byte) Math.Clamp(component >> 8, 0, 255);

    private Image<Rgba32> Display()
    {
        var image = new Image<Rgba32>(_width, _height);
        for (var y = 0; y < _height; y++)
        {
            var p = y * _stride;
            var uv = _area + (y / 2) * (_stride / 2);
            for (var x = 0; x < _width; x++)
            {
                var luma = 298 * (_picture[p + x] - 16) + 128;
                var cb = _picture[uv + x / 2] - 128;
                var cr = _picture[uv + _area / 4 + x / 2] - 128;
                image[x, y] = new Rgba32(Clamp(luma + 409 * cr), Clamp(luma - 100 * cb - 208 * cr),
                    Clamp(luma + 516 * cb), 255);
            }
        }
        return image;
    }
}
