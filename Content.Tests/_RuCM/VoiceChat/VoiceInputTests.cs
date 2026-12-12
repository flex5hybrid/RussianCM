using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Content.Client._RuCM.VoiceChat;
using Content.RuCM.VoiceAudio;
using Content.Shared._RuCM.VoiceChat;
using NUnit.Framework;

namespace Content.Tests._RuCM.VoiceChat;

[TestFixture]
public sealed class VoiceInputTests
{
    [TestCase(15)]
    [TestCase(30)]
    [TestCase(60)]
    [TestCase(144)]
    public void CaptureKeepsEveryFrameAtRenderCadence(int fps)
    {
        var source = new SyntheticCapture();
        using var input = new VoiceCaptureWorker(() => source, () => new TestEncoder());
        input.SetMode(VoiceInputMode.Transmit);

        var sent = 0;
        var received = 0;
        for (var frame = 1; frame <= fps; frame++)
        {
            var due = frame * 50 / fps;
            while (sent < due)
                source.Add((short) ++sent);
            if (received == due)
                continue;

            WaitFor(() => input.Diagnostics.BufferedFrames >= due - received);
            while (input.TryRead(out var captured))
                Assert.That(BitConverter.ToInt16(captured.Packet!), Is.EqualTo(++received));
        }

        Assert.That(received, Is.EqualTo(50));
        Assert.That(input.Diagnostics.DroppedFrames, Is.Zero);
    }

    [Test]
    public void RetainsPreRollOnlyAfterPressAndClearsOnRelease()
    {
        var source = new SyntheticCapture();
        using var input = new VoiceCaptureWorker(() => source, () => new TestEncoder());
        for (short value = 1; value <= VoiceFormat.PreRollFrames; value++)
            source.Add(value);
        WaitFor(() => input.Diagnostics.Input.Peak >= VoiceFormat.PreRollFrames / 32768f);
        Assert.That(input.TryRead(out _), Is.False);

        input.SetMode(VoiceInputMode.Transmit);
        source.Add(4);
        WaitFor(() => input.Diagnostics.BufferedFrames == VoiceFormat.PreRollFrames + 1);
        for (var value = 1; value <= 4; value++)
        {
            Assert.That(input.TryRead(out var frame), Is.True);
            Assert.That(BitConverter.ToInt16(frame.Packet!), Is.EqualTo(value));
        }

        source.Add(5);
        WaitFor(() => input.Diagnostics.BufferedFrames == 1);
        input.SetMode(VoiceInputMode.Idle);
        Assert.That(input.TryRead(out _), Is.False);
        input.Dispose();
        WaitFor(() => source.Closed);
    }

    [Test]
    public void StalledConsumerRetainsBoundedTailAndCountsDrops()
    {
        var source = new SyntheticCapture();
        using var input = new VoiceCaptureWorker(() => source, () => new TestEncoder());
        input.SetMode(VoiceInputMode.Transmit);
        for (short value = 1; value <= VoiceFormat.InputBufferFrames; value++)
            source.Add(value);
        WaitFor(() => input.Diagnostics.BufferedFrames == VoiceFormat.InputBufferFrames);
        Assert.That(input.Diagnostics.DroppedFrames, Is.Zero);
        source.Add(9);
        WaitFor(() => input.Diagnostics.Overflows == 1);
        Assert.That(input.TryRead(out var oldest), Is.True);
        Assert.That(BitConverter.ToInt16(oldest.Packet!), Is.EqualTo(2));
        Assert.That(input.Diagnostics.DroppedFrames, Is.EqualTo(1));
    }

    [Test]
    public void ReleaseDuringProcessingCannotPublishTheFrame()
    {
        var source = new SyntheticCapture();
        using var started = new ManualResetEventSlim();
        using var finish = new ManualResetEventSlim();
        using var input = new VoiceCaptureWorker(() => source, () => new TestEncoder());
        input.SetMode(VoiceInputMode.Transmit, (_, _) =>
        {
            started.Set();
            finish.Wait(TimeSpan.FromSeconds(2));
        });
        source.Add(10);
        try
        {
            Assert.That(started.Wait(TimeSpan.FromSeconds(2)), Is.True);
            input.SetMode(VoiceInputMode.Idle);
        }
        finally
        {
            finish.Set();
        }

        input.SetMode(VoiceInputMode.Check);
        source.Add(11);
        WaitFor(() => input.Diagnostics.BufferedFrames != 0);
        Assert.That(input.TryRead(out var current), Is.True);
        Assert.That(BitConverter.ToInt16(current.Packet!), Is.EqualTo(11));
        Assert.That(input.TryRead(out _), Is.False);
    }

