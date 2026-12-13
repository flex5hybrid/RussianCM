using System;
using Stopwatch = System.Diagnostics.Stopwatch;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client.Resources;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Timing;
using Robust.Shared.Input;
using Robust.Shared.Graphics;
using Robust.Shared.Utility;
using SixLabors.ImageSharp.PixelFormats;
using Image = SixLabors.ImageSharp.Image;

namespace Content.Client.CMU14.Replay;

internal sealed partial class CMUReplayWindow : DefaultWindow
{
    private readonly CMUReplayUIController _owner;
    private readonly Font _buttonFont = IoCManager.Resolve<IResourceCache>()
        .GetFont("/Fonts/RobotoMono/RobotoMono-Bold.ttf", 11);
    private readonly IClyde _clyde;
    private readonly Label _status = new() { HorizontalExpand = true, ClipText = true };
    private readonly Label _notice = new() { ClipText = true, FontColorOverride = Color.LightCyan };
    private readonly Label _time = new() { HorizontalExpand = true, ClipText = true };
    private readonly OptionButton _library = new() { HorizontalExpand = true };
    private readonly CMUReplayTimeline _timeline = new();
    private readonly CMUReplayPreview _crop = new();
    private readonly OutputPanel _chat = new() { VerticalExpand = true, HorizontalExpand = true };
    private readonly LineEdit _wide = new() { PlaceHolder = "1000", HorizontalExpand = true };
    private readonly LineEdit _tall = new() { PlaceHolder = "1000", HorizontalExpand = true };
    private readonly List<Button> _sizes = new();
    private readonly Button _custom;
    private readonly Button _cancel;
    private readonly Button _confirmRender;
    private readonly Button _speed;
    private readonly double[] _speeds = { 0.25, 0.5, 1, 1.5, 2, 4 };
    private int _speedIndex = 2;
    private int _chatLines;
    private bool _armed;
    private readonly int[] _heights = { 720, 1080, 1440, 2160 };
    private readonly Label _placeholder = new()
    {
        Text = Loc.GetString("cmu-replay-select"),
        HorizontalAlignment = HAlignment.Center,
        VerticalAlignment = VAlignment.Center,
    };
    private readonly Stopwatch _clock = new();
    private readonly Button _play;
    private readonly Button _delete;
    private readonly Button _manual;
    private readonly Button _save;
    private readonly Button _export;
    private readonly Button _import;
    private readonly Button _refresh;
    private bool _dialog;
    private readonly CheckBox _enabled;
    private readonly CheckBox _hud;
    private readonly OptionButton _height;
    private readonly OptionButton _duration;
    private OwnedTexture? _texture;
    private CMUReplayClip? _clip;
    private string[] _files = Array.Empty<string>();
    private string? _confirm;
    private int _revision;
    private int _cursor;
    private int _shown = -1;
    private int _start;
    private int _end;
    private long _origin;
    private float _update;
    private bool _decoding;
    private bool _loading;
    private bool _released;
    private int _previewFrames;
    private int _layoutPasses;
    private readonly BoxContainer _side;

