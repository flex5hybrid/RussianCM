using System;

namespace Content.Client.CMU14.Replay;

internal sealed partial class CMUReplayAvc
{
    // One 16x16 macroblock: sixteen Y blocks, four Cb, four Cr, then the two 2x2 DC groups.
    private const int Dc = 384;
    private readonly int[] _coeff = new int[392];
    private readonly int[] _tmp = new int[16];
    private readonly int[] _dc = new int[4];
    private static readonly int[] Quant = { 13107, 8066, 5243 };
    private static readonly int[] Scale = { 80, 104, 128 }; // LevelScale at QP 18.

    private static int Quantize(int value, int factor, int shift)
    {
        var magnitude = (Math.Abs(value) * factor + (1 << shift) / 3) >> shift;
        return value < 0 ? -magnitude : magnitude;
    }

    private static void Forward(int[] v, int i, int d, int a, int b, int c, int e)
    {
        v[i] = a + b + c + e;
        v[i + d] = 2 * (a - e) + b - c;
        v[i + 2 * d] = a - b - c + e;
        v[i + 3 * d] = a - e - 2 * (b - c);
    }

    private bool Transform(int pos, int pitch, int offset, int prediction, bool chroma)
    {
        for (var y = 0; y < 4; y++, pos += pitch)
        {
            var a = _source[pos] - (prediction < 0 ? _picture[pos] : prediction);
            var b = _source[pos + 1] - (prediction < 0 ? _picture[pos + 1] : prediction);
            var c = _source[pos + 2] - (prediction < 0 ? _picture[pos + 2] : prediction);
            var d = _source[pos + 3] - (prediction < 0 ? _picture[pos + 3] : prediction);
            Forward(_tmp, 4 * y, 1, a, b, c, d);
        }
        for (var x = 0; x < 4; x++)
            Forward(_tmp, x, 4, _tmp[x], _tmp[x + 4], _tmp[x + 8], _tmp[x + 12]);

        var any = 0;
        for (var i = chroma ? 1 : 0; i < 16; i++)
        {
            var q = Quantize(_tmp[i], Quant[(i & 1) + ((i >> 2) & 1)], 18);
            _coeff[offset + i] = q;
            any |= q;
        }
        return any != 0;
    }

    private static void Hadamard(int[] src, int at, int[] dest)
    {
        var a = src[at] + src[at + 1];
        var b = src[at] - src[at + 1];
        var c = src[at + 2] + src[at + 3];
        var d = src[at + 2] - src[at + 3];
        dest[0] = a + c;
        dest[1] = b + d;
        dest[2] = a - c;
        dest[3] = b - d;
    }

    private void Reconstruct(int pos, int pitch, int offset, int prediction, int? chromaDc)
    {
        for (var y = 0; y < 4; y++)
        {
            var p = offset + 4 * y;
            var even = Scale[y & 1];
            var odd = Scale[(y & 1) + 1];
            var a = y == 0 && chromaDc.HasValue ? chromaDc.Value : _coeff[p] * even;
            var b = _coeff[p + 1] * odd;
            var c = _coeff[p + 2] * even;
            var d = _coeff[p + 3] * odd;
            _tmp[4 * y] = (a + c) + (b + (d >> 1));
            _tmp[4 * y + 1] = (a - c) + ((b >> 1) - d);
            _tmp[4 * y + 2] = (a - c) - ((b >> 1) - d);
            _tmp[4 * y + 3] = (a + c) - (b + (d >> 1));
        }
        for (var x = 0; x < 4; x++, pos++)
        {
            var a = _tmp[x] + _tmp[8 + x] + 32;
            var b = _tmp[x] - _tmp[8 + x] + 32;
            var c = (_tmp[4 + x] >> 1) - _tmp[12 + x];
            var d = _tmp[4 + x] + (_tmp[12 + x] >> 1);
            Pixel(pos, prediction, (a + d) >> 6);
            Pixel(pos + pitch, prediction, (b + c) >> 6);
            Pixel(pos + 2 * pitch, prediction, (b - c) >> 6);
            Pixel(pos + 3 * pitch, prediction, (a - d) >> 6);
        }
    }

