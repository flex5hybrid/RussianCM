using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Content.Client.CMU14.Replay;

internal sealed record CMUReplayLine(long At, string Text, bool Emote);

internal sealed record CMUReplayFrame(long At, byte[] Data, bool Marker = false, bool Key = true);

/// <summary>Frames are immutable. Saving snapshots only copies references, never the frame payload.</summary>
internal sealed class CMUReplayBuffer
{
    internal const int MaxBytes = 128 * 1024 * 1024;
    internal const int MaxFrame = 16 * 1024 * 1024;
    internal const int MaxFrames = 18001;
    private readonly Queue<CMUReplayFrame> _frames = new();

    public int Bytes { get; private set; }
    public int Count => _frames.Count;
    public long First => _frames.Peek().At;
    public long Last { get; private set; }
    public long Duration => Count == 0 ? 0 : Last - First;

    public void Add(CMUReplayFrame frame)
    {
        if (frame.Data.Length is 0 or > MaxFrame || Count != 0 && frame.At <= Last)
            throw new InvalidDataException();

        while (Count > 0 && (!_frames.Peek().Key || frame.At - First > 300000 || Bytes + frame.Data.Length > MaxBytes || Count >= MaxFrames))
            Bytes -= _frames.Dequeue().Data.Length;

        if (Count == 0 && !frame.Key)
            throw new InvalidDataException();
        _frames.Enqueue(frame);
        Last = frame.At;
        Bytes += frame.Data.Length;
    }

    public CMUReplayFrame[] Snapshot(long since)
    {
        // Keep the preceding IDR for decoding only. Trim removes the prefix on the save worker.
        var start = 0;
        var index = 0;
        foreach (var frame in _frames)
        {
            if (frame.At >= since)
            {
                if (frame.Key)
                    start = index;
                break;
            }
            if (frame.Key)
                start = index;
            index++;
        }
        return since > Last ? Array.Empty<CMUReplayFrame>() : _frames.Skip(start).ToArray();
    }

    public void Clear()
    {
        _frames.Clear();
        Last = Bytes = 0;
    }
}

/// <summary>
/// A narrow Matroska profile. AVC access units or legacy independent images with millisecond timestamps.
/// No native codec, filesystem access or external process. The reader accepts only our own profile.
/// </summary>
internal sealed record CMUReplayClip(int Width, int Height, bool Hud, CMUReplayFrame[] Frames)
{
    private const uint Cluster = 0x1F43B675;
    private const uint Segment = 0x18538067;
    private const uint Magic = 0x52434D31; // RCM1 in a legal EBML Void, ignored by other players.

    internal const int AudioRate = 24000;
    internal const int SamplesPerMs = AudioRate / 1000;
    internal const int MaxFile = CMUReplayBuffer.MaxBytes + 20 * 1024 * 1024;
    public short[] Audio { get; init; } = Array.Empty<short>();
    public bool Avc { get; init; }
    public bool Lossless { get; init; }
    public string Codec => Avc ? "H.264" : Lossless ? "PNG" : "JPEG";
    public CMUReplayLine[] Chat { get; init; } = Array.Empty<CMUReplayLine>();

    public long Duration => Frames[^1].At - Frames[0].At;

    public int MediaMs => checked((int) Duration + FrameMs(Frames.Length - 1));

    public int FrameMs(int index)
    {
        if (index + 1 < Frames.Length)
            return checked((int) (Frames[index + 1].At - Frames[index].At));
        return index == 0 ? 100 : Math.Clamp((int) (Frames[index].At - Frames[index - 1].At), 1, 1000);
    }

    public CMUReplayClip Trim(int start, int end)
    {
        if (start < 0 || end < start || end >= Frames.Length)
            throw new ArgumentOutOfRangeException();
        var frames = Frames.Skip(start).Take(end - start + 1).ToArray();
        if (Avc && !frames[0].Key)
        {
            // Rebuild only the leading partial GOP, so no frame preceding the requested cut leaks.
            var decoder = new CMUReplayAvc(Width, Height);
            var encoder = new CMUReplayAvc(Width, Height);
            for (var i = 0; i < frames.Length && !frames[i].Key; i++)
            {
                using var image = decoder.Decode(this, start + i);
                frames[i] = encoder.Encode(image, frames[i].At) with { Marker = frames[i].Marker };
            }
        }
        var result = this with
        {
            Frames = frames,
            Chat = Chat.Where(line => line.At >= Frames[start].At && line.At <= Frames[end].At).ToArray(),
        };
        if (Audio.Length == 0)
            return result;
        var samples = new short[result.MediaMs * SamplesPerMs];
        var offset = checked((int) (Frames[start].At - Frames[0].At) * SamplesPerMs);
        // Never include sound from beyond the selected end, even if the new last frame is longer.
        var limit = checked((int) (Frames[end].At - Frames[start].At) + FrameMs(end));
        Array.Copy(Audio, offset, samples, 0, Math.Min(samples.Length, limit * SamplesPerMs));
        return result with { Audio = samples };
    }