    [Test]
    public void MonitoringKeepsRawAndProcessedFramesOutOfEncodedQueue()
    {
        var source = new SyntheticCapture();
        using var input = new VoiceCaptureWorker(() => source, () => new TestEncoder());

        input.SetMode(VoiceInputMode.MonitorRaw);
        source.Add(170);
        WaitFor(() => input.Diagnostics.BufferedFrames == 1);
        Assert.That(input.TryRead(out var raw), Is.True);
        Assert.That(raw.Packet, Is.Null);
        Assert.That(raw.Pcm![0], Is.EqualTo(170));

        input.SetMode(VoiceInputMode.MonitorProcessed, (pcm, _) => pcm[0] = 680);
        source.Add(170);
        WaitFor(() => input.Diagnostics.BufferedFrames == 1);
        Assert.That(input.TryRead(out var processed), Is.True);
        Assert.That(processed.Packet, Is.Null);
        Assert.That(processed.Pcm![0], Is.EqualTo(680));
    }

    [Test]
    public void RecordingKeepsRawFramesWithoutDrainingTheLiveQueue()
    {
        const int batchSize = 5;
        const int frames = IVoiceInput.MaxRecordedSamples / VoiceFormat.FrameSamples;
        var source = new SyntheticCapture();
        using var input = new VoiceCaptureWorker(() => source, () => new TestEncoder());
        input.SetMode(VoiceInputMode.RecordSample);

        for (var first = 0; first < frames; first += batchSize)
        {
            var next = Math.Min(first + batchSize, frames);
            for (var frame = first; frame < next; frame++)
                source.Add((short) (frame + 1));
            WaitFor(() => input.Diagnostics.RecordedSamples == next * VoiceFormat.FrameSamples);
        }

        source.Add(frames + 1);
        WaitFor(() => input.Diagnostics.Input.Peak >= (frames + 1) / 32768f);
        Assert.That(input.TryRead(out _), Is.False);
        Assert.That(input.Diagnostics.DroppedFrames, Is.Zero);

        var recording = input.StopRecording();
        Assert.That(recording, Has.Length.EqualTo(IVoiceInput.MaxRecordedSamples));
        for (var frame = 0; frame < frames; frame++)
            Assert.That(recording[frame * VoiceFormat.FrameSamples], Is.EqualTo(frame + 1));
        Assert.That(input.StopRecording(), Is.Empty);

        input.SetMode(VoiceInputMode.RecordSample);
        source.Add(42);
        WaitFor(() => input.Diagnostics.RecordedSamples == VoiceFormat.FrameSamples);
        Assert.That(input.StopRecording(), Has.Length.EqualTo(VoiceFormat.FrameSamples).And.All.EqualTo(42));
    }

    [Test]
    public void SampleReplayAppliesCurrentPresetWithoutChangingRecording()
    {
        var recording = new short[(VoiceFormat.PlaybackBufferFrames + 2) * VoiceFormat.FrameSamples];
        Fill(recording, 1200);
        var original = (short[]) recording.Clone();

        var natural = Replay(new VoicePreset(0, 0, 0, 0));
        var edited = Replay(new VoicePreset(-5, -3, 0.3f, 6));
        var equalized = Replay(new VoicePreset(0, 0, 0, 0, new VoiceEq(0, 0, 6, 0, 0, 0)));

        Assert.That(recording, Is.EqualTo(original));
        Assert.That(natural, Has.Count.EqualTo(recording.Length));
        Assert.That(edited, Has.Count.EqualTo(recording.Length).And.Not.EqualTo(natural));
        Assert.That(equalized, Has.Count.EqualTo(recording.Length).And.Not.EqualTo(natural));
        Assert.That(Replay(new VoicePreset(0, 0, 0, 0)), Is.EqualTo(natural));

        List<short> Replay(VoicePreset preset)
        {
            var output = new SampleOutput();
            var processor = new VoiceProcessor();
            using var playback = new VoiceSamplePlayback(output, recording,
                (pcm, level) => processor.Process(pcm, preset, VoicePresetId.Natural, default, level));
            WaitFor(() =>
            {
                var playing = playback.Update(0.5f);
                output.Drain();
                return !playing;
            });
            return output.Samples;
        }
    }

