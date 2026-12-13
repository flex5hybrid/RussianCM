using System;

namespace Content.Client.CMU14.Replay;

/// <summary>Reusable DCT-IV via a phase-rotated 2N point FFT, shared by Vorbis synthesis and AAC analysis.</summary>
internal sealed class CMUReplayDct
{
    private readonly double[] _real;
    private readonly double[] _imag;
    private readonly double[] _cos;
    private readonly double[] _sin;
    private readonly int[] _reverse;

    public CMUReplayDct(int n)
    {
        _real = new double[2 * n];
        _imag = new double[2 * n];
        _cos = new double[4 * n];
        _sin = new double[4 * n];
        _reverse = new int[n];
        for (var k = 0; k < _cos.Length; k++)
        {
            _cos[k] = Math.Cos(Math.PI * k / (4 * n));
            _sin[k] = Math.Sin(Math.PI * k / (4 * n));
        }
        for (var k = 1; k < n; k++)
            _reverse[k] = (_reverse[k / 2] >> 1) | ((k & 1) * n);
    }

    public void Transform(float[] values)
    {
        var n = _reverse.Length;
        for (var k = 0; k < n; k++)
        {
            var j = _reverse[k];
            _real[j] = values[k] * _cos[2 * k];
            _imag[j] = values[k] * _sin[2 * k];
            _real[j + 1] = _imag[j + 1] = 0;
        }
        for (var half = 1; half <= n; half *= 2)
        {
            var step = 4 * n / half;
            for (var start = 0; start < 2 * n; start += 2 * half)
            for (var i = 0; i < half; i++)
            {
                var j = start + i;
                var m = j + half;
                var c = _cos[i * step];
                var s = _sin[i * step];
                var r = _real[m] * c - _imag[m] * s;
                var t = _real[m] * s + _imag[m] * c;
                _real[m] = _real[j] - r;
                _imag[m] = _imag[j] - t;
                _real[j] += r;
                _imag[j] += t;
            }
        }
        for (var k = 0; k < n; k++)
            values[k] = (float) (_real[k] * _cos[2 * k + 1] - _imag[k] * _sin[2 * k + 1]);
    }
}
