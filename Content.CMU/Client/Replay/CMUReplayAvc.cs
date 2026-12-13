using System;
using System.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client.CMU14.Replay;

/// <summary>
/// A narrow AVC codec for screen content. DC-predicted I4x4 on IDR, co-located P16x16
/// prediction and P-skip elsewhere. No B pictures, lookahead or dependency on future frames.
/// The reader accepts only the subset produced here, never arbitrary external AVC streams.
/// </summary>
internal sealed partial class CMUReplayAvc
{
    private static readonly int[] IntraPattern =
    {
        47,31,15,0,23,27,29,30,7,11,13,14,39,43,45,46,16,3,5,10,12,19,21,26,
        28,35,37,42,44,1,2,4,8,17,18,20,24,6,9,22,25,32,33,34,36,40,38,41,
    };
    private static readonly int[] InterPattern =
    {
        0,16,1,2,4,8,32,3,5,10,12,15,47,7,11,13,14,6,9,31,35,37,42,44,
        33,34,36,40,39,43,45,46,17,18,20,24,19,21,26,28,23,27,29,30,22,25,38,41,
    };

    private readonly Writer _output = new();
    private readonly Reader _input = new();
    private readonly int _width;
    private readonly int _height;
    private readonly int _stride;
    private readonly int _rows;
    private readonly int _area;
    private readonly byte[] _picture;
    private readonly byte[] _counts;
    private readonly MemoryStream _bitmap = new();
    private byte[] _source = Array.Empty<byte>();
    private byte[] _last = Array.Empty<byte>();
    private int _frameNumber;
    private int _idr;
    private long _lastIdr;
    private int _groupBytes;
    private int _index = -1;

    public CMUReplayAvc(int width, int height)
    {
        if (width is < 2 or > 4096 || height is < 2 or > 4096 ||
            (width & 1) != 0 || (height & 1) != 0 || width * height > 4096 * 2160)
            throw new InvalidDataException();
        _width = width;
        _height = height;
        _stride = (width + 15) & ~15;
        _rows = (height + 15) & ~15;
        _area = _stride * _rows;
        _picture = new byte[_area * 3 / 2];
        _counts = new byte[_picture.Length / 16];
    }

    private int Context(int i, int pitch, int x, int y)
    {
        var count = y == 0 ? 0 : _counts[i - pitch];
        if (x != 0)
            count = y == 0 ? _counts[i - 1] : (count + _counts[i - 1] + 1) >> 1;
        return count < 2 ? 0 : count < 4 ? 1 : count < 8 ? 2 : 3;
    }

    private void Residual(int x, int y, int pattern, bool encode)
    {
        if (pattern == 0)
            return;
        for (var i = 0; i < 16; i++)
        {
            if ((pattern & (1 << (i / 4))) == 0)
                continue;
            var bx = (x + BlockX(i)) / 4;
            var by = (y + BlockY(i)) / 4;
            var at = by * (_stride / 4) + bx;
            var context = Context(at, _stride / 4, bx, by);
            _counts[at] = (byte) (encode ? WriteBlock(16 * i, context, 16) : ReadBlock(16 * i, context, 16));
        }
        if (pattern < 16)
            return;
        for (var plane = 0; plane < 2; plane++)
        {
            if (encode)
                WriteBlock(Dc + 4 * plane, 4, 4);
            else
                ReadBlock(Dc + 4 * plane, 4, 4);
        }
        if (pattern < 32)
            return;
        for (var i = 0; i < 8; i++)
        {
            var bx = x / 8 + (i & 1);
            var by = y / 8 + ((i >> 1) & 1);
            var at = _area / 16 + (i >> 2) * (_area / 64) + by * (_stride / 8) + bx;
            var context = Context(at, _stride / 8, bx, by);
            _counts[at] = (byte) (encode ? WriteBlock(256 + 16 * i, context, 15) : ReadBlock(256 + 16 * i, context, 15));
        }
    }

    // Macroblocks have padded, 8-byte aligned rows. Compare eight samples per read.
    private bool Changed(int offset) =>
        BitConverter.ToInt64(_source, offset) != BitConverter.ToInt64(_last, offset);

