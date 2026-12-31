namespace Launcher.Core;

/// <summary>
/// Raised when an update has to replace client files while the game is still open.
/// The player has to close every game window first.
/// </summary>
public sealed class ClientRunningException : Exception
{
    /// <summary>Creates the exception for a game found running before any file was replaced.</summary>
    public ClientRunningException()
        : base("The game is running; its files cannot be replaced.")
    {
    }

    /// <summary>Creates the exception, keeping the I/O error of the file that could not be replaced.</summary>
    public ClientRunningException(Exception innerException)
        : base("The game is running; its files cannot be replaced.", innerException)
    {
    }
}
