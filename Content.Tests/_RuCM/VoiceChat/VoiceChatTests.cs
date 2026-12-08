using System;
using Content.Client._RuCM.VoiceChat;
using Content.RuCM.VoiceAudio;
using Content.Shared._RuCM.VoiceChat;
using NUnit.Framework;

namespace Content.Tests._RuCM.VoiceChat;

[TestFixture]
public sealed class VoiceChatTests
{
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

    private static void FillTone(Span<short> samples, int start, double frequency)
    {
        for (var i = 0; i < samples.Length; i++)
            samples[i] = (short) (9500 * Math.Sin(Math.Tau * (start + i) * frequency / VoiceFormat.SampleRate));
    }
}
