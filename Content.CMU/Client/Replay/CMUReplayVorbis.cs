using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Content.Client.CMU14.Replay;

/// <summary>
/// Decodes stock mono/stereo game assets on the save worker. Never invoked on imported replays.
/// Vorbis I, floor type 1, one submap. https://xiph.org/vorbis/doc/Vorbis_I_spec.html
/// </summary>
internal sealed class CMUReplayVorbis
{
    private sealed class EndOfPacket : Exception { }

    private sealed class Bits(byte[] data)
    {
        private int _at;
        public int Read(int n)
        {
            if (n < 0 || n > 32 || _at + n > data.Length * 8)
                throw new EndOfPacket();
            var value = 0;
            for (var i = 0; i < n; i++)
            {
                value |= ((data[_at >> 3] >> (_at & 7)) & 1) << i;
                _at++;
            }
            return value;
        }

        public float PackedFloat()
        {
            var v = Read(32);
            var m = v & 0x1fffff;
            return (float) ((v < 0 ? -m : m) * Math.Pow(2, ((v >> 21) & 1023) - 788));
        }
    }

    private static int Log(int n)
    {
        var bits = 0;
        while (n > 0)
        {
            bits++;
            n >>= 1;
        }
        return bits;
    }

    private sealed class Book
    {
        private readonly int[] _tree;
        public readonly int Dim;
        public readonly float[] Vectors = Array.Empty<float>();

        public Book(Bits b, ref int budget)
        {
            if (b.Read(24) != 0x564342)
                throw new InvalidDataException();
            Dim = b.Read(16);
            var entries = b.Read(24);
            if (Dim is < 1 or > 64 || entries is < 1 or > 65536 || (budget -= entries * (Dim + 4)) < 0)
                throw new InvalidDataException();
            var lengths = new int[entries];
            if (b.Read(1) == 1)
            {
                var len = b.Read(5) + 1;
                for (var i = 0; i < entries; len++)
                {
                    var count = b.Read(Log(entries - i));
                    if (len > 32 || i + count > entries)
                        throw new InvalidDataException();
                    Array.Fill(lengths, len, i, count);
                    i += count;
                }
            }
            else
            {
                var sparse = b.Read(1) != 0;
                for (var i = 0; i < entries; i++)
                    if (!sparse || b.Read(1) == 1)
                        lengths[i] = b.Read(5) + 1;
            }

            // Vorbis assigns each symbol the leftmost unused path of the requested depth.
            _tree = new int[entries * 4 + 66];
            var available = new int[33];
            available[0] = 1;
            var next = 2;
            for (var i = 0; i < entries; i++)
            {
                var len = lengths[i];
                if (len == 0)
                    continue;
                var depth = len;
                while (depth >= 0 && available[depth] == 0)
                    depth--;
                if (depth < 0)
                    throw new InvalidDataException();
                var cell = available[depth];
                available[depth] = 0;
                while (depth < len)
                {
                    _tree[cell] = next;
                    cell = next;
                    next += 2;
                    available[++depth] = cell + 1;
                }
                _tree[cell] = ~i;
            }
            var type = b.Read(4);
            if (type == 0)
                return;
            if (type > 2)
                throw new InvalidDataException();
            var min = b.PackedFloat();
            var delta = b.PackedFloat();
            var width = b.Read(4) + 1;
            var sequence = b.Read(1) == 1;
            var size = type == 1 ? (int) Math.Floor(Math.Pow(entries, 1d / Dim) + 1e-8) : entries * Dim;
            var values = new int[size];
            for (var i = 0; i < size; i++)
                values[i] = b.Read(width);
            Vectors = new float[entries * Dim];
            for (var i = 0; i < entries; i++)
            {
                var last = 0f;
                var index = i;
                for (var j = 0; j < Dim; j++)
                {
                    var pos = i * Dim + j;
                    var value = values[type == 1 ? index % size : pos] * delta + min + last;
                    Vectors[pos] = value;
                    if (sequence)
                        last = value;
                    if (type == 1)
                        index /= size;
                }
            }
        }

        public int Symbol(Bits b)
        {
            var node = _tree[1];
            while (node > 0)
                node = _tree[node + b.Read(1)];
            if (node == 0)
                throw new InvalidDataException();
            return ~node;
        }
    }

    private sealed class Floor
    {
        private readonly record struct Partition(int Size, int Bits, int Master, int[] Sub);
        private readonly Partition[] _parts;
        private readonly int[] _x;
        private readonly int[] _order;
        private readonly int _multiplier;
        private readonly int _range;

