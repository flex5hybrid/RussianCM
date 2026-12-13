using System;
using Content.Client._RuCM.VoiceChat;
using Content.RuCM.VoiceAudio;
using Content.Server._RuCM.VoiceChat;
using Content.Shared._RuCM.VoiceChat;
using NUnit.Framework;

namespace Content.Tests._RuCM.VoiceChat;

[TestFixture]
public sealed class VoiceChatTests
{
    [Test]
    public void SpeechLevelsChangeBothRangeAndGain()
    {
        Assert.That(VoiceFormat.Range(SpeechLevel.Whisper), Is.EqualTo(3f));
        Assert.That(VoiceFormat.Range(SpeechLevel.Normal), Is.EqualTo(10f));
        Assert.That(VoiceFormat.Range(SpeechLevel.Shout), Is.EqualTo(18f));
        Assert.That(VoiceFormat.SpeechGain(SpeechLevel.Whisper), Is.LessThan(1f));
        Assert.That(VoiceFormat.SpeechGain(SpeechLevel.Normal), Is.EqualTo(1f));
        Assert.That(VoiceFormat.SpeechGain(SpeechLevel.Shout), Is.GreaterThan(1f));
    }

    [Test]
    public void LeadershipAttenuatesOnlyLowerRanksAndNeverSilencesThem()
    {
        Assert.That(VoiceFormat.PriorityGain(2, 2), Is.EqualTo(1f));
        Assert.That(VoiceFormat.PriorityGain(2, 3), Is.EqualTo(1f));
        Assert.That(VoiceFormat.PriorityGain(2, 1), Is.LessThan(1f));
        Assert.That(VoiceFormat.PriorityGain(2, 0), Is.LessThan(VoiceFormat.PriorityGain(2, 1)));
        Assert.That(VoiceFormat.PriorityGain(10, 0), Is.EqualTo(0.25f));
    }

    [Test]
    public void HeadphonesHaveDistinctEnvironmentalProfiles()
    {
        const string step = "/Audio/Effects/Footsteps/carpet1.ogg";
        Assert.That(ActiveHeadphonesSystem.Adjustment(null, step, -12), Is.Zero);
        Assert.That(ActiveHeadphonesSystem.Adjustment(HearingMode.Scout, step, -12), Is.Positive);
        Assert.That(ActiveHeadphonesSystem.Adjustment(HearingMode.Guard, step, -12), Is.Zero);
        Assert.That(ActiveHeadphonesSystem.Adjustment(HearingMode.Guard, step, 0), Is.Negative);
        Assert.That(ActiveHeadphonesSystem.Adjustment(HearingMode.Comms, step, -12), Is.Negative);
    }

    [Test]
    public void RadioSwitchSoundsAreDistinctAndBounded()
    {
        ReadOnlySpan<short> down = RadioSound.Key(true);
        ReadOnlySpan<short> up = RadioSound.Key(false);
        Assert.That(down.Length, Is.InRange(1, VoiceFormat.SampleRate / 5));
        Assert.That(up.Length, Is.InRange(1, VoiceFormat.SampleRate / 5));
        Assert.That(down.SequenceEqual(up), Is.False);
        Assert.That(VoiceFormat.GetSignalLevel(down), Is.Positive);
        Assert.That(VoiceFormat.GetSignalLevel(up), Is.Positive);
    }

    [Test]
    public void FormantOnlyProcessingPreservesFundamental()
    {
        var processor = new VoiceProcessor();
        var frame = new short[VoiceFormat.FrameSamples];
        var crossings = 0;
        short previous = 0;
        for (var i = 0; i < 60; i++)
        {
            FillTone(frame, i * frame.Length, 220);
            processor.Process(frame, new VoicePreset(0, 2, 0, 0), VoicePresetId.Natural);
            if (i < 10)
                continue;
            foreach (var value in frame)
            {
                if (previous <= 0 && value > 0)
                    crossings++;
                previous = value;
            }
        }
        Assert.That(crossings, Is.EqualTo(220).Within(3));
    }

