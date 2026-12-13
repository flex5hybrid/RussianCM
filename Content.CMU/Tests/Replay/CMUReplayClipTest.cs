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
        Assert.That(mp4.ToArray().AsSpan().IndexOf(new byte[] { 255, 216, 255 }), Is.GreaterThan(0));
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

    [Test]
    public void NativeJpegExportCopiesOriginalSamples()
    {
        using var output = new MemoryStream();
        var clip = Example();
        CMUReplayVideo.Render(output, clip, 64, 36, CancellationToken.None, _ => { });
        Assert.That(output.ToArray().AsSpan().IndexOf(clip.Frames[0].Data), Is.GreaterThan(0));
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

    [Test]
    public void FullDiskPropagatesWriteFailure()
    {
        using var fixedSize = new MemoryStream(new byte[512], writable: true);
        Assert.Throws<NotSupportedException>(() => Example().Write(fixedSize));
    }
}
