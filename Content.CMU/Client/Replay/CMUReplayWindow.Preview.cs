using System;
using System.IO;
using Robust.Client.Graphics;

namespace Content.Client.CMU14.Replay;

internal sealed partial class CMUReplayWindow
{
    // Explicit menu-only regression screenshots. Only the game render target is read.
    private int _previewFrames;
    private string? _preview;
    private bool _sequence;

    internal void RequestPreview(string mode)
    {
        if (_owner.InGame || _released)
            return;
        _sequence = mode == "flow";
        ShowLibrary(true);
        _preview = _sequence || _files.Length == 0 ? "library" :
            mode is "library" or "selection" or "portrait" ? mode : "player";
        _previewFrames = 16;
        if (_preview != "library")
            SelectFile(_files[0]);
    }

    private void UpdatePreview()
    {
        if (_preview == null || _previewFrames == 0 || _layoutPasses < 3 || _loading || _released || _owner.InGame)
            return;
        if (_clip != null && _filesPanel.Visible && _preview is not ("library" or "selection"))
        {
            PlaySelection();
            if (_preview == "portrait")
            {
                BeginExport(true);
                _start = _clip.FrameAt(_clip.Duration / 5);
                _end = _clip.FrameAt(_clip.Duration * 3 / 10);
                Seek(_end);
            }
            return;
        }
        if (!_filesPanel.Visible && (_shown < 0 || !_clock.IsRunning && _shown != _cursor))
            return;
        if (_preview == "end" && _clock.IsRunning)
            return;
        if (--_previewFrames == 0)
            CapturePreview();
    }

    private void AdvancePreview()
    {
        if (!_sequence || _files.Length == 0)
            return;
        switch (_preview)
        {
            case "library":
                SelectFile(_files[0]);
                _preview = "selection";
                break;
            case "selection" when _clip != null:
                _preview = "player";
                break;
            case "player":
                _preview = "end";
                break;
            case "end":
                BeginExport(true);
                _preview = "portrait";
                break;
            default:
                return;
        }
        _previewFrames = 12;
    }

    private void CapturePreview()
    {
        _clyde.Screenshot(ScreenshotType.Final, image =>
        {
            using (image)
            {
                if (_released || _owner.InGame || !IsOpen)
                    return;
                try
                {
                    _owner.Storage.CreateDir(CMUReplayUIController.Directory);
                    var path = CMUReplayUIController.Directory / $"Studio-{_preview}-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.png";
                    using var file = _owner.Storage.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    SixLabors.ImageSharp.ImageExtensions.SaveAsPng(image, file);
                    AdvancePreview();
                    if (_previewFrames == 0)
                        _owner.Log.Info($"Replay preview saved: {path}");
                    else
                        _owner.Log.Info($"Replay stage: {path}");
                }
                catch (Exception)
                {
                    _owner.Notify(L("write-error"));
                }
            }
        });
    }
}
