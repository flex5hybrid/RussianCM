using System.Numerics;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CmuOrbitPlot
{
    private string _systemId = string.Empty;
    private float _trackingHold;
    private readonly Vessel _primary = new();
    private readonly Vessel _secondary = new();
    private string _terrainName = string.Empty;
    private Vector4 _surface = new(0, 0, 0, 1);
    private CmuOrbitProfile _profile = CmuOrbitProfile.For("");
    private Vector4 _oldSurface;
    private CmuOrbitProfile _oldProfile;
    private readonly CmuOrbitAcquisition _acquisition = new();

    /// <summary>Uses the game map ID for the survey and the server's display name for the ship.</summary>
    public void SetSystem(string mapId, string shipName, string secondShipName = "",
        string? shipId = null, string? secondShipId = null)
    {
        static void UpdateShip(Vessel ship, string? id, string name)
        {
            if (ship.Id != (id ?? "") || ship.Name != name)
                ship.ClearHit();
            ship.Id = id ?? "";
            ship.Name = name.Trim();
        }

        UpdateShip(_primary, shipId, shipName);
        UpdateShip(_secondary, secondShipId, secondShipName);

        if (_systemId == mapId)
            return;

        var hadContact = _systemId.Length > 0 && !_acquisition.Active && _calibration <= 0;
        _oldSurface = _surface;
        _oldProfile = _profile;
        _primary.ClearHit();
        _secondary.ClearHit();
        Pointer = null;
        _flightAngle = 0.44f;
        _systemId = mapId;
        _profile = CmuOrbitProfile.For(mapId);
        ResetView();
        if (mapId.Length > 0 && Motion && Strength > 0)
            StartScan(hadContact);
        else if (mapId.Length == 0)
            StopOrbitAudio();

        // These profiles describe the map's predominant surface, not a live weather report.
        // Sources: CMU14/Maps/Planets prototypes, announcements and the associated level-zero
        // tile palettes. Sorokyne for example has ice and snow despite the jungle uniform.
        var kind = mapId switch
        {
            "Sheperds" or "CMULV624" or "LV624" or "StableGarrisonRedux" or "StableGarrisonReduxDistress" => 1,
            "SolarisRidge" or "AU747" or "BosenmoriBasho" or "hopesretreat" or "auKutjevo" or
                "stablegarrison" or "AUTrijentMap" or "banerjeescanal" => 2,
            "auShivas" or "au14sorokyne" => 3,
            "CMUVaradero" or "portneroid" => 4,
            "CMUCharonsCrucible" => 5,
            "hybrisaprospera" or "hybrisametro" or "hybrisanew" or "Flight" => 6,
            "CMULV376BarkersLament" or "auchances" or "cmufortmcneil" or "GixensCaverns" or "aufiorina" => 7,
            "aucorsat" => 8,
            _ => 0,
        };
        _terrainName = kind switch
        {
            1 => Loc.GetString("cmu-plot-forest"),
            2 => Loc.GetString("cmu-plot-desert"),
            3 => Loc.GetString("cmu-plot-ice"),
            4 => Loc.GetString("cmu-plot-coast"),
            5 => Loc.GetString("cmu-plot-lava"),
            6 => Loc.GetString("cmu-plot-city"),
            7 => Loc.GetString("cmu-plot-rock"),
            8 => Loc.GetString("cmu-plot-complex"),
            _ => string.Empty,
        };

        var seed = CmuOrbitProfile.Seed(mapId == "StableGarrisonReduxDistress" ? "StableGarrisonRedux" : mapId);

        var waterline = kind switch
        {
            1 => -0.25f,
            2 => -0.85f,
            3 => -0.55f,
            4 => 0.91f,
            7 => -0.32f,
            _ => 0f,
        };
        _surface = new Vector4(kind, (seed & 0xffff) * (MathF.Tau / 65536f), waterline,
            0.86f + (seed >> 16) * (0.56f / 65536f));
    }

    // The playable area spans a local sector, not a whole globe. Its corners must all
    // face the camera at reset. Map coordinates increase east and south.
    private static Vector2 SurveyAngles(Vector2 normalized)
    {
        var point = Vector2.Clamp(normalized, Vector2.Zero, Vector2.One) - new Vector2(0.5f);
        return new Vector2(point.X * 1.38f, point.Y * 1.12f - 0.25f);
    }

    internal static Vector2 SurveyOrientation(Vector2 normalized) => -SurveyAngles(normalized);

    /// <summary>Turn the selected surface point to the centre before resuming automatic rotation.</summary>
    public void AimAt(Vector2 normalized)
    {
        FinishScan();
        _grab = null;
        var orientation = SurveyOrientation(normalized);
        if (Motion && Strength > 0)
        {
            _aimStart = new Vector2(_longitude, _latitude);
            _aimChange = new Vector2(MathF.IEEERemainder(orientation.X - _longitude, MathF.Tau),
                MathF.IEEERemainder(orientation.Y - _latitude, MathF.Tau));
            _aimDuration = AimTime;
        }
        else
        {
            _longitude = orientation.X;
            _latitude = orientation.Y;
        }
        _trackingHold = 6f;
    }

    /// <summary>Project a surface point into logical coordinates local to this plot.</summary>
    public bool TryProject(Vector2 normalized, out Vector2 position)
        => TryProjectPoint(normalized, new Vector2(_longitude, _latitude), Size, PlotRadius, out position, _profile.Axis);

    internal static bool TryProjectPoint(Vector2 normalized, Vector2 orientation, Vector2 size,
        float radius, out Vector2 position, float axis = CmuOrbitProfile.DefaultAxis)
    {
        var angles = SurveyAngles(normalized);
        var longitude = angles.X + orientation.X;
        var x = MathF.Sin(longitude) * MathF.Cos(angles.Y);
        var y = MathF.Sin(angles.Y);
        var v = MathF.Cos(longitude) * MathF.Cos(angles.Y);
        var q = y * MathF.Cos(orientation.Y) + v * MathF.Sin(orientation.Y);
        var depth = v * MathF.Cos(orientation.Y) - y * MathF.Sin(orientation.Y);
        // Inverse of the axial tilt in lobby_orbit.swsl.
        var (sin, cos) = MathF.SinCos(axis);
        position = size / 2 + new Vector2(cos * x + sin * q, -sin * x + cos * q) * radius;
        return depth > 0 && position.X >= 0 && position.Y >= 0 && position.X < size.X && position.Y < size.Y;
    }
}
