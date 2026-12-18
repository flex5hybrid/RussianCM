using System.Numerics;
using Content.Client.CMU14.Interface;
using Content.Client.Stylesheets;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Log;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Lobby;

/// <summary>Interactive CRT scope. Contacts come from the public lobby snapshot.</summary>
public sealed partial class CmuOrbitPlot : Control
{
    private static readonly ProtoId<ShaderPrototype> PlotId = "CMULobbyOrbit";
    [Dependency] private IPrototypeManager _prototypes = default!;
    private ShaderInstance? _plot;
    private bool _fallback;
    private Font _font;
    private Font _title;
    private Font _label;
    private readonly string _standby = Loc.GetString("cmu-os-standby");
    private string _zoomText = string.Empty;
    private string _caption = string.Empty;
    private (string Map, int Width, float Scale, Font Face) _captionKey;
    private int _lastBearing = -1;
    private int _lastTilt;
    private string _bearing = string.Empty;
    private string _elevation = string.Empty;
    internal Font CodeFont => _font;
    internal Font SiteFont => _label;
    public string MapTitle { get; set; } = string.Empty;
    /// <summary>Logical coordinates for other overlays sharing this viewport.</summary>
    public Vector2 PlotCenter => Size / 2;
    public float PlotRadius => MathF.Min(Width * 0.274f, Height * 0.337f) * _zoom * _profile.Size;
    public event Action<Vector2>? SurfaceRequested;
    public event Action<bool>? VesselRequested;
    internal Vector2? Pointer { get; private set; }
    private bool? _pressedShip;

    private Vector2? _grab;
    private bool _dragged;
    private bool _pressedOnSurface;
    private float _longitude;
    private float _latitude = 0.25f;
    private float _zoom = 1f;
    private float _phase;
    private float _warmup;

    public bool Motion { get; set; }
    public float Strength { get; set; }

    public CmuOrbitPlot()
    {
        IoCManager.InjectDependencies(this);
        MouseFilter = MouseFilterMode.Stop;
        RectClipContent = true;
        var cache = IoCManager.Resolve<IResourceCache>();
        _font = CmuLobbyFonts.Code(cache, 10);
        _title = CmuLobbyFonts.Title(cache, 16);
        _label = CmuLobbyFonts.Strong(cache, 12);
        UpdateZoomText();
    }

    protected override void StylePropertiesChanged()
    {
        base.StylePropertiesChanged();
        _font = StylePropertyDefault("font", _font);
        _title = StylePropertyDefault("plot-title", _title);
        _label = StylePropertyDefault("plot-label", _label);
        _captionKey = default;
        _primary.Key = _secondary.Key = default;
    }

    public void ResetView()
    {
        FinishScan();
        _grab = null;
        _trackingHold = 0;
        _zoom = 1;
        UpdateZoomText();
        _latitude = 0.25f;
        _longitude = 0;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function == EngineKeyFunctions.UIRightClick && Motion && Strength > 0)
        {
            Calibrate();
            args.Handle();
            return;
        }
        if (args.Function == EngineKeyFunctions.UIClick && _calibration > 0)
        {
            FinishScan();
            args.Handle();
            return;
        }
        if (args.Function != EngineKeyFunctions.UIClick)
            return;

