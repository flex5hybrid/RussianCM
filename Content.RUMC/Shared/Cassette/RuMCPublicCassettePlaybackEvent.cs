namespace Content.Shared._RuMC14.Cassette;

[ByRefEvent]
public record struct RuMCPublicCassettePlaybackEvent(EntityUid Cassette, int Track, bool Handled = false);