    [Test]
    public void CalibrationRejectsBackgroundAndAcceptsQuietSpeechAboveIt()
    {
        var check = new VoiceMicrophoneCheck();
        for (var frame = 0; frame < 80; frame++)
            Assert.That(check.Observe(new VoiceSignalLevel(0.001f, 0.003f, false)), Is.False);

        var accepted = false;
        for (var frame = 0; frame < 12; frame++)
            accepted |= check.Observe(new VoiceSignalLevel(0.0035f, 0.01f, false));
        Assert.That(accepted, Is.True);
    }

    [Test]
    public void QuietMicrophonePassesServerCheckAfterOpusRoundTrip()
    {
        var backend = new NativeVoiceAudio();
        using var encoder = backend.CreateEncoder();
        using var decoder = backend.CreateDecoder();
        var check = new VoiceMicrophoneCheck();
        var pcm = new short[VoiceFormat.FrameSamples];
        var decoded = new short[pcm.Length];
        var accepted = false;
        var noise = new Random(346);
        for (var frame = 0; frame < 55; frame++)
        {
            var amplitude = frame < 24 ? 0 : 150;
            Fill(pcm, amplitude);
            for (var sample = 0; sample < pcm.Length; sample++)
                pcm[sample] += (short) noise.Next(-30, 31);
            Assert.That(decoder.Decode(encoder.Encode(pcm), decoded, false), Is.True);
            accepted |= check.Observe(VoiceSignalLevel.Measure(decoded));
            if (frame < 24)
                Assert.That(accepted, Is.False);
        }

        Assert.That(accepted, Is.True);
    }

    [Test]
    public void GainImprovesQuietSignalAndLimitsFirstLoudPeak()
    {
        var pcm = new short[VoiceFormat.FrameSamples];
        var processor = new VoiceProcessor();
        var settings = new VoiceInputSettings(12f, true, false);
        for (var frame = 0; frame < 25; frame++)
        {
            Fill(pcm, 120);
            processor.Process(pcm, default, VoicePresetId.Natural, settings, VoiceSignalLevel.Measure(pcm));
        }
        Assert.That(VoiceSignalLevel.Measure(pcm).Rms, Is.GreaterThan(0.025f));

        Fill(pcm, 31000);
        processor.Process(pcm, default, VoicePresetId.Natural, settings, VoiceSignalLevel.Measure(pcm));
        Assert.That(VoiceSignalLevel.Measure(pcm).Peak, Is.LessThan(0.91f));

        pcm[0] = short.MinValue;
        Assert.That(VoiceSignalLevel.Measure(pcm).Clipped, Is.True);
    }

    private static void Fill(Span<short> pcm, int amplitude)
    {
        for (var i = 0; i < pcm.Length; i++)
            pcm[i] = (short) (amplitude * Math.Sin(i * Math.Tau / 96));
    }

    private static void WaitFor(Func<bool> condition) =>
        Assert.That(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(3)), Is.True);

    private sealed class SyntheticCapture : IVoiceCapture
    {
        private readonly ConcurrentQueue<short> _frames = new();
        public volatile bool Closed;
        public int Pending => _frames.Count;
        public int SamplesAvailable => Pending * VoiceFormat.FrameSamples;
        public void Add(short value) => _frames.Enqueue(value);
        public void Read(short[] frame)
        {
            if (!_frames.TryDequeue(out var value))
                throw new InvalidOperationException("No capture frame is available.");
            Array.Fill(frame, value);
        }

        public void Dispose() => Closed = true;
    }

    private sealed class TestEncoder : IVoiceEncoder
    {
        public byte[] Encode(ReadOnlySpan<short> pcm) => BitConverter.GetBytes(pcm[0]);
        public void Reset() { }
        public void Dispose() { }
    }

    private sealed class SampleOutput : IVoicePlayback
    {
        public readonly List<short> Samples = new();
        public int QueuedFrames { get; private set; }

        public void Queue(ReadOnlySpan<short> pcm)
        {
            foreach (var sample in pcm)
                Samples.Add(sample);
            QueuedFrames++;
        }

        public void Drain() => QueuedFrames = 0;
        public void Play(float pan, float volume) { }
        public void Dispose() { }
    }
}
