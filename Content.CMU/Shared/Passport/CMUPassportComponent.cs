using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Robust.Shared.Enums;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Passport;

/// <summary>
/// A passport. The issuing details are set on the prototype; the holder's (their data page and a portrait of them as
/// they were at round start) are filled in when it's issued to them at spawn. Opened in hand to show the data page.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUPassportComponent : Component
{
    /// <summary>The state or body named on the cover, e.g. "United Americas".</summary>
    [DataField(required: true)]
    public LocId IssuingState;

    /// <summary>The office named as the issuing authority.</summary>
    [DataField(required: true)]
    public LocId Authority;

    /// <summary>The nationality printed on the data page.</summary>
    [DataField(required: true)]
    public LocId Nationality;

    /// <summary>Three-letter issuing state code, as used on the data page and the machine-readable lines.</summary>
    [DataField(required: true)]
    public string Code = "XXX";

    /// <summary>Document type: P for a national passport.</summary>
    [DataField]
    public string DocumentType = "P";

    /// <summary>The issue date is picked from within this many years back.</summary>
    [DataField]
    public int ValidYears = 10;

    /// <summary>The colour of the band across the top of the data page, matching the cover.</summary>
    [DataField]
    public Color CoverColor = Color.FromHex("#2B3A55");

    // The holder's details, empty until issued.

    [DataField, AutoNetworkedField]
    public string Holder = string.Empty;

    [DataField, AutoNetworkedField]
    public string Number = string.Empty;

    [DataField, AutoNetworkedField]
    public string Surname = string.Empty;

    [DataField, AutoNetworkedField]
    public string GivenNames = string.Empty;

    [DataField, AutoNetworkedField]
    public string SexCode = string.Empty;

    [DataField, AutoNetworkedField]
    public string PlaceOfBirth = string.Empty;

    [DataField, AutoNetworkedField]
    public string Height = string.Empty;

    [DataField, AutoNetworkedField]
    public string Weight = string.Empty;

    [DataField, AutoNetworkedField]
    public string IssueDate = string.Empty;

    [DataField, AutoNetworkedField]
    public string Mrz1 = string.Empty;

    [DataField, AutoNetworkedField]
    public string Mrz2 = string.Empty;

    // The portrait: what the holder looked like at round start, drawn in colony clothes.

    [DataField, AutoNetworkedField]
    public ProtoId<SpeciesPrototype>? PortraitSpecies;

    [DataField, AutoNetworkedField]
    public Sex PortraitSex;

    [DataField, AutoNetworkedField]
    public Gender PortraitGender;

    [DataField, AutoNetworkedField]
    public HumanoidCharacterAppearance? PortraitAppearance;
}

[Serializable, NetSerializable]
public enum CMUPassportUiKey : byte
{
    Key,
}
