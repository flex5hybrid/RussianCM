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
using Robust.Shared.Utility;
using SixLabors.ImageSharp.PixelFormats;
using Image = SixLabors.ImageSharp.Image;

namespace Content.Client.CMU14.Replay;

internal sealed class CMUReplayWindow : DefaultWindow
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
    private readonly CMUReplayCropOverlay _crop = new();
    private readonly OutputPanel _chat = new() { VerticalExpand = true, HorizontalExpand = true };
    private readonly LineEdit _wide = new() { Text = "1000", HorizontalExpand = true };
    private readonly LineEdit _tall = new() { Text = "1000", HorizontalExpand = true };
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
    private static readonly Color Accent = Color.FromHex("#BE670D");
    private static readonly Color Graphite = Color.FromHex("#444446");
    private readonly TextureRect _screen = new()
    {
        CanShrink = true,
        Stretch = TextureRect.StretchMode.KeepAspectCentered,
        VerticalExpand = true,
        HorizontalExpand = true,
    };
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
    internal void RequestPreview()
    {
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

    public CMUReplayWindow(CMUReplayUIController owner, IClyde clyde)
    {
        _owner = owner;
        _clyde = clyde;
        Title = L("viewer");
        MinSize = new Vector2(716, 448);
        var available = UserInterfaceManager.RootControl.Size;
        SetSize = new Vector2(Math.Clamp(available.X - 46, 716, 1250), Math.Clamp(available.Y - 48, 448, 740));
        if (GetChild(0) is PanelContainer outer)
            outer.PanelOverride = Flat(Color.FromHex("#141415"));
        if (GetChild(1) is BoxContainer shell && shell.GetChild(0) is PanelContainer header)
        {
            header.PanelOverride = Flat(Color.FromHex("#242425"));
            if (header.GetChild(0).GetChild(0) is Label title)
            {
                title.FontColorOverride = Color.FromHex("#D99C30");
                title.FontOverride = IoCManager.Resolve<IResourceCache>()
                    .GetFont("/Fonts/RobotoMono/RobotoMono-Bold.ttf", 13);
            }
        }

        var root = Column(Contents);
        var library = Row(root);
        _library.Filterable = true;
        library.AddChild(_library);
        _library.OnItemSelected += item =>
        {
            _library.SelectId(item.Id);
            LoadSelected();
        };
        _import = Add(library, L("import"), Import);
        _import.ToolTip = L("import-help");
        _refresh = Add(library, L("refresh"), () => Reload());
        _refresh.ToolTip = L("refresh");
        _delete = Add(library, L("delete"), Delete);
        Add(library, L("folder"), OpenFolder);
        var settings = Column(root);
        settings.Visible = false;
        Add(library, L("settings"), () => settings.Visible = !settings.Visible);
        var capture = Row(settings);
        _enabled = new CheckBox { Text = L("buffer"), Pressed = owner.Enabled };
        _enabled.OnToggled += args => owner.SetEnabled(args.Pressed);
        capture.AddChild(_enabled);
        _hud = new CheckBox { Text = "HUD", Pressed = owner.Hud, ToolTip = L("privacy") };
        _hud.OnToggled += args => owner.SetHud(args.Pressed);
        capture.AddChild(_hud);
        _height = Select(capture, CMUReplayUIController.Heights, owner.Height, "p", owner.SetHeight);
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

        var body = Row(root);
        body.VerticalExpand = true;
        var preview = new PanelContainer
        {
            PanelOverride = Flat(Color.Black),
            HorizontalExpand = true,
            VerticalExpand = true,
            MinHeight = 96,
        };
        body.AddChild(preview);
        preview.AddChild(_screen);
        preview.AddChild(_crop);
        preview.AddChild(_placeholder);

        var side = _side = Column(body);
        side.MinWidth = Math.Clamp(available.X * 0.28f, 280, 360);
        var chatPanel = new PanelContainer { PanelOverride = Flat(Color.FromHex("#212123")), VerticalExpand = true };
        side.AddChild(chatPanel);
        var chatBody = Column(chatPanel);
        chatBody.Margin = new Thickness(9);
        chatBody.AddChild(new Label { Text = L("chat"), FontOverride = _buttonFont, FontColorOverride = Color.White });
        chatBody.AddChild(_chat);
        _export = Add(side, L("export"), () =>
        {
            _armed = true;
            _notice.Text = L("check");
            Refresh();
        });
        _cancel = Add(side, L("cancel"), () =>
        {
            _armed = false;
            _owner.CancelExport();
            Refresh();
        });
        var sizes = Row(side);
        for (var i = 0; i < _heights.Length; i++)
        {
            var id = i;
            var button = Add(sizes, i == 3 ? "4K" : _heights[i] + "p", () => ChooseSize(id));
            button.HorizontalExpand = true;
            _sizes.Add(button);
        }
        var custom = Row(side);
        _custom = Add(custom, L("custom"), () => ChooseSize(-1));
        custom.AddChild(_wide);
        custom.AddChild(new Label { Text = "×", VerticalAlignment = VAlignment.Center });
        custom.AddChild(_tall);
        _wide.OnTextChanged += _ => ChooseSize(-1);
        _tall.OnTextChanged += _ => ChooseSize(-1);
        ChooseSize(1);

        var lower = new PanelContainer { PanelOverride = Flat(Color.FromHex("#212123")) };
        root.AddChild(lower);
        var playback = Column(lower);
        playback.Margin = new Thickness(9, 3, 9, 8);
        var timeline = Row(playback);
        _time.HorizontalExpand = false;
        _time.FontOverride = _buttonFont;
        _time.MinWidth = 112;
        _time.VerticalAlignment = VAlignment.Center;
        timeline.AddChild(_time);
        timeline.AddChild(_timeline);
        _timeline.Seek = Seek;
        _timeline.SelectRange = (first, last) => { _start = first; _end = last; };
        var transport = Row(playback);
        Add(transport, "−", () => ChangeSpeed(-1)).MinWidth = 42;
        Add(transport, "+", () => ChangeSpeed(1)).MinWidth = 42;
        _speed = Add(transport, "×1", () => ChangeSpeed(2 - _speedIndex));
        _speed.MinWidth = 60;
        Add(transport, "−1", () => Seek(_cursor - 1));
        _play = Add(transport, L("play"), Play);
        Add(transport, "+1", () => Seek(_cursor + 1));
        Add(transport, "◆", ToggleMarker).ToolTip = L("mark");
        Add(transport, "◆›", NextMarker).ToolTip = L("next-mark");
        _notice.HorizontalExpand = true;
        transport.AddChild(_notice);
        _confirmRender = Add(transport, L("confirm-video"), Render);
        _confirmRender.MinWidth = 130;
        _confirmRender.StyleBoxOverride = Flat(Accent);
        Reload();
        Refresh();
    }

    private static StyleBoxFlat Flat(Color color) => new()
    {
        BackgroundColor = color,
        ContentMarginLeftOverride = 5,
        ContentMarginRightOverride = 5,
        ContentMarginTopOverride = 2,
        ContentMarginBottomOverride = 2,
    };

    private static BoxContainer Column(Control parent)
    {
        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 7 };
        parent.AddChild(box);
        return box;
    }

    private void ChooseSize(int index)
    {
        for (var i = 0; i < _sizes.Count; i++)
            _sizes[i].StyleBoxOverride = Flat(i == index ? Accent : Graphite);
        _custom.StyleBoxOverride = Flat(index < 0 ? Accent : Graphite);
        if (index >= 0)
        {
            _crop.OutputHeight = _heights[index];
            _crop.OutputWidth = _heights[index] * 16 / 9;
        }
        else
        {
            int.TryParse(_wide.Text, out _crop.OutputWidth);
            int.TryParse(_tall.Text, out _crop.OutputHeight);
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
        _speed.Text = $"×{_speeds[_speedIndex]:0.##}";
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
            StyleBoxOverride = Flat(Graphite),
            ModulateSelfOverride = Color.White,
        };
        button.Label.FontOverride = _buttonFont;
        button.Label.FontColorOverride = Color.White;
        button.OnMouseEntered += _ => button.Modulate = Color.FromHex("#E2E2E2");
        button.OnMouseExited += _ => button.Modulate = Color.White;
        button.OnPressed += _ => action();
        row.AddChild(button);
        return button;
    }

    private static OptionButton Select(Control row, int[] choices, int current, string unit, Action<int> set)
    {
        var options = new OptionButton();
        foreach (var choice in choices)
            options.AddItem(choice + unit, choice);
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
                _loading = false;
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
        _time.ToolTip = $"#{_cursor + 1}   {frame.At / 1000d:0.000} s   [{_start + 1} – {_end + 1}]";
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
            message.AddText(line.Text);
            _chat.AddMessage(message, line.Emote ? Color.LightGray : Color.FromHex("#E7B38F"));
        }
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        // Startup commands can open the viewer before the window root has a measured size.
        if (_layoutPasses < 3 && Parent is { Width: > 0, Height: > 0 } parent)
        {
            if (_layoutPasses++ == 0)
            {
                SetSize = new Vector2(Math.Clamp(parent.Width - 46, 716, 1250),
                    Math.Clamp(parent.Height - 48, 448, 740));
                _side.MinWidth = Math.Clamp(parent.Width * 0.28f, 280, 360);
            }
            RecenterWindow(new Vector2(0.5f, 0.5f));
        }

        if (_previewFrames > 0 && _layoutPasses >= 3 && !_loading && (_clip == null || _shown >= 0) && --_previewFrames == 0)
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
        _status.Text = _owner.Status();
        _notice.Text = _owner.Exporting ? $"{_owner.Progress}%" : _armed ? L("check") : _owner.Notice;
        _notice.ToolTip = _notice.Text;
        _confirmRender.Disabled = _clip == null || _owner.Exporting;
        _confirmRender.Modulate = _confirmRender.Disabled ? Color.Gray : Color.White;
        _cancel.Disabled = !_armed && !_owner.Exporting;
        _cancel.Label.FontColorOverride = _cancel.Disabled ? Color.LightGray : Color.White;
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
                using var stream = new MemoryStream(clip.Frames[index].Jpeg, false);
                return Image.Load<Rgba32>(stream);
            });
            if (_released || clip != _clip || !_clock.IsRunning && _cursor != index)
                return;
            if (_texture == null)
            {
                _texture = _clyde.LoadTextureFromImage(image, "cmu-replay-preview");
                _screen.Texture = _texture;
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
        _screen.Texture = null;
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
