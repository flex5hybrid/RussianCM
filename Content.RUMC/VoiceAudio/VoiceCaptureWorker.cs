using System.Diagnostics;
using Content.Shared._RuCM.VoiceChat;

namespace Content.RuCM.VoiceAudio;

/// <summary>Owns OpenAL capture and the audio clock. The game thread only changes intent and drains results.</summary>
internal sealed class VoiceCaptureWorker : IVoiceInput
{
    private const int DeviceFrames = 10;
    private static readonly TimeSpan MaximumPreRollAge = TimeSpan.FromMilliseconds(85);
    private readonly object _sync = new();
    private readonly Thread _thread;
    private readonly Func<IVoiceCapture?> _open;
    private readonly Func<IVoiceEncoder> _createEncoder;
    private readonly (VoiceInputFrame Frame, long At)[] _output = new (VoiceInputFrame, long)[VoiceFormat.InputBufferFrames];
    private int _read;
    private int _count;
    private int _generation;
    private VoiceInputMode _mode;
    private VoiceInputProcessor? _processor;
    private short[]? _recording;
    private int _recordedSamples;
    private bool _ready;
    private bool _failed;
    private volatile bool _disposed;
    private VoiceSignalLevel _inputLevel;
    private VoiceSignalLevel _outputLevel;
    private long _lastClipAt;
    private long _lastMeterAt;
    private double _processingMilliseconds;
    private double _peakProcessingMilliseconds;
    private long _overflows;
    private long _dropped;

    public VoiceCaptureWorker(Func<IVoiceCapture?> open, Func<IVoiceEncoder> createEncoder)
    {
        _open = open;
        _createEncoder = createEncoder;
        _thread = new Thread(Run) { IsBackground = true, Name = "RuCM microphone" };
        _thread.Start();
    }

    public VoiceInputDiagnostics Diagnostics
    {
        get
        {
            lock (_sync)
            {
                var queueAge = _count != 0 ? Stopwatch.GetElapsedTime(_output[_read].At).TotalMilliseconds : 0;
                var clipped = _lastClipAt != 0 && Stopwatch.GetElapsedTime(_lastClipAt).TotalMilliseconds < 500;
                return new VoiceInputDiagnostics(_ready, _failed, _inputLevel with { Clipped = clipped }, _outputLevel, _count,
                    _overflows, _dropped, _processingMilliseconds, _peakProcessingMilliseconds, queueAge, _recordedSamples);
            }
        }
    }

