namespace Content.Client.Voting.UI;

public sealed partial class VotePopup
{
    // A journal entry only needs a stable identifier. Never retain the popup, title or choices.
    internal int LobbyBallotId => _vote.Id;

    internal void RevealInLobby() => SetMinimized(false);
}
