using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Robust.Shared.Utility;

namespace Content.Client.CMU14.Replay;

public sealed partial class CMUReplayUIController
{
    private CancellationTokenSource? _export;
    private int _progress;
    internal bool Exporting => _export != null;
    internal int Progress => Interlocked.CompareExchange(ref _progress, 0, 0);
    internal void CancelExport() => _export?.Cancel();

    internal async void Render(CMUReplayClip source, int first, int last, int width, int height)
    {
        if (Exporting || !CMUReplayVideo.ValidSize(width, height))
            return;
        using var cancel = new CancellationTokenSource();
        _export = cancel;
        _progress = 0;
        var name = $"RuCM-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}Z-{width}x{height}.mp4";
        try
        {
            var storage = Storage;
            await Task.Run(() =>
            {
                var selection = first == 0 && last == source.Frames.Length - 1 ? source : source.Trim(first, last);
                cancel.Token.ThrowIfCancellationRequested();
                storage.CreateDir(Directory);
                var part = Directory / (name + ".part");
                var started = false;
                try
                {
                    using (var file = storage.Open(part, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        started = true;
                        CMUReplayVideo.Render(file, selection, width, height, cancel.Token,
                            value => Interlocked.Exchange(ref _progress, value));
                    }
                    cancel.Token.ThrowIfCancellationRequested();
                    storage.Rename(part, Directory / name);
                }
                catch
                {
                    if (started && storage.Exists(part) && !storage.IsDir(part))
                        storage.Delete(part);
                    throw;
                }
            });
            Notify(Loc.GetString("cmu-replay-rendered", ("name", name)));
        }
        catch (OperationCanceledException)
        {
            Notify(Loc.GetString("cmu-replay-cancelled"));
        }
        catch (Exception e)
        {
            Log.Warning($"Replay export failed: {e.Message}");
            Notify(Loc.GetString("cmu-replay-write-error"));
        }
        finally
        {
            _export = null;
        }
    }
}
