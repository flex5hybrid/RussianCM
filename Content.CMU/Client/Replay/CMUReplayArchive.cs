using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Content.Client.CMU14.Replay;

/// <summary>A portable video clip with its original build and timestamp, independent of engine replay versions.</summary>
internal sealed record CMUReplayArchive(CMUReplayClip Clip, DateTime? RecordedUtc, string Build, int Round)
{
    private const int MaxVideo = CMUReplayBuffer.MaxBytes + 4 * 1024 * 1024;
    private const string Video = "replay.mkv";
    private const string Metadata = "rucm.txt";
    private const string Signature = "RuCM Replay 1";

    public static string NextName(DateTime local, string kind, Func<string, bool> exists)
    {
        var prefix = local.ToString("dd_MM_yy", CultureInfo.InvariantCulture) + "_" + kind;
        for (var i = 1; i < 10000; i++)
        {
            var name = i == 1 ? prefix + ".zip" : $"{prefix}_{i}.zip";
            if (!exists(name) && !exists(name + ".part"))
                return name;
        }
        throw new IOException();
    }

    private static string Clean(string value) =>
        new(value.Where(c => !char.IsControl(c)).Take(96).ToArray());

    public void Write(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, true);
        using (var meta = zip.CreateEntry(Metadata, CompressionLevel.NoCompression).Open())
        {
            var bytes = Encoding.UTF8.GetBytes($"{Signature}\n{RecordedUtc?.Ticks ?? 0}\n{Round}\n{Clean(Build)}");
            meta.Write(bytes, 0, bytes.Length);
        }
        // Already compressed frames. Stream them directly into the temporary file.
        using var video = zip.CreateEntry(Video, CompressionLevel.NoCompression).Open();
        Clip.Write(video);
    }

    public static CMUReplayArchive Read(Stream stream, string name = "")
    {
        if (!stream.CanSeek || stream.Length is < 4 or > MaxVideo + 4096)
            throw new InvalidDataException();
        var legacy = stream.ReadByte() == 0x1A;
        stream.Position = 0;
        if (legacy)
        {
            DateTime? time = null;
            if (name.StartsWith("RuCM-", StringComparison.Ordinal) && name.Length >= 24 &&
                DateTime.TryParseExact(name.Substring(5, 19), "yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var saved))
                time = saved;
            return new CMUReplayArchive(CMUReplayClip.Read(stream), time, "", 0);
        }

        // Accept only this small, comment-free, two-entry archive. Never extract paths to disk.
        if (stream.Length < 22)
            throw new InvalidDataException();
        stream.Position = stream.Length - 22;
        using (var reader = new BinaryReader(stream, Encoding.UTF8, true))
        {
            if (reader.ReadUInt32() != 0x06054B50 || reader.ReadUInt32() != 0 ||
                reader.ReadUInt32() != 0x00020002 || reader.ReadUInt32() > 1024 ||
                reader.ReadUInt32() >= stream.Length || reader.ReadUInt16() != 0)
                throw new InvalidDataException();
        }
        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, true);
        var lines = Encoding.UTF8.GetString(ReadEntry(zip.GetEntry(Metadata), 512)).Split('\n');
        if (lines.Length != 4 || lines[0] != Signature || !long.TryParse(lines[1], out var ticks) ||
            !int.TryParse(lines[2], out var round) || ticks < 0 || ticks > DateTime.MaxValue.Ticks)
            throw new InvalidDataException();
        DateTime? recorded = ticks == 0 ? null : new DateTime(ticks, DateTimeKind.Utc);
        using var video = new MemoryStream(ReadEntry(zip.GetEntry(Video), MaxVideo), false);
        return new CMUReplayArchive(CMUReplayClip.Read(video), recorded, Clean(lines[3]), round);
    }

    private static byte[] ReadEntry(ZipArchiveEntry? entry, int limit)
    {
        if (entry == null || entry.Length <= 0 || entry.Length > limit || entry.Length != entry.CompressedLength)
            throw new InvalidDataException();
        var bytes = new byte[(int) entry.Length];
        using var input = entry.Open();
        input.ReadExactly(bytes, 0, bytes.Length);
        if (input.ReadByte() != -1)
            throw new InvalidDataException();
        return bytes;
    }
}