    [Test]
    public void ConstantInputDoesNotPassMicrophoneCheck()
    {
        var frame = new short[VoiceFormat.FrameSamples];
        Array.Fill(frame, (short) 6500);
        Assert.That(VoiceFormat.GetSignalLevel(frame), Is.LessThan(VoiceMicrophoneCheck.AbsoluteFloor));
    }

    [Test]
    public void PresetLowersPitchWithoutChangingFrameSize()
    {
        const double sourceFrequency = 330;
        var audio = new short[VoiceFormat.FrameSamples];
        var preset = new VoicePreset(-4, -2, 0, 0);
        var processor = new VoiceProcessor();
        var crossings = 0;
        var previous = (short) 0;

        for (var frame = 0; frame < 50; frame++)
        {
            FillTone(audio, frame * audio.Length, sourceFrequency);
            processor.Process(audio, preset, VoicePresetId.Veteran);
            if (frame < 10)
                continue;

            foreach (var sample in audio)
            {
                if (sample > 0 && previous <= 0)
                    crossings++;
                previous = sample;
            }
        }

        var measured = crossings / (40 * VoiceFormat.FrameSeconds);
        var expected = sourceFrequency * Math.Pow(2, preset.Pitch / 12.0);
        Assert.That(measured, Is.EqualTo(expected).Within(8));
    }

    [TestCase(VoiceRoute.Hive)]
    [TestCase(VoiceRoute.Ooc)]
    public void LanguageMaskLeavesOtherChannelsAlone(VoiceRoute route)
    {
        using var mask = new VoiceLanguageMask();
        var msg = new MsgVoiceUpload { Route = route, Audio = [1, 2, 3] };
        byte[]? replacement = null;
        Assert.That(mask.Select(msg, false, false, ref replacement), Is.SameAs(msg.Audio));
        Assert.That(replacement, Is.Null);
    }

    [TestCase(VoiceRoute.Local)]
    [TestCase(VoiceRoute.Radio)]
    public void UnknownLanguageUsesSeparatePlayableAudio(VoiceRoute route)
    {
        var backend = new NativeVoiceAudio();
        using var encoder = backend.CreateEncoder();
        using var decoder = backend.CreateDecoder();
        using var mask = new VoiceLanguageMask();
        var pcm = new short[VoiceFormat.FrameSamples];
        var decoded = new short[pcm.Length];
        for (ushort i = 0; i < 12; i++)
        {
            FillTone(pcm, i * pcm.Length, 220);
            var msg = new MsgVoiceUpload { Route = route, Stream = 1, Sequence = i, Audio = encoder.Encode(pcm) };
            var original = (byte[]) msg.Audio.Clone();
            byte[]? replacement = null;
            var masked = mask.Select(msg, false, false, ref replacement);
            Assert.That(masked, Is.Not.EqualTo(original));
            Assert.That(mask.Select(msg, false, true, ref replacement), Is.EqualTo(original));
            Assert.That(mask.Select(msg, false, false, ref replacement), Is.SameAs(masked));
            Assert.That(mask.Select(msg, true, false, ref replacement), Is.EqualTo(new byte[] { 0 }));
            Assert.That(decoder.Decode(masked, decoded, false), Is.True);
        }
        Assert.That(VoiceFormat.GetSignalLevel(decoded), Is.GreaterThan(VoiceMicrophoneCheck.AbsoluteFloor));
    }