    // Explicit menu-only UI regression capture. Only the game render target is read.
    internal void RequestPreview(string mode)
    {
        ShowLibrary(mode == "library");
        _demoSelection = mode == "portrait";
        _previewFrames = 20;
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
                    var path = CMUReplayUIController.Directory / $"Studio-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.png";
                    using var file = _owner.Storage.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    SixLabors.ImageSharp.ImageExtensions.SaveAsPng(image, file);
                    _owner.Log.Info($"Replay preview saved: {path}");
                }
                catch (Exception)
                {
                    _owner.Notify(L("write-error"));
                }
            }
        });
    }

    private readonly BoxContainer _filesPanel;
    private readonly BoxContainer _tools;
    private readonly BoxContainer _body;
    private readonly BoxContainer _presets;
    private readonly BoxContainer _customRow;
    private readonly BoxContainer _chatBody;
    private readonly BoxContainer _playback;
    private readonly BoxContainer _transport;
    private readonly Button _minus;
    private readonly Button _plus;
    private readonly Label _chatTitle;
    private readonly Label _times;
    private readonly CMUReplayHeaderButton _expand = new() { Expand = true };
    private readonly CMUReplayHeaderButton _close = new();
    private readonly PanelContainer _header;
    private readonly Label _title;
    private readonly BoxContainer _root;
    private Vector2 _parentSize;
    private Vector2 _layoutSize;
    private Vector2 _restore;
    private int _preset = 1;
    private bool _portrait;
    private bool _demoSelection;

    public CMUReplayWindow(CMUReplayUIController owner, IClyde clyde)
    {
        _owner = owner;
        _clyde = clyde;
        MinSize = new Vector2(700, 432);
        SetSize = InitialSize(UserInterfaceManager.RootControl.Size);

        // These are the stock DefaultWindow title bar and content hosts.
        ((PanelContainer) GetChild(0)).PanelOverride = new StyleBoxFlat(CMUReplayStyle.Ink);
        _header = (PanelContainer) GetChild(1).GetChild(0);
        _header.PanelOverride = new StyleBoxFlat(Color.FromHex("#182940"));
        var bar = (BoxContainer) _header.GetChild(0);
        bar.SeparationOverride = 0;
        _title = (Label) bar.GetChild(0);
        _title.FontColorOverride = CMUReplayStyle.Cyan;
        _title.HorizontalExpand = false;
        _title.ClipText = false;
        _title.MouseFilter = MouseFilterMode.Stop;
        _root = Column(Contents);
        _filesPanel = Column(_root);
        _title.OnKeyBindDown += ev =>
        {
            if (ev.Function != EngineKeyFunctions.UIClick)
                return;
            ShowLibrary(!_filesPanel.Visible);
            ev.Handle();
        };
        bar.GetChild(1).Visible = false;
        bar.AddChild(new Control { HorizontalExpand = true });
        _expand.ToolTip = L("expand");
        _expand.OnPressed += _ => ToggleWindowSize();
        _close.OnPressed += _ => Close();
        bar.AddChild(_expand);
        bar.AddChild(_close);

        var library = Row(_filesPanel);
        _library.Filterable = true;
        library.AddChild(_library);
        _library.OnItemSelected += item =>
        {
            _library.SelectId(item.Id);
            LoadSelected();
            ShowLibrary(false);
        };
        _import = Add(library, L("import"), Import);
        _import.ToolTip = L("import-help");
        _refresh = Add(library, L("refresh"), () => Reload());
        _delete = Add(library, L("delete"), Delete);
        Add(library, L("folder"), OpenFolder);
        var settings = Column(_filesPanel);
        settings.Visible = false;
        Add(library, L("settings"), () => settings.Visible = !settings.Visible);
        Add(library, L("viewer"), () => ShowLibrary(false)).StyleBoxOverride = new CMUReplayStyle(CMUReplayStyle.Selected);
        var capture = Row(settings);
        _enabled = new CheckBox { Text = L("buffer"), Pressed = owner.Enabled };
        _enabled.OnToggled += args => owner.SetEnabled(args.Pressed);
        capture.AddChild(_enabled);
        _hud = new CheckBox { Text = "HUD", Pressed = owner.Hud, ToolTip = L("privacy") };
        _hud.OnToggled += args => owner.SetHud(args.Pressed);
        capture.AddChild(_hud);
        _height = Select(capture, CMUReplayUIController.Heights, owner.Height, "p", owner.SetHeight);
        _height.ToolTip = L("native-hint");
        Select(capture, CMUReplayUIController.Rates, owner.Fps, " FPS", owner.SetRate);
        capture.AddChild(_status);
        var actions = Row(settings);
        _manual = Add(actions, L("manual"), owner.ToggleManual);
        _duration = Select(actions, new[] { 15, 30, 60, 120, 300 }, 300, " s", _ => { });
        _save = Add(actions, L("save"), () => owner.SaveBuffer(_duration.SelectedId));
        Add(actions, L("mark-live"), owner.Mark);
        Add(actions, L("save-cut"), () =>
        {
            if (_clip != null)
                owner.Save(_clip.Trim(_start, _end));
        });
        settings.AddChild(new Label { Text = L("privacy"), ClipText = true, FontColorOverride = Color.LightGray });

        _body = Row(_root);
        _body.VerticalExpand = true;
        var preview = new PanelContainer
        {
            PanelOverride = new CMUReplayStyle(Color.Black, 12),
            HorizontalExpand = true,
            VerticalExpand = true,
            MinHeight = 72,
            RectClipContent = true,
        };
        _body.AddChild(preview);
        preview.AddChild(_crop);
        preview.AddChild(_placeholder);
        _crop.OnKeyBindDown += ev =>
        {
            if (ev.Function != EngineKeyFunctions.UIClick)
                return;
            Play();
            ev.Handle();
        };

        // Keep all frame and marker controls out of the picture until the pointer approaches them.
        _tools = Row(preview);
        _tools.Visible = false;
        Add(_tools, L("title"), () => ShowLibrary(true));
        _tools.VerticalAlignment = VAlignment.Bottom;
        _tools.HorizontalAlignment = HAlignment.Center;
        _tools.Margin = new Thickness(0, 0, 0, 8);
        Add(_tools, "−1", () => Seek(_cursor - 1));
        _play = Add(_tools, L("play"), Play);
        Add(_tools, "+1", () => Seek(_cursor + 1));
        Add(_tools, L("mark"), ToggleMarker);
        Add(_tools, L("next-mark"), NextMarker);
        var pixels = Add(_tools, "1:1", () => _crop.ActualPixels = !_crop.ActualPixels);
        pixels.OnPressed += _ => pixels.StyleBoxOverride =
            new CMUReplayStyle(_crop.ActualPixels ? CMUReplayStyle.Selected : CMUReplayStyle.Button);
        pixels.ToolTip = L("pixels");

        _side = Column(_body);
        var chatPanel = new PanelContainer
        {
            PanelOverride = new CMUReplayStyle(CMUReplayStyle.Panel, 10),
            VerticalExpand = true,
            RectClipContent = true,
        };
        _side.AddChild(chatPanel);
        _chatBody = Column(chatPanel);
        _chatBody.SeparationOverride = 0;
        _chatTitle = new Label { Text = L("chat"), FontColorOverride = CMUReplayStyle.Text };
        _chatBody.AddChild(_chatTitle);
        _chat.StyleBoxOverride = new StyleBoxEmpty();
        _chatBody.AddChild(_chat);

        _export = Add(_side, L("export"), () =>
        {
            _armed = true;
            _notice.Text = L("check");
            Refresh();
        });
        _cancel = Add(_side, L("cancel"), () =>
        {
            _armed = false;
            _owner.CancelExport();
            Refresh();
        });
        _presets = Row(_side);
        for (var i = 0; i < _heights.Length; i++)
        {
            var id = i;
            var button = Add(_presets, i == 3 ? "4K" : _heights[i] + "p", () =>
            {
                if (_preset == id)
                    _portrait = !_portrait;
                ChooseSize(id);
            });
            button.HorizontalExpand = true;
            button.ToolTip = L("rotate");
            _sizes.Add(button);
        }
        _customRow = Row(_side);
        _custom = Add(_customRow, L("custom"), () => ChooseSize(-1));
        _customRow.AddChild(_wide);
        _times = new Label { Text = "×", VerticalAlignment = VAlignment.Center, FontColorOverride = Color.FromHex("#7189A9") };
        _customRow.AddChild(_times);
        _customRow.AddChild(_tall);
        _wide.OnTextChanged += _ => ChooseSize(-1);
        _tall.OnTextChanged += _ => ChooseSize(-1);
        ChooseSize(1);

        var lower = new PanelContainer { PanelOverride = new CMUReplayStyle(CMUReplayStyle.Panel, 3) };
        _root.AddChild(lower);
        _playback = Column(lower);
        var timeline = Row(_playback);
        timeline.SeparationOverride = 0;
        _time.HorizontalExpand = false;
        _time.VerticalAlignment = VAlignment.Top;
        timeline.AddChild(_time);
        timeline.AddChild(_timeline);
        _timeline.Seek = Seek;
        _timeline.SelectRange = (first, last) => { _start = first; _end = last; };
        _transport = Row(_playback);
        _minus = Add(_transport, "−", () => ChangeSpeed(-1));
        _plus = Add(_transport, "+", () => ChangeSpeed(1));
        _speed = Add(_transport, "x1", () => ChangeSpeed(2 - _speedIndex));
        _notice.HorizontalExpand = true;
        _notice.VerticalAlignment = VAlignment.Center;
        _transport.AddChild(_notice);
        _confirmRender = Add(_transport, L("confirm-video"), Render);
        _confirmRender.StyleBoxOverride = new CMUReplayStyle(Color.FromHex("#228BDB"), 5, Color.FromHex("#105BCB"));
        ShowLibrary(true);
        ApplyLayout(SetSize);
        Reload();
        Refresh();
    }

    private void ShowLibrary(bool visible)
    {
        _filesPanel.Visible = visible;
        Title = L(visible ? "title" : "viewer");
        _title.ToolTip = L(visible ? "viewer" : "library");
    }

    private static BoxContainer Column(Control parent)
    {
        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 7 };
        parent.AddChild(box);
        return box;
    }

    private void ChooseSize(int index)
    {
        _preset = index;
        var selected = new CMUReplayStyle(CMUReplayStyle.Selected);
        var idle = new CMUReplayStyle(CMUReplayStyle.Button);
        for (var i = 0; i < _sizes.Count; i++)
        {
            _sizes[i].StyleBoxOverride = i == index ? selected : idle;
            _sizes[i].ToolTip = L("rotate");
        }
        _custom.StyleBoxOverride = index < 0 ? selected : idle;
        if (index >= 0)
        {
            _crop.OutputHeight = _heights[index];
            _crop.OutputWidth = _heights[index] * 16 / 9;
            if (_portrait)
                (_crop.OutputWidth, _crop.OutputHeight) = (_crop.OutputHeight, _crop.OutputWidth);
            _sizes[index].ToolTip = $"{_crop.OutputWidth} × {_crop.OutputHeight}   {L("rotate")}";
        }
        else
        {
            int.TryParse(_wide.Text.Length == 0 ? "1000" : _wide.Text, out _crop.OutputWidth);
            int.TryParse(_tall.Text.Length == 0 ? "1000" : _tall.Text, out _crop.OutputHeight);
        }
    }

    private void Render()
    {
        if (_clip == null || _owner.Exporting)
            return;
        if (!CMUReplayVideo.ValidSize(_crop.OutputWidth, _crop.OutputHeight))
        {
            _owner.Notify(L("invalid-size"));
            _armed = false;
            return;
        }
        _armed = false;
        Seek(_cursor);
        _owner.Render(_clip.Trim(_start, _end), _crop.OutputWidth, _crop.OutputHeight);
        Refresh();
    }

    private void ChangeSpeed(int by)
    {
        _speedIndex = Math.Clamp(_speedIndex + by, 0, _speeds.Length - 1);
        _speed.Text = $"x{_speeds[_speedIndex]:0.##}";
        if (_clock.IsRunning && _clip != null)
        {
            _origin = _clip.Frames[_cursor].At;
            _clock.Restart();
        }
    }

    private static string Time(long ms) => $"{ms / 60000}:{ms / 1000 % 60:00}";

    private static string L(string key) => Loc.GetString("cmu-replay-" + key);

    private static BoxContainer Row(Control parent)
    {
        var row = new BoxContainer { SeparationOverride = 6 };
        parent.AddChild(row);
        return row;
    }

    private Button Add(Control row, string text, Action action)
    {
        var button = new Button
        {
            Text = text,
            MinHeight = 31,
            MinWidth = 32,
            StyleBoxOverride = new CMUReplayStyle(CMUReplayStyle.Button) { ContentMarginLeftOverride = 4, ContentMarginRightOverride = 4 },
            ModulateSelfOverride = Color.White,
        };
        button.Label.FontOverride = _buttonFont;
        button.Label.FontColorOverride = CMUReplayStyle.Text;
        button.OnMouseEntered += _ => button.Modulate = Color.FromHex("#C0E5FF");
        button.OnMouseExited += _ => button.Modulate = Color.White;
        button.OnPressed += _ => action();
        row.AddChild(button);
        return button;
    }

    private static OptionButton Select(Control row, int[] choices, int current, string unit, Action<int> set)
    {
        var options = new OptionButton();
        foreach (var choice in choices)
            options.AddItem(choice == 0 ? L("native") : choice + unit, choice);
        options.SelectId(current);
        options.OnItemSelected += item =>
        {
            options.SelectId(item.Id);
            set(item.Id);
        };
        row.AddChild(options);
        return options;
    }

    internal void Reload(string? select = null)
    {
        try
        {
            _files = _owner.Storage.DirectoryEntries(CMUReplayUIController.Directory)
                .Where(name => name.StartsWith("RuCM-", StringComparison.Ordinal) &&
                               name.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(name => name, StringComparer.Ordinal).ToArray();
            _library.Clear();
            for (var i = 0; i < _files.Length; i++)
                _library.AddItem(_files[i], i);
            if (_files.Length != 0)
                _library.Select(Math.Max(0, Array.IndexOf(_files, select)));
            LoadSelected();
        }
        catch (Exception)
        {
            _owner.Notify(L("read-error"));
        }
    }

    private async void LoadSelected()
    {
        ClearPreview();
        _confirm = null;
        _delete.Text = L("delete");
        _loading = _files.Length > 0;
        if (!_loading)
            return;

        var revision = _revision;
        var path = CMUReplayUIController.Directory / _files[_library.SelectedId];
        var storage = _owner.Storage;
        _placeholder.Text = L("loading");
        try
        {
            var clip = await Task.Run(() =>
            {
                using var stream = storage.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                return CMUReplayClip.Read(stream);
            });
            if (revision != _revision)
                return;
            _clip = clip;
            _end = clip.Frames.Length - 1;
            _crop.Clip = _timeline.Clip = clip;
            _timeline.End = _end;
            if (clip.Chat.Length == 0)
                _chat.AddText(L("no-chat"));
            Seek(0);
        }
        catch (Exception)
        {
            if (revision == _revision)
                _placeholder.Text = L("read-error");
        }
        finally
        {
            if (revision == _revision)
            {
                _loading = false;
                Refresh();
            }
        }
    }

    private async void Import()
    {
        if (_dialog || _owner.Saving || _loading)
            return;
        _dialog = true;
        try
        {
            var dialogs = IoCManager.Resolve<IFileDialogManager>();
            var filter = new FileDialogFilters(new FileDialogFilters.Group("mkv", "part"));
            using var stream = await dialogs.OpenFile(filter, FileAccess.Read);
            if (stream == null || _released)
                return;
            var clip = await Task.Run(() => CMUReplayClip.Read(stream));
            if (!_released)
                _owner.Save(clip, imported: true);
        }
        catch (Exception)
        {
            _owner.Notify(L("import-help"));
        }
        finally
        {
            _dialog = false;
        }
    }

    private void OpenFolder()
    {
        try
        {
            _owner.Storage.CreateDir(CMUReplayUIController.Directory);
            _owner.Storage.OpenOsWindow(CMUReplayUIController.Directory);
        }
        catch (Exception)
        {
            _owner.Notify(L("read-error"));
        }
    }

    private void Delete()
    {
        if (_files.Length == 0 || _loading)
            return;
        var name = _files[_library.SelectedId];
        if (_confirm != name)
        {
            _confirm = name;
            _delete.Text = L("confirm");
            return;
        }
        try
        {
            var file = CMUReplayUIController.Directory / name;
            if (!_owner.Storage.IsDir(file))
                _owner.Storage.Delete(file);
            Reload();
        }
        catch (Exception)
        {
            _owner.Notify(L("write-error"));
        }
    }

    private void Play()
    {
        if (_clip == null)
            return;
        if (_clock.IsRunning)
        {
            Seek(_cursor);
            return;
        }
        if (_cursor >= _end || _cursor < _start)
            Seek(_start);
        _origin = _clip.Frames[_cursor].At;
        _clock.Restart();
        _play.Text = L("pause");
    }

    private void Seek(int index)
    {
        if (_clip == null)
            return;
        _clock.Reset();
        _play.Text = L("play");
        _cursor = Math.Clamp(index, 0, _clip.Frames.Length - 1);
        UpdateTime();
        if (_chat.GetChild(0) is VScrollBar scroll)
        {
            scroll.Visible = scroll.Page < scroll.MaxValue;
            scroll.Value = scroll.MaxValue;
        }
    }

    private void ToggleMarker()
    {
        if (_clip == null)
            return;
        var frame = _clip.Frames[_cursor];
        _clip.Frames[_cursor] = frame with { Marker = !frame.Marker };
        UpdateTime();
    }

    private void NextMarker()
    {
        if (_clip == null)
            return;
        for (var i = 1; i <= _clip.Frames.Length; i++)
        {
            var index = (_cursor + i) % _clip.Frames.Length;
            if (!_clip.Frames[index].Marker)
                continue;
            Seek(index);
            return;
        }
    }

    private void UpdateTime()
    {
        if (_clip == null)
            return;
        var frame = _clip.Frames[_cursor];
        _time.Text = $"{Time(frame.At)} / {Time(_clip.Duration)}";
        _time.ToolTip = $"{_clip.Width} × {_clip.Height}  {(_clip.Lossless ? "PNG" : "JPEG")}    #{_cursor + 1}   {frame.At / 1000d:0.000} s   [{_start + 1} – {_end + 1}]";
        _timeline.Current = _cursor;
        _timeline.Start = _start;
        _timeline.End = _end;
        if (_chatLines > 0 && _clip.Chat[_chatLines - 1].At > frame.At)
        {
            _chat.Clear();
            _chatLines = 0;
        }
        while (_chatLines < _clip.Chat.Length && _clip.Chat[_chatLines].At <= frame.At)
        {
            var line = _clip.Chat[_chatLines++];
            var message = new FormattedMessage();
            // Only style literal text already visible to this player. Never parse markup from a file.
            var quote = line.Text.IndexOfAny(new[] { '«', '"', '“' });
            var speaker = quote > 1 ? line.Text.LastIndexOf(' ', quote - 2) : -1;
            if (line.Emote)
            {
                message.PushTag(new MarkupNode("italic", null, null));
                message.AddText(line.Text);
                message.Pop();
            }
            else if (speaker > 0)
            {
                message.PushColor(CMUReplayStyle.Cyan);
                message.AddText(line.Text[..speaker]);
                message.Pop();
                message.AddText(line.Text[speaker..]);
            }
            else
                message.AddText(line.Text);
            _chat.AddMessage(message, line.Emote ? Color.FromHex("#A4BFD9") : Color.FromHex("#D4E1F2"));
        }
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        UpdateLayoutSize();

        // Optional local regression screenshot exercises the same orientation and range controls.
        if (_demoSelection && !_loading && _clip != null && _shown >= 0)
        {
            _demoSelection = false;
            _portrait = true;
            ChooseSize(1);
            _start = _clip.FrameAt(_clip.Duration / 5);
            _end = _clip.FrameAt(_clip.Duration * 3 / 10);
            Seek(_end);
        }
        if (_previewFrames > 0 && _layoutPasses >= 3 && !_loading && (_clip == null || _shown == _cursor) && --_previewFrames == 0)
            CapturePreview();
        _update -= args.DeltaSeconds;
        if (_update <= 0)
        {
            _update = 0.2f;
            Refresh();
        }
        if (_clip == null || _released)
            return;
        if (_clock.IsRunning)
        {
            var next = _clip.FrameAt(_origin + (long) (_clock.Elapsed.TotalMilliseconds * _speeds[_speedIndex]));
            if (next >= _end)
                Seek(_end);
            else if (_cursor != next)
            {
                _cursor = next;
                UpdateTime();
            }
        }
        if (!_decoding && _cursor != _shown)
            Decode(_clip, _cursor);
    }

    private void Refresh()
    {
        if (_chat.GetChild(0) is VScrollBar scroll)
            scroll.Visible = scroll.Page < scroll.MaxValue;
        _status.Text = _owner.Status();
        _notice.Text = _owner.Exporting ? $"{_owner.Progress}%" : _armed ? L("check") : _owner.Notice;
        _notice.ToolTip = _notice.Text;
        _confirmRender.Disabled = _clip == null || _owner.Exporting;
        _confirmRender.Modulate = _confirmRender.Disabled ? Color.Gray : Color.White;
        _cancel.Disabled = !_armed && !_owner.Exporting;
        _cancel.Label.FontColorOverride = _cancel.Disabled ? Color.FromHex("#D9E7F7") : CMUReplayStyle.Text;
        _export.Text = _owner.Exporting ? $"{L("export")}   {_owner.Progress}%" : L("export");
        _manual.Text = L(_owner.Manual ? "stop" : "manual");
        _manual.Disabled = !_owner.InGame || _owner.Saving;
        _hud.Disabled = _height.Disabled = _enabled.Disabled = _owner.Manual;
        _save.Disabled = !_owner.HasFrames || _owner.Saving || _owner.Manual;
        _play.Disabled = _clip == null;
        _import.Disabled = _loading || _dialog || _owner.Saving;
        _refresh.Disabled = _loading || _dialog;
        _library.Disabled = _loading || _files.Length == 0;
        _delete.Disabled = _loading || _files.Length == 0;
        _export.Disabled = _clip == null || _owner.Exporting || _armed;
    }

    private async void Decode(CMUReplayClip clip, int index)
    {
        _decoding = true;
        try
        {
            using var image = await Task.Run(() =>
            {
                using var stream = new MemoryStream(clip.Frames[index].Data, false);
                return Image.Load<Rgba32>(stream);
            });
            if (_released || clip != _clip || !_clock.IsRunning && _cursor != index)
                return;
            if (_texture == null)
            {
                var parameters = TextureLoadParameters.Default;
                // Keep pixel art sharp when magnified, filter large HUD captures when shrinking.
                parameters.SampleParameters = new TextureSampleParameters
                {
                    Filter = image.Width > _crop.PixelWidth || image.Height > _crop.PixelHeight,
                };
                _texture = _clyde.LoadTextureFromImage(image, "cmu-replay-preview", parameters);
                _crop.Image = _texture;
            }
            else
                _texture.SetSubImage(Vector2i.Zero, image);
            _shown = index;
            _placeholder.Visible = false;
        }
        catch (Exception)
        {
            if (clip == _clip)
            {
                ClearPreview();
                _placeholder.Text = L("read-error");
            }
        }
        finally
        {
            _decoding = false;
        }
    }

    private void ClearPreview()
    {
        _revision++;
        _clock.Reset();
        _clip = null;
        _shown = -1;
        _start = _end = _cursor = 0;
        _time.Text = "0:00 / 0:00";
        _chat.Clear();
        _chatLines = 0;
        _armed = false;
        _crop.Clip = _timeline.Clip = null;
        _play.Text = L("play");
        _timeline.Current = _timeline.Start = _timeline.End = 0;
        _crop.Image = null;
        _texture?.Dispose();
        _texture = null;
        _placeholder.Visible = true;
        _placeholder.Text = L("select");
    }

    public void Release()
    {
        _released = true;
        ClearPreview();
    }
}
