using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Content.Client.CMU14.Replay;

/// <summary>AVC in ISO BMFF. Native-size AVC is remuxed; legacy clips and crops are transcoded.</summary>
internal static class CMUReplayVideo
{
    internal static bool ValidSize(int width, int height) =>
        width is >= 16 and <= 4096 && height is >= 16 and <= 4096 && ((width | height) & 1) == 0 && width * height <= 4096 * 2160;

    // Share exact integer crop geometry between the Studio preview and the encoder.
    internal static Rectangle Crop(int sourceWidth, int sourceHeight, int width, int height)
    {
        var cropWidth = Math.Min(sourceWidth, Math.Max(1, (int) Math.Round(sourceHeight * (double) width / height)));
        var cropHeight = Math.Min(sourceHeight, Math.Max(1, (int) Math.Round(sourceWidth * (double) height / width)));
        return new Rectangle((sourceWidth - cropWidth) / 2, (sourceHeight - cropHeight) / 2, cropWidth, cropHeight);
    }

    private static void Put(Stream file, long value, int bytes = 4)
    {
        for (var i = bytes - 1; i >= 0; i--)
            file.WriteByte((byte) (value >> (i * 8)));
    }

    private static void Tag(Stream file, string tag)
    {
        var data = Encoding.UTF8.GetBytes(tag);
        file.Write(data, 0, data.Length);
    }

    private static void Box(Stream file, string type, Action<Stream> body)
    {
        using var buffer = new MemoryStream();
        body(buffer);
        Put(file, 8 + buffer.Length);
        Tag(file, type);
        buffer.WriteTo(file);
    }

    private static void Matrix(Stream s)
    {
        foreach (var n in new[] { 65536, 0, 0, 0, 65536, 0, 0, 0, 1073741824 })
            Put(s, n);
    }

