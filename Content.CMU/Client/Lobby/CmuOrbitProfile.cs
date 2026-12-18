using System.Numerics;

namespace Content.Client.CMU14.Lobby;

/// <summary>Illustrative display parameters, not measurements of a physical atmosphere.</summary>
internal readonly record struct CmuOrbitProfile(float Axis, float Spin, float Light, float Size)
{
    public const float DefaultAxis = 0.28f;

    public static CmuOrbitProfile For(string id)
    {
        // Separate operations in the same system share the orientation of its primary.
        var key = id switch
        {
            "hybrisaprospera" or "hybrisametro" or "hybrisanew" => "LV-759",
            "StableGarrisonReduxDistress" or "stablegarrison" => "StableGarrisonRedux",
            "CMULV624" => "LV624",
            _ => id,
        };
        // Screen rotation is a presentation rate. The tidally locked Ascanius holds its day side.
        return key switch
        {
            "hopesretreat" => new(0.06f, 0, -0.98f, 1.02f),
            "aucorsat" => new(-0.16f, 0.028f, 0.65f, 0.95f),
            "LV-759" => new(0.21f, 0.049f, -0.65f, 1.04f),
            "CMUCharonsCrucible" => new(-0.36f, 0.066f, 0.91f, 0.99f),
            "auShivas" => new(0.47f, -0.032f, 0.72f, 1.03f),
            "au14sorokyne" => new(-0.19f, 0.046f, -0.54f, 0.96f),
            "CMUVaradero" => new(-0.23f, 0.077f, 0.62f, 1.06f),
            "SolarisRidge" => new(0.13f, 0.055f, -1, 1.05f),
            "Sheperds" => new(0.32f, 0.059f, -0.85f, 1.02f),
            "" => new(DefaultAxis, 0, -0.8f, 1),
            _ => FromId(key),
        };
    }

    public static uint Seed(string id)
    {
        uint seed = 2166136261;
        foreach (var character in id)
            seed = unchecked((seed ^ character) * 16777619u);
        return seed;
    }

    private static CmuOrbitProfile FromId(string id)
    {
        var hash = Seed(id);
        return new CmuOrbitProfile(
            ((hash & 255) - 127f) * 0.0033f,
            0.034f + ((hash >> 8) & 255) * 0.00016f,
            (hash & 65536) == 0 ? -0.74f : 0.74f,
            0.94f + (hash >> 24) * 0.00045f);
    }
}

internal enum CmuOrbitStage : byte
{
    Idle,
    Lost,
    Search,
    Sweep,
    Lock,
}

/// <summary>A single interruptible acquisition. No scheduled callbacks can outlive a map change.</summary>
internal sealed class CmuOrbitAcquisition
{
    private const float Drop = 0.34f;
    private const float Search = 0.84f;
    private const float Sweep = 1.58f;
    private const float Lock = 0.72f;
    private float _elapsed;
    public CmuOrbitStage Stage { get; private set; }
    public bool Active => Stage != CmuOrbitStage.Idle;
    public float Progress => Stage switch
    {
        CmuOrbitStage.Lost => _elapsed / Drop,
        CmuOrbitStage.Search => _elapsed / Search,
        CmuOrbitStage.Sweep => _elapsed / Sweep,
        CmuOrbitStage.Lock => _elapsed / Lock,
        _ => 1,
    };
    public float Contacts => Stage switch
    {
        CmuOrbitStage.Idle => 1,
        CmuOrbitStage.Lock => Math.Min(1, Progress * 2.8f),
        _ => 0,
    };

    public Vector4 Shader(float strength)
    {
        var t = Progress;
        return Stage switch
        {
            CmuOrbitStage.Lost => new(1, (0.52f + 0.42f * t) * strength, (1 - t) * (1 - t), 0),
            CmuOrbitStage.Search => new(0, 0.3f * (1 - t) * strength, 0, 0),
            CmuOrbitStage.Sweep => new(t, 0.045f * (1 - t) * strength, 1, 0),
            _ => new(1, 0, 1, 0),
        };
    }

    public void Begin(bool previousContact)
    {
        _elapsed = 0;
        Stage = previousContact ? CmuOrbitStage.Lost : CmuOrbitStage.Search;
    }

    public void Finish()
    {
        _elapsed = 0;
        Stage = CmuOrbitStage.Idle;
    }

    public void Advance(float seconds)
    {
        _elapsed += seconds;
        while (Active)
        {
            var duration = Stage switch
            {
                CmuOrbitStage.Lost => Drop,
                CmuOrbitStage.Search => Search,
                CmuOrbitStage.Sweep => Sweep,
                _ => Lock,
            };
            if (_elapsed < duration)
                return;
            _elapsed -= duration;
            if (Stage == CmuOrbitStage.Lock)
            {
                Finish();
                return;
            }
            Stage++;
        }
    }
}
