using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Content.Shared._RuCM.VoiceChat;

namespace Content.Server._RuCM.VoiceChat;

// No ECS calls from the HTTP or WebSocket workers. Only the main thread issues tickets.
internal sealed class BrowserVoiceGateway : IDisposable
{
    private readonly HttpListener _http = new();
    private readonly ConcurrentDictionary<string, BrowserPeer> _tickets = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _slots = new(256);
    private readonly Dictionary<string, (byte[] Data, string Mime)> _assets = new();
    private readonly string _origin;

    public BrowserVoiceGateway(string origin, int port)
    {
        _origin = origin;
        foreach (var name in new[] { "index.html", "voice.js", "capture.js" })
        {
            using var file = typeof(BrowserVoiceGateway).Assembly.GetManifestResourceStream("RuCM.BrowserVoice." + name)
                ?? throw new FileNotFoundException(name);
            using var data = new MemoryStream();
            file.CopyTo(data);
            _assets[name == "index.html" ? "/" : "/" + name] =
                (data.ToArray(), name == "index.html" ? "text/html; charset=utf-8" : "text/javascript; charset=utf-8");
        }
        _http.Prefixes.Add($"http://127.0.0.1:{port}/");
        _http.Start();
        _ = Accept(_stop.Token);
    }

    public BrowserPeer Issue()
    {
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var peer = new BrowserPeer(key, _tickets);
        _tickets[key] = peer;
        return peer;
    }

    private async Task Accept(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var context = await _http.GetContextAsync().ConfigureAwait(false);
                if (!_slots.Wait(0))
                {
                    context.Response.StatusCode = 503;
                    context.Response.Close();
                    continue;
                }
                _ = Serve(context, stop);
            }
            catch (Exception) when (stop.IsCancellationRequested) { break; }
            catch (HttpListenerException) { break; }
        }
    }

    private async Task Serve(HttpListenerContext context, CancellationToken stop)
    {
        var response = context.Response;
        var request = context.Request;
        var upgraded = false;
        try
        {
            var path = request.Url?.AbsolutePath ?? "";
            if (request.HttpMethod == "GET" && _assets.TryGetValue(path, out var asset))
            {
                response.ContentType = asset.Mime;
                response.Headers["Cache-Control"] = "no-store";
                response.Headers["Referrer-Policy"] = "no-referrer";
                response.Headers["Permissions-Policy"] = "microphone=(self), camera=()";
                response.Headers["Content-Security-Policy"] =
                    "default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; connect-src 'self' "
                    + _origin.Replace("https://", "wss://") + "; frame-ancestors 'none'; base-uri 'none'";
                response.ContentLength64 = asset.Data.Length;
                await response.OutputStream.WriteAsync(asset.Data, stop).ConfigureAwait(false);
                return;
            }
            if (path != "/voice" || !request.IsWebSocketRequest || request.Headers["Origin"] != _origin)
            {
                response.StatusCode = 403;
                return;
            }

            var connection = await context.AcceptWebSocketAsync(null).ConfigureAwait(false);
            upgraded = true;
            using var socket = connection.WebSocket;
            using var auth = CancellationTokenSource.CreateLinkedTokenSource(stop);
            auth.CancelAfter(TimeSpan.FromSeconds(8));
            var bytes = new byte[64];
            var hello = await socket.ReceiveAsync(bytes.AsMemory(), auth.Token).ConfigureAwait(false);
            if (!hello.EndOfMessage || hello.MessageType != WebSocketMessageType.Text || hello.Count != bytes.Length
                || !_tickets.TryRemove(Encoding.ASCII.GetString(bytes), out var peer) || peer.Expired)
                return;
            await peer.Run(socket, stop).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or HttpListenerException
            or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { }
        finally
        {
            if (!upgraded)
                response.Close();
            _slots.Release();
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _http.Close();
        _tickets.Clear();
        _stop.Dispose();
    }
}

internal sealed class BrowserPeer(string ticket, ConcurrentDictionary<string, BrowserPeer> tickets) : IDisposable
{
    private readonly long _issued = Environment.TickCount64;
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<byte[]> _outgoing = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(64)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
    });
    private readonly Channel<byte[]> _incoming = Channel.CreateBounded<byte[]>(VoiceFormat.InputBufferFrames);

    public string Ticket { get; } = ticket;
    public volatile bool Connected;
    public volatile bool Microphone;
    public volatile bool Closed;
    public bool Expired => !Connected && Environment.TickCount64 - _issued > 120000;
    public volatile ushort Tools;
    public ushort AnnouncedTools;
    public bool Announced;
    public bool AnnouncedMic;
    public BrowserVoiceControl? Control;
    public TimeSpan Lease;
    public TimeSpan LastControl;
    public ushort Sequence;
    public readonly Dictionary<Guid, TimeSpan> Hud = new();

    public void Send(byte[] data) => _outgoing.Writer.TryWrite(data);
    public bool Read(out byte[] data) => _incoming.Reader.TryRead(out data!);

    public async Task Run(WebSocket socket, CancellationToken stop)
    {
        using var link = CancellationTokenSource.CreateLinkedTokenSource(stop, _stop.Token);
        try
        {
            var read = Receive(socket, link.Token);
            var write = SendLoop(socket, link.Token);
            await Task.WhenAny(read, write).ConfigureAwait(false);
            link.Cancel();
            await Task.WhenAll(read, write).ConfigureAwait(false);
        }
        finally
        {
            Closed = true;
        }
    }

    private async Task SendLoop(WebSocket socket, CancellationToken stop)
    {
        await foreach (var frame in _outgoing.Reader.ReadAllAsync(stop).ConfigureAwait(false))
            await socket.SendAsync(frame.AsMemory(), WebSocketMessageType.Binary, true, stop).ConfigureAwait(false);
    }

    private async Task Receive(WebSocket socket, CancellationToken stop)
    {
        var buffer = new byte[VoiceFormat.MaxPacketSize + 2];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var start = Environment.TickCount64;
        var count = 0;
        while (!stop.IsCancellationRequested)
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var frame = await socket.ReceiveAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false);
            if (!frame.EndOfMessage || frame.MessageType != WebSocketMessageType.Binary)
                return;
            if (Environment.TickCount64 - start >= 1000)
            {
                start = Environment.TickCount64;
                count = 0;
            }
            if (++count > 85)
                return;
            if (frame.Count == 1)
            {
                Microphone = buffer[0] == 1;
                Connected = true;
            }
            else if (frame.Count == 2 && Microphone)
                Tools = (ushort) (buffer[0] | (buffer[1] << 8));
            else if (frame.Count > 2 && Microphone)
                _incoming.Writer.TryWrite(buffer[..frame.Count]);
        }
    }

    public void Dispose()
    {
        tickets.TryRemove(Ticket, out _);
        _stop.Cancel();
        _outgoing.Writer.TryComplete();
        _incoming.Writer.TryComplete();
    }
}