    public static void Render(Stream output, CMUReplayClip clip, int width, int height,
        CancellationToken token, Action<int> progress)
    {
        if (!ValidSize(width, height) || clip.Frames.Length == 0)
            throw new InvalidDataException();

        var crop = Crop(clip.Width, clip.Height, width, height);
        var sizes = new int[clip.Frames.Length];
        var offsets = new long[clip.Frames.Length];
        var durations = new List<(int Count, int Ms)>();
        long total = 0;
        var sync = new List<int>();
        var copy = clip.Avc && clip.Width == width && clip.Height == height;
        var encoder = copy ? null : new CMUReplayAvc(width, height);
        var decoder = !copy && clip.Avc ? new CMUReplayAvc(clip.Width, clip.Height) : null;
        Box(output, "ftyp", f => { Tag(f, "isom"); Put(f, 512); Tag(f, "isomiso2avc1mp41"); });
        for (var i = 0; i < clip.Frames.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var frame = clip.Frames[i];
            var ms = clip.FrameMs(i);
            if (durations.Count > 0 && durations[^1].Ms == ms)
                durations[^1] = (durations[^1].Count + 1, ms);
            else
                durations.Add((1, ms));
            total += ms;

            var packet = frame;
            if (encoder != null)
            {
                using var input = new MemoryStream(frame.Data, false);
                using var image = decoder == null ? Image.Load<Rgba32>(input) : decoder.Decode(clip, i);
                using var scaled = clip.Width == width && clip.Height == height
                    ? null
                    : image.Clone(op => op.Crop(crop).Resize(width, height));
                token.ThrowIfCancellationRequested();
                packet = encoder.Encode(scaled ?? image, frame.At);
            }
            if (packet.Key)
                sync.Add(i + 1);
            sizes[i] = packet.Data.Length;
            Put(output, sizes[i] + 8);
            Tag(output, "mdat");
            offsets[i] = output.Position;
            output.Write(packet.Data, 0, sizes[i]);
            progress((i + 1) * (clip.Audio.Length == 0 ? 100 : 90) / clip.Frames.Length);
        }

        token.ThrowIfCancellationRequested();
        var audioSizes = new List<int>();
        var audioOffsets = new List<long>();
        if (clip.Audio.Length > 0)
        {
            if (clip.Audio.Length != total * CMUReplayClip.SamplesPerMs)
                throw new InvalidDataException();
            var aac = new CMUReplayAac();
            using var packet = new MemoryStream(768);
            for (var at = 0; at < clip.Audio.Length + CMUReplayAac.Step; at += CMUReplayAac.Step)
            {
                token.ThrowIfCancellationRequested();
                packet.SetLength(0);
                var size = aac.Write(packet, clip.Audio, at);
                Put(output, size + 8);
                Tag(output, "mdat");
                audioOffsets.Add(output.Position);
                audioSizes.Add(size);
                packet.WriteTo(output);
                progress(90 + 10 * at / (clip.Audio.Length + CMUReplayAac.Step));
            }
        }
        token.ThrowIfCancellationRequested();
        Box(output, "moov", movie =>
        {
            Box(movie, "mvhd", s =>
            {
                Put(s, 0, 8);
                Put(s, 0);
                Put(s, 1000);
                Put(s, total);
                Put(s, 65536);
                Put(s, 0x01000000);
                Put(s, 0, 8);
                Matrix(s);
                Put(s, 0, 8);
                Put(s, 0, 8);
                Put(s, 0, 8);
                Put(s, audioSizes.Count == 0 ? 2 : 3);
            });
            Box(movie, "trak", track =>
            {
                Box(track, "tkhd", s =>
                {
                    Put(s, 7);
                    Put(s, 0, 8);
                    Put(s, 1);
                    Put(s, 0);
                    Put(s, total);
                    Put(s, 0, 8);
                    Put(s, 0, 8);
                    Matrix(s);
                    Put(s, width << 16);
                    Put(s, height << 16);
                });
                Box(track, "mdia", media =>
                {
                    Box(media, "mdhd", s =>
                    {
                        Put(s, 0, 8);
                        Put(s, 0);
                        Put(s, 1000);
                        Put(s, total);
                        Put(s, 0x55C40000);
                    });
                    Box(media, "hdlr", s =>
                    {
                        Put(s, 0, 8);
                        Tag(s, "vide");
                        Put(s, 0, 8);
                        Put(s, 0);
                        Tag(s, "RuCM Replay\0");
                    });
                    Box(media, "minf", info =>
                    {
                        Box(info, "vmhd", s => { Put(s, 1); Put(s, 0, 8); });
                        Box(info, "dinf", d => Box(d, "dref", s =>
                        {
                            Put(s, 0);
                            Put(s, 1);
                            Box(s, "url ", url => Put(url, 1));
                        }));
                        Box(info, "stbl", table => WriteSamples(table, width, height, durations, sizes, offsets, sync));
                    });
                });
            });
            if (audioSizes.Count > 0)
                WriteAudioTrack(movie, clip.MediaMs, clip.Audio.Length, audioSizes, audioOffsets);
        });
        if (audioSizes.Count > 0)
            progress(100);
    }

