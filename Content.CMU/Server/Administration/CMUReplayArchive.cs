using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Content.Server.Administration.Logs;

public sealed partial class CMUIncidentSceneSystem
{
    // The page index contains no player data. File ownership never crosses rounds.
    private sealed record MotionPage(DateTime First, DateTime Last, Task<(long Offset, int Length)> Location);

    private sealed class MotionArchive : IDisposable
    {
        private static readonly JsonSerializerOptions Options = new() { IncludeFields = true };
        private readonly object _gate = new();
        private FileStream? _file;
        private bool _closed;
        private bool _failed;

        public MotionPage Store(MotionFrame[] frames) =>
            new(frames[0].At, frames[^1].At, Task.Run(() => Write(frames)));

        private (long, int) Write(MotionFrame[] frames)
        {
            try
            {
                lock (_gate)
                {
                    if (_closed || _failed)
                        return default;
                }

                using var bytes = new MemoryStream();
                using (var zip = new DeflateStream(bytes, CompressionLevel.Fastest, true))
                    JsonSerializer.Serialize(zip, frames, Options);

                lock (_gate)
                {
                    if (_closed || _failed)
                        return default;

                    _file ??= new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
                        FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 4096,
                        FileOptions.DeleteOnClose | FileOptions.RandomAccess);
                    var offset = _file.Seek(0, SeekOrigin.End);
                    _file.Write(bytes.GetBuffer(), 0, (int) bytes.Length);
                    return (offset, (int) bytes.Length);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                lock (_gate)
                    _failed = true;
                Logger.GetSawmill("admin.logs").Error($"Cannot save replay movement. Recent samples and log events remain available. {e.Message}");
                return default;
            }
        }

        public async Task<MotionFrame[]> Load(MotionPage page, CancellationToken token)
        {
            var (offset, length) = await page.Location.WaitAsync(token).ConfigureAwait(false);
            if (length == 0)
                return [];
            return await Task.Run(() =>
            {
                var data = new byte[length];
                lock (_gate)
                {
                    if (_file == null)
                        return Array.Empty<MotionFrame>();
                    _file.Position = offset;
                    _file.ReadExactly(data);
                }
                using var bytes = new MemoryStream(data);
                using var zip = new DeflateStream(bytes, CompressionMode.Decompress);
                return JsonSerializer.Deserialize<MotionFrame[]>(zip, Options) ?? [];
            }, token).ConfigureAwait(false);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _closed = true;
                _file?.Dispose();
                _file = null;
            }
        }
    }
}