        public Floor(Bits b)
        {
            if (b.Read(16) != 1)
                throw new InvalidDataException();
            var classes = new int[b.Read(5)];
            var max = -1;
            for (var i = 0; i < classes.Length; i++)
                max = Math.Max(max, classes[i] = b.Read(4));
            var parts = new Partition[max + 1];
            for (var i = 0; i < parts.Length; i++)
            {
                var size = b.Read(3) + 1;
                var bits = b.Read(2);
                var master = bits > 0 ? b.Read(8) : 0;
                var sub = new int[1 << bits];
                for (var j = 0; j < sub.Length; j++)
                    sub[j] = b.Read(8) - 1;
                parts[i] = new Partition(size, bits, master, sub);
            }
            _parts = classes.Select(k => parts[k]).ToArray();
            _multiplier = b.Read(2) + 1;
            _range = 256 / _multiplier + (_multiplier == 3 ? 1 : 0);
            var width = b.Read(4);
            _x = new int[2 + _parts.Sum(p => p.Size)];
            _x[1] = 1 << width;
            for (var i = 2; i < _x.Length; i++)
                _x[i] = b.Read(width);
            _order = Enumerable.Range(0, _x.Length).OrderBy(i => _x[i]).ToArray();
        }

        private static readonly float[] Amplitudes = Enumerable.Range(0, 256)
            .Select(i => (float) Math.Exp((i - 255) * 0.062961312)).ToArray();

        public float[]? Decode(Bits b, Book[] books, int n)
        {
            if (b.Read(1) == 0)
                return null;
            var y = new int[_x.Length];
            var use = new bool[_x.Length];
            use[0] = use[1] = true;
            y[0] = b.Read(Log(_range - 1));
            y[1] = b.Read(Log(_range - 1));
            var at = 2;
            foreach (var part in _parts)
            {
                var selector = part.Bits == 0 ? 0 : books[part.Master].Symbol(b);
                for (var j = 0; j < part.Size; j++)
                {
                    var book = part.Sub[selector & (part.Sub.Length - 1)];
                    selector >>= part.Bits;
                    y[at++] = book < 0 ? 0 : books[book].Symbol(b);
                }
            }
            for (var i = 2; i < y.Length; i++)
            {
                var lo = 0;
                var hi = 1;
                for (var j = 2; j < i; j++)
                {
                    if (_x[j] > _x[lo] && _x[j] < _x[i])
                        lo = j;
                    if (_x[j] < _x[hi] && _x[j] > _x[i])
                        hi = j;
                }
                var pred = y[lo] + (y[hi] - y[lo]) * (_x[i] - _x[lo]) / (_x[hi] - _x[lo]);
                var v = y[i];
                var above = _range - pred;
                if (v > 0)
                    use[lo] = use[hi] = use[i] = true;
                y[i] = v >= 2 * Math.Min(pred, above)
                    ? above > pred ? v : _range - v - 1
                    : pred + ((v & 1) == 0 ? v / 2 : -(v + 1) / 2);
            }
            var floor = new float[n];
            var x0 = 0;
            var y0 = y[0] * _multiplier;
            foreach (var i in _order)
            {
                if (!use[i] || i == 0)
                    continue;
                var x1 = _x[i];
                var y1 = y[i] * _multiplier;
                for (var j = x0; j < Math.Min(n, x1); j++)
                    floor[j] = Amplitudes[Math.Clamp(y0 + (y1 - y0) * (j - x0) / (x1 - x0), 0, 255)];
                x0 = x1;
                y0 = y1;
            }
            if (x0 < n)
                Array.Fill(floor, Amplitudes[Math.Clamp(y0, 0, 255)], x0, n - x0);
            return floor;
        }
    }

    private sealed class Residue
    {
        private readonly int _type;
        private readonly int _start;
        private readonly int _end;
        private readonly int _size;
        private readonly int _classes;
        private readonly int _master;
        private readonly int[] _books;

        public Residue(Bits b)
        {
            _type = b.Read(16);
            _start = b.Read(24);
            _end = b.Read(24);
            _size = b.Read(24) + 1;
            _classes = b.Read(6) + 1;
            _master = b.Read(8);
            var masks = new int[_classes];
            for (var i = 0; i < _classes; i++)
                masks[i] = b.Read(3) | (b.Read(1) == 1 ? b.Read(5) << 3 : 0);
            _books = new int[_classes * 8];
            for (var i = 0; i < _books.Length; i++)
                _books[i] = (masks[i / 8] & (1 << (i % 8))) == 0 ? -1 : b.Read(8);
            if (_type > 2)
                throw new InvalidDataException();
        }

