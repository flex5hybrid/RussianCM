namespace Content.Shared._RMC14.Dropship;

public sealed partial class DropshipNavigationComputerComponent
{
    /// <summary>
    /// CMU14: when set, a non-fly-by flight from this console takes exactly this long (arrival included), ignoring
    /// the server travel time, pilot skill and engine modules.
    /// </summary>
    [DataField]
    public TimeSpan? FlightTime;
}
