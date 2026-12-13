using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Content.Client.CMU14.Replay;

/// <summary>Samples of game asset playback, never microphone data or desktop loopback.</summary>
internal readonly record struct CMUReplaySound(string File, int Id, long Time, float Offset, float Pitch, float Gain, int LeadMs = 0)
{
    internal const int Interval = 12;
    internal const int MaxPoints = 240000;

    public static short[] Mix(CMUReplayClip clip, CMUReplaySound[] points, Func<string, Stream> load,
        Action<string> unsupported)
    {
        if (points.Length == 0)
            return Array.Empty<short>();

        var mix = new float[clip.MediaMs * CMUReplayClip.SamplesPerMs];
        var origin = clip.Frames[0].At;
        var loaded = false;
        foreach (var group in points.GroupBy(s => s.File))
        {
            try
            {
                // Paths come from active local game sources only. A replay file contains PCM,
                // never a list of resources for a recipient to load.
                using var input = load(group.Key);
                using var buffer = new MemoryStream();
                var block = new byte[16384];
                int read;
                while ((read = input.Read(block, 0, block.Length)) > 0)
                {
                    if (buffer.Length + read > 24 * 1024 * 1024)
                        throw new InvalidDataException();
                    buffer.Write(block, 0, read);
                }
                var bytes = buffer.ToArray();
                var seconds = 1 + (int) Math.Min(600, Math.Ceiling(group.Max(p => p.Offset)));
                var (samples, rate) = group.Key.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase)
                    ? CMUReplayVorbis.Read(bytes, seconds)
                    : Wave(bytes);
                foreach (var voice in group.GroupBy(s => s.Id))
                    Add(mix, origin, voice.ToArray(), samples, rate);
                loaded = true;
            }
            // An unsupported game resource must not prevent saving the rest of the replay.
            catch (Exception)
            {
                unsupported(group.Key);
            }
        }
        if (!loaded)
            return Array.Empty<short>();

        var result = new short[mix.Length];
        for (var i = 0; i < result.Length; i++)
            result[i] = (short) Math.Clamp((int) (mix[i] * 32767), -32768, 32767);
        return result;
    }

    private static void Add(float[] output, long origin, CMUReplaySound[] points, float[] samples, int rate)
    {
        double source = 0;
        var continuous = false;
        for (var i = 0; i < points.Length; i++)
        {
            var point = points[i];
            var lead = point.LeadMs;
            var start = checked((int) (point.Time - origin) - lead) * CMUReplayClip.SamplesPerMs;
            var gap = i + 1 == points.Length ? long.MaxValue : points[i + 1].Time - point.Time;
            var linked = gap <= 3 * Interval;
            var count = (lead + (linked ? (int) gap : Interval)) * CMUReplayClip.SamplesPerMs;
            var gain = point.Gain;
            var nextGain = linked ? points[i + 1].Gain : 0f;
            // OpenAL position advances in device-sized steps. Keep the fractional cursor
            // across polls and re-anchor on a restart, loop wrap or a real discontinuity.
            var expected = (double) point.Offset * rate;
            if (lead > 0)
                source = 0;
            else if (!continuous || Math.Abs(expected - source) > 0.065 * rate)
                source = expected;
            var step = (double) rate * point.Pitch / CMUReplayClip.AudioRate;
            for (var j = 0; j < count && start + j < output.Length; j++, source += step)
            {
                var idx = (int) source;
                if (start + j < 0 || idx < 0 || idx + 1 >= samples.Length)
                    continue;
                var value = samples[idx] + (samples[idx + 1] - samples[idx]) * (float) (source - idx);
                output[start + j] += value * (gain + (nextGain - gain) * j / count);
            }
            continuous = linked;
        }
    }

    private static (float[] Samples, int Rate) Wave(byte[] bytes)
    {
        if (BitConverter.ToUInt32(bytes, 0) != 0x46464952 || BitConverter.ToUInt32(bytes, 8) != 0x45564157)
            throw new InvalidDataException();
        int channels = 0, rate = 0, size = 0;
        for (var pos = 12; pos <= bytes.Length - 8;)
        {
            var type = BitConverter.ToUInt32(bytes, pos);
            var length = BitConverter.ToInt32(bytes, pos + 4);
            pos += 8;
            if (length < 0 || length > bytes.Length - pos)
                throw new InvalidDataException();
            if (type == 0x20746D66 && length >= 16)
            {
                if (BitConverter.ToUInt16(bytes, pos) != 1)
                    throw new InvalidDataException();
                channels = BitConverter.ToUInt16(bytes, pos + 2);
                rate = BitConverter.ToInt32(bytes, pos + 4);
                size = BitConverter.ToUInt16(bytes, pos + 14);
            }
            if (type == 0x61746164 && channels is 1 or 2 && size is 8 or 16 && rate is >= 8000 and <= 192000)
            {
                var samples = new float[length / (size / 8 * channels)];
                for (var i = 0; i < samples.Length; i++)
                for (var j = 0; j < channels; j++, pos += size / 8)
                    samples[i] += (size == 8 ? (bytes[pos] - 128) / 128f : BitConverter.ToInt16(bytes, pos) / 32768f) / channels;
                return (samples, rate);
            }
            pos += length + (length & 1);
        }
        throw new InvalidDataException();
    }
}
