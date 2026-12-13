using System;
using System.IO;

namespace Content.Client.CMU14.Replay;

/// <summary>
/// Mono AAC-LC for MP4 export. Sine long windows, 45 bands at 24 kHz, one
/// escape section and a common quantizer. One overlap frame of encoder delay.
/// </summary>
internal sealed class CMUReplayAac
{
    internal const int Step = 1024;
    // ISO/IEC 14496-3, spectral codebook 11. The leading 1 marks the code length.
    // Numerical codewords checked against FFmpeg n7.1 libavcodec/aactab.c.
    private static readonly int[] Codes =
    {
        16, 38, 89, 189, 412, 454, 935, 1936, 1986, 2015, 4070, 4083, 8187, 4076, 8186, 8190, 1934,
        37, 17, 40, 84, 183, 194, 402, 431, 913, 933, 949, 1950, 1984, 1954, 1997, 4054, 430,
        87, 39, 41, 88, 185, 192, 398, 419, 440, 921, 940, 961, 1969, 1942, 1982, 1994, 413,
        188, 85, 86, 90, 187, 196, 401, 421, 446, 918, 942, 953, 1953, 1937, 1957, 2005, 404,
        410, 182, 184, 186, 193, 396, 411, 432, 451, 926, 939, 956, 1951, 1935, 1961, 1999, 403,
        447, 190, 191, 195, 197, 414, 423, 441, 916, 930, 954, 963, 1958, 1959, 1979, 2004, 415,
        928, 399, 397, 400, 408, 422, 438, 452, 927, 943, 959, 1945, 1983, 1972, 1993, 2023, 424,
        950, 427, 420, 426, 434, 450, 453, 920, 932, 952, 1932, 1956, 1988, 1990, 2013, 2024, 429,
        1967, 914, 445, 444, 910, 919, 922, 931, 945, 1933, 1944, 1975, 2003, 2001, 2011, 4061, 436,
        2014, 937, 923, 924, 929, 938, 941, 947, 1931, 1970, 1976, 1998, 2017, 2016, 4050, 4069, 439,
        4067, 955, 936, 934, 944, 946, 951, 1947, 1946, 1978, 1973, 2006, 4055, 2020, 4056, 4074, 442,
        4072, 1952, 957, 948, 1930, 964, 1938, 1962, 1968, 1980, 2007, 4052, 4060, 4059, 4053, 4080, 449,
        4091, 1992, 1955, 1941, 1949, 1964, 1966, 1989, 2008, 2018, 2022, 4068, 4071, 4064, 4073, 4087, 912,
        4082, 1939, 958, 960, 1940, 1943, 1965, 1987, 1985, 2002, 4058, 4057, 4063, 4075, 4084, 4090, 917,
        4088, 1981, 1948, 1963, 1960, 1971, 1977, 2000, 2019, 2021, 4066, 4062, 4077, 4081, 4089, 4092, 915,
        8189, 2012, 1974, 1991, 1996, 1995, 2009, 2010, 4051, 4065, 4078, 4079, 4085, 4086, 8188, 8191, 925,
        962, 437, 417, 406, 407, 405, 409, 416, 418, 428, 425, 433, 435, 443, 448, 911, 36,
    };

    private readonly CMUReplayDct _dct = new(Step);
    private readonly float[] _spectrum = new float[Step];
    private readonly float[] _window = new float[Step * 2];
    private readonly int[] _values = new int[896];
    private readonly byte[] _packet = new byte[768];
    private int _bits;

    public CMUReplayAac()
    {
        for (var i = 0; i < _window.Length; i++)
            _window[i] = (float) Math.Sin(Math.PI * (i + 0.5) / _window.Length);
    }

    private void Put(int v, int width)
    {
        for (var i = width - 1; i >= 0; i--)
        {
            if (_bits < _packet.Length * 8 && (v & (1 << i)) != 0)
                _packet[_bits / 8] |= (byte) (128 >> (_bits & 7));
            _bits++;
        }
    }

    private void Escape(int v)
    {
        if (v < 16)
            return;
        var width = 4;
        while (v >= 2 << width)
            width++;
        Put(-1, width - 4);
        Put(0, 1);
        Put(v, width);
    }

    private void WritePair(int a, int b)
    {
        var x = Math.Abs(a);
        var y = Math.Abs(b);
        var code = Codes[17 * Math.Min(16, x) + Math.Min(16, y)];
        var width = 0;
        while (code >= (2 << width))
            width++;
        Put(code, width);
        if (x != 0)
            Put(a < 0 ? 1 : 0, 1);
        if (y != 0)
            Put(b < 0 ? 1 : 0, 1);
        Escape(x);
        Escape(y);
    }

    internal int Write(Stream file, short[] samples, int position)
    {
        float Sample(int i)
        {
            var at = position + i - Step;
            return (uint) at < samples.Length ? 2 * samples[at] * _window[i] : 0;
        }
        for (var i = 0; i < Step / 2; i++)
        {
            _spectrum[i] = -Sample(3 * Step / 2 - 1 - i) - Sample(3 * Step / 2 + i);
            _spectrum[Step / 2 + i] = Sample(i) - Sample(Step - 1 - i);
        }
        _dct.Transform(_spectrum);
        var peak = 0f;
        for (var i = 0; i < _values.Length; i++)
        {
            var x = _spectrum[i];
            var power = MathF.Pow(MathF.Abs(x), 0.75f);
            peak = Math.Max(peak, power);
            _spectrum[i] = x < 0 ? -power : power;
        }

        // Bound both the largest escape and the AAC bit reservoir per channel.
        var gain = Math.Max(100, (int) Math.Ceiling(100 + Math.Log(Math.Max(1, peak / 8190), 2) * (16d / 3)));
        for (; gain < 255; gain += Math.Max(1, (_bits - 4900) / 420))
        {
            var factor = MathF.Pow(2, (100 - gain) * (3f / 16));
            for (var i = 0; i < _values.Length; i++)
                _values[i] = (int) Math.Round(_spectrum[i] * factor);
            _bits = 0;
            Array.Clear(_packet, 0, _packet.Length);
            Put(0, 7); // single channel element
            Put(gain, 8);
            Put(0, 4);
            Put(45, 6);
            Put(0, 1);
            Put(11, 4);
            Put(31, 5);
            Put(14, 5);
            Put(0, 24);
            Put(0, 24); // 45 zero scale deltas, no pulse, TNS or gain control
            for (var i = 0; i < _values.Length; i += 2)
                WritePair(_values[i], _values[i + 1]);
            Put(7, 3);
            if (_bits > 5400)
                continue;
            var bytes = (_bits + 7) / 8;
            file.Write(_packet, 0, bytes);
            return bytes;
        }
        throw new InvalidDataException();
    }
}
