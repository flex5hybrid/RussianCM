namespace Content.Shared.CMU14.Cassette;

[ByRefEvent]
public record struct CMUPublicCassettePlaybackEvent(EntityUid Cassette, int Track, bool Handled = false);
