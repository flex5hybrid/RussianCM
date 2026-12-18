using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.Maths;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CmuOrbitPlot
{
    private sealed class Vessel
    {
        public string Name = string.Empty;
        public string Id = string.Empty;
        public (string Name, string Id, int Width, float Scale) Key;
        public string Caption = string.Empty;
        public string Contact = string.Empty;
        public string Near = string.Empty;
        public string Far = string.Empty;
        public string Action = string.Empty;
        public float CaptionWidth;
        public float CardWidth;
        public UIBox2? Hull;
        public UIBox2? Label;
        public bool Behind;

        public void ClearHit()
        {
            Hull = Label = null;
        }
    }

    // Original side elevations. # = luminous armour, + = plating, - = dark hull,
    // o = windows, * = running lights, > = nozzle. Each run becomes one quad.
    private static readonly string[] Bush =
    [
        "                 *",
        "                 +       #",
        "            #####++      +",
        "             +ooo+##     +            *",
        "        ######+++####    ###      ######",
        "  ######+---++++++--##############+----+######",
        ">#+++++++-oo+-+-++o+-o-o-o-o-o-o-o+oooo+#####++",
        "  ++--###########################++++++------++###",
        "   +++----++----+---+--------+---+----+#######+++#",
        ">#+++++++-++####+---+########+---+####+#########",
        "  ######++--++-++###++++++++++###++--++",
        "       ++   +-+--++ ++++++++++  +--+",
        "            #####      *          +",
        "              +"
    ];

    private static readonly string[] Riptide =
    [
        "         *                        +",
        "         #                       #+",
        "    #####++####                 ##++",
        " >##++++++---+##        ################",
        "    +---+##--+##########++--+oooooo---++#####",
        "       +++--o+o-o-o-o-o-++--+++++++++--++########",
        ">#######++######################################++*",
        "   ++++------++----o-o-o-+---++++++------++####",
        "      +++###--++####+++++####+----++######",
        " >#####++----+###  *         +####+",
        "     #########                  +",
        "         +"
    ];

    private static readonly string[] Daybreak =
    [
        "           #                 *",
        "         ##++#               #",
        "        +oooo+#   #### #### #### ####",
        "   ######++++++#  #++# #++# #++# #++#  #####",
        ">#++---+#-----+####+-###+-###+-###+-####++++###",
        "    ++--+o-o-o+---+--+---+---+---+-----+ooo++##",
        ">#++---+#-----+#########################++++###",
        "   ######+++++#   #++# #++# #++# #++#  #####",
        "         ++       #### #### #### ####",
        "          *"
    ];

    private static readonly string[] Hunter =
    [
        "    ####",
        "      +###++",
        "         +###++         #",
        "     >#++-+++###++     #++",
        "         ##++--++#########+++",
        "          +#--+-+-++++++---o+##",
        "  >############++#######++######+++*",
        "          +#--+-+-++++++---o+##",
        "         ##++--++#########+++",
        "     >#++-+++###++     #++",
        "         +###++         #",
        "      +###++",
        "    ####"
    ];

    private static readonly string[] Transport =
    [
        "           *",
        "           +",
        "         ##+##",
        "    #####+--++###    #######",
        ">###+---+oooo+++#####++--++######",
        "  ++##+++---+--+-----++--++-oo++##",
        ">###+---+ooo++++################",
        "    #####++++###   +---++",
        "          +        #####"
    ];

    private DrawVertexUV2DColor[]? _hullVertices;
    private float _lastTrackTime;
    private float _flightAngle = RestingVesselAngle(1);

    // Keep both contacts outside the disc and their centres in the viewport even
    // at maximum magnification when orbital animation is disabled.
    internal static float RestingVesselAngle(float zoom) => 0.81f + 0.34f * (zoom - 1);

    private bool? VesselAt(Vector2 position)
    {
        // Landing markers are drawn on top of contacts, so they also own the click.
        if (OverLanding?.Invoke(position) == true)
            return null;
        if (Contains(_primary))
            return true;
        if (Contains(_secondary))
            return false;
        return null;

        bool Contains(Vessel ship)
        {
            if (ship.Name.Length == 0 || ship.Key.Name != ship.Name || ship.Key.Id != ship.Id)
                return false;
            if (ship.Label?.Contains(position) == true)
                return true;
            return ship.Hull?.Contains(position) == true && (!ship.Behind ||
                Vector2.DistanceSquared(position, PlotCenter) >= PlotRadius * PlotRadius);
        }
    }

    // Same projected circular orbit as lobby_orbit.swsl, in planet radii. Positive Z
    // passes in front of the planet. Keep the two orbital contacts half a turn apart.
    internal static Vector3 VesselTrack(float angle)
    {
        var x = 1.84f * MathF.Cos(angle);
        var depth = MathF.Sin(angle);
        var y = 0.51f * depth;
        return new Vector3(0.909f * x + 0.417f * y, -0.417f * x + 0.909f * y, depth);
    }

    private void DrawVessels(DrawingHandleScreen handle, Vector2 size, float radius, float reveal)
    {
        var hovered = Pointer is { } mouse ? VesselAt(mouse) : null;
        var step = Math.Clamp(_time - _lastTrackTime, 0f, 0.25f);
        _lastTrackTime = _time;
        _primary.ClearHit();
        _secondary.ClearHit();
        if (Width < 175 || Height < 155 || reveal <= 0)
            return;

        if (!Motion)
            _flightAngle = RestingVesselAngle(_zoom);
        else if (hovered == null && _grab == null)
            _flightAngle = (_flightAngle + step * 0.12f) % MathF.Tau;

        if (_primary.Name.Length > 0)
            DrawContact(handle, size, radius, reveal, _primary, _flightAngle, hovered == true);
        if (_secondary.Name.Length > 0)
            DrawContact(handle, size, radius, reveal, _secondary, _flightAngle + MathF.PI, hovered == false);
        if (hovered is { } gov)
            DrawContactCard(handle, size, gov ? _primary : _secondary);
    }

    private void DrawContact(DrawingHandleScreen handle, Vector2 size, float radius, float reveal,
        Vessel ship, float angle, bool hovered)
    {
        var track = VesselTrack(angle);
        var delta = new Vector2(track.X, track.Y) * radius;
        var origin = size / 2 + delta;
        var scale = UIScale;
        var cell = MathF.Max(1, scale * Math.Clamp(Width / 315f, 1f, 2.7f) * (0.93f + 0.12f * track.Z));
        var rows = ship.Id switch
        {
            "USSBush" or "USSBushRedux" => Bush,
            "Riptide" => Riptide,
            "Daybreak" => Daybreak,
            "CMUYautjaHunterShip" => Hunter,
            _ => Transport
        };
        ship.Behind = track.Z < 0;
        var maxWidth = 0;
        foreach (var row in rows)
            maxWidth = Math.Max(maxWidth, row.Length);
        var halfWidth = maxWidth * 0.5f;
        if (ship.Behind && delta.Length() + (halfWidth + 9) * cell < radius)
            return;

        var mirror = -1.673f * track.Z + 0.213f * MathF.Cos(angle) < 0;
        var brightness = Math.Clamp(reveal, 0, 1) * (ship.Behind && !hovered ? 0.76f : 1f);
        var flash = Motion && Strength > 0 ? MathF.Sin(_time * 14) : 0;
        var armour = Color.FromSrgb(Ink.TextBright.WithAlpha(brightness));
        var identification = ship == _secondary ? Ink.Caution : Ink.Accent;
        var plate = Color.FromSrgb((hovered ? Ink.Caution : identification).WithAlpha(brightness));
        var shadow = Color.FromSrgb(Ink.Surface1.WithAlpha(brightness));
        var window = Color.FromSrgb(Ink.Text.WithAlpha(brightness));
        var lamp = Color.FromSrgb(Ink.Caution.WithAlpha(brightness * (0.78f + flash * 0.21f)));
        var plume = Color.FromSrgb(Ink.Accent.WithAlpha(brightness * 0.4f));
        var buffer = _hullVertices ??= new DrawVertexUV2DColor[1152];
        var count = 0;
        for (var row = 0; row < rows.Length; row++)
        {
            var pixels = rows[row];
            var y = origin.Y + (row - rows.Length * 0.5f) * cell;
            for (var col = 0; col < pixels.Length;)
            {
                var start = col;
                var pixel = pixels[col++];
                while (col < pixels.Length && pixels[col] == pixel)
                    col++;
                if (pixel == ' ')
                    continue;

                if (pixel == '>')
                    Quad(start - 6 - flash * 1.5f, start, y, plume);
                var tint = pixel switch
                {
                    '#' or '>' => armour,
                    '+' => plate,
                    'o' => window,
                    '*' => lamp,
                    _ => shadow,
                };
                Quad(start, col, y, tint);
            }
        }

        void Quad(float start, float end, float top, Color tint)
        {
            var left = origin.X + (mirror ? halfWidth - end : start - halfWidth) * cell;
            var right = origin.X + (mirror ? halfWidth - start : end - halfWidth) * cell;
            var bottom = MathF.Round(top + cell);
            top = MathF.Round(top);
            if (ship.Behind)
            {
                // Clip each row at the planetary limb, including the exhaust and running lights.
                var dy = (top + bottom - size.Y) / 2;
                var chord = MathF.Sqrt(MathF.Max(0, radius * radius - dy * dy));
                if (chord > 0)
                {
                    if (delta.X < 0)
                        right = MathF.Min(right, size.X / 2 - chord);
                    else
                        left = MathF.Max(left, size.X / 2 + chord);
                }
            }
            left = MathF.Round(left);
            right = MathF.Round(right);
            if (left >= right || top >= bottom || count + 6 > buffer.Length)
                return;

            buffer[count++] = new(new Vector2(left, top), tint);
            buffer[count++] = new(new Vector2(left, bottom), tint);
            buffer[count++] = new(new Vector2(right, top), tint);
            buffer[count++] = new(new Vector2(right, top), tint);
            buffer[count++] = new(new Vector2(left, bottom), tint);
            buffer[count++] = new(new Vector2(right, bottom), tint);
        }

        if (count == 0)
            return;
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, Texture.White, buffer.AsSpan(0, count));

        var half = new Vector2(halfWidth * cell + 3 * scale, rows.Length * cell / 2 + 5 * scale);
        var bounds = new UIBox2(origin - half, origin + half);
        if (reveal > 0.5f)
            ship.Hull = new UIBox2(bounds.TopLeft / scale, bounds.BottomRight / scale);
        if (hovered)
            handle.DrawRect(bounds, Ink.Caution, false);
        var width = Math.Min((int) Width - 12, 258);
        if (ship.Key != (ship.Name, ship.Id, width, scale))
        {
            ship.Key = (ship.Name, ship.Id, width, scale);
            var name = ship.Name.ToUpperInvariant();
            var divider = name.IndexOf("  /  ", StringComparison.Ordinal);
            var call = divider < 0 ? name : name[(divider + 5)..];
            ship.Caption = LobbyCaption.Fit(call, _label, Math.Min(width - 18, 178), scale);
            ship.CaptionWidth = handle.GetDimensions(_label, ship.Caption, scale).X;
            ship.CardWidth = width * scale;
            ship.Contact = LobbyCaption.Fit(name, _label, width - 18, scale);
            // Number of authored map levels including the base map. No invented crew counts.
            var decks = ship.Id switch
            {
                "USSBushRedux" => 5,
                "USSBush" or "CMUYautjaHunterShip" => 3,
                "Daybreak" or "Riptide" => 1,
                _ => 0
            };
            var deckInfo = decks > 0 ? Loc.GetString("cmu-vessel-decks", ("count", decks)) : string.Empty;
            ship.Near = LobbyCaption.Fit(Loc.GetString("cmu-vessel-near") + deckInfo, _label, width - 18, scale);
            ship.Far = LobbyCaption.Fit(Loc.GetString("cmu-vessel-far") + deckInfo, _label, width - 18, scale);
            ship.Action = LobbyCaption.Fit(Loc.GetString("cmu-vessel-chart"), _label, width - 18, scale);
        }
        if (ship.Behind && delta.Length() < radius + 0.4f * half.X)
            return;
        if (origin.X < 0 || origin.X > size.X || origin.Y < 0 || origin.Y > size.Y)
            return;

        var line = _label.GetLineHeight(scale);
        var x = Math.Clamp(origin.X - ship.CaptionWidth / 2, 5 * scale, size.X - ship.CaptionWidth - 5 * scale);
        var yText = bounds.Bottom + 3 * scale;
        if (yText + line > size.Y - 38 * scale || ship.Behind && delta.Y < 0)
            yText = bounds.Top - line - 3 * scale;
        if (yText < 0 || yText + line > size.Y)
            return;
        var at = new Vector2(x, yText);
        var rect = new UIBox2(at - new Vector2(3 * scale, 2 * scale),
            at + new Vector2(ship.CaptionWidth + 3 * scale, line + 2 * scale));
        handle.DrawRect(rect, Ink.Void.WithAlpha(0.98f * brightness));
        handle.DrawString(_label, at, ship.Caption, scale, (hovered || ship == _secondary ? Ink.Caution : Ink.TextBright).WithAlpha(brightness));
        if (reveal > 0.5f)
            ship.Label = new UIBox2(rect.TopLeft / scale, rect.BottomRight / scale);
    }

    private void DrawContactCard(DrawingHandleScreen handle, Vector2 size, Vessel ship)
    {
        if (ship.Hull is not { } hull || ship.Label is not { } label)
            return;

        var scale = UIScale;
        var line = _label.GetLineHeight(scale) + 3 * scale;
        var height = line * 3 + 12 * scale;
        var x = Math.Clamp((hull.Left + hull.Right) * scale / 2 - ship.CardWidth / 2,
            4 * scale, size.X - ship.CardWidth - 4 * scale);
        var bottom = (MathF.Max(hull.Bottom, label.Bottom) + 6) * scale;
        var top = (MathF.Min(hull.Top, label.Top) - 6) * scale - height;
        var y = bottom + height + 4 * scale <= size.Y ? bottom : top;
        y = Math.Clamp(y, 4 * scale, size.Y - height - 4 * scale);
        var panel = new UIBox2(x, y, x + ship.CardWidth, y + height);
        handle.DrawRect(panel, Ink.Void.WithAlpha(0.98f));
        handle.DrawRect(panel, Ink.Caution, false);
        handle.DrawRect(new UIBox2(x, y, x + ship.CardWidth, y + line + 5 * scale), Ink.Caution);
        var at = new Vector2(x + 9 * scale, y + 4 * scale);
        handle.DrawString(_label, at, ship.Contact, scale, Ink.Void);
        at.Y += line + 4 * scale;
        handle.DrawString(_label, at, ship.Behind ? ship.Far : ship.Near, scale, Ink.TextBright);
        at.Y += line;
        handle.DrawString(_label, at, ship.Action, scale, Ink.Accent);
    }
}
