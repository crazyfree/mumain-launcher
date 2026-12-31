namespace Launcher.Core;

/// <summary>Tells whether the game is running from a given executable.</summary>
/// <remarks>
/// Asks the file instead of the process list: the OS refuses to open a running program for
/// writing. That covers every open game window, also one started as administrator (whose path
/// other processes can't read), and ignores a game installed in another folder. A client run
/// through Wine is not detected; Linux lets its files be replaced while it runs.
/// </remarks>
public static class RunningClientProbe
{
    /// <summary>True when <paramref name="executablePath"/> is in use; false when it is free or missing.</summary>
    public static bool IsRunning(string executablePath)
    {
        try
        {
            // Shares everything, so only a running program refuses it, not a program reading the file.
            using var stream = new FileStream(
                executablePath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
        {
            // Not installed yet, or a read-only file: neither says that the game runs.
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }
}
