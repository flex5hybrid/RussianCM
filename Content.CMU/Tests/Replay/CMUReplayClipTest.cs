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
        for (var i = 0; i < 20; i++)
            buffer.Add(new CMUReplayFrame(i, data));
        Assert.That(buffer.Bytes, Is.EqualTo(CMUReplayBuffer.MaxBytes));
        Assert.That(buffer.First, Is.EqualTo(4));
        Assert.Throws<InvalidDataException>(() => buffer.Add(new CMUReplayFrame(19, data)));
        Assert.Throws<InvalidDataException>(() => buffer.Add(new CMUReplayFrame(20, Array.Empty<byte>())));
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
        Assert.That(loaded.Frames[^1].Jpeg, Is.EqualTo(source.Frames[^1].Jpeg));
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
    public void FullDiskPropagatesWriteFailure()
    {
        using var fixedSize = new MemoryStream(new byte[512], writable: true);
        Assert.Throws<NotSupportedException>(() => Example().Write(fixedSize));
    }
}
