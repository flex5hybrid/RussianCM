using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Robust.Client.Audio;
using Robust.Shared.Audio;
using Robust.Shared.Player;

namespace Content.Client.CMU14.Replay;

public sealed partial class CMUReplayUIController
{
    // Explicit, local A/B measurement. Never changes archived user settings.
    private List<double>? _trial;
    private double _trialStart;
    private double _trialLast;
    private bool _trialCapture;

    private bool _beforeTrialHud;
    private bool _trialAudio;
    private int _trialCue;
    private readonly Queue<(bool Hud, int Height, int Fps)> _profiles = new();

    private void StartTrial(string mode)
    {
        if (_trial != null || Enabled || Manual || Saving || HasFrames)
        {
            Log.Warning("ReplayTrial refused: stop recording and clear the buffer before testing.");
            return;
        }

        _beforeTrialHud = Hud;
        _trialAudio = mode == "audio";
        _trialCue = 0;
        _profiles.Clear();
        _profiles.Enqueue((mode == "hud", Height, Fps));
        if (mode == "matrix")
        {
            foreach (var height in new[] { 720, 1080, 1440 })
            foreach (var fps in new[] { 30, 60 })
                _profiles.Enqueue((true, height, fps));
        }
        Reset();
        _trial = new List<double>();
        _trialStart = 0;
        Log.Info("ReplayTrial armed. Waiting for gameplay.");
    }

    private void FinishTrial()
    {
        _trial = null;
        _profiles.Clear();
        _trialCapture = false;
        Hud = _beforeTrialHud;
        Reset();
        Configure();
    }

    private void CancelTrial()
    {
        if (_trial == null)
            return;
        FinishTrial();
        Log.Warning("ReplayTrial incomplete.");
    }

    private void UpdateTrial()
    {
        if (_trial == null)
            return;
        if (Enabled || Manual || _studio is { IsOpen: true } || _faulted)
        {
            CancelTrial();
            return;
        }

        var now = _clock.Elapsed.TotalMilliseconds;
        if (_trialStart == 0)
            _trialStart = now + 10000;
        if (now < _trialStart)
            return;
        // The same local sound runs in both phases. Each mark is assigned to the next video frame.
        if (_trialAudio && _trialCue < 4 && now - _trialStart >= 1500 + _trialCue * 5000)
        {
            EntityManager.System<AudioSystem>().PlayGlobal(new ResolvedPathSpecifier("/Audio/Effects/beep1.ogg"),
                Filter.Local(), false);
            if (_trialCapture)
                _markNext = true;
            Log.Info($"ReplayCue capture={_trialCapture} time_ms={(long) now}");
            _trialCue++;
        }
        if (_trialLast >= _trialStart)
            _trial.Add(now - _trialLast);
        _trialLast = now;
        if (now - _trialStart < 20000 || _trial.Count == 0)
            return;

        _trial.Sort();
        var count = _trial.Count;
        double Percentile(double p) => _trial[(int) Math.Ceiling(count * p) - 1];
        var avgFps = 1000 / _trial.Average();
        var phase = _trialCapture ? "capture" : "baseline";
        Log.Info(string.Format(CultureInfo.InvariantCulture,
            "ReplayTrial phase={0} frames={1} fps={2:F3} p50_ms={3:F3} p95_ms={4:F3} p99_ms={5:F3} encoded={6} skipped={7} read_ms={8} encode_ms={9} bytes={10} width={11} height={12} target={13} requested_height={14} hud={15} retained={16} lossless={17} source_width={18} source_height={19} codec=h264 gpu_conversion={20} rgb_readback={21}",
            new object[]
            {
                phase, count, avgFps, Percentile(0.50), Percentile(0.95), Percentile(0.99),
                _accepted, _skipped, _readMs, _encodedMs, _buffer.Bytes, _size.X, _size.Y, Fps, Height, Hud ? 1 : 0, _buffer.Count,
                0, _sourceSize.X, _sourceSize.Y, !Hud && _gpuConversion ? 1 : 0,
                !Hud && _gpuConversion && _config.GetCVar(CMUReplayClientCVars.RgbReadback) && _size.X % 8 == 0 ? 1 : 0,
            }));

        if (!_trialCapture)
        {
            (Hud, Height, Fps) = _profiles.Dequeue();
            Reset();
            _trial.Clear();
            _trialStart = now + 3000;
            _trialCue = 0;
            _trialCapture = true;
            return;
        }

        if (_accepted == 0 || Saving)
        {
            FinishTrial();
            Log.Warning("ReplayTrial invalid: no encoded frames or previous save incomplete.");
            return;
        }

        SaveBuffer(trial: true);
        if (_profiles.Count == 0)
        {
            FinishTrial();
            Log.Info("ReplayTrial measurements finished.");
            return;
        }

        _trialCapture = false;
        _trial.Clear();
        _trialStart = now + 3000;
        Reset();
    }
}
