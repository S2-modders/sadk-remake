namespace Sadk.Net.Lobby;

/// <summary>
/// The text keys of a failed login and of a lost connection to the lobby, for the player
/// (<see cref="TinCatLobbyClient.LastErrorKey"/>): the original's text where it has one, else core.game's.
/// </summary>
public static class LobbyEndKeys
{
    /// <summary>No server is given.</summary>
    public const string NoServer = "!core.game.lobby.server.missing";

    /// <summary>No user name is given.</summary>
    public const string NoName = "!core.game.lobby.name.missing";

    /// <summary>The server does not answer.</summary>
    public const string Unreachable = "!core.game.lobby.end.unreachable";

    /// <summary>The server closed the connection, or it was lost.</summary>
    public const string Closed = "!core.game.lobby.end.closed";

    /// <summary>The server does not take this version of the game.</summary>
    public const string Version = "!core.game.lobby.end.version";

    /// <summary>The server's answer is not what the login needs: a fault of the server, or no lobby server at all.</summary>
    public const string Answer = "!core.game.lobby.end.answer";

    /// <summary>The user name or the password is wrong (the original's text).</summary>
    public const string Login = "!LOGIN_FAILED";

    /// <summary>The account could not be made (the original's text).</summary>
    public const string Account = "!CREATE_ACCOUNT_FAILED_TEXT";
}
