using System;
using System.IO;
using System.Threading;
using Content.Client.CMU14.Replay;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Tests.CMU.Replay;

[TestFixture]
public sealed class CMUReplayClipTest
{
    private static CMUReplayClip Example()
    {
        using var image = new Image<Rgba32>(64, 36, new Rgba32(12, 42, 71, 255));
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        var bytes = stream.ToArray();
        return new CMUReplayClip(64, 36, true, new CMUReplayFrame[]
        {
            new(4100, bytes), new(4120, bytes, true), new(4200, bytes), new(4300, bytes),
        });
    }

    private static CMUReplayClip SharpClip()
    {
        using var image = new Image<Rgba32>(64, 36);
        for (var y = 0; y < image.Height; y++)
        for (var x = 0; x < image.Width; x++)
            image[x, y] = GridPixel(x, y);
        var data = new CMUReplayPng().Encode(image);
        return new CMUReplayClip(64, 36, false, new CMUReplayFrame[] { new(10, data) })
        {
            Lossless = true,
        };
    }

    private static Rgba32 GridPixel(int x, int y) =>
        (x + y) % 2 == 0 ? new Rgba32(12, 88, 247, 255) : new Rgba32(255, 51, 10, 255);

    [Test]
    public void NativePreviewPreservesSinglePixelDetails()
    {
        using var saved = new MemoryStream();
        SharpClip().Trim(0, 0).Write(saved);
        saved.Position = 0;
        var clip = CMUReplayClip.Read(saved);
        Assert.That(clip.Lossless, Is.True);
        Assert.That(clip.Hud, Is.False);
        using var input = new MemoryStream(clip.Frames[0].Data);
        using var image = Image.Load<Rgba32>(input);
        for (var y = 0; y < image.Height; y++)
        for (var x = 0; x < image.Width; x++)
            Assert.That(image[x, y], Is.EqualTo(GridPixel(x, y)));
        using var mp4 = new MemoryStream();
        CMUReplayVideo.Render(mp4, clip, 64, 36, CancellationToken.None, _ => { });
        using var rendered = DecodeFirstAvcSample(mp4, 64, 36);
        Assert.That(rendered.Width, Is.EqualTo(64));
    }

    [Test]
    public void PngWorkerHandlesPaddingAndReusesStorageWithoutOverwritingOldFrames()
    {
        var encoder = new CMUReplayPng();
        using var first = new Image<Rgba32>(137, 71, new Rgba32(12, 27, 119, 255));
        first[14, 70] = new Rgba32(243, 88, 42, 255);
        var original = encoder.Encode(first);
        using var next = new Image<Rgba32>(65, 33, new Rgba32(103, 166, 12, 255));
        var last = encoder.Encode(next);
        using var a = Image.Load<Rgba32>(new MemoryStream(original));
        using var b = Image.Load<Rgba32>(new MemoryStream(last));
        Assert.That(a[14, 70], Is.EqualTo(first[14, 70]));
        Assert.That(a[0, 0], Is.EqualTo(first[0, 0]));
        Assert.That(b[64, 32], Is.EqualTo(next[64, 32]));
    }

