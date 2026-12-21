namespace Launcher.Core;

/// <summary>
/// The languages of the launcher's UI and which one it starts in. The player switches
/// between them with the language button; the choice is kept in
/// <c>launcher.local.json</c> (<see cref="LinuxLaunchConfig.Language"/>).
/// </summary>
public static class LauncherLanguage
{
    /// <summary>Vietnamese, the language the launcher starts in.</summary>
    public const string Vietnamese = "vi";

    /// <summary>English.</summary>
    public const string English = "en";

    /// <summary>The language of a player who has not chosen one.</summary>
    public const string Default = Vietnamese;

    /// <summary>A known language code, or <see cref="Default"/> for a missing or unknown one.</summary>
    /// <param name="code">The stored code, e.g. <c>vi</c> or <c>EN</c>.</param>
    public static string Normalize(string? code) =>
        string.Equals(code, English, StringComparison.OrdinalIgnoreCase) ? English
        : string.Equals(code, Vietnamese, StringComparison.OrdinalIgnoreCase) ? Vietnamese
        : Default;

    /// <summary>The language the button switches to from <paramref name="code"/>.</summary>
    /// <param name="code">The current language.</param>
    public static string Other(string? code) =>
        Normalize(code) == Vietnamese ? English : Vietnamese;
}