    private void Pixel(int i, int prediction, int delta) =>
        _picture[i] = (byte) Math.Clamp((prediction < 0 ? _picture[i] : prediction) + delta, 0, 255);

    private int Predict(int pos, int pitch, bool top, bool left)
    {
        var sum = 0;
        if (top)
            sum += _picture[pos - pitch] + _picture[pos - pitch + 1] +
                   _picture[pos - pitch + 2] + _picture[pos - pitch + 3];
        if (left)
            sum += _picture[pos - 1] + _picture[pos - 1 + pitch] +
                   _picture[pos - 1 + pitch * 2] + _picture[pos - 1 + pitch * 3];
        return top && left ? (sum + 4) >> 3 : top || left ? (sum + 2) >> 2 : 128;
    }

    private static int BlockX(int block) => ((block & 1) << 2) + (block & 4) * 2;
    private static int BlockY(int block) => ((block & 2) << 1) + (block & 8);

    // Prediction is made against reconstructed pixels, so quantisation errors never accumulate
    // between our reference and the picture held by an independent decoder.
    private int Macroblock(int x, int y, bool key, bool encode, int pattern)
    {
        var pos = y * _stride + x;
        for (var i = 0; i < 16; i++)
        {
            var bx = BlockX(i);
            var by = BlockY(i);
            var at = pos + by * _stride + bx;
            var prediction = key ? Predict(at, _stride, y + by != 0, x + bx != 0) : -1;
            var flag = 1 << (i / 4);
            var coded = encode ? Transform(at, _stride, i * 16, prediction, false) : (pattern & flag) != 0;
            if (coded)
                pattern |= flag;
            if (key || coded)
                Reconstruct(at, _stride, i * 16, prediction, null);
        }

        var pitch = _stride / 2;
        var chroma = pattern >> 4;
        for (var plane = 0; plane < 2; plane++)
        {
            var start = _area + plane * (_area / 4) + (y / 2) * pitch + x / 2;
            var dc = Dc + 4 * plane;
            var block = 256 + 64 * plane;
            if (encode)
            {
                for (var i = 0; i < 4; i++)
                {
                    var at = start + BlockY(i) * pitch + BlockX(i);
                    var prediction = key ? ChromaPrediction(start, pitch, x, y, i) : -1;
                    if (Transform(at, pitch, block + 16 * i, prediction, true))
                        chroma = 2;
                    _dc[i] = _tmp[0];
                }
                Hadamard(_dc, 0, _dc);
                for (var i = 0; i < 4; i++)
                {
                    var value = Quantize(_dc[i], Quant[0], 19);
                    _coeff[dc + i] = value;
                    if (value != 0 && chroma == 0)
                        chroma = 1;
                }
            }
            if (!key && chroma == 0)
                continue;
            Hadamard(_coeff, dc, _dc);
            for (var i = 0; i < 4; i++)
            {
                var at = start + BlockY(i) * pitch + BlockX(i);
                Reconstruct(at, pitch, block + 16 * i,
                    key ? ChromaPrediction(start, pitch, x, y, i) : -1, _dc[i] * 40);
            }
        }
        return (pattern & 15) | (chroma << 4);
    }

    private int ChromaPrediction(int start, int pitch, int x, int y, int block)
    {
        var top = y != 0 && (block != 2 || x == 0);
        var left = x != 0 && (block != 1 || y == 0);
        var sum = 0;
        for (var i = 0; i < 4; i++)
        {
            if (top)
                sum += _picture[start - pitch + BlockX(block) + i];
            if (left)
                sum += _picture[start - 1 + (BlockY(block) + i) * pitch];
        }
        return top && left ? (sum + 4) >> 3 : top || left ? (sum + 2) >> 2 : 128;
    }
}
