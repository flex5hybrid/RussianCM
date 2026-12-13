using System;
using System.IO;

namespace Content.Client.CMU14.Replay;

internal sealed partial class CMUReplayAvc
{
    // Bounded prefix tables: decoding never depends on a code length supplied by the file.
    private sealed class Codebook
    {
        private readonly int[] _codes;
        private readonly int[] _lookup;
        private readonly int _width;

        public Codebook(params int[] codes)
        {
            _codes = codes;
            foreach (var code in codes)
                _width = Math.Max(_width, code & 31);
            _lookup = new int[1 << _width];
            for (var i = 0; i < codes.Length; i++)
            {
                var length = codes[i] & 31;
                if (length == 0)
                    continue;
                var count = 1 << (_width - length);
                var index = (codes[i] >> 5) * count;
                Array.Fill(_lookup, (i << 5) | length, index, count);
            }
        }

        public void Write(Writer w, int symbol)
        {
            var code = _codes[symbol];
            if (code == 0)
                throw new InvalidDataException();
            w.Put(code >> 5, code & 31);
        }

        public int Read(Reader r)
        {
            var entry = _lookup[r.Peek(_width)];
            if (entry == 0)
                throw new InvalidDataException();
            r.Skip(entry & 31);
            return entry >> 5;
        }
    }

    private static readonly int[] Scan = { 0, 1, 4, 8, 5, 2, 3, 6, 9, 12, 13, 10, 7, 11, 14, 15 };
    private readonly int[] _values = new int[16];
    private readonly int[] _indices = new int[16];

    private static int Suffix(int old, int level)
    {
        var length = old == 0 ? 1 : old;
        return length < 6 && Math.Abs(level) > (3 << (length - 1)) ? length + 1 : length;
    }

    private void WriteLevel(int code, int suffix)
    {
        var prefix = code >> suffix;
        if (prefix < 14 || prefix == 14 && suffix != 0)
        {
            _output.Put(1, prefix + 1);
            _output.Put(code & ((1 << suffix) - 1), suffix);
        }
        else if (suffix == 0 && code < 30)
        {
            _output.Put(1, 15);
            _output.Put(code - 14, 4);
        }
        else
        {
            _output.Put(1, 16);
            _output.Put(code - (suffix == 0 ? 30 : 15 << suffix), 12);
        }
    }

    private int ReadLevel(int suffix)
    {
        var prefix = _input.Prefix();
        if (prefix == 15)
            return (suffix == 0 ? 30 : 15 << suffix) + _input.Get(12);
        if (prefix == 14 && suffix == 0)
            return 14 + _input.Get(4);
        return (prefix << suffix) + _input.Get(suffix);
    }

    private int WriteBlock(int offset, int context, int count)
    {
        var n = 0;
        var ones = 0;
        var first = count == 15 ? 1 : 0;
        for (var i = count - 1; i >= 0; i--)
        {
            var value = _coeff[offset + (count == 4 ? i : Scan[i + first])];
            if (value == 0)
                continue;
            if (n == ones && ones < 3 && Math.Abs(value) == 1)
                ones++;
            _values[n] = value;
            _indices[n++] = i;
        }
        Tokens[context].Write(_output, 4 * n + ones);
        if (n == 0)
            return 0;
        for (var i = 0; i < ones; i++)
            _output.Put(_values[i] < 0 ? 1 : 0, 1);
        var suffix = n > 10 && ones < 3 ? 1 : 0;
        for (var i = ones; i < n; i++)
        {
            var level = _values[i];
            var code = level < 0 ? -2 * level - 1 : 2 * level - 2;
            WriteLevel(i == ones && ones < 3 ? code - 2 : code, suffix);
            suffix = Suffix(suffix, level);
        }
        var zeros = _indices[0] + 1 - n;
        if (n < count)
            (count == 4 ? DcZeros : Zeros)[n].Write(_output, zeros);
        for (var i = 1; i < n && zeros > 0; i++)
        {
            var run = _indices[i - 1] - _indices[i] - 1;
            Runs[Math.Min(zeros, 7)].Write(_output, run);
            zeros -= run;
        }
        return n;
    }

    private int ReadBlock(int offset, int context, int count)
    {
        var token = Tokens[context].Read(_input);
        var n = token >> 2;
        var ones = token & 3;
        if (n > count || ones > n)
            throw new InvalidDataException();
        if (n == 0)
            return 0;
        for (var i = 0; i < ones; i++)
            _values[i] = _input.Get(1) == 0 ? 1 : -1;
        var suffix = n > 10 && ones < 3 ? 1 : 0;
        for (var i = ones; i < n; i++)
        {
            var code = ReadLevel(suffix);
            if (i == ones && ones < 3)
                code += 2;
            var level = (code >> 1) + 1;
            if (level > 2047)
                throw new InvalidDataException();
            _values[i] = (code & 1) == 0 ? level : -level;
            suffix = Suffix(suffix, level);
        }
        var zeros = n == count ? 0 : (count == 4 ? DcZeros : Zeros)[n].Read(_input);
        if (zeros + n > count)
            throw new InvalidDataException();
        var position = zeros + n - 1;
        for (var i = 0; i < n; i++)
        {
            _coeff[offset + (count == 4 ? position : Scan[position + (count == 15 ? 1 : 0)])] = _values[i];
            if (zeros > 0 && i < n - 1)
            {
                var run = Runs[Math.Min(zeros, 7)].Read(_input);
                if (run > zeros)
                    throw new InvalidDataException();
                zeros -= run;
                position -= run;
            }
            position--;
        }
        return n;
    }
}