    private static void WriteAudioTrack(Stream movie, int ms, int samples, List<int> sizes, List<long> offsets)
    {
        const int delay = CMUReplayAac.Step;
        const int rate = CMUReplayClip.AudioRate;
        Box(movie, "trak", track =>
        {
            Box(track, "tkhd", s =>
            {
                Put(s, 7);
                Put(s, 0, 8);
                Put(s, 2);
                Put(s, 0);
                Put(s, ms);
                Put(s, 0, 8);
                Put(s, 0);
                Put(s, 0x01000000);
                Matrix(s);
                Put(s, 0, 8);
            });
            // Skip the AAC overlap delay in media time, not in the video clock.
            Box(track, "edts", edits => Box(edits, "elst", s =>
            {
                Put(s, 0);
                Put(s, 1);
                Put(s, ms);
                Put(s, delay);
                Put(s, 65536);
            }));
            Box(track, "mdia", media =>
            {
                Box(media, "mdhd", s =>
                {
                    Put(s, 0, 8);
                    Put(s, 0);
                    Put(s, rate);
                    Put(s, samples + delay);
                    Put(s, 0x55C40000);
                });
                Box(media, "hdlr", s =>
                {
                    Put(s, 0, 8);
                    Tag(s, "soun");
                    Put(s, 0, 8);
                    Put(s, 0);
                    Tag(s, "RuCM Game\0");
                });
                Box(media, "minf", info =>
                {
                    Box(info, "smhd", s => Put(s, 0, 8));
                    Box(info, "dinf", d => Box(d, "dref", s =>
                    {
                        Put(s, 0);
                        Put(s, 1);
                        Box(s, "url ", url => Put(url, 1));
                    }));
                    Box(info, "stbl", table =>
                    {
                        Box(table, "stsd", desc =>
                        {
                            Put(desc, 0);
                            Put(desc, 1);
                            Box(desc, "mp4a", s =>
                            {
                                Put(s, 1, 8);
                                Put(s, 0, 8);
                                Put(s, 1, 2);
                                Put(s, 16, 2);
                                Put(s, 0);
                                Put(s, rate << 16);
                                Box(s, "esds", es =>
                                {
                                    Put(es, 0);
                                    // ES, MPEG-4 audio decoder, AAC-LC 24 kHz mono ASC and SL descriptors.
                                    Put(es, 0x03190002);
                                    Put(es, 0, 1);
                                    Put(es, 0x04114015);
                                    Put(es, 768, 3);
                                    Put(es, 144000);
                                    Put(es, 0);
                                    Put(es, 0x05021308);
                                    Put(es, 0x060102, 3);
                                });
                            });
                        });
                        Box(table, "stts", s =>
                        {
                            Put(s, 0);
                            Put(s, 2);
                            Put(s, sizes.Count - 1);
                            Put(s, delay);
                            Put(s, 1);
                            Put(s, samples + delay - (sizes.Count - 1) * delay);
                        });
                        WriteChunks(table, sizes, offsets);
                    });
                });
            });
        });
    }

    private static void WriteSamples(Stream table, int width, int height,
        List<(int Count, int Ms)> durations, int[] sizes, long[] offsets, List<int> sync)
    {
        Box(table, "stsd", desc =>
        {
            Put(desc, 0);
            Put(desc, 1);
            Box(desc, "avc1", s =>
            {
                Put(s, 1, 8);
                Put(s, 0, 8);
                Put(s, 0, 8);
                Put(s, width, 2);
                Put(s, height, 2);
                Put(s, 72 << 16);
                Put(s, 72 << 16);
                Put(s, 0);
                Put(s, 1, 2);
                for (var i = 0; i < 4; i++)
                    Put(s, 0, 8);
                Put(s, 24, 2);
                Put(s, 65535, 2);
                Box(s, "avcC", codec =>
                {
                    var config = CMUReplayAvc.Configuration(width, height);
                    codec.Write(config, 0, config.Length);
                });
            });
        });
        Box(table, "stss", s =>
        {
            Put(s, 0);
            Put(s, sync.Count);
            foreach (var sample in sync)
                Put(s, sample);
        });
        Box(table, "stts", s =>
        {
            Put(s, 0);
            Put(s, durations.Count);
            foreach (var (count, ms) in durations)
            {
                Put(s, count);
                Put(s, ms);
            }
        });
        WriteChunks(table, sizes, offsets);
    }

    private static void WriteChunks(Stream table, IReadOnlyList<int> sizes, IReadOnlyList<long> offsets)
    {
        Box(table, "stsc", s => { Put(s, 0); Put(s, 1); Put(s, 1); Put(s, 1); Put(s, 1); });
        Box(table, "stsz", s =>
        {
            Put(s, 0, 8);
            Put(s, sizes.Count);
            foreach (var size in sizes)
                Put(s, size);
        });
        Box(table, "co64", s =>
        {
            Put(s, 0);
            Put(s, offsets.Count);
            foreach (var offset in offsets)
                Put(s, offset, 8);
        });
    }
}
