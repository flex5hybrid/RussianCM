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
    private readonly PanelContainer _lower;
    private readonly Button _vertical;
    private readonly Button _pixelButton;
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
    private CMUReplayAvc? _decoder;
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
    private int _layoutPasses;
    private readonly BoxContainer _side;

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

    public CMUReplayWindow(CMUReplayUIController owner, IClyde clyde)
    {
        _owner = owner;
        _clyde = clyde;
        MinSize = new Vector2(700, 432);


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
        _settings = Column(_root);
        _filesPanel = Row(_root);
        _filesPanel.VerticalExpand = true;
        _title.OnKeyBindDown += ev =>
        {
            if (ev.Function != EngineKeyFunctions.UIClick)
                return;
            if (_filesPanel.Visible)
                _settings.Visible = !_settings.Visible;
            else
                ShowLibrary(true);
            ev.Handle();
        };
        bar.GetChild(1).Visible = false;
        bar.AddChild(new Control { HorizontalExpand = true });
        _expand.ToolTip = L("expand");
        _expand.OnPressed += _ => ToggleWindowSize();
        _close.OnPressed += _ =>
        {
            if (_filesPanel.Visible)
                Close();
            else
                ShowLibrary(true);
        };
        bar.AddChild(_expand);
        bar.AddChild(_close);

        _filesPanel.AddChild(_listPanel);
        var scroll = new ScrollContainer { HScrollEnabled = false };
        _listPanel.AddChild(scroll);
        _entries = Column(scroll);
        var details = new PanelContainer
        {
            HorizontalExpand = true,
            RectClipContent = true,
            PanelOverride = new CMUReplayStyle(CMUReplayStyle.Panel, 10),
        };
        _filesPanel.AddChild(details);
        _info = Column(details);
        _info.AddChild(_name);
        _info.AddChild(_metadata);
        _info.AddChild(new Control { VerticalExpand = true });
        _info.AddChild(_validation);
        var choices = Row(_info);
        _openFolder = Add(choices, L("folder"), OpenFolder);
        choices.AddChild(new Control { HorizontalExpand = true });
        _launch = Add(choices, L("play"), PlaySelection);
        _launch.Disabled = true;

        var library = Row(_settings);
        _import = Add(library, L("import"), Import);
        _import.ToolTip = L("import-help");
        _refresh = Add(library, L("refresh"), () => Reload());
        _delete = Add(library, L("delete"), Delete);
        library.AddChild(_status);
        var capture = Row(_settings);
        _enabled = new CheckBox { Text = L("buffer"), Pressed = owner.Enabled };
        _enabled.OnToggled += args => owner.SetEnabled(args.Pressed);
        capture.AddChild(_enabled);
        _hud = new CheckBox { Text = "HUD", Pressed = owner.Hud, ToolTip = L("privacy") };
        _hud.OnToggled += args => owner.SetHud(args.Pressed);
        capture.AddChild(_hud);
        _height = Select(capture, CMUReplayUIController.Heights, owner.Height, "p", owner.SetHeight);
        _height.ToolTip = L("native-hint");
        Select(capture, CMUReplayUIController.Rates, owner.Fps, " FPS", owner.SetRate);
        var actions = Row(_settings);
        _manual = Add(actions, L("manual"), owner.ToggleManual);
        _duration = Select(actions, new[] { 15, 30, 60, 120, 300 }, 300, " s", _ => { });
        _save = Add(actions, L("save"), () => owner.SaveBuffer(_duration.SelectedId));
        Add(actions, L("mark-live"), owner.Mark);
        Add(actions, L("settings-close"), () => _settings.Visible = false);
        _settings.AddChild(new Label { Text = L("privacy"), ClipText = true, FontColorOverride = Color.LightGray });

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
        Add(_tools, "+1", () => Seek(_cursor + 1));
        Add(_tools, L("mark"), ToggleMarker);
        Add(_tools, L("next-mark"), NextMarker);
        Add(_tools, L("save-cut"), () =>
        {
            if (_clip != null && _source != null)
            {
                _owner.Save(_clip, imported: _source, start: _start, end: _end, edit: true);
            }
        });
        _pixelButton = Add(_tools, "1:1", () => _crop.ActualPixels = !_crop.ActualPixels);
        _pixelButton.OnPressed += _ => _pixelButton.StyleBoxOverride =
            new CMUReplayStyle(_crop.ActualPixels ? CMUReplayStyle.Selected : CMUReplayStyle.Button);
        _pixelButton.ToolTip = L("pixels");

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

        _export = Add(_side, L("export"), () => BeginExport(false));
        _vertical = Add(_side, L("vertical"), () => BeginExport(true));
        _cancel = Add(_side, L("cancel"), () =>
        {
            _owner.CancelExport();
            SetEditing(false);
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

        _lower = new PanelContainer { PanelOverride = new CMUReplayStyle(CMUReplayStyle.Panel, 3) };
        _root.AddChild(_lower);
        _playback = Column(_lower);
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
        _play = Add(_transport, L("play"), Play);
        _play.StyleBoxOverride = Primary();
        _confirmRender = Add(_transport, L("confirm-video"), Render);
        _confirmRender.StyleBoxOverride = Primary();
        ShowLibrary(true);
        SetEditing(false);
        Reload();
    }

    private void BeginExport(bool portrait)
    {
        if (_clip == null || _owner.Exporting)
            return;
        Seek(_cursor);
        _portrait = portrait;
        ChooseSize(_preset < 0 ? 1 : _preset);
        SetEditing(true);
    }

    private void SetEditing(bool value)
    {
        _armed = _crop.Editing = _timeline.Editing = value;
        _vertical.Visible = _play.Visible = !value;
        _cancel.Visible = _presets.Visible = _customRow.Visible = _confirmRender.Visible = value;
        if (!value && _clip != null)
        {
            _start = 0;
            _end = _clip.Frames.Length - 1;
            UpdateTime();
        }
        ApplyLayout(Size.X > 0 && Size.Y > 0 ? Size : SetSize);
        Refresh();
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
            _notice.Text = L("invalid-size");
            return;
        }
        Seek(_cursor);
        _owner.Render(_clip, _start, _end, _crop.OutputWidth, _crop.OutputHeight);
        Refresh();
    }

    private void ChangeSpeed(int by)
    {
        _speedIndex = Math.Clamp(_speedIndex + by, 0, _speeds.Length - 1);
        _speed.Text = $"x{_speeds[_speedIndex]:0.##}";
        if (_clock.IsRunning && _clip != null)
        {
            _origin = _clip.Frames[_cursor].At;
            StartAudio();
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

    private async void Import()
    {
        if (_dialog || _owner.Saving || _loading)
            return;
        _dialog = true;
        try
        {
            var dialogs = IoCManager.Resolve<IFileDialogManager>();
            var filter = new FileDialogFilters(new FileDialogFilters.Group("zip", "mkv", "part"));
            using var stream = await dialogs.OpenFile(filter, FileAccess.Read);
            if (stream == null || _released)
                return;
            var archive = await Task.Run(() => CMUReplayArchive.Read(stream));
            if (!_released)
                _owner.Save(archive.Clip, imported: archive);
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
        if (_selected is not { } name || _loading)
            return;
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
        StartAudio();
        _clock.Restart();
        _play.Text = L("pause");
    }

    private void Seek(int index)
    {
        if (_clip == null)
            return;
        _audioSource?.Pause();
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
        _time.ToolTip = $"{_clip.Width} × {_clip.Height}  {_clip.Codec}    #{_cursor + 1}   {frame.At / 1000d:0.000} s   [{_start + 1} – {_end + 1}]";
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

        UpdatePreview();
        _update -= args.DeltaSeconds;
        if (_update <= 0)
        {
            _update = 0.2f;
            Refresh();
        }
        if (_clip == null || _released || _filesPanel.Visible)
            return;
        if (_clock.IsRunning)
        {
            SyncAudio();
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
        _notice.Text = _owner.Exporting ? $"{_owner.Progress}%" : _owner.Notice;
        if (_armed && string.IsNullOrEmpty(_notice.Text))
            _notice.Text = L("check");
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
        _delete.Disabled = _loading || _selected == null;
        _export.Disabled = _vertical.Disabled = _clip == null || _owner.Exporting || _armed;
        var disabled = _loading || _clip == null;
        if (_launch.Disabled != disabled)
        {
            _launch.Disabled = disabled;
            _launch.StyleBoxOverride = disabled ? new CMUReplayStyle(CMUReplayStyle.Button) : Primary();
        }
    }

    private async void Decode(CMUReplayClip clip, int index)
    {
        _decoding = true;
        try
        {
            var decoder = clip.Avc ? _decoder ??= new CMUReplayAvc(clip.Width, clip.Height) : null;
            using var image = await Task.Run(() =>
            {
                if (decoder != null)
                    return decoder.Decode(clip, index);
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
                _validation.Text = L("read-error");
                ShowLibrary(true);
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
        DisposeAudio();
        _audioUnavailable = false;
        _clock.Reset();
        _clip = null;
        _decoder = null;
        _source = null;
        _metadata.ToolTip = null;
        _shown = -1;
        _start = _end = _cursor = 0;
        _time.Text = "0:00 / 0:00";
        _chat.Clear();
        _chatLines = 0;
        _crop.ActualPixels = false;
        _pixelButton.StyleBoxOverride = new CMUReplayStyle(CMUReplayStyle.Button);
        _crop.Clip = _timeline.Clip = null;
        _play.Text = L("play");
        _speedIndex = 2;
        _speed.Text = "x1";
        _timeline.Current = _timeline.Start = _timeline.End = 0;
        _crop.Image = null;
        _texture?.Dispose();
        _texture = null;
        _placeholder.Visible = true;
        _placeholder.Text = L("select");
        if (!_released && _armed)
            SetEditing(false);
    }

    public void Release()
    {
        _released = true;
        ClearPreview();
    }
}