    public void SetMode(VoiceInputMode mode, VoiceInputProcessor? processor = null)
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            _mode = mode;
            _processor = processor;
            _recording = mode == VoiceInputMode.RecordSample ? new short[IVoiceInput.MaxRecordedSamples] : null;
            _recordedSamples = 0;
            _generation++;
            ClearOutput();
        }
    }

    public short[] StopRecording()
    {
        short[] recording;
        int length;
        lock (_sync)
        {
            if (_recording == null)
                return [];

            recording = _recording;
            length = _recordedSamples;
            _recording = null;
            _recordedSamples = 0;
            _mode = VoiceInputMode.Idle;
            _generation++;
        }

        return length == recording.Length ? recording : recording.AsSpan(0, length).ToArray();
    }

    public bool TryRead(out VoiceInputFrame frame)
    {
        lock (_sync)
        {
            if (_count == 0 || _mode == VoiceInputMode.Idle || _disposed)
            {
                frame = default;
                return false;
            }

            frame = _output[_read].Frame;
            _output[_read] = default;
            _read = (_read + 1) % _output.Length;
            _count--;
            return true;
        }
    }

    private void ClearOutput()
    {
        Array.Clear(_output);
        _read = _count = 0;
        _outputLevel = default;
    }

    private void Run()
    {
        try
        {
            using var capture = _open();
            if (capture == null)
            {
                lock (_sync)
                    _failed = true;
                return;
            }

            if (_disposed)
                return;

            lock (_sync)
                _ready = true;

            using var encoder = _createEncoder();
            var raw = new short[VoiceFormat.FrameSamples];
            var warm = new short[VoiceFormat.PreRollFrames][];
            for (var i = 0; i < warm.Length; i++)
                warm[i] = new short[VoiceFormat.FrameSamples];
            var warmStart = 0;
            var warmCount = 0;
            var lastWarm = Stopwatch.GetTimestamp();
            var generation = -1;
            ushort sequence = 0;
            var lastCapture = Stopwatch.GetTimestamp();

            while (!_disposed)
            {
                var frames = capture.SamplesAvailable / VoiceFormat.FrameSamples;
                if (frames <= 0)
                {
                    if (Stopwatch.GetElapsedTime(lastCapture).TotalSeconds > 1.5)
                    {
                        lock (_sync)
                            _failed = true;
                        break;
                    }

                    Thread.Sleep(2);
                    continue;
                }

                // OpenAL does not expose its internal loss counter. A full device buffer
                // is an observed overrun risk; account for frames we explicitly skip.
                if (frames >= DeviceFrames)
                {
                    var skip = frames - DeviceFrames / 2;
                    for (var i = 0; i < skip && !_disposed; i++)
                        capture.Read(raw);
                    lock (_sync)
                    {
                        _overflows++;
                        _dropped += skip;
                    }
                    sequence = unchecked((ushort) (sequence + skip));
                    warmCount = 0;
                }

                if (_disposed)
                    break;

                capture.Read(raw);
                lastCapture = Stopwatch.GetTimestamp();
                VoiceInputMode mode;
                VoiceInputProcessor? processor;
                int requested;
                lock (_sync)
                {
                    mode = _mode;
                    processor = _processor;
                    requested = _generation;
                }

                if (generation != requested)
                {
                    generation = requested;
                    sequence = 0;
                    if (mode is VoiceInputMode.Transmit or VoiceInputMode.Check)
                        encoder.Reset();
                    if (mode == VoiceInputMode.Transmit && Stopwatch.GetElapsedTime(lastWarm) < MaximumPreRollAge)
                    {
                        for (var i = 0; i < warmCount; i++)
                        {
                            Process(warm[(warmStart + i) % warm.Length], mode, processor, encoder, generation, sequence);
                            sequence = unchecked((ushort) (sequence + 1));
                        }
                    }
                    warmStart = warmCount = 0;
                }

                if (mode == VoiceInputMode.Idle)
                {
                    raw.CopyTo(warm[(warmStart + warmCount) % warm.Length], 0);
                    lastWarm = lastCapture;
                    if (warmCount == warm.Length)
                        warmStart = (warmStart + 1) % warm.Length;
                    else
                        warmCount++;
                    var level = VoiceSignalLevel.Measure(raw);
                    lock (_sync)
                        UpdateMeter(level, lastCapture);
                    continue;
                }

                if (mode == VoiceInputMode.RecordSample)
                {
                    var level = VoiceSignalLevel.Measure(raw);
                    lock (_sync)
                    {
                        if (_disposed || generation != _generation || _recording == null)
                            continue;

                        // Keep sample recording independent of the short live output queue.
                        if (_recordedSamples < _recording.Length)
                        {
                            raw.CopyTo(_recording, _recordedSamples);
                            _recordedSamples += raw.Length;
                        }
                        UpdateMeter(level, lastCapture);
                    }
                    continue;
                }

                Process(raw, mode, processor, encoder, generation, sequence);
                sequence = unchecked((ushort) (sequence + 1));
            }
        }
        catch (Exception)
        {
            lock (_sync)
                _failed = true;
        }
        finally
        {
            lock (_sync)
                _ready = false;
        }
    }

    private void Process(short[] raw, VoiceInputMode mode, VoiceInputProcessor? processor, IVoiceEncoder encoder,
        int generation, ushort sequence)
    {
        var started = Stopwatch.GetTimestamp();
        var level = VoiceSignalLevel.Measure(raw);
        processor?.Invoke(raw, level);
        var outputLevel = processor != null ? VoiceSignalLevel.Measure(raw) : level;
        var frame = mode is VoiceInputMode.Transmit or VoiceInputMode.Check
            ? new VoiceInputFrame(sequence, encoder.Encode(raw), null)
            : new VoiceInputFrame(sequence, null, (short[]) raw.Clone());
        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        lock (_sync)
        {
            // A release, focus loss, or device change may occur while DSP or Opus is running.
            if (_disposed || generation != _generation || _mode == VoiceInputMode.Idle)
                return;

            if (_count == _output.Length)
            {
                _read = (_read + 1) % _output.Length;
                _count--;
                _overflows++;
                _dropped++;
            }
            _output[(_read + _count) % _output.Length] = (frame, started);
            _count++;
            UpdateMeter(level, started);
            _outputLevel = outputLevel;
            _processingMilliseconds = elapsed;
            _peakProcessingMilliseconds = Math.Max(_peakProcessingMilliseconds, elapsed);
        }
    }

    // Hold a short peak across frame-bound UI reads, even at 15 FPS.
    private void UpdateMeter(VoiceSignalLevel level, long at)
    {
        var elapsed = _lastMeterAt == 0 ? 0 : Stopwatch.GetElapsedTime(_lastMeterAt, at).TotalSeconds;
        _lastMeterAt = at;
        if (level.Clipped)
            _lastClipAt = at;
        _inputLevel = level with { Peak = Math.Max(level.Peak, _inputLevel.Peak * (float) Math.Exp(-5 * elapsed)) };
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;
            _mode = VoiceInputMode.Idle;
            _generation++;
            _recording = null;
            _recordedSamples = 0;
            ClearOutput();
        }

        // Hardware open can block in a driver. If it does, the worker still
        // owns and closes the handle when it returns, with publication disabled.
        _thread.Join(millisecondsTimeout: 40);
    }
}