        public void Decode(Bits b, Book[] books, float[][] data, bool[] active)
        {
            var interleave = _type == 2 ? data.Length : 1;
            var channels = _type == 2 ? 1 : data.Length;
            var count = (Math.Min(data[0].Length * interleave, _end) - _start) / _size;
            if (count <= 0 || !active.Any(a => a))
                return;
            var master = books[_master];
            var classes = new int[count * channels];
            for (var pass = 0; pass < 8; pass++)
            for (var p = 0; p < count;)
            {
                if (pass == 0)
                {
                    for (var c = 0; c < channels; c++)
                    {
                        if (_type != 2 && !active[c])
                            continue;
                        var code = master.Symbol(b);
                        for (var j = master.Dim - 1; j >= 0; j--)
                        {
                            if (p + j < count)
                                classes[(p + j) * channels + c] = code % _classes;
                            code /= _classes;
                        }
                    }
                }
                for (var j = 0; j < master.Dim && p < count; j++, p++)
                for (var c = 0; c < channels; c++)
                {
                    if (_type != 2 && !active[c])
                        continue;
                    var index = _books[classes[p * channels + c] * 8 + pass];
                    if (index < 0)
                        continue;
                    var book = books[index];
                    for (var k = 0; k < _size; k += book.Dim)
                    {
                        var vector = book.Symbol(b) * book.Dim;
                        for (var a = 0; a < book.Dim; a++)
                        {
                            var at = _start + p * _size + (_type == 0 ? k / book.Dim + a * (_size / book.Dim) : k + a);
                            data[c + at % interleave][at / interleave] += book.Vectors[vector + a];
                        }
                    }
                }
            }
        }
    }

    private readonly record struct Mapping(int Floor, int Residue, int Mag);
    private readonly record struct Mode(bool Long, int Map);
    private readonly Book[] _books;
    private readonly Floor[] _floors;
    private readonly Residue[] _residues;
    private readonly Mapping[] _maps;
    private readonly Mode[] _modes;
    private readonly int _channels;
    private readonly int _small;
    private readonly int _large;
    private readonly CMUReplayDct _shortDct;
    private readonly CMUReplayDct _longDct;

    private CMUReplayVorbis(byte[] header, byte[] setup)
    {
        _channels = header[11];
        _small = 1 << (header[28] & 15);
        _large = 1 << (header[28] >> 4);
        if (_channels is < 1 or > 2 || _small < 64 || _large > 8192 || _small > _large)
            throw new InvalidDataException();
        _shortDct = new CMUReplayDct(_small / 2);
        _longDct = new CMUReplayDct(_large / 2);
        var b = new Bits(setup);
        if (b.Read(8) != 5 || b.Read(24) != 0x726f76 || b.Read(24) != 0x736962)
            throw new InvalidDataException();
        var budget = 4000000;
        _books = new Book[b.Read(8) + 1];
        for (var i = 0; i < _books.Length; i++)
            _books[i] = new Book(b, ref budget);
        for (var i = b.Read(6); i >= 0; i--)
            if (b.Read(16) != 0)
                throw new InvalidDataException();
        _floors = new Floor[b.Read(6) + 1];
        for (var i = 0; i < _floors.Length; i++)
            _floors[i] = new Floor(b);
        _residues = new Residue[b.Read(6) + 1];
        for (var i = 0; i < _residues.Length; i++)
            _residues[i] = new Residue(b);
        _maps = new Mapping[b.Read(6) + 1];
        for (var i = 0; i < _maps.Length; i++)
        {
            if (b.Read(16) != 0 || b.Read(1) == 1 && b.Read(4) != 0)
                throw new InvalidDataException();
            var mag = -1;
            if (b.Read(1) == 1)
            {
                if (_channels != 2 || b.Read(8) != 0)
                    throw new InvalidDataException();
                mag = b.Read(1);
                if (b.Read(1) == mag)
                    throw new InvalidDataException();
            }
            b.Read(10);
            _maps[i] = new Mapping(b.Read(8), b.Read(8), mag);
        }
        _modes = new Mode[b.Read(6) + 1];
        for (var i = 0; i < _modes.Length; i++)
        {
            var large = b.Read(1) == 1;
            if (b.Read(32) != 0)
                throw new InvalidDataException();
            _modes[i] = new Mode(large, b.Read(8));
        }
        if (b.Read(1) == 0)
            throw new InvalidDataException();
    }