    [Test]
    public void SpeechRecognitionReceivesMono16KhzWave()
    {
        var backend = new NativeVoiceAudio();
        using var encoder = backend.CreateEncoder();
        var frames = new System.Collections.Generic.List<byte[]>();
        var pcm = new short[VoiceFormat.FrameSamples];
        for (var i = 0; i < 10; i++)
        {
            FillTone(pcm, i * pcm.Length, 220);
            frames.Add(encoder.Encode(pcm));
        }

        var wave = Content.Server._RuCM.VoiceChat.VoiceChatSystem.ToWave(frames);
        Assert.That(wave.Length, Is.EqualTo(44 + 320 * 2 * frames.Count));
        Assert.That(BitConverter.ToInt16(wave, 22), Is.EqualTo(1));
        Assert.That(BitConverter.ToInt32(wave, 24), Is.EqualTo(16000));
        Assert.That(BitConverter.ToInt32(wave, 40), Is.EqualTo(wave.Length - 44));
    }

    [Test]
    public void EqualizerLimitsStackedBoosts()
    {
        var eq = new VoiceEq(99, 99, 99, 99, 99, 99).Clamp();
        Assert.That(eq.Bass, Is.EqualTo(6f));
        Assert.That(eq.HeadroomDb(), Is.GreaterThanOrEqualTo(6f));
        Assert.That(default(VoiceEq).HeadroomDb(), Is.Zero);
        var preset = new VoicePreset(0, 0, 0, 99, eq).Clamp();
        var samples = new short[VoiceFormat.FrameSamples];
        var processor = new VoiceProcessor();
        for (var i = 0; i < 12; i++)
        {
            FillTone(samples, samples.Length * i, 1000);
            processor.Process(samples, preset, VoicePresetId.Natural, new VoiceInputSettings(12, false, false),
                VoiceSignalLevel.Measure(samples));
            Assert.That(VoiceSignalLevel.Measure(samples).Peak, Is.LessThanOrEqualTo(0.891f));
        }
    }

    [Test]
    public void OpusFramesCanBeDecodedAfterLoss()
    {
        var backend = new NativeVoiceAudio();
        using var encoder = backend.CreateEncoder();
        using var decoder = backend.CreateDecoder();
        var frame = new short[VoiceFormat.FrameSamples];
        var decoded = new short[frame.Length];
        FillTone(frame, 0, 220);

        var packet = encoder.Encode(frame);
        Assert.That(packet.Length, Is.InRange(1, VoiceFormat.MaxPacketSize));
        Assert.That(decoder.Decode(packet, decoded, false), Is.True);

        // Advance the encoder without delivering the intervening frame.
        FillTone(frame, frame.Length, 220);
        encoder.Encode(frame);
        Assert.That(decoder.Decode([], decoded, false), Is.True);
        FillTone(frame, frame.Length * 2, 220);
        Assert.That(decoder.Decode(encoder.Encode(frame), decoded, false), Is.True);
        Assert.That(VoiceFormat.GetSignalLevel(decoded), Is.GreaterThan(VoiceMicrophoneCheck.AbsoluteFloor));
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    public void FrequencyAnalysisFindsToneAndEqualizerBoostsIt(int band)
    {
        var tone = new short[VoiceFormat.SampleRate / 4];
        FillTone(tone, 0, VoiceEq.Frequencies[band]);
        var original = VoiceSampleSpectrum.Analyze(tone);
        for (var other = 0; other < original.Length; other++)
        {
            if (other != band)
                Assert.That(original[band], Is.GreaterThan(original[other] + 2f));
        }

        var equalizer = new VoiceEqualizer();
        equalizer.Configure(default(VoiceEq).WithBand(band, 6));
        for (var i = 0; i < tone.Length; i++)
            tone[i] = (short) (32768f * equalizer.Process(tone[i] / 32768f));

        Assert.That(VoiceSampleSpectrum.Analyze(tone)[band] - original[band], Is.EqualTo(6f).Within(0.4f));
    }

    private static void FillTone(Span<short> samples, int start, double frequency)
    {
        for (var i = 0; i < samples.Length; i++)
            samples[i] = (short) (9500 * Math.Sin(Math.Tau * (start + i) * frequency / VoiceFormat.SampleRate));
    }
}