    public int FrameAt(long at)
    {
        var lo = 0;
        var hi = Frames.Length;
        while (lo + 1 < hi)
        {
            var mid = (lo + hi) / 2;
            if (Frames[mid].At <= at)
                lo = mid;
            else
                hi = mid;
        }

        return lo;
    }

    private static void Number(Stream stream, long value, int bytes)
    {
        for (var i = bytes - 1; i >= 0; i--)
            stream.WriteByte((byte) (value >> (8 * i)));
    }

    // Four-byte EBML sizes make packet headers constant length. The largest packet is capped at 16 MiB.
    private static void Header(Stream stream, uint id, int length)
    {
        Number(stream, id, id > 0xFFFFFF ? 4 : id > 0xFFFF ? 3 : id > 0xFF ? 2 : 1);
        Number(stream, 0x10000000 | length, 4);
    }

    private static void UInt(Stream stream, uint id, int value)
    {
        Header(stream, id, 4);
        Number(stream, value, 4);
    }

    private static void Text(Stream stream, uint id, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        Header(stream, id, bytes.Length);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static void Group(Stream parent, uint id, Action<Stream> write)
    {
        using var buffer = new MemoryStream();
        write(buffer);
        Header(parent, id, (int) buffer.Length);
        buffer.WriteTo(parent);
    }

    private static void Preamble(Stream stream)
    {
        Group(stream, 0x1A45DFA3, s =>
        {
            UInt(s, 0x4286, 1);
            UInt(s, 0x42F7, 1);
            UInt(s, 0x42F2, 4);
            UInt(s, 0x42F3, 4);
            Text(s, 0x4282, "matroska");
            UInt(s, 0x4287, 4);
            UInt(s, 0x4285, 2);
        });
        Header(stream, Segment, 0x0FFFFFFF); // unknown length for streaming
    }

    private static void WriteTrack(Stream stream, int width, int height, bool hud, bool lossless, bool avc, bool hasAudio)
    {
        Group(stream, 0x1654AE6B, tracks =>
        {
            WriteVideoTrack(tracks, width, height, hud, lossless, avc);
            if (!hasAudio)
                return;
            Group(tracks, 0xAE, track =>
            {
                UInt(track, 0xD7, 2);
                UInt(track, 0x73C5, 2);
                UInt(track, 0x83, 2);
                Text(track, 0x86, "A_PCM/INT/LIT");
                Text(track, 0x536E, "RuCM / Game");
                Group(track, 0xE1, audio =>
                {
                    Header(audio, 0xB5, 8);
                    Number(audio, BitConverter.DoubleToInt64Bits(AudioRate), 8);
                    UInt(audio, 0x9F, 1);
                    UInt(audio, 0x6264, 16);
                });
            });
        });
    }

    private static void WriteVideoTrack(Stream tracks, int width, int height, bool hud, bool lossless, bool avc)
    {
        Group(tracks, 0xAE, track =>
        {
            UInt(track, 0xD7, 1);
            UInt(track, 0x73C5, 1);
            UInt(track, 0x83, 1);
            Text(track, 0x86, avc ? "V_MPEG4/ISO/AVC" : lossless ? "V_MS/VFW/FOURCC" : "V_MJPEG");
            if (avc)
            {
                var config = CMUReplayAvc.Configuration(width, height);
                Header(track, 0x63A2, config.Length);
                track.Write(config, 0, config.Length);
            }
            else if (lossless)
            {
                // Matroska VfW CodecPrivate: little-endian BITMAPINFOHEADER for independent PNG frames.
                Header(track, 0x63A2, 40);
                Number(track, 0x28000000, 4);
                Number(track, width & 255, 1);
                Number(track, width >> 8, 1);
                Number(track, 0, 2);
                Number(track, height & 255, 1);
                Number(track, height >> 8, 1);
                Number(track, 0, 2);
                Number(track, 0x01002000, 4); // 1 plane, 32 bpp
                Number(track, 0x4D504E47, 4); // MPNG
                Number(track, 0, 8);
                Number(track, 0, 8);
                Number(track, 0, 4);
            }
            Text(track, 0x536E, hud ? "RuCM / HUD" : "RuCM / World");
            Group(track, 0xE0, video =>
            {
                UInt(video, 0xB0, width);
                UInt(video, 0xBA, height);
            });
        });
    }

    public void Write(Stream stream)
    {
        if (Frames.Length is 0 or > CMUReplayBuffer.MaxFrames || Width is < 1 or > 2560 || Height is < 1 or > 1440)
            throw new InvalidDataException();

        if (!Frames[0].Key || Avc && (Lossless || ((Width | Height) & 1) != 0))
            throw new InvalidDataException();
        var sound = Audio.Length > 0;
        if (sound && Audio.Length != MediaMs * SamplesPerMs)
            throw new InvalidDataException();
        Preamble(stream);
        var origin = stream.Position;
        Header(stream, 0xEC, 13);
        Number(stream, Magic, 4);
        Number(stream, Width, 2);
        Number(stream, Height, 2);
        Number(stream, (Hud ? 1 : 0) | (Lossless ? 2 : 0) | (Avc ? 4 : 0) | (sound ? 8 : 0), 1);
        Number(stream, Frames.Length, 4);

        Group(stream, 0x1549A966, s =>
        {
            UInt(s, 0x2AD7B1, 1000000);
            Text(s, 0x4D80, "RuCM Replay");
            Text(s, 0x5741, "RussianCM Content");
            Header(s, 0x4489, 8);
            Number(s, BitConverter.DoubleToInt64Bits(MediaMs), 8);
        });
        WriteTrack(stream, Width, Height, Hud, Lossless, Avc, sound);

        var cues = new List<(int Time, int Position)>();
        var pcm = sound ? new byte[8192] : Array.Empty<byte>();
        for (var i = 0; i < Frames.Length; i++)
        {
            var frame = Frames[i];
            var time = checked((int) (frame.At - Frames[0].At));
            if (frame.Key && (Avc || cues.Count == 0 || time - cues[^1].Time >= 2000 || frame.Marker))
                cues.Add((time, checked((int) (stream.Position - origin))));

            var samples = sound ? FrameMs(i) * SamplesPerMs : 0;
            Header(stream, Cluster, 24 + frame.Data.Length + (sound ? 9 + 2 * samples : 0));
            UInt(stream, 0xE7, time);
            Header(stream, 0xEC, 1);
            stream.WriteByte(frame.Marker ? (byte) 1 : (byte) 0);
            Header(stream, 0xA3, frame.Data.Length + 4);
            Number(stream, frame.Key ? 0x81000080 : 0x81000000, 4);
            stream.Write(frame.Data, 0, frame.Data.Length);
            if (!sound)
                continue;
            Header(stream, 0xA3, 4 + 2 * samples);
            Number(stream, 0x82000080, 4);
            var pos = time * SamplesPerMs;
            while (samples > 0)
            {
                var chunk = Math.Min(samples, pcm.Length / 2);
                for (var j = 0; j < chunk; j++)
                {
                    var value = Audio[pos++];
                    pcm[2 * j] = (byte) value;
                    pcm[2 * j + 1] = (byte) (value >> 8);
                }
                stream.Write(pcm, 0, chunk * 2);
                samples -= chunk;
            }
        }

        // Optional local transcript. The rendered MP4 deliberately has no transcript.
        if (Chat.Length > 0)
        {
            Group(stream, 0xEC, chat =>
            {
                Number(chat, Chat.Length, 2);
                foreach (var line in Chat)
                {
                    var bytes = Encoding.UTF8.GetBytes(line.Text);
                    Number(chat, line.At - Frames[0].At, 4);
                    Number(chat, line.Emote ? 1 : 0, 1);
                    Number(chat, bytes.Length, 2);
                    chat.Write(bytes, 0, bytes.Length);
                }
            });
        }

        Group(stream, 0x1C53BB6B, s =>
        {
            foreach (var cue in cues)
                Group(s, 0xBB, point =>
                {
                    UInt(point, 0xB3, cue.Time);
                    Group(point, 0xB7, pos =>
                    {
                        UInt(pos, 0xF7, 1);
                        UInt(pos, 0xF1, cue.Position);
                    });
                });
        });
    }

    private static uint ReadUInt(Stream stream, int bytes)
    {
        uint result = 0;
        for (var i = 0; i < bytes; i++)
        {
            var b = stream.ReadByte();
            if (b < 0)
                throw new InvalidDataException();
            result = (result << 8) | (byte) b;
        }
        return result;
    }

    private static void Expect(Stream stream, uint value, int bytes)
    {
        if (ReadUInt(stream, bytes) != value)
            throw new InvalidDataException();
    }

    private static int Size(Stream stream)
    {
        var length = (int) ReadUInt(stream, 4) - 0x10000000;
        if (length < 0 || length > stream.Length - stream.Position)
            throw new InvalidDataException();
        return length;
    }

    // Check the actual SOF dimensions before handing any local file to the image decoder.
    private static void CheckJpeg(byte[] data, int width, int height)
    {
        if (data.Length < 16 || data[0] != 255 || data[1] != 216 || data[^2] != 255 || data[^1] != 217)
            throw new InvalidDataException();
        var found = false;
        for (var p = 2; p + 9 < data.Length;)
        {
            if (data[p++] != 255)
                break;
            var code = data[p++];
            var length = data[p] * 256 + data[p + 1];
            if (length < 2 || p + length > data.Length)
                break;
            if (code == 0xDA && found)
                return;
            if (code is >= 0xC0 and <= 0xCF and not 0xC4)
            {
                if (found || code != 0xC0 || length < 8 || data[p + 3] * 256 + data[p + 4] != height ||
                    data[p + 5] * 256 + data[p + 6] != width)
                    break;
                found = true;
            }
            p += length;
        }
        throw new InvalidDataException();
    }

    // Only the static RGB/RGBA subset emitted by our recorder. Exclude animation,
    // compressed profiles and text chunks before handing a file to ImageSharp.
    private static void CheckPng(byte[] data, int width, int height)
    {
        using var s = new MemoryStream(data, false);
        Expect(s, 0x89504E47, 4);
        Expect(s, 0x0D0A1A0A, 4);
        Expect(s, 13, 4);
        Expect(s, 0x49484452, 4); // IHDR
        Expect(s, (uint) width, 4);
        Expect(s, (uint) height, 4);
        Expect(s, 8, 1);
        if (ReadUInt(s, 1) is not (2 or 6))
            throw new InvalidDataException();
        Expect(s, 0, 3);
        s.Seek(4, SeekOrigin.Current); // CRC
        var pixels = false;
        while (s.Position + 12 <= s.Length)
        {
            var length = ReadUInt(s, 4);
            var id = ReadUInt(s, 4);
            if (length > s.Length - s.Position - 4)
                break;
            if (id == 0x49454E44 && pixels && length == 0 && s.Position + 4 == s.Length) // IEND
                return;
            if (id == 0x49444154) // IDAT
                pixels |= length > 0;
            else if (pixels || id != 0x70485973 || length != 9) // pHYs
                break;
            s.Seek(length + 4, SeekOrigin.Current);
        }
        throw new InvalidDataException();
    }

    public static CMUReplayClip Read(Stream stream)
    {
        if (!stream.CanSeek || stream.Length > MaxFile)
            throw new InvalidDataException();
        using var expected = new MemoryStream();
        Preamble(expected);
        foreach (var b in expected.ToArray())
            Expect(stream, b, 1);

        Expect(stream, 0xEC, 1);
        Expect(stream, 0x1000000D, 4);
        Expect(stream, Magic, 4);
        var width = (int) ReadUInt(stream, 2);
        var height = (int) ReadUInt(stream, 2);
        var flags = ReadUInt(stream, 1);
        var hud = (flags & 1) != 0;
        var lossless = (flags & 2) != 0;
        var avc = (flags & 4) != 0;
        var sound = (flags & 8) != 0;
        var count = ReadUInt(stream, 4);
        if (width is < 1 or > 2560 || height is < 1 or > 1440 || flags > 13 || (flags & 7) > 5 ||
            avc && ((width | height) & 1) != 0 || count is 0 or > CMUReplayBuffer.MaxFrames)
            throw new InvalidDataException();

        Expect(stream, 0x1549A966, 4);
        stream.Seek(Size(stream), SeekOrigin.Current);
        using var track = new MemoryStream();
        WriteTrack(track, width, height, hud, lossless, avc, sound);
        foreach (var b in track.ToArray())
            Expect(stream, b, 1);

        var frames = new CMUReplayFrame[count];
        using var pcm = new MemoryStream();
        var chunk = sound ? new byte[8192] : Array.Empty<byte>();
        var budget = CMUReplayBuffer.MaxBytes;
        var keyIndex = 0;
        for (var i = 0; i < frames.Length; i++)
        {
            Expect(stream, Cluster, 4);
            var size = Size(stream);
            Expect(stream, 0xE7, 1);
            Expect(stream, 0x10000004, 4);
            var at = ReadUInt(stream, 4);
            if (i == 0 && at != 0 || i > 0 && at <= frames[i - 1].At || at > 300000)
                throw new InvalidDataException();
            Expect(stream, 0xEC, 1);
            Expect(stream, 0x10000001, 4);
            var marked = ReadUInt(stream, 1);
            Expect(stream, 0xA3, 1);
            var bytes = Size(stream) - 4;
            if (marked > 1 || bytes is < 1 or > CMUReplayBuffer.MaxFrame || bytes > budget || (!sound && size != bytes + 24))
                throw new InvalidDataException();
            budget -= bytes;
            var block = ReadUInt(stream, 4);
            var key = block == 0x81000080;
            if (!key && (!avc || block != 0x81000000 || i == 0 || i - keyIndex > 254))
                throw new InvalidDataException();
            if (key)
                keyIndex = i;
            var data = new byte[bytes];
            stream.ReadExactly(data, 0, data.Length);
            if (avc)
                CMUReplayAvc.CheckPacket(data, key);
            else if (lossless)
                CheckPng(data, width, height);
            else
                CheckJpeg(data, width, height);
            frames[i] = new CMUReplayFrame(at, data, marked == 1, key);
            if (!sound)
                continue;
            Expect(stream, 0xA3, 1);
            var remaining = Size(stream) - 4;
            if (remaining <= 0 || remaining % (2 * SamplesPerMs) != 0 || size != bytes + 33 + remaining ||
                pcm.Length != at * (2 * SamplesPerMs) || pcm.Length + remaining > 301000 * SamplesPerMs * 2)
                throw new InvalidDataException();
            Expect(stream, 0x82000080, 4);
            while (remaining > 0)
            {
                var length = Math.Min(chunk.Length, remaining);
                stream.ReadExactly(chunk, 0, length);
                pcm.Write(chunk, 0, length);
                remaining -= length;
            }
        }
        var chat = Array.Empty<CMUReplayLine>();
        var next = ReadUInt(stream, 1);
        if (next == 0xEC)
        {
            var bytes = Size(stream);
            var end = stream.Position + bytes;
            var lines = ReadUInt(stream, 2);
            if (lines > 512 || bytes > 1100000)
                throw new InvalidDataException();
            chat = new CMUReplayLine[lines];
            for (var i = 0; i < lines; i++)
            {
                var at = ReadUInt(stream, 4);
                var emote = ReadUInt(stream, 1);
                var length = ReadUInt(stream, 2);
                if (at > frames[^1].At || (i > 0 && chat[i - 1].At > at) || emote > 1 || length > 2048)
                    throw new InvalidDataException();
                var text = new byte[length];
                stream.ReadExactly(text, 0, text.Length);
                chat[i] = new CMUReplayLine(at, Encoding.UTF8.GetString(text), emote == 1);
            }
            if (stream.Position != end)
                throw new InvalidDataException();
            next = ReadUInt(stream, 1);
        }
        if (next != 0x1C)
            throw new InvalidDataException();
        Expect(stream, 0x53BB6B, 3);
        var cues = Size(stream);
        if (cues == 0 || stream.Position + cues != stream.Length)
            throw new InvalidDataException();
        var result = new CMUReplayClip(width, height, hud, frames) { Chat = chat, Lossless = lossless, Avc = avc };
        if (!sound)
            return result;
        if (pcm.Length != result.MediaMs * SamplesPerMs * 2)
            throw new InvalidDataException();
        var raw = pcm.GetBuffer();
        var samples = new short[pcm.Length / 2];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = (short) (raw[2 * i] | (raw[2 * i + 1] << 8));
        return result with { Audio = samples };
    }
}
