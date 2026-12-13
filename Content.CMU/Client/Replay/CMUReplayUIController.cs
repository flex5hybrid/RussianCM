using System;
using Stopwatch = System.Diagnostics.Stopwatch;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Content.Client.Gameplay;
using Content.Client.GameTicking.Managers;
using Content.Client.UserInterface.Systems.Chat.Widgets;
using Content.Shared.CCVar;
using Content.Shared.Input;
using Content.Shared.Chat;
using JetBrains.Annotations;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controllers;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Console;
using Robust.Shared.ContentPack;
using Robust.Shared.Input.Binding;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Color = Robust.Shared.Maths.Color;

namespace Content.Client.CMU14.Replay;

[CVarDefs]
public static class CMUReplayClientCVars
{
    public static readonly CVarDef<bool> GameAudio =
        CVarDef.Create("cmu.replay_game_audio", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> RgbReadback =
        CVarDef.Create("cmu.replay_rgb_readback", false, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> GpuConversion =
        CVarDef.Create("cmu.replay_gpu_conversion", true, CVar.CLIENTONLY | CVar.ARCHIVE);
}

[UsedImplicitly]
public sealed partial class CMUReplayUIController : UIController, IOnStateChanged<GameplayState>
{
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IInputManager _input = default!;
    [Dependency] private IResourceManager _resources = default!;
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IConsoleHost _console = default!;

    internal static readonly ResPath Directory = new("/RuCM-Replay");
    internal static readonly int[] Heights = { 0, 360, 720, 1080, 1440 };
    internal static readonly int[] Rates = { 5, 10, 15, 30, 60 };

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly CMUReplayBuffer _buffer = new();
    private readonly Queue<CMUReplayLine> _chat = new();
    private readonly CMUReplayPacer _pacer = new();
    private readonly Label _indicator = new() { MouseFilter = Control.MouseFilterMode.Ignore };
    private GameplayState? _game;
    private ClientGameTicker? _ticker;
    private CMUReplayWindow? _studio;
    private IRenderTexture? _target;
    private ShaderInstance? _converter;
    private bool _gpuConversion;
    private static readonly ProtoId<ShaderPrototype> ConversionShader = "CMUReplayYuv";
    private Vector2i _size;
    private Vector2i _sourceSize;
    private int _round;
    private int _generation;
    private bool _pending;
    private long? _stagedRead;
    private CMUReplayAvc? _encoder;
    private bool _encoding;
    private Action? _queued;
    private double _interval;
    private int _stable;
    private double _next;
    private long _refresh;
    private long _noticeUntil;
    private long _readMs;
    private long _encodedMs;
    private long _accepted;
    private long _skipped;
    private bool _faulted;
    private string _notice = string.Empty;

    internal bool Enabled { get; private set; }
    internal bool Manual { get; private set; }
    internal bool Hud { get; private set; }
    internal int Height { get; private set; }
    internal int Fps { get; private set; }
    internal bool Saving { get; private set; }
    internal bool InGame => _game != null;
    internal bool HasFrames => _buffer.Count > 0;
    internal IWritableDirProvider Storage => _resources.UserData;
    internal string Notice => _faulted || _clock.ElapsedMilliseconds < _noticeUntil ? _notice : string.Empty;
    private bool Active => (Enabled || Manual || _trialCapture) && !_faulted;
    private double BaseInterval => 1000d / Fps;

    public override void Initialize()
    {
        _config.OnValueChanged(CCVars.CMUReplayEnabled, _ => Configure(), true);
        _config.OnValueChanged(CCVars.CMUReplayHeight, _ => Configure());
        _config.OnValueChanged(CCVars.CMUReplayFps, _ => Configure());
        _config.OnValueChanged(CMUReplayClientCVars.GpuConversion, _ => Configure());
        _config.OnValueChanged(CMUReplayClientCVars.GameAudio, _ =>
        {
            _sounds.Clear();
            _newSounds.Clear();
        });

        _input.SetInputCommand(ContentKeyFunctions.ReplaySaveClip, InputCmdHandler.FromDelegate(_ => SaveBuffer()));
        _input.SetInputCommand(ContentKeyFunctions.ReplayManual, InputCmdHandler.FromDelegate(_ => ToggleManual()));
        _input.SetInputCommand(ContentKeyFunctions.ReplayStudio, InputCmdHandler.FromDelegate(_ => Open()));
        _console.RegisterCommand("rucm_replay", Loc.GetString("cmu-replay-title"),
            "rucm_replay [save|manual|status|mark|bench]", (shell, _, args) =>
            {
                switch (args.Length == 0 ? "" : args[0])
                {
                    case "": Open(); break;
                    case "preview":
                        if (!InGame)
                        {
                            if (_studio == null)
                                Open();
                            _studio?.RequestPreview(args.Length == 2 ? args[1] : "");
                        }
                        break;
                    case "save": SaveBuffer(); break;
                    case "manual": ToggleManual(); break;
                    case "mark": Mark(); break;
                    case "bench":
                        if (args.Length == 1 || args.Length == 2 && args[1] is "hud" or "matrix" or "audio")
                            StartTrial(args.Length == 1 ? "world" : args[1]);
                        else
                            shell.WriteError("rucm_replay bench [hud|matrix|audio]");
                        break;
                    case "status":
                        shell.WriteLine(Status());
                        shell.WriteLine($"frames={_accepted} skipped={_skipped} read_ms={_readMs} encode_ms={_encodedMs}");
                        break;
                    default: shell.WriteError("rucm_replay [save|manual|status|mark|bench]"); break;
                }
            });
    }

    private void Configure()
    {
        var enabled = _config.GetCVar(CCVars.CMUReplayEnabled);
        var height = _config.GetCVar(CCVars.CMUReplayHeight);
        var fps = _config.GetCVar(CCVars.CMUReplayFps);
        height = Heights.Contains(height) ? height : 0;
        fps = Rates.Contains(fps) ? fps : 30;
        var gpu = _config.GetCVar(CMUReplayClientCVars.GpuConversion);
        if (Enabled != enabled || Height != height || gpu != _gpuConversion)
        {
            FinishManual();
            Reset();
        }
        _gpuConversion = gpu;
        Enabled = enabled;
        Height = height;
        Fps = fps;
        _interval = BaseInterval;
    }

    internal void SetEnabled(bool value) => _config.SetCVar(CCVars.CMUReplayEnabled, value);
    internal void SetHeight(int value) => _config.SetCVar(CCVars.CMUReplayHeight, value);
    internal void SetRate(int value) => _config.SetCVar(CCVars.CMUReplayFps, value);

    internal void SetHud(bool value)
    {
        if (Hud == value)
            return;
        FinishManual();
        Reset();
        Hud = value;
    }

    public void OnStateEntered(GameplayState state)
    {
        _game = state;
        _ticker = EntityManager.System<ClientGameTicker>();
        _round = _ticker.RoundId;
        UIManager.OnPostDrawUIRoot += Capture;
        _indicator.Visible = false;
        if (Enabled)
            Notify(Loc.GetString("cmu-replay-hint", ("key", _input.GetKeyFunctionButtonString(ContentKeyFunctions.ReplaySaveClip))));
        _indicator.Margin = new Thickness(12, 8, 0, 0);
        UIManager.StateRoot.AddChild(_indicator);
    }

    public void OnStateExited(GameplayState state)
    {
        UIManager.OnPostDrawUIRoot -= Capture;
        _indicator.Orphan();
        CancelTrial();
        FinishManual();
        Reset();
        Hud = false;
        _game = null;
        _ticker = null;
    }

    private void Reset()
    {
        _generation++;
        _buffer.Clear();
        _chat.Clear();
        _sounds.Clear();
        _newSounds.Clear();
        _nextSound = 0;
        _soundError = false;
        _pacer.Reset();
        _markNext = false;
        if (_stagedRead != null)
        {
            _stagedRead = null;
            _pending = false;
        }
        _target?.Dispose();
        _target = null;
        _converter?.Dispose();
        _converter = null;
        _encoder = null;
        _size = _sourceSize = default;
        _faulted = false;
        _next = 0;
        _accepted = _skipped = _readMs = _encodedMs = 0;
        _interval = Fps > 0 ? BaseInterval : 1000d / 30;
        _stable = 0;
    }

    public override void FrameUpdate(FrameEventArgs args)
    {
        if (_toast != null && _clock.ElapsedMilliseconds >= _toastUntil)
        {
            _toast.Orphan();
            _toast = null;
        }
        if (_game == null)
            return;

        if (_trial != null)
            UpdateTrial();

        if (_ticker != null && _round != _ticker.RoundId)
        {
            CancelTrial();
            FinishManual();
            Reset();
            _round = _ticker.RoundId;
        }

        var now = _clock.ElapsedMilliseconds;
        ObserveSound(now);
        if (now < _refresh)
            return;
        _refresh = now + 250;
        // Keep the idle overlay to a single rectangle. Text relayout and glyphs are only needed for notices.
        _indicator.Visible = _faulted || now < _noticeUntil;
        if (_indicator.Visible)
        {
            _indicator.FontColorOverride = Manual || _faulted ? Color.OrangeRed : Color.LightCyan;
            _indicator.Text = _notice;
        }
    }

    internal string Status()
    {
        if (_faulted)
            return Loc.GetString("cmu-replay-failed");
        if (!Active)
            return Loc.GetString("cmu-replay-off");
        if (!InGame)
            return Loc.GetString("cmu-replay-wait");
        var mode = Manual ? "REC" : "Replay";
        return $"{mode}   {_buffer.Duration / 60000:00}:{_buffer.Duration / 1000 % 60:00}   " +
               $"{_buffer.Bytes / 1048576d:0.0} MiB   ≤ {1000d / _interval:0.#} FPS";
    }

    internal void Notify(string message)
    {
        _notice = message;
        _noticeUntil = _clock.ElapsedMilliseconds + 4000;
        _refresh = 0;
        Log.Info(message);
    }

    private void Failure(Exception error)
    {
        Log.Warning($"Replay capture stopped: {error.Message}");
        _faulted = true;
        Manual = false;
        Notify(Loc.GetString("cmu-replay-failed"));
    }

    // Only the main game root is eligible. Sampling never causes an extra game render.
    private void Capture(PostDrawUIRootEventArgs args)
    {
        if (!Active || _game == null || args.Root != UIManager.RootControl || _studio is { IsOpen: true })
            return;

        var clock = _clock.Elapsed.TotalMilliseconds;
        var now = (long) clock;
        if (_clyde.MainWindow.IsMinimized)
            return;
        args.DrawingHandle.DrawRect(UIBox2.FromDimensions(8, 8, 7, 7), Manual ? Color.OrangeRed : Color.LightCyan);
        if (_pacer.Observe(clock))
        {
            _stable = 0;
            _interval = Math.Max(_interval, Math.Min(250, _interval * 1.3));
        }
        // Let the GPU finish the YUV pass before asking Clyde for the transfer.
        // Never defer when the game frame period approaches the capture interval.
        if (_stagedRead is { } at)
        {
            _stagedRead = null;
            try
            {
                ReadTarget(at, _generation, true);
            }
            catch (Exception e)
            {
                _pending = false;
                Failure(e);
            }
            return;
        }
        if (clock < _next)
            return;

        // A late callback may finish just after the deadline. Do not lose an
        // entire recording interval or queue more work in that case.
        if (_pending)
        {
            if (clock < _next + _interval * 0.25)
                return;
            _next = clock + _interval * 0.75;
            _skipped++;
            _stable = 0;
            // A cold encoder can span both the first IDR and its queued frame.
            // These still count as dropped frames, but are not sustained pressure.
            if (_accepted >= 2)
                _pacer.MissDeadline();
            return;
        }

        try
        {
            var source = _game.Viewport?.Viewport.ReplayTarget;
            if (source == null)
                return;

            List<UIBox2i>? masks = null;
            if (Hud)
            {
                // The popup root also owns persistent HUD controls. Its mere presence is not a dialog.
                var chat = UIManager.ActiveScreen?.GetWidget<ChatBox>() ??
                           UIManager.ActiveScreen?.GetWidget<ResizableChatBox>();
                if (chat == null || chat.Root != args.Root || UIManager.KeyboardFocused is { VisibleInTree: true })
                {
                    _next = clock + _interval;
                    if (_trial != null && _skipped++ == 0)
                        Log.Info($"ReplayTrial HUD paused. Chat found={chat != null}, focus={UIManager.KeyboardFocused?.GetType().Name}");
                    return;
                }

                masks = new List<UIBox2i>();
                if (chat.VisibleInTree)
                    masks.Add(chat.GlobalPixelRect);
                MaskOverlays(UIManager.WindowRoot, masks);
                MaskOverlays(UIManager.ModalRoot, masks);
                MaskOverlays(UIManager.PopupRoot, masks);
            }

            var input = Hud ? _clyde.ScreenSize : source.Size;
            if (input.X < 2 || input.Y < 2)
                return;
            if (_size == default)
            {
                _sourceSize = input;
                var scale = Math.Min(1d, Math.Min((Height == 0 ? 1440d : Height) / input.Y, 2560d / input.X));
                // AVC 4:2:0 needs even dimensions. Avoid an unnecessary resize at native resolution.
                _size = new Vector2i(Math.Max(2, (int) Math.Round(input.X * scale) & ~1),
                    Math.Max(2, (int) Math.Round(input.Y * scale) & ~1));
            }

            // Keep fractional 30/60 Hz cadence but never try to catch up a paused game.
            if (_pacer.Backlogged())
                _interval = Math.Min(500, _interval + Math.Max(5, _interval / 4));
            _next = clock - _next < _interval ? _next + _interval : clock + _interval;
            _pacer.BeginReadback();
            _pending = true;
            var generation = _generation;
            if (Hud)
            {
                _clyde.Screenshot(ScreenshotType.Final, image => Encode(image, generation, now, masks));
                return;
            }

            // Pack 4:2:0 before readback. The fallback keeps the same video profile
            // on drivers where a second render target is more expensive than the transfer.
            var packed = _gpuConversion;
            if (!packed && source.Size == _size)
            {
                source.CopyPixelsToMemory<Rgba32>(image => Encode(image, generation, now, null));
                return;
            }

            var targetSize = packed ? new Vector2i(_size.X / 2, _size.Y) : _size;
            if (packed && _converter == null)
            {
                _converter = _prototypes.Index(ConversionShader).InstanceUnique();
                _converter.SetParameter("OutputPixel", new System.Numerics.Vector2(1f / _size.X, 1f / _size.Y));
            }
            _target ??= _clyde.CreateRenderTarget(targetSize,
                packed ? RenderTargetColorFormat.Rgba8 : RenderTargetColorFormat.Rgba8Srgb, name: "cmu-replay");
            var handle = args.DrawingHandle;
            var old = handle.Modulate;
            try
            {
                handle.RenderInRenderTarget(_target, () =>
                {
                    handle.Modulate = Color.White;
                    if (packed)
                        handle.UseShader(_converter);
                    handle.DrawTextureRect(source.Texture, UIBox2.FromDimensions(0, 0, targetSize.X, targetSize.Y));
                }, Color.Black);
            }
            finally
            {
                if (packed)
                    handle.UseShader(null);
                handle.Modulate = old;
            }

            if (packed && _pacer.CanDefer(BaseInterval))
                _stagedRead = now;
            else
                ReadTarget(now, generation, packed);
        }
        catch (Exception e)
        {
            _pending = false;
            Failure(e);
        }
    }

    private void ReadTarget(long at, int generation, bool packed)
    {
        if (_target == null)
            throw new InvalidOperationException();
        // A packed pixel only needs RGB. Some drivers natively transfer RGBA faster.
        if (packed && _config.GetCVar(CMUReplayClientCVars.RgbReadback) && _target.Size.X % 4 == 0)
            _target.CopyPixelsToMemory<Rgb24>(image => Encode(image, generation, at, null, true));
        else
            _target.CopyPixelsToMemory<Rgba32>(image => Encode(image, generation, at, null, packed));
    }

    private static void MaskOverlays(Control root, List<UIBox2i> masks)
    {
        foreach (var child in root.Children)
        {
            if (child.VisibleInTree && child.PixelSize.X > 0 && child.PixelSize.Y > 0)
                masks.Add(child.GlobalPixelRect);
        }
    }

    // At most one readback/queued image and one encoder job. Allow the GPU to run
    // concurrently without ever feeding a prediction chain out of timestamp order.
    private async void Encode<T>(Image<T> image, int generation, long at, List<UIBox2i>? masks, bool packed = false)
        where T : unmanaged, IPixel<T>
    {
        if (_encoding)
        {
            _queued = () => Encode(image, generation, at, masks, packed);
            return;
        }
        _encoding = true;
        _pending = false;
        try
        {
            using (image)
            {
                if (generation != _generation || _faulted ||
                    _buffer.Count > 0 && at - _buffer.Last > 300000)
                {
                    if (generation == _generation && !_faulted)
                        Reset();
                    return;
                }
                var size = _size;
                var encoder = _encoder ??= new CMUReplayAvc(size.X, size.Y);
                var start = _clock.ElapsedMilliseconds;
                var data = await Task.Run(() =>
                {
                    if (masks != null)
                    {
                        // Redact the source before resampling so interpolation cannot leak the edges.
                        foreach (var rect in masks)
                        {
                            for (var y = Math.Max(0, rect.Top - 4); y < Math.Min(image.Height, rect.Bottom + 4); y++)
                            for (var x = Math.Max(0, rect.Left - 4); x < Math.Min(image.Width, rect.Right + 4); x++)
                                image[x, y] = default;
                        }
                    }
                    using var scaled = packed || image.Width == size.X && image.Height == size.Y
                        ? null
                        : image.Clone(op => op.Resize(size.X, size.Y));
                    return encoder.Encode(scaled ?? image, at, packed);
                });
                if (generation != _generation || _faulted)
                    return;

                _readMs += start - at;
                _encodedMs += _clock.ElapsedMilliseconds - start;
                _accepted++;
                if (++_stable >= Math.Max(12, Fps / 2))
                {
                    _interval = Math.Max(BaseInterval, _interval - Math.Max(1, _interval / 10));
                    _stable = 0;
                }

                _buffer.Add(_markNext ? data with { Marker = true } : data);
                _markNext = false;
                if (Manual && (_buffer.Bytes > CMUReplayBuffer.MaxBytes - CMUReplayBuffer.MaxFrame ||
                               _buffer.Duration >= 299000))
                    FinishManual();
            }
        }
        catch (Exception e)
        {
            if (generation == _generation)
                Failure(e);
        }
        finally
        {
            _encoding = false;
            var queued = _queued;
            _queued = null;
            queued?.Invoke();
        }
    }

    private bool _markNext;

    internal void OnChat(ChatMessage msg)
    {
        if (!Active || !InGame || _studio is { IsOpen: true } ||
            msg.Channel is not (ChatChannel.Local or ChatChannel.Emotes))
            return;

        var text = FormattedMessage.RemoveMarkupPermissive(msg.WrappedMessage).Trim();
        if (text.Length == 0)
            return;
        if (_chat.Count >= 512)
            _chat.Dequeue();
        _chat.Enqueue(new CMUReplayLine(_clock.ElapsedMilliseconds, text[..Math.Min(text.Length, 500)],
            msg.Channel == ChatChannel.Emotes));
    }

    internal void Mark()
    {
        if (!Active || !InGame)
            return;
        _markNext = true;
        Notify(Loc.GetString("cmu-replay-marked"));
    }

    internal void ToggleManual()
    {
        if (Manual)
        {
            FinishManual();
            return;
        }
        if (!InGame || Saving)
            return;

        Reset();
        Manual = true;
        Notify(Loc.GetString("cmu-replay-recording"));
        _studio?.Close();
    }

    private void FinishManual()
    {
        if (!Manual)
            return;
        Manual = false;
        SaveBuffer();
    }

    internal void SaveBuffer(int seconds = 300, bool trial = false)
    {
        if (!HasFrames)
        {
            Notify(Loc.GetString("cmu-replay-empty"));
            return;
        }
        var since = _buffer.Last - seconds * 1000L;
        var frames = _buffer.Snapshot(since);
        var first = Array.FindIndex(frames, f => f.At >= since);
        Save(new CMUReplayClip(_size.X, _size.Y, Hud, frames)
        {
            Avc = true,
            Chat = _chat.Where(line => line.At >= frames[0].At && line.At <= frames[^1].At).ToArray(),
        }, _round, trial, start: first, sounds: _sounds.ToArray());
    }

    internal async void Save(CMUReplayClip clip, int round = 0, bool trial = false, CMUReplayArchive? imported = null,
        int start = 0, int? end = null, bool edit = false, CMUReplaySound[]? sounds = null)
    {
        if (Saving)
        {
            Notify(Loc.GetString("cmu-replay-busy"));
            return;
        }
        Saving = true;
        try
        {
            var storage = Storage;
            var now = DateTime.UtcNow;
            var fork = _config.GetCVar(Robust.Shared.CVars.BuildForkId);
            var version = _config.GetCVar(Robust.Shared.CVars.BuildVersion);
            var build = $"{(string.IsNullOrWhiteSpace(fork) ? "RussianCM" : fork)} {version}".Trim();
            var archive = imported ?? new CMUReplayArchive(clip, now, build, round);
            var name = await Task.Run(() =>
            {
                storage.CreateDir(Directory);
                if (start != 0 || end != null)
                {
                    clip = clip.Trim(start, end ?? clip.Frames.Length - 1);
                    archive = archive with { Clip = clip };
                }
                if (sounds is { Length: > 0 })
                {
                    var samples = CMUReplaySound.Mix(clip, sounds, path => _resources.ContentFileRead(path),
                        path => Log.Warning($"Replay could not mix game resource {path}"));
                    clip = clip with { Audio = samples };
                    archive = archive with { Clip = clip };
                    if (trial)
                        Log.Info($"ReplaySound points={sounds.Length} samples={samples.Length} rate={CMUReplayClip.AudioRate} origin_ms={clip.Frames[0].At}");
                }
                // The lab reads standalone Matroska files for frame-by-frame measurements.
                var file = trial
                    ? $"RuCM-{now:yyyyMMdd-HHmmss-fff}Z-R{round}-{(clip.Hud ? "HUD" : "World")}.mkv"
                    : CMUReplayArchive.NextName(now.ToLocalTime(), edit ? "edit" : imported == null ? "auto" : "import",
                        candidate => storage.Exists(Directory / candidate));
                var part = Directory / (file + ".part");
                using (var stream = storage.Open(part, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    if (trial)
                        clip.Write(stream);
                    else
                        archive.Write(stream);
                }
                storage.Rename(part, Directory / file);
                return file;
            });
            if (trial)
                Notify(Loc.GetString("cmu-replay-saved", ("name", name)));
            else
                ShowSaved(name);
            _studio?.Reload(name);
        }
        catch (Exception e)
        {
            Log.Warning($"Replay save failed: {e.Message}");
            Notify(Loc.GetString("cmu-replay-write-error"));
        }
        finally
        {
            Saving = false;
        }
    }

    public void Open()
    {
        if (_studio is { IsOpen: true })
        {
            _studio.Close();
            return;
        }

        var window = new CMUReplayWindow(this, _clyde);
        _studio = window;
        window.OnClose += () =>
        {
            window.Release();
            _studio = null;
        };
        window.OpenCentered();
    }
}