    private float[] Block(byte[] packet)
    {
        var b = new Bits(packet);
        if (b.Read(1) != 0)
            throw new InvalidDataException();
        var mode = _modes[b.Read(Log(_modes.Length - 1))];
        var map = _maps[mode.Map];
        var n = (mode.Long ? _large : _small) / 2;
        if (mode.Long)
            b.Read(2);
        var data = new float[_channels][];
        var floors = new float[]?[_channels];
        var active = new bool[_channels];
        for (var c = 0; c < _channels; c++)
        {
            data[c] = new float[n];
            floors[c] = _floors[map.Floor].Decode(b, _books, n);
            active[c] = floors[c] != null;
        }
        if (map.Mag >= 0 && (active[0] || active[1]))
            active[0] = active[1] = true;
        try
        {
            _residues[map.Residue].Decode(b, _books, data, active);
        }
        catch (EndOfPacket)
        {
            // Vorbis permits a residue packet to end before all refinement passes.
        }
        if (map.Mag >= 0)
        {
            var mag = data[map.Mag];
            var angle = data[1 - map.Mag];
            for (var i = 0; i < n; i++)
            {
                var m = mag[i];
                var a = angle[i];
                mag[i] = a > 0 ? m : m + (m > 0 ? a : -a);
                angle[i] = a <= 0 ? m : m - (m > 0 ? a : -a);
            }
        }
        // Downmix before the linear inverse transform.
        var samples = new float[n];
        for (var c = 0; c < _channels; c++)
            if (floors[c] is { } floor)
                for (var i = 0; i < n; i++)
                    samples[i] += data[c][i] * floor[i] / _channels;
        (mode.Long ? _longDct : _shortDct).Transform(samples);
        var block = new float[n * 2];
        for (var i = 0; i < n / 2; i++)
        {
            block[i] = samples[n / 2 + i];
            block[n - 1 - i] = -block[i];
            block[n + i] = -samples[n / 2 - 1 - i];
            block[2 * n - 1 - i] = block[n + i];
        }
        return block;
    }

    // The overlap spans the smaller of the two neighboring half blocks.
    public static (float[] Samples, int Rate) Read(byte[] data, int maxSeconds)
    {
        var packets = new List<byte[]>();
        using var buffer = new MemoryStream();
        long length = 0;
        for (var p = 0; p < data.Length;)
        {
            if (data.Length - p < 27 || BitConverter.ToInt32(data, p) != 0x5367674F)
                throw new InvalidDataException();
            length = BitConverter.ToInt64(data, p + 6);
            var count = data[p + 26];
            var table = p + 27;
            p = table + count;
            for (var j = 0; j < count; j++)
            {
                var size = data[table + j];
                buffer.Write(data, p, size);
                p += size;
                if (size == 255)
                    continue;
                if (packets.Count > 65536)
                    throw new InvalidDataException();
                packets.Add(buffer.ToArray());
                buffer.SetLength(0);
            }
        }
        var rate = BitConverter.ToInt32(packets[0], 12);
        if (rate is < 8000 or > 192000 || length <= 0 || length > rate * 600L)
            throw new InvalidDataException();
        var output = new float[Math.Min(length, Math.Min(24000000, maxSeconds * rate))];
        var reader = new CMUReplayVorbis(packets[0], packets[2]);
        var prev = reader.Block(packets[3]);
        var written = 0;
        var windows = new Dictionary<int, float[]>();
        for (var i = 4; i < packets.Count && written < output.Length; i++)
        {
            var current = reader.Block(packets[i]);
            var overlap = Math.Min(prev.Length, current.Length) / 2;
            if (!windows.TryGetValue(overlap, out var window))
            {
                window = new float[overlap];
                for (var k = 0; k < overlap; k++)
                {
                    var wave = Math.Sin(Math.PI / 2 * (k + 0.5) / overlap);
                    window[k] = (float) Math.Sin(Math.PI / 2 * wave * wave);
                }
                windows.Add(overlap, window);
            }
            var before = (prev.Length - 2 * overlap) / 4;
            var after = (current.Length - 2 * overlap) / 4;
            var a = prev.Length / 2;
            var b = after;
            for (var k = 0; k < before && written < output.Length; k++)
                output[written++] = prev[a++];
            for (var k = 0; k < overlap && written < output.Length; k++)
                output[written++] = prev[a++] * window[overlap - 1 - k] + current[b++] * window[k];
            for (var k = 0; k < after && written < output.Length; k++)
                output[written++] = current[b++];
            prev = current;
        }
        if (written == 0)
            throw new InvalidDataException();
        for (var i = 0; i < written; i++)
            output[i] = Math.Clamp(output[i], -1f, 1f);
        return (output, rate);
    }
}
