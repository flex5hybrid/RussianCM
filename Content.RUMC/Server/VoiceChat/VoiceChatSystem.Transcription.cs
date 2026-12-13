using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Concentus;
using Content.Server.Administration.Logs;
using Content.Shared.Database;
using Content.Shared._RuCM.VoiceChat;
using Robust.Shared.Player;

namespace Content.Server._RuCM.VoiceChat;

public sealed partial class VoiceChatSystem
{
    [Dependency] private IAdminLogManager _voiceLogs = default!;
    private readonly Dictionary<ICommonSession, Utterance> _speaking = new();
    private readonly Queue<Utterance> _pendingLogs = new();
    private HttpClient? _recognizer;
    private RecognitionJob? _processing;

    // A stopped session drops its job. Late completion cannot overwrite a newer transcript.
    private sealed class RecognitionJob(Utterance audio)
    {
        public readonly Utterance Audio = audio;
        public string? Text;
        public volatile bool Completed;
    }

    private TimeSpan _warnAfter;

    private sealed record Utterance(ICommonSession Speaker, int Round, ushort Stream, VoiceRoute Route,
        SpeechLevel Speech, string Channel, TimeSpan Started)
    {
        public readonly List<byte[]> Frames = new();
        public TimeSpan Last = Started;
    }

    private void CollectVoice(ICommonSession session, MsgVoiceUpload msg, SpeechLevel speech, string channel)
    {
        if (!_cfg.GetCVar(VoiceChatConfig.Transcribe) || msg.Route == VoiceRoute.MicrophoneCheck)
            return;

        var now = _timing.RealTime;
        if (!_speaking.TryGetValue(session, out var phrase) || phrase.Stream != msg.Stream ||
            phrase.Channel != channel || phrase.Route != msg.Route || phrase.Speech != speech ||
            phrase.Round != _ticker.RoundId || now - phrase.Last > TimeSpan.FromMilliseconds(450))
        {
            FinishPhrase(session);
            phrase = new Utterance(session, _ticker.RoundId, msg.Stream, msg.Route, speech, channel, now);
            _speaking[session] = phrase;
        }
        phrase.Frames.Add(msg.Audio);
        phrase.Last = now;
        if (phrase.Frames.Count >= 400)
            FinishPhrase(session);
    }

    private void FinishPhrase(ICommonSession speaker)
    {
        if (!_speaking.Remove(speaker, out var phrase) || phrase.Frames.Count < 6)
            return;
        if (_pendingLogs.Count >= 32)
        {
            WarnTranscription("queue full, dropping audio");
            return;
        }
        _pendingLogs.Enqueue(phrase);
    }

    private void WarnTranscription(string reason)
    {
        if (_timing.RealTime < _warnAfter)
            return;
        _warnAfter = _timing.RealTime + TimeSpan.FromSeconds(30);
        Log.Warning($"Voice transcription: {reason}");
    }

    private void StopTranscription()
    {
        _speaking.Clear();
        _pendingLogs.Clear();
        _recognizer?.Dispose();
        _recognizer = null;
        _processing = null;
    }

    private void UpdateTranscription()
    {
        if (!_cfg.GetCVar(VoiceChatConfig.Enabled) || !_cfg.GetCVar(VoiceChatConfig.Transcribe))
        {
            if (_recognizer != null || _speaking.Count > 0 || _pendingLogs.Count > 0)
                StopTranscription();
            return;
        }

        var now = _timing.RealTime;
        foreach (var (session, current) in _speaking)
        {
            if (now - current.Last > TimeSpan.FromMilliseconds(450))
                FinishPhrase(session);
        }

        if (_processing is { } work)
        {
            if (!work.Completed)
                return;
            _processing = null;
            var clip = work.Audio;
            if (work.Text is not { } text)
                WarnTranscription("local recognition failed, check whisper-server");
            else if (text.Length > 0 && clip.Round == _ticker.RoundId)
            {
                var route = $"{clip.Route} {clip.Speech} {clip.Channel}".Trim();
                _voiceLogs.Add(LogType.Audio, LogImpact.Low,
                    $"[ASR] {clip.Speaker:Player} ({route}): {text}");
            }
        }

        if (!_pendingLogs.TryDequeue(out var next) || next.Round != _ticker.RoundId)
            return;
        var port = _cfg.GetCVar(VoiceChatConfig.TranscriptionPort);
        if (port is < 1024 or > 65535)
        {
            WarnTranscription("invalid local port");
            return;
        }
        var client = _recognizer ??= new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
        }) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 65536 };
        // No ECS or admin log calls from the worker. Only bounded in-memory audio crosses the loopback.
        var job = new RecognitionJob(next);
        _processing = job;
        _ = Task.Run(async () =>
        {
            job.Text = await Recognize(client, port, next.Frames).ConfigureAwait(false);
            // Publish the text before the game thread observes completion.
            job.Completed = true;
        });
    }

    private static async Task<string?> Recognize(HttpClient client, int port, List<byte[]> frames)
    {
        try
        {
            var wav = ToWave(frames);
            if (wav.Length == 0)
                return "";
            using var body = new MultipartFormDataContent();
            var file = new ByteArrayContent(wav);
            file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            body.Add(file, "file", "speech.wav");
            body.Add(new StringContent("ru"), "language");
            body.Add(new StringContent("json"), "response_format");
            using var response = await client.PostAsync($"http://127.0.0.1:{port}/inference", body).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            var text = json.RootElement.GetProperty("text").GetString() ?? "";
            return new string(text.Take(1500).Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        }
        catch (Exception)
        {
            // No audio, transcripts or response bodies in ordinary server logs.
            return null;
        }
    }

    internal static byte[] ToWave(List<byte[]> frames)
    {
        const int rate = 16000;
        const int samples = rate / 50;
        using var decoder = OpusCodecFactory.CreateDecoder(rate, 1);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, true);
        var size = frames.Count * samples * sizeof(short);
        writer.Write("RIFF"u8);
        writer.Write(36 + size);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short) 1);
        writer.Write((short) 1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short) 2);
        writer.Write((short) 16);
        writer.Write("data"u8);
        writer.Write(size);
        Span<short> pcm = stackalloc short[samples];
        var voiced = 0;
        foreach (var frame in frames)
        {
            if (decoder.Decode(frame, pcm, samples, false) != samples)
                return [];
            if (VoiceFormat.GetSignalLevel(pcm) > 0.004f)
                voiced++;
            foreach (var sample in pcm)
                writer.Write(sample);
        }
        return voiced >= 4 ? stream.ToArray() : [];
    }
}