    private bool Unchanged(int x, int y)
    {
        var p = y * _stride + x;
        for (var r = 0; r < 16; r++, p += _stride)
            if (Changed(p) || Changed(p + 8))
                return false;
        p = _area + y / 2 * (_stride / 2) + x / 2;
        for (var r = 0; r < 8; r++, p += _stride / 2)
            if (Changed(p) || Changed(p + _area / 4))
                return false;
        return true;
    }

    public CMUReplayFrame Encode(Image image, long at, bool packed = false)
    {
        if (_source.Length == 0)
        {
            _source = new byte[_picture.Length];
            _last = new byte[_picture.Length];
        }
        ConvertPixels(image, packed);
        var key = _groupBytes == 0 || at - _lastIdr >= 2000 ||
                  _groupBytes > CMUReplayBuffer.MaxBytes / 2 || _frameNumber == 254;
        if (key)
        {
            _lastIdr = at;
            _groupBytes = 0;
            _idr ^= 1;
        }
        _frameNumber = key ? 0 : _frameNumber + 1;
        StartSlice(key);
        Array.Clear(_counts, 0, _counts.Length);
        var skips = 0;
        for (var y = 0; y < _rows; y += 16)
        for (var x = 0; x < _stride; x += 16)
        {
            if (!key && Unchanged(x, y))
            {
                skips++;
                continue;
            }
            var pattern = Macroblock(x, y, key, true, 0);
            if (key)
            {
                _output.Put(0x3FFFF, 18); // I_NxN, 16 most-probable modes, chroma DC
                _output.Ue(Array.IndexOf(IntraPattern, pattern));
            }
            else
            {
                if (pattern == 0)
                {
                    skips++;
                    continue;
                }
                _output.Ue(skips);
                skips = 0;
                _output.Put(7, 3); // P_L0_16x16, zero motion vector difference
                _output.Ue(Array.IndexOf(InterPattern, pattern));
            }
            if (pattern != 0)
                _output.Put(1, 1); // mb_qp_delta
            Residual(x, y, pattern, true);
        }
        if (skips != 0)
            _output.Ue(skips);
        (_last, _source) = (_source, _last);
        var data = _output.Finish();
        _groupBytes += data.Length;
        return new CMUReplayFrame(at, data, Key: key);
    }

    private void DecodePacket(CMUReplayFrame frame)
    {
        ReadSlice(frame);
        Array.Clear(_counts, 0, _counts.Length);
        var blocks = _area / 256;
        var width = _stride / 16;
        var map = frame.Key ? IntraPattern : InterPattern;
        for (var block = 0; block < blocks; block++)
        {
            if (frame.Key)
            {
                _input.Expect(65535, 16);
                _input.Expect(3, 2);
            }
            else
            {
                block += _input.Ue();
                if (block > blocks)
                    throw new InvalidDataException();
                if (block == blocks)
                    break;
                _input.Expect(7, 3);
            }
            var code = _input.Ue();
            if (code >= map.Length)
                throw new InvalidDataException();
            var pattern = map[code];
            if (pattern != 0)
                _input.Expect(1, 1);
            var x = (block % width) * 16;
            var y = (block / width) * 16;
            Array.Clear(_coeff, 0, _coeff.Length);
            Residual(x, y, pattern, false);
            Macroblock(x, y, frame.Key, false, pattern);
        }
        _input.Finish();
    }

    // Sequential playback is one delta. A seek restarts at the nearest independent picture.
    public Image<Rgba32> Decode(CMUReplayClip clip, int index)
    {
        if (clip.Width != _width || clip.Height != _height || (uint) index >= clip.Frames.Length)
            throw new InvalidDataException();
        var key = index;
        while (key > 0 && !clip.Frames[key].Key)
            key--;
        if (!clip.Frames[key].Key || index - key > 254)
            throw new InvalidDataException();
        if (index < _index || _index < key)
            _index = key - 1;
        while (_index < index)
        {
            DecodePacket(clip.Frames[_index + 1]);
            _index++;
        }
        return Display();
    }
}
