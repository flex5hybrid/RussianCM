using Robust.Shared.Configuration;

namespace Content.Shared._RMC14.DonorGhosts;

[CVarDefs]
public sealed class RMCDonorGhostCVars
{
    /// <summary>
    ///     The <see cref="RMCDonorGhostPrototype"/> the player wants as their ghost, empty for the regular one.
    ///     The server checks the player's sponsor tier before using it.
    /// </summary>
    public static readonly CVarDef<string> GhostSkin =
        CVarDef.Create("rmc.donor_ghost_skin", string.Empty, CVar.CLIENT | CVar.ARCHIVE | CVar.REPLICATED);
}
