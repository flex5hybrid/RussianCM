using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.CMU14.Replay;

internal sealed partial class CMUReplayWindow
{
    private readonly PanelContainer _listPanel = new()
    {
        PanelOverride = new CMUReplayStyle(CMUReplayStyle.Panel, 10),
        RectClipContent = true,
    };
    private readonly BoxContainer _entries;
    private readonly BoxContainer _info;
    private readonly BoxContainer _settings;
    private readonly Label _name = new() { ClipText = true, FontColorOverride = CMUReplayStyle.Text };
    private readonly Label _metadata = new() { ClipText = true, FontColorOverride = Color.FromHex("#BECEE4") };
    private readonly Label _validation = new() { ClipText = true, FontColorOverride = Color.FromHex("#BECEE4") };
    private readonly Button _openFolder;
    private readonly Button _launch;
    private static readonly Stylesheet FileStyle = new(new StyleRule[]
    {
        StylesheetHelpers.Element<Label>().Prop(Label.StylePropertyAlignMode, Label.AlignMode.Left),
    });
    private readonly List<Button> _rows = new();
    private string? _selected;
    private CMUReplayArchive? _source;
    private static CMUReplayStyle Primary() => new(Color.FromHex("#228BDB"), 5, Color.FromHex("#105BCB"));

    private void ShowLibrary(bool visible)
    {
        _filesPanel.Visible = visible;
        _settings.Visible = false;
        _body.Visible = _lower.Visible = !visible;
        Title = L(visible ? "title" : "viewer");
        _title.ToolTip = L(visible ? "manage" : "library");
        _close.ToolTip = visible ? null : L("library");
        _audioSource?.Pause();
        _clock.Reset();
        if (visible && _armed)
            SetEditing(false);
        _play.Text = L("play");
        _layoutPasses = 0;
        _restore = InitialSize(UserInterfaceManager.RootControl.Size);
        if (!_expand.Maximized)
            SetSize = _restore;
        ApplyLayout(SetSize);
        Refresh();
    }

    private void PlaySelection()
    {
        if (_clip == null || _loading)
            return;
        ShowLibrary(false);
        Seek(0);
        Play();
    }

    internal void Reload(string? select = null)
    {
        if (_released)
            return;
        if (!_filesPanel.Visible)
            ShowLibrary(true);
        ClearPreview();
        _selected = null;
        _entries.RemoveAllChildren();
        _rows.Clear();
        _name.Text = L("choose");
        _metadata.Text = _validation.Text = "";
        _confirm = null;
        _delete.Text = L("delete");
        _files = Array.Empty<string>();
        try
        {
            var dir = CMUReplayUIController.Directory;
            _owner.Storage.CreateDir(dir);
            _files = _owner.Storage.DirectoryEntries(dir)
                .Where(name => (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase)) && !_owner.Storage.IsDir(dir / name))
                .OrderByDescending(name => name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var file in _files)
            {
                var button = Add(_entries, file[..^4], () => SelectFile(file));
                button.ClipText = true;
                button.TextAlign = Label.AlignMode.Left;
                button.Label.Stylesheet = FileStyle;
                button.ToolTip = file;
                _rows.Add(button);
            }
            if (_files.Length == 0)
                _metadata.Text = L("select");
            StyleRows();
            if (select != null && _files.Contains(select))
                SelectFile(select);
        }
        catch (Exception)
        {
            _validation.Text = L("read-error");
        }
        Refresh();
    }

    private void SelectFile(string name)
    {
        if (_selected == name && _clip != null)
            return;
        ClearPreview();
        _selected = name;
        _confirm = null;
        _delete.Text = L("delete");
        _name.Text = name[..^4];
        _metadata.Text = "";
        _validation.Text = L("loading");
        StyleRows();
        if (!_loading)
            LoadSelected();
        Refresh();
    }

    // Only one file read can be in flight. If the selection changed, skip straight to the latest one.
    private async void LoadSelected()
    {
        var storage = _owner.Storage;
        _loading = true;
        while (_selected is { } name && !_released)
        {
            var revision = _revision;
            try
            {
                var (source, bytes) = await Task.Run(() =>
                {
                    using var file = storage.Open(CMUReplayUIController.Directory / name, FileMode.Open,
                        FileAccess.Read, FileShare.Read);
                    var archive = CMUReplayArchive.Read(file, name);
                    return (archive, file.Length);
                });
                if (revision != _revision)
                    continue;
                _source = source;
                _clip = source.Clip;
                _end = _clip.Frames.Length - 1;
                _crop.Clip = _timeline.Clip = _clip;
                _timeline.End = _end;
                if (_clip.Chat.Length == 0)
                    _chat.AddText(L("no-chat"));
                Seek(0);
                var recorded = source.RecordedUtc?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "—";
                var size = (bytes / 1048576d).ToString("0.0");
                var build = string.IsNullOrEmpty(source.Build) ? "—" : source.Build;
                _metadata.Text = string.Join("\n", new[]
                {
                    Loc.GetString("cmu-replay-file", ("name", name)),
                    Loc.GetString("cmu-replay-size", ("size", size)),
                    Loc.GetString("cmu-replay-recorded", ("date", recorded)),
                    Loc.GetString("cmu-replay-length", ("time", Time(_clip.Duration))),
                    Loc.GetString("cmu-replay-build", ("build", build)),
                    $"RuCM Replay · {_clip.Width} × {_clip.Height} · {_clip.Codec} · {L(_clip.Audio.Length > 0 ? "audio" : "silent")}",
                });
                _metadata.ToolTip = _metadata.Text;
                _validation.Text = L("valid");
            }
            catch (Exception e)
            {
                if (revision != _revision)
                    continue;
                _owner.Log.Warning($"Replay read failed: {e.Message}");
                ClearPreview();
                _validation.Text = L("read-error");
            }
            break;
        }
        _loading = false;
        if (!_released)
            Refresh();
    }

    private void LayoutLibrary(float scale, Vector2 size, Font regular, Font heading)
    {
        int Px(float n) => (int) MathF.Round(n * scale);
        _filesPanel.SeparationOverride = Px(8);
        _listPanel.SetWidth = MathF.Round((size.X - Px(24)) * (300f / 836));
        _entries.Margin = new Thickness(Px(3));
        _entries.SeparationOverride = Px(2);
        _info.Margin = new Thickness(Px(14));
        _info.SeparationOverride = Px(10);
        _name.FontOverride = heading;
        _metadata.FontOverride = _validation.FontOverride = regular;
        _openFolder.MinHeight = _launch.MinHeight = Px(34);
        _openFolder.Label.FontOverride = _launch.Label.FontOverride = regular;
        _openFolder.MinWidth = Px(210);
        _launch.SetWidth = Px(158);
        StyleRows();
    }

    private void StyleRows()
    {
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            row.Label.FontOverride = _metadata.FontOverride;
            row.MinHeight = _launch.MinHeight + 2;
            row.StyleBoxOverride = new CMUReplayStyle(
                _files[i] == _selected ? CMUReplayStyle.Selected : Color.FromHex("#20304A"), 5)
            {
                ContentMarginLeftOverride = _launch.MinHeight * 0.26f,
                ContentMarginRightOverride = 5,
            };
        }
    }
}