        _aimDuration = 0;
        FinishScan();
        _grab = args.PointerLocation.Position / UIScale;
        _dragged = false;
        _pressedOnSurface = IsOnSurface(_grab.Value);
        _pressedShip = VesselAt(_grab.Value - GlobalPosition);
        args.Handle();
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);
        if (args.Function != EngineKeyFunctions.UIClick || _grab is not { } start)
            return;

        var end = args.PointerLocation.Position / UIScale;
        _grab = null;
        args.Handle();
        if (_dragged || Vector2.DistanceSquared(start, end) > 16)
            return;
        if (_pressedShip is { } gov)
        {
            if ((gov ? _primary : _secondary).Name.Length > 0)
                VesselRequested?.Invoke(gov);
        }
        else if (_pressedOnSurface && IsOnSurface(end))
            SurfaceRequested?.Invoke(end - GlobalPosition);
    }

    private bool IsOnSurface(Vector2 position)
    {
        return VisibleInTree && Vector2.DistanceSquared(position - GlobalPosition, PlotCenter) <= PlotRadius * PlotRadius;
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        Pointer = args.RelativePosition;
        if (_grab is not { } last)
            return;

        var delta = args.GlobalPosition - last;
        if (!_dragged && delta.LengthSquared() <= 16)
            return;

        _dragged = true;
        _grab = args.GlobalPosition;
        _longitude += delta.X * 0.009f;
        _latitude += delta.Y * 0.008f;
    }

    protected override void MouseExited()
    {
        base.MouseExited();
        Pointer = null;
    }

    protected override void MouseWheel(GUIMouseWheelEventArgs args)
    {
        base.MouseWheel(args);
        FinishScan();
        if (_grab != null)
            _dragged = true;
        _zoom = Math.Clamp(_zoom + args.Delta.Y * 0.1f, 0.65f, 1.4f);
        UpdateZoomText();
        args.Handle();
    }

    private void UpdateZoomText()
    {
        _zoomText = Loc.GetString("cmu-plot-scale", ("zoom", _zoom.ToString("0.0")));
    }

    protected override void ControlFocusExited()
    {
        base.ControlFocusExited();
        _grab = null;
    }

    protected override void ExitedTree()
    {
        FinishScan();
        StopOrbitAudio();
        _plot?.Dispose();
        _plot = null;
        base.ExitedTree();
    }

    protected override void VisibilityChanged(bool newVisible)
    {
        base.VisibilityChanged(newVisible);
        if (!newVisible)
        {
            _grab = null;
            Pointer = null;
            FinishScan();
            StopOrbitAudio();
        }
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        UpdateOrbitAudio(args.DeltaSeconds);
        UpdateSignal(args.DeltaSeconds);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        var size = (Vector2) PixelSize;
        var testing = _calibration > 0;
        var radius = testing ? MathF.Min(size.X / 4.5f, size.Y / 3.5f) : PlotRadius * UIScale;
        if (radius < 1)
            return;

        var lost = _acquisition.Stage == CmuOrbitStage.Lost;
        var profile = lost ? _oldProfile : _profile;
        var signal = _acquisition.Shader(Strength);
        if (testing)
            signal.W = CalibrationTime - _calibration + 0.001f;
        var color = Color.InterpolateBetween(CrtTerminalPalette.Accent, CrtTerminalPalette.Text, 0.43f);
        var startup = Motion && Strength > 0 ? _warmup : 1f;
        if (!_fallback)
        {
            var previous = handle.GetShader();
            try
            {
                if (_plot == null && _prototypes.TryIndex<ShaderPrototype>(PlotId, out var shader))
                    _plot = shader.InstanceUnique();
                if (_plot != null)
                {
                    var tint = Color.FromSrgb(color);
                    _plot.SetParameter("aspect", size / (2 * radius));
                    _plot.SetParameter("spin", new Vector2(MathF.Cos(_longitude), MathF.Sin(_longitude)));
                    _plot.SetParameter("tilt", new Vector2(MathF.Cos(_latitude), MathF.Sin(_latitude)));
                    _plot.SetParameter("surface", lost ? _oldSurface : _surface);
                    _plot.SetParameter("climate", new Vector4(Motion ? _time : 0, profile.Axis,
                        Motion ? Strength : 0, profile.Light));
                    _plot.SetParameter("acquisition", signal);
                    _plot.SetParameter("pixel", 1f / radius);
                    _plot.SetParameter("strength", Strength);
                    _plot.SetParameter("warmup", startup);
                    _plot.SetParameter("sweep", Motion ? _phase * (4 / MathF.Tau) - 1.5f : -2f);
                    _plot.SetParameter("phosphor", new Vector3(tint.R, tint.G, tint.B));
                    handle.UseShader(_plot);
                    handle.DrawRect(new UIBox2(Vector2.Zero, size), Color.White);
                }
                else
                    _fallback = true;
            }
            catch (Exception e)
            {
                _fallback = true;
                IoCManager.Resolve<ILogManager>().GetSawmill("cmu.orbit").Warning($"Using the wireframe orbital plot: {e.Message}");
            }
            finally
            {
                handle.UseShader(previous);
            }
        }
        if (_fallback && signal.Z > 0)
            DrawWireframe(handle, size / 2, radius, color.WithAlpha(signal.Z));
        if (testing)
        {
            DrawCalibration(handle, size);
            return;
        }
        var contacts = startup > 0.78f ? _acquisition.Contacts : 0;
        if (startup > 0.78f && !lost)
            DrawReadouts(handle, size, color);
        if (_systemId.Length > 0)
            DrawSignal(handle, size, radius);
        DrawVessels(handle, size, radius, contacts);
    }

    private void DrawReadouts(DrawingHandleScreen handle, Vector2 size, Color color)
    {
        if (Width < 135 || Height < 100)
            return;

        var scale = UIScale;
        var pad = (Width < 300 ? 8 : 16) * scale;
        var line = _font.GetLineHeight(scale);
        var tall = Height > 210;
        var full = Width >= 420 && tall;
        var titleFont = Width >= 300 && tall ? _title : _label;
        var width = (int) (Width - (full ? 114 : 0) - 2 * pad / scale);
        if (_captionKey != (MapTitle, width, scale, titleFont))
        {
            _captionKey = (MapTitle, width, scale, titleFont);
            _caption = LobbyCaption.Fit(MapTitle.ToUpperInvariant(), titleFont, width, scale);
        }
        var titlePos = new Vector2(pad, pad);
        var dim = CrtTerminalPalette.Text;
        var shadow = CrtTerminalPalette.Void;
        // A magnified day side can fill the whole plot. Keep instrument ink clear
        // of the surface, even with a bright palette and the CRT filter disabled.
        void Readout(Font font, Vector2 at, string text, Color ink)
        {
            var margin = new Vector2(3, 1) * scale;
            handle.DrawRect(new UIBox2(at - margin, at + handle.GetDimensions(font, text, scale) + margin),
                shadow.WithAlpha(0.9f));
            handle.DrawString(font, at, text, scale, ink);
        }

        Readout(titleFont, titlePos, _caption, CrtTerminalPalette.TextBright);

        if (full && Height >= 310 && _terrainName.Length > 0)
        {
            var at = titlePos + new Vector2(0, titleFont.GetLineHeight(scale) + 3 * scale);
            Readout(_label, at, _terrainName, dim);
        }

        var right = size.X - pad;
        if (full)
        {
            // Projected view angles only. Do not invent server coordinates.
            var bearing = ((int) MathF.Round(_longitude * (180 / MathF.PI)) % 360 + 360) % 360;
            var tilt = (int) MathF.Round(MathF.Asin(MathF.Sin(_latitude)) * (180 / MathF.PI));
            if (bearing != _lastBearing || tilt != _lastTilt)
            {
                _lastBearing = bearing;
                _lastTilt = tilt;
                _bearing = $"AZ  {bearing:000}°";
                _elevation = $"EL  {tilt:+00;-00;00}°";
            }
            var heading = right - handle.GetDimensions(_font, _bearing, scale).X;
            var elevation = right - handle.GetDimensions(_font, _elevation, scale).X;
            Readout(_font, new Vector2(heading, pad), _bearing, dim);
            Readout(_font, new Vector2(elevation, pad + line), _elevation, dim);
        }

        if (_acquisition.Active && Width < 485)
            return;

        var bottom = size.Y - pad;
        var zoomAt = new Vector2(pad, bottom - line);
        Readout(_font, zoomAt, _zoomText, dim);
        if (Width < 270 || !tall)
            return;

        var y = bottom - line - 7 * scale;
        handle.DrawLine(new Vector2(pad, y), new Vector2(pad + 80 * scale, y), dim);
        for (var i = 0; i <= 8; i++)
        {
            var at = new Vector2(pad + i * 10 * scale, y);
            handle.DrawLine(at, at - new Vector2(0, (i % 4 == 0 ? 7 : 3) * scale), dim);
        }

        if (_acquisition.Active)
            return;
        var status = _systemId.Length == 0 ? _standby : _messages[0];
        var readout = new Vector2(right - handle.GetDimensions(_font, status, scale).X, bottom - line - 12 * scale);
        Readout(_font, readout, status, dim);
        var lit = Motion ? (int) (_phase * 40 / MathF.Tau) % 10 + 1 : 10;
        for (var i = 0; i < 10; i++)
        {
            var x = right - (10 - i) * 10 * scale;
            handle.DrawRect(new UIBox2(x, bottom - 7 * scale, x + 8 * scale, bottom), i < lit ? color : CrtTerminalPalette.Line);
        }
    }

    private void DrawWireframe(DrawingHandleScreen handle, Vector2 center, float radius, Color color)
    {
        handle.DrawCircle(center, radius, color, false);
        handle.DrawCircle(center, radius * 1.15f, CrtTerminalPalette.Line, false);
        for (var i = -4; i <= 4; i++)
        {
            var offset = i * 0.2f;
            var y = offset * radius;
            var span = MathF.Sqrt(1 - offset * offset) * radius;
            handle.DrawLine(center + new Vector2(-span, y), center + new Vector2(span, y), CrtTerminalPalette.Line);
            var fraction = MathF.Sin(i * 0.33f + _longitude);
            var last = center - new Vector2(0, radius);
            for (var step = 1; step <= 20; step++)
            {
                var a = step * MathF.PI / 20;
                var point = center + new Vector2(fraction * MathF.Sin(a), -MathF.Cos(a)) * radius;
                handle.DrawLine(last, point, CrtTerminalPalette.Line);
                last = point;
            }
        }
    }
}
