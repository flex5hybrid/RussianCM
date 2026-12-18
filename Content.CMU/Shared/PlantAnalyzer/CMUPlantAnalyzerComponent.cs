using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.PlantAnalyzer;

/// <summary>
/// Reads out a plant's genetics when used on a tray, a plant, seeds or produce
/// (CM13 /obj/item/device/analyzer/plant_analyzer).
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUPlantAnalyzerComponent : Component
{
    [DataField]
    public SoundSpecifier? ScanSound = new SoundPathSpecifier("/Audio/Items/Medical/healthscanner.ogg");
}
