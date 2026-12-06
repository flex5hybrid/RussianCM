namespace Content.Shared.CriminalRecords.Components;

public sealed partial class CriminalRecordsConsoleComponent
{
    /// <summary>Restricts this terminal to database lookups regardless of the user's ID.</summary>
    [DataField("cmuReadOnly")]
    public bool CMUReadOnly;
}
