using System.Net.Http;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.Styling;
using Launcher.App.ViewModels;
using Launcher.Core;
using Launcher.Core.SelfUpdate;

namespace Launcher.App;

/// <summary>
/// Avalonia application: loads the XAML resources (theme, branding) and wires the
/// launcher's services into the main window at startup.
/// </summary>
public partial class App : Application
{
    /// <summary>Loads App.axaml, which pulls in the theme and Branding.axaml.</summary>
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>
    /// Shows the UI in <paramref name="language"/> (<see cref="LauncherLanguage"/>) by
    /// replacing the merged Strings.&lt;language&gt;.axaml; every DynamicResource text
    /// follows at once.
    /// </summary>
    /// <param name="language">The language code, e.g. <c>vi</c> or <c>en</c>.</param>
    public void SetLanguage(string language)
    {
        var code = LauncherLanguage.Normalize(language);
        var strings = (IResourceProvider)AvaloniaXamlLoader.Load(new Uri($"avares://Launcher.App/Branding/Strings.{code}.axaml"));
        var merged = Resources.MergedDictionaries;
        var current = merged.OfType<ResourceInclude>().FirstOrDefault(IsStrings)
            ?? (IResourceProvider?)merged.OfType<ResourceDictionary>().FirstOrDefault(d => d.ContainsKey("UiLanguageSwitch"));
        if (current is not null)
        {
            merged[merged.IndexOf(current)] = strings;
        }
        else
        {
            merged.Add(strings);
        }

        static bool IsStrings(ResourceInclude include) =>
            include.Source?.OriginalString.Contains("/Strings.", StringComparison.Ordinal) == true;
    }

    /// <summary>Creates the main window once Avalonia is ready.</summary>
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = CreateMainWindow();
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Composition root: builds the patch source, updater, client starter, self-updater
    /// and config access from <see cref="LauncherConfig"/>, and hands them to the window.
    /// </summary>
    private static MainWindow CreateMainWindow()
    {
        var clientDirectory = LauncherConfig.ClientDirectory;
        var httpClient = new HttpClient();
        var isWindows = OperatingSystem.IsWindows();

        // The updater and launcher are built per resolved ClientProfile (native vs Wine),
        // which on Linux may not be known until the player is prompted - so they are
        // late-bound through factories rather than constructed up front. The native
        // Linux client's Main needs its exec bit set after download; Windows/Wine don't.
        Func<ClientProfile, ClientUpdater> updaterFactory = profile => new ClientUpdater(
            new HttpPatchSource(httpClient, profile.ManifestUrl),
            clientDirectory,
            executableToMark: !isWindows && profile.ExecutableName == LauncherConfig.NativeLinuxClientExecutableName
                ? profile.ExecutableName
                : null,
            isClientRunning: () => RunningClientProbe.IsRunning(Path.Combine(clientDirectory, profile.ExecutableName)));
        Func<ClientProfile, ClientLauncher> launcherFactory = profile =>
            new ClientLauncher(clientDirectory, profile.ExecutableName);
        IClientModeStore clientModeStore = new LinuxClientModeStore(clientDirectory);

        var selfUpdater = new LauncherSelfUpdater(
            httpClient,
            LauncherConfig.LauncherManifestUrl,
            LauncherConfig.CurrentLauncherVersion,
            LauncherConfig.CurrentExecutablePath,
            RuntimePlatform.Current());

        // Resolved on each use: on Linux the folder follows the native/Wine choice.
        var clientConfig = new ClientConfig(clientDirectory, () => ClientUserFolder.Resolve(
            isWindows,
            isWindows ? null : LinuxLaunchConfig.Load(clientDirectory),
            UserFolderEnvironment.Current(),
            LauncherConfig.UserFolderName).LocalPath);

        // The player's language, kept next to the launcher; Vietnamese until they switch.
        var language = LauncherLanguage.Normalize(LinuxLaunchConfig.Load(clientDirectory).Language);
        ((App)Current!).SetLanguage(language);

        var window = new MainWindow();
        var viewModel = new MainWindowViewModel(
            updaterFactory, launcherFactory, clientModeStore, isWindows,
            selfUpdater, clientConfig,
            LauncherConfig.CurrentLauncherVersion,
            window.Close,
            language,
            code =>
            {
                ((App)Current!).SetLanguage(code);
                SaveLanguage(clientDirectory, code);
            },
            () => LauncherRestart.RestartTo(LauncherConfig.CurrentExecutablePath));
        window.DataContext = viewModel;
        window.Opened += async (_, _) => await viewModel.StartAsync();
        window.Closing += (_, _) => viewModel.Cancel();
        return window;
    }

    /// <summary>
    /// Keeps the player's language in launcher.local.json, with the file's other
    /// settings. A folder the player can't write to only costs the choice: the
    /// launcher starts in the default language again.
    /// </summary>
    private static void SaveLanguage(string clientDirectory, string language)
    {
        try
        {
            LinuxLaunchConfig.Load(clientDirectory).WithLanguage(language).Save(clientDirectory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning($"Could not save the launcher language: {exception.Message}");
        }
    }
}