    private static Image<Rgba32> DecodeFirstAvcSample(MemoryStream output, int width, int height)
    {
        var bytes = output.ToArray();
        var header = System.Text.Encoding.ASCII.GetString(bytes);
        Assert.That(header, Does.Contain("avc1").And.Contain("avcC").And.Not.Contain("mp4v"));
        var mdat = header.IndexOf("mdat", StringComparison.Ordinal);
        Assert.That(mdat, Is.GreaterThan(4));
        var size = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(mdat - 4, 4));
        var sample = bytes[(mdat + 4)..(mdat - 4 + size)];
        var track = new CMUReplayClip(width, height, false, new[] { new CMUReplayFrame(0, sample) }) { Avc = true };
        return new CMUReplayAvc(width, height).Decode(track, 0);
    }

    [Test]
    public void LegacyJpegExportTranscodesToAvc()
    {
        using var output = new MemoryStream();
        var clip = Example();
        CMUReplayVideo.Render(output, clip, 64, 36, CancellationToken.None, _ => { });
        Assert.That(output.ToArray().AsSpan().IndexOf(clip.Frames[0].Data), Is.EqualTo(-1));
        using var picture = DecodeFirstAvcSample(output, 64, 36);
        Assert.That((int) picture[20, 12].B, Is.EqualTo(71).Within(5));
    }

    [TestCase("dimensions")]
    [TestCase("codec")]
    [TestCase("animation")]
    [TestCase("truncated")]
    public void RejectForeignPngProfile(string error)
    {
        var clip = SharpClip();
        var bytes = clip.Frames[0].Data;
        switch (error)
        {
            case "dimensions": clip = clip with { Width = 63 }; break;
            case "codec": clip = clip with { Lossless = false }; break;
            case "animation": "acTL"u8.CopyTo(bytes.AsSpan(37)); break;
            case "truncated": clip.Frames[0] = new CMUReplayFrame(10, bytes[..^1]); break;
        }
        using var saved = new MemoryStream();
        clip.Write(saved);
        saved.Position = 0;
        Assert.Throws<InvalidDataException>(() => CMUReplayClip.Read(saved));
    }

    [Test]
    public void BackoffCountsSlowRequestsInsteadOfDeadlines()
    {
        var pacer = new CMUReplayPacer();
        for (var i = 0; i < 6; i++)
            pacer.MissDeadline();
        Assert.That(pacer.Backlogged(), Is.False);
        Assert.That(pacer.Backlogged(), Is.False);
        pacer.MissDeadline();
        Assert.That(pacer.Backlogged(), Is.False);
        pacer.MissDeadline();
        Assert.That(pacer.Backlogged(), Is.True);
        pacer.MissDeadline();
        pacer.Reset();
        Assert.That(pacer.Backlogged(), Is.False);
    }

    [TestCase(0, false)]
    [TestCase(1, false)]
    [TestCase(6, true)]
    public void PacerDetectsRepeatedReadbackStalls(int stalls, bool expected)
    {
        var pacer = new CMUReplayPacer();
        double now = 0;
        var reduced = false;
        for (var i = 0; i < 12; i++)
        {
            pacer.Observe(now += 5);
            pacer.BeginReadback();
            reduced |= pacer.Observe(now += i < stalls ? 10 : 5);
            reduced |= pacer.Observe(now += 5);
        }
        Assert.That(reduced, Is.EqualTo(expected));
        pacer.Reset();
        Assert.That(pacer.Observe(12345), Is.False);
    }

    [Test]
    public void SnapshotSurvivesExpiryAndReset()
    {
        var queue = new CMUReplayBuffer();
        queue.Add(new CMUReplayFrame(0, new byte[2]));
        queue.Add(new CMUReplayFrame(300000, new byte[4]));
        var saved = queue.Snapshot(0);
        queue.Add(new CMUReplayFrame(300001, new byte[1]));
        Assert.That(queue.Count, Is.EqualTo(2));
        Assert.That(queue.Bytes, Is.EqualTo(5));
        Assert.That(queue.Snapshot(300001), Has.Length.EqualTo(1));
        queue.Clear();
        Assert.That(saved, Has.Length.EqualTo(2));
        Assert.That(queue.Bytes, Is.Zero);
        Assert.That(queue.Duration, Is.Zero);
    }

    [Test]
    public void CapacityAndClockAreBounded()
    {
        var buffer = new CMUReplayBuffer();
        var data = new byte[CMUReplayBuffer.MaxFrame];
        for (var i = 0; i < 4 + CMUReplayBuffer.MaxBytes / data.Length; i++)
            buffer.Add(new CMUReplayFrame(i, data));
        Assert.That(buffer.Bytes, Is.EqualTo(CMUReplayBuffer.MaxBytes));
        Assert.That(buffer.First, Is.EqualTo(4));
        Assert.Throws<InvalidDataException>(() => buffer.Add(new CMUReplayFrame(buffer.Last, data)));
        Assert.Throws<InvalidDataException>(() => buffer.Add(new CMUReplayFrame(buffer.Last + 1, Array.Empty<byte>())));
    }

    [Test]
    public void TrimPreservesMarkersAndVariableFrameSpacing()
    {
        var source = Example();
        var clip = source.Trim(1, 3);
        using var stream = new MemoryStream();
        clip.Write(stream);
        stream.Position = 0;
        var loaded = CMUReplayClip.Read(stream);
        Assert.That(loaded.Hud, Is.True);
        Assert.That(loaded.Frames[0].At, Is.Zero);
        Assert.That(loaded.Frames[0].Marker, Is.True);
        Assert.That(loaded.FrameAt(79), Is.Zero);
        Assert.That(loaded.FrameAt(80), Is.EqualTo(1));
        Assert.That(loaded.FrameAt(4000), Is.EqualTo(2));
        Assert.That(loaded.Duration, Is.EqualTo(180));
        Assert.That(loaded.Frames[^1].Data, Is.EqualTo(source.Frames[^1].Data));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.Trim(2, 1));
    }

    [Test]
    public void InvalidOrIncompleteFileIsRejected()
    {
        using var stream = new MemoryStream();
        Example().Write(stream);
        var data = stream.ToArray();
        foreach (var length in new[] { 0, 1, 80, 320, data.Length / 2, data.Length - 1 })
        {
            using var cut = new MemoryStream(data, 0, length);
            Assert.Throws<InvalidDataException>(() => CMUReplayClip.Read(cut));
        }
        data[0] = 0;
        Assert.Throws<InvalidDataException>(() => CMUReplayClip.Read(new MemoryStream(data)));
    }

    [Test]
    public void MismatchedJpegDimensionsAreRejectedBeforeDecode()
    {
        using var stream = new MemoryStream();
        (Example() with { Width = 63 }).Write(stream);
        stream.Position = 0;
        Assert.Throws<InvalidDataException>(() => CMUReplayClip.Read(stream));
    }

    [Test]
    public void ChatTracksTrimAndDoesNotAppearInPublication()
    {
        var clip = Example() with
        {
            Chat = new CMUReplayLine[] { new(4100, "before", true), new(4175, "public-dialogue", false) },
        };
        using var saved = new MemoryStream();
        clip.Trim(1, 3).Write(saved);
        saved.Position = 0;
        var loaded = CMUReplayClip.Read(saved);
        Assert.That(loaded.Chat, Has.Length.EqualTo(1));
        Assert.That(loaded.Chat[0].At, Is.EqualTo(55));
        Assert.That(loaded.Chat[0].Text, Is.EqualTo("public-dialogue"));
        using var video = new MemoryStream();
        var progress = 0;
        CMUReplayVideo.Render(video, loaded, 144, 256, CancellationToken.None, value => progress = value);
        Assert.That(progress, Is.EqualTo(100));
        var binary = System.Text.Encoding.ASCII.GetString(video.ToArray());
        Assert.That(binary, Does.Contain("ftypisom").And.Contain("moov").And.Contain("mdat"));
        Assert.That(binary, Does.Not.Contain("public-dialogue"));
    }

    [TestCase(1280, 720, true)]
    [TestCase(1920, 1080, true)]
    [TestCase(2560, 1440, true)]
    [TestCase(3840, 2160, true)]
    [TestCase(1080, 1920, true)]
    [TestCase(1000, 1000, true)]
    [TestCase(1281, 720, false)]
    [TestCase(1920, 1079, false)]
    [TestCase(4096, 4096, false)]
    [TestCase(0, 1080, false)]
    [TestCase(16, 999999, false)]
    public void ValidateRenderSize(int width, int height, bool valid)
    {
        Assert.That(CMUReplayVideo.ValidSize(width, height), Is.EqualTo(valid));
    }

    [Test]
    public void CropMatchesPreviewAndCancellationStopsAfterOneFrame()
    {
        var crop = CMUReplayVideo.Crop(1920, 1080, 1000, 1000);
        Assert.That(crop.X, Is.EqualTo(420));
        Assert.That(crop.Width, Is.EqualTo(1080));
        using var cancel = new CancellationTokenSource();
        using var output = new MemoryStream();
        Assert.Throws<OperationCanceledException>(() =>
            CMUReplayVideo.Render(output, Example(), 160, 90, cancel.Token, _ => cancel.Cancel()));
        Assert.That(System.Text.Encoding.ASCII.GetString(output.ToArray()), Does.Not.Contain("moov"));
    }

    [Test]
    public void ReplayArchiveContainsPortableVideoWithOriginalMetadata()
    {
        var recorded = new DateTime(2026, 12, 13, 12, 7, 0, DateTimeKind.Utc);
        var clip = Example() with { Chat = new[] { new CMUReplayLine(4120, "test", true) } };
        using var output = new MemoryStream();
        new CMUReplayArchive(clip, recorded, "RussianCM 42", 9).Write(output);
        output.Position = 0;
        var archive = CMUReplayArchive.Read(output);
        Assert.That(archive.RecordedUtc, Is.EqualTo(recorded));
        Assert.That(archive.Build, Is.EqualTo("RussianCM 42"));
        Assert.That(archive.Round, Is.EqualTo(9));
        Assert.That(archive.Clip.Duration, Is.EqualTo(200));
        Assert.That(archive.Clip.Chat[0].At, Is.EqualTo(20));
        Assert.That(archive.Clip.Frames[1].Marker, Is.True);
        Assert.That(archive.Clip.Frames[1].Data, Is.EqualTo(clip.Frames[1].Data));
    }

    [Test]
    public void SaveKeepsBothExistingAndInterruptedReplays()
    {
        var day = new DateTime(2026, 12, 13);
        Assert.That(CMUReplayArchive.NextName(day, "auto", _ => false), Is.EqualTo("13_12_26_auto.zip"));
        Assert.That(CMUReplayArchive.NextName(day, "auto",
            s => s is "13_12_26_auto.zip" or "13_12_26_auto_2.zip.part"), Is.EqualTo("13_12_26_auto_3.zip"));
    }

    [Test]
    public void LegacyMkvRemainsPlayable()
    {
        using var output = new MemoryStream();
        SharpClip().Write(output);
        output.Position = 0;
        var archive = CMUReplayArchive.Read(output, "RuCM-20261213-150704-023Z-R2-World.mkv");
        Assert.That(archive.RecordedUtc, Is.EqualTo(new DateTime(2026, 12, 13, 15, 7, 4, 23, DateTimeKind.Utc)));
        Assert.That(archive.Clip.Lossless, Is.True);
        Assert.That(archive.Clip.Frames.Length, Is.EqualTo(1));
    }

    [Test]
    public void DamagedOrUnrelatedZipCannotStartPlayback()
    {
        using var output = new MemoryStream();
        new CMUReplayArchive(Example(), null, "", 0).Write(output);
        output.SetLength(output.Length - 1);
        output.Position = 0;
        Assert.Throws<InvalidDataException>(() => CMUReplayArchive.Read(output));
        using var unrelated = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(unrelated, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            zip.CreateEntry("replay.mkv");
            zip.CreateEntry("../rucm.txt");
        }
        unrelated.Position = 0;
        Assert.Throws<InvalidDataException>(() => CMUReplayArchive.Read(unrelated));
    }

    private static CMUReplayClip Video()
    {
        const int width = 82;
        const int height = 50;
        using var img = new Image<Rgba32>(width, height, new Rgba32(12, 42, 71, 255));
        var encoder = new CMUReplayAvc(width, height);
        var frames = new CMUReplayFrame[66];
        for (var i = 0; i < frames.Length; i++)
        {
            if (i > 1)
            {
                for (var x = 0; x < width; x++)
                for (var y = 0; y < height; y++)
                    img[x, y] = x >= i && x < i + 12 ? new Rgba32(246, 212, 73, 255) : new Rgba32(12, 42, 71, 255);
            }
            frames[i] = encoder.Encode(img, 100 + i * 34);
        }
        return new CMUReplayClip(width, height, false, frames) { Avc = true };
    }

    [Test]
    public void PackedGpuRowsPreserveLumaOrderAndChroma()
    {
        const int w = 34, h = 18;
        // A red field. Rows carry Cb and Cr alternately, two Y samples per packed pixel.
        using var packed = new Image<Rgba32>(w / 2, h);
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w / 2; x++)
            packed[x, y] = new Rgba32(82, 82, (byte) (y % 2 == 0 ? 90 : 240), 255);
        var encoder = new CMUReplayAvc(w, h);
        var frame = encoder.Encode(packed, 0, true);
        var clip = new CMUReplayClip(w, h, false, new[] { frame }) { Avc = true };
        using var actual = new CMUReplayAvc(w, h).Decode(clip, 0);
        Assert.That(actual[0, 0].R, Is.GreaterThan(246));
        Assert.That(actual[w - 1, h - 1].G, Is.LessThan(6));
        Assert.That(actual[w - 1, h - 1].B, Is.LessThan(6));
    }

    [Test]
    public void AvcUsesPredictiveFramesAndSeeksFromNearestIdr()
    {
        var clip = Video();
        Assert.That(clip.Frames[0].Key, Is.True);
        Assert.That(clip.Frames[1].Key, Is.False);
        Assert.That(clip.Frames[1].Data.Length, Is.LessThan(20));
        Assert.That(clip.Frames[59].Key, Is.True);
        using var file = new MemoryStream();
        new CMUReplayArchive(clip, null, "", 42).Write(file);
        file.Position = 0;
        var loaded = CMUReplayArchive.Read(file).Clip;
        Assert.That(loaded.Avc, Is.True);
        Assert.That(loaded.Duration, Is.EqualTo(clip.Duration));
        var decoder = new CMUReplayAvc(82, 50);
        foreach (var i in new[] { 0, 1, 22, 65, 3, 60, 33 })
        {
            using var picture = decoder.Decode(loaded, i);
            Assert.That(picture[0, 15].R, Is.LessThan(25));
            if (i >= 2)
                Assert.That(picture[i + 6, 15].R, Is.GreaterThan(220));
        }
    }

    [Test]
    public void CuttingOnDeltaRebuildsOnlyLeadingGroup()
    {
        var clip = Video();
        var cut = clip.Trim(12, 64);
        Assert.That(cut.Frames[0].Key, Is.True);
        Assert.That(cut.Frames[1].Key, Is.False);
        Assert.That(cut.Frames[59 - 12].Data, Is.SameAs(clip.Frames[59].Data));
        var decoder = new CMUReplayAvc(82, 50);
        using var pic = decoder.Decode(cut, 0);
        Assert.That(pic[18, 19].R, Is.GreaterThan(220));
        using var output = new MemoryStream();
        CMUReplayVideo.Render(output, cut, 82, 50, CancellationToken.None, _ => { });
        var data = output.ToArray();
        var text = System.Text.Encoding.ASCII.GetString(data);
        Assert.That(text, Does.Contain("avc1").And.Contain("avcC").And.Contain("stss"));
        var start = text.IndexOf("mdat", StringComparison.Ordinal) + 4;
        Assert.That(data[start..(start + cut.Frames[0].Data.Length)], Is.EqualTo(cut.Frames[0].Data));
    }

    [Test]
    public void EvictionNeverExposesAnOrphanedDelta()
    {
        var buffer = new CMUReplayBuffer();
        buffer.Add(new CMUReplayFrame(0, new byte[7]));
        buffer.Add(new CMUReplayFrame(50, new byte[7], Key: false));
        buffer.Add(new CMUReplayFrame(1000, new byte[7]));
        buffer.Add(new CMUReplayFrame(1500, new byte[7], Key: false));
        Assert.That(buffer.Snapshot(1001)[0].At, Is.EqualTo(1000));
        buffer.Add(new CMUReplayFrame(300001, new byte[7]));
        Assert.That(buffer.First, Is.EqualTo(1000));
        Assert.That(buffer.Bytes, Is.EqualTo(21));
        Assert.Throws<InvalidDataException>(() =>
            new CMUReplayBuffer().Add(new CMUReplayFrame(33, new byte[7], Key: false)));
    }

    [Test]
    public void CorruptAvcAndMissingReferenceAreRejected()
    {
        var clip = Video();
        var decoder = new CMUReplayAvc(82, 50);
        var packet = clip.Frames[1].Data;
        packet[^1] = 0;
        Assert.Throws<InvalidDataException>(() => decoder.Decode(clip, 1));
        clip.Frames[0] = clip.Frames[0] with { Key = false };
        Assert.Throws<InvalidDataException>(() => new CMUReplayAvc(82, 50).Decode(clip, 0));
    }

    [Test]
    public void AudioMatchesTrimmedVariableTimeAndExportsWithAac()
    {
        var original = Example();
        var pcm = new short[original.MediaMs * CMUReplayClip.SamplesPerMs];
        for (var i = 0; i < pcm.Length; i++)
            pcm[i] = (short) (i - 200);
        var clip = (original with { Audio = pcm }).Trim(1, 2);
        Assert.That(clip.Audio, Has.Length.EqualTo(160 * 24));
        Assert.That(clip.Audio[0], Is.EqualTo(pcm[20 * 24]));
        Assert.That(clip.Audio[^1], Is.EqualTo(pcm[180 * 24 - 1]));
        using var buffer = new MemoryStream();
        new CMUReplayArchive(clip, DateTime.UtcNow, "test", 42).Write(buffer);
        buffer.Position = 0;
        var saved = CMUReplayArchive.Read(buffer).Clip;
        Assert.That(saved.Audio, Is.EqualTo(clip.Audio));
        using var output = new MemoryStream();
        CMUReplayVideo.Render(output, saved, 64, 36, default, _ => { });
        var boxes = System.Text.Encoding.ASCII.GetString(output.ToArray());
        Assert.That(boxes, Does.Contain("mp4a").And.Contain("elst").And.Contain("soun"));
    }

    [Test]
    public void AudioTrimPadsSilencePastSelectedEnd()
    {
        var src = Example();
        src.Frames[2] = src.Frames[2] with { At = 4298 };
        var pcm = new short[src.MediaMs * 24];
        Array.Fill(pcm, (short) 100);
        var clip = (src with { Audio = pcm }).Trim(1, 2);
        Assert.That(clip.Audio[180 * 24 - 1], Is.EqualTo(100));
        Assert.That(clip.Audio[180 * 24], Is.Zero);
        Assert.That(clip.Audio[^1], Is.Zero);
    }

    [Test]
    public void SilentClipsStaySilentAndMismatchedAudioIsRejected()
    {
        var src = Example();
        using var file = new MemoryStream();
        src.Write(file);
        file.Position = 0;
        Assert.That(CMUReplayClip.Read(file).Audio, Is.Empty);
        var invalid = src with { Audio = new short[] { 1, 2, 3 } };
        Assert.Throws<InvalidDataException>(() => invalid.Write(new MemoryStream()));
    }

    [Test]
    public void AudioMixUsesPlaybackOffsetsAndLoadsEachAssetOnce()
    {
        var clip = Example();
        var path = "/Audio/example.wav";
        var points = new[]
        {
            new CMUReplaySound(path, 1, 4120, 0.01f, 1, 0.5f),
            new CMUReplaySound(path, 1, 4132, 0.022f, 1, 0.5f),
            new CMUReplaySound(path, 2, 4120, 0.01f, 1, 0.25f),
        };
        var count = 0;
        Stream Load(string name)
        {
            count++;
            Assert.That(name, Is.EqualTo(path));
            using var wave = new MemoryStream();
            using var w = new BinaryWriter(wave);
            w.Write(0x46464952);
            w.Write(2436);
            w.Write(0x45564157);
            w.Write(0x20746D66);
            w.Write(16);
            w.Write((short) 1);
            w.Write((short) 1);
            w.Write(24000);
            w.Write(48000);
            w.Write((short) 2);
            w.Write((short) 16);
            w.Write(0x61746164);
            w.Write(2400);
            for (var i = 0; i < 1200; i++)
                w.Write((short) (i >= 239 ? 16000 : 0));
            return new MemoryStream(wave.ToArray());
        }
        var audio = CMUReplaySound.Mix(clip, points, Load, _ => Assert.Fail());
        Assert.That(count, Is.EqualTo(1));
        Assert.That(audio[479], Is.Zero);
        Assert.That(audio[480], Is.InRange(11990, 12000));
        Assert.That(audio[48 * 24], Is.Zero);
        var launch = new[] { new CMUReplaySound(path, 3, 4140, 0.02f, 1, 1, 30) };
        var anchored = CMUReplaySound.Mix(clip, launch, Load, _ => Assert.Fail());
        Assert.That(anchored[470], Is.Zero);
        Assert.That(anchored[481], Is.GreaterThan(11000));
        var skipped = false;
        Assert.That(CMUReplaySound.Mix(clip, points, _ => throw new IOException(), _ => skipped = true), Is.Empty);
        Assert.That(skipped, Is.True);
    }

    [Test]
    public void FullDiskPropagatesWriteFailure()
    {
        using var fixedSize = new MemoryStream(new byte[512], writable: true);
        Assert.Throws<NotSupportedException>(() => Example().Write(fixedSize));
    }
}
