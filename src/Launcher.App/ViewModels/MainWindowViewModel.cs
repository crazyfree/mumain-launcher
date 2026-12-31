using System.Globalization;
using Avalonia;
using Launcher.Core;
using Launcher.Core.SelfUpdate;

namespace Launcher.App.ViewModels;

/// <summary>
/// Drives the launcher window: runs the update on open, maps progress to the
/// status text and progress bar, and starts the client when the user clicks Play.
/// Holds no update logic of its own - it delegates to <see cref="ClientUpdater"/>.
/// User-facing text comes from the language resources (Strings.&lt;language&gt;.axaml),
/// which the player switches at runtime with <see cref="SwitchLanguageCommand"/>.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "The view model lives as long as the process. Disposing the token source on close could break an update still finishing, for a few bytes freed at exit anyway.")]
public sealed class MainWindowViewModel : ViewModelBase
{
    /// <summary>How often the "close the game" popup checks whether the game is closed.</summary>
    private static readonly TimeSpan ClientClosedPollInterval = TimeSpan.FromSeconds(1);

    private readonly Func<ClientProfile, ClientUpdater> _updaterFactory;
    private readonly Func<ClientProfile, ClientLauncher> _launcherFactory;
    private readonly IClientModeStore _clientModeStore;
    private readonly bool _isWindows;
    private readonly LauncherSelfUpdater _selfUpdater;
    private readonly ClientConfig _clientConfig;
    private readonly Action _closeWindow;
    private readonly Action _restart;
    private readonly Action<string> _applyLanguage;
    private readonly string _launcherVersion;
    private readonly CancellationTokenSource _cancellation = new();

    private ClientUpdater? _updater;
    private ClientLauncher? _launcher;
    private TaskCompletionSource? _clientChoicePending;

    private string _language;
    private Func<string> _status = () => Text("UiStarting", "Starting…");
    private string _statusText = Text("UiStarting", "Starting…");
    private double _progressValue;
    private bool _isProgressIndeterminate = true;
    private bool _canPlay;
    private bool _canRetry;
    private string? _gameVersion;
    private bool _isSettingsOpen;
    private bool _isAboutOpen;
    private bool _isClientChoiceOpen;
    private bool _canCancelClientChoice;
    private bool _isCloseGameOpen;

    /// <summary>Wires the window to the launcher services built in App.axaml.cs.</summary>
    /// <param name="updaterFactory">Builds the client updater for the resolved client profile.</param>
    /// <param name="launcherFactory">Builds the client starter for the resolved client profile.</param>
    /// <param name="clientModeStore">Remembers the Linux native/Wine choice between runs.</param>
    /// <param name="isWindows">True on Windows, where there is no client choice.</param>
    /// <param name="selfUpdater">Checks for and installs a newer launcher before the client update.</param>
    /// <param name="clientConfig">The client's config.ini, edited by the settings panel.</param>
    /// <param name="launcherVersion">Launcher version shown under the progress bar and in the About panel.</param>
    /// <param name="closeWindow">Closes the launcher after the client starts.</param>
    /// <param name="language">The UI language the launcher starts in.</param>
    /// <param name="applyLanguage">Shows the UI in another language and keeps the choice.</param>
    /// <param name="restart">Restarts the launcher after it updated itself.</param>
    public MainWindowViewModel(
        Func<ClientProfile, ClientUpdater> updaterFactory,
        Func<ClientProfile, ClientLauncher> launcherFactory,
        IClientModeStore clientModeStore,
        bool isWindows,
        LauncherSelfUpdater selfUpdater,
        ClientConfig clientConfig,
        string launcherVersion,
        Action closeWindow,
        string language,
        Action<string> applyLanguage,
        Action restart)
    {
        _updaterFactory = updaterFactory;
        _launcherFactory = launcherFactory;
        _clientModeStore = clientModeStore;
        _isWindows = isWindows;
        _selfUpdater = selfUpdater;
        _clientConfig = clientConfig;
        _closeWindow = closeWindow;
        _restart = restart;
        _language = LauncherLanguage.Normalize(language);
        _applyLanguage = applyLanguage;
        _launcherVersion = launcherVersion;
        SwitchLanguageCommand = new RelayCommand(SwitchLanguage);
        PlayCommand = new RelayCommand(Play, () => CanPlay);
        RetryCommand = new RelayCommand(() => _ = RunUpdateAsync(), () => CanRetry);
        Settings = new SettingsViewModel(clientConfig, () => IsSettingsOpen = false);
        OpenSettingsCommand = new RelayCommand(OpenSettings);
        About = new AboutViewModel(launcherVersion, () => IsAboutOpen = false);
        OpenAboutCommand = new RelayCommand(OpenAbout);
        ChooseNativeCommand = new RelayCommand(() => OnClientChosen(ClientMode.Native));
        ChooseWineCommand = new RelayCommand(() => OnClientChosen(ClientMode.Wine));
        ChangeClientCommand = new RelayCommand(OpenClientChoice);
        CancelClientChoiceCommand = new RelayCommand(CancelClientChoice);
        CloseLauncherCommand = new RelayCommand(closeWindow);
    }

    /// <summary>Starts the client and closes the launcher; enabled once the update succeeded.</summary>
    public RelayCommand PlayCommand { get; }

    /// <summary>Runs the update again after a failure.</summary>
    public RelayCommand RetryCommand { get; }

    /// <summary>Switches the UI between Vietnamese and English (the language button).</summary>
    public RelayCommand SwitchLanguageCommand { get; }

    /// <summary>Opens the settings panel (gear icon).</summary>
    public RelayCommand OpenSettingsCommand { get; }

    /// <summary>Opens the About panel ("i" icon).</summary>
    public RelayCommand OpenAboutCommand { get; }

    /// <summary>Picks the native Linux client in the client chooser.</summary>
    public RelayCommand ChooseNativeCommand { get; }

    /// <summary>Picks the Windows client via Wine in the client chooser.</summary>
    public RelayCommand ChooseWineCommand { get; }

    /// <summary>Re-opens the client chooser to switch between native and Wine.</summary>
    public RelayCommand ChangeClientCommand { get; }

    /// <summary>Closes the chooser without changing the client (only when changing, not on first run).</summary>
    public RelayCommand CancelClientChoiceCommand { get; }

    /// <summary>Closes the launcher from the "close the game" popup, leaving the update for later.</summary>
    public RelayCommand CloseLauncherCommand { get; }

    /// <summary>Model of the settings panel.</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>Model of the About / Licenses panel.</summary>
    public AboutViewModel About { get; }

    /// <summary>Whether the settings panel overlay is showing.</summary>
    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        private set => SetField(ref _isSettingsOpen, value);
    }

    /// <summary>Whether the About panel overlay is showing.</summary>
    public bool IsAboutOpen
    {
        get => _isAboutOpen;
        private set => SetField(ref _isAboutOpen, value);
    }

    /// <summary>Whether the client-type (native vs Wine) chooser overlay is showing.</summary>
    public bool IsClientChoiceOpen
    {
        get => _isClientChoiceOpen;
        private set => SetField(ref _isClientChoiceOpen, value);
    }

    /// <summary>Whether the popup asking to close every game window before the update is showing.</summary>
    public bool IsCloseGameOpen
    {
        get => _isCloseGameOpen;
        private set => SetField(ref _isCloseGameOpen, value);
    }

    /// <summary>
    /// Cancel is offered only when re-opening the chooser to change an existing choice,
    /// not on the mandatory first-run prompt.
    /// </summary>
    public bool CanCancelClientChoice
    {
        get => _canCancelClientChoice;
        private set => SetField(ref _canCancelClientChoice, value);
    }

    /// <summary>The client chooser and its button only exist on Linux; Windows never sees them.</summary>
    public bool IsLinux => !_isWindows;

    /// <summary>Whether any title (text or logo) is shown at the top.</summary>
    /// <remarks>
    /// The three Show* flags follow the BrandTitleMode branding resource (Text | Logo |
    /// None). It is constant per build, so they are plain getters without change
    /// notification.
    /// </remarks>
    public bool ShowTitleArea => !IsTitleMode("None");

    /// <summary>Whether the server name and subtitle are shown as text.</summary>
    public bool ShowTextTitle => IsTitleMode("Text");

    /// <summary>Whether Assets/logo.png is shown instead of the text title.</summary>
    public bool ShowLogo => IsTitleMode("Logo");

    /// <summary>The status line above the progress bar.</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    /// <summary>Progress bar value, 0-100 (downloaded bytes during the download phase).</summary>
    public double ProgressValue
    {
        get => _progressValue;
        private set
        {
            if (SetField(ref _progressValue, value))
            {
                OnPropertyChanged(nameof(ProgressText));
            }
        }
    }

    /// <summary>True while the total work is unknown (checking, cleaning up): the bar animates instead.</summary>
    public bool IsProgressIndeterminate
    {
        get => _isProgressIndeterminate;
        private set
        {
            if (SetField(ref _isProgressIndeterminate, value))
            {
                OnPropertyChanged(nameof(ProgressText));
            }
        }
    }

    /// <summary>The progress in percent, empty while the total work is unknown or the update failed.</summary>
    public string ProgressText => IsProgressIndeterminate || CanRetry
        ? string.Empty
        : string.Create(CultureInfo.CurrentCulture, $"{Math.Floor(ProgressValue):0}%");

    /// <summary>
    /// The versions under the progress bar: the launcher's, and the game's once the update server was reached.
    /// </summary>
    public string VersionText
    {
        get
        {
            var launcher = Format("UiLauncherVersion", "Launcher {0}", _launcherVersion);
            return _gameVersion is null
                ? launcher
                : Format("UiGameVersion", "Game {0}", _gameVersion) + "  ·  " + launcher;
        }
    }

    /// <summary>Whether PLAY is enabled; changes refresh <see cref="PlayCommand"/>.</summary>
    public bool CanPlay
    {
        get => _canPlay;
        private set
        {
            if (SetField(ref _canPlay, value))
            {
                PlayCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Whether Retry is enabled; changes refresh <see cref="RetryCommand"/>.</summary>
    public bool CanRetry
    {
        get => _canRetry;
        private set
        {
            if (SetField(ref _canRetry, value))
            {
                RetryCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(ProgressText));
            }
        }
    }

    /// <summary>
    /// Begins the flow when the window is shown: resolve which client to run (prompting
    /// once on Linux if the choice is not stored yet), then run the update. On Windows
    /// this resolves immediately to the Windows client - no prompt, no branching.
    /// </summary>
    public async Task StartAsync()
    {
        if (!_isWindows && _clientModeStore.Load() is null)
        {
            // First run on Linux: hold here until the player picks a client. The choice
            // provisions the updater/launcher and completes this task.
            _clientChoicePending = new TaskCompletionSource();
            OpenClientChoice(canCancel: false);
            await _clientChoicePending.Task;
        }
        else
        {
            var mode = _isWindows ? default : _clientModeStore.Load()!.Value;
            Provision(mode);
        }

        await RunUpdateAsync();
    }

    /// <summary>Cancels an in-flight update, e.g. when the window is closing.</summary>
    public void Cancel() => _cancellation.Cancel();

    // Builds the updater/launcher for the chosen client. On Windows the mode is ignored.
    private void Provision(ClientMode mode)
    {
        var profile = ClientProfileResolver.Resolve(_isWindows, mode);
        _updater = _updaterFactory(profile);
        _launcher = _launcherFactory(profile);
    }

    /// <summary>"Client version…" button: re-open the chooser with Cancel available.</summary>
    private void OpenClientChoice() => OpenClientChoice(canCancel: true);

    /// <summary>Shows the client chooser overlay.</summary>
    private void OpenClientChoice(bool canCancel)
    {
        CanCancelClientChoice = canCancel;
        IsClientChoiceOpen = true;
    }

    /// <summary>Closes the chooser and keeps the current client.</summary>
    private void CancelClientChoice()
    {
        // Only reachable from the "change client" button (never the first-run prompt).
        IsClientChoiceOpen = false;
    }

    /// <summary>Stores the chosen client, rebuilds the updater for it and continues or re-runs the update.</summary>
    private void OnClientChosen(ClientMode mode)
    {
        _clientModeStore.Save(mode);
        Provision(mode);
        IsClientChoiceOpen = false;

        if (_clientChoicePending is { } pending)
        {
            // First-run prompt: let StartAsync continue into the update.
            _clientChoicePending = null;
            pending.SetResult();
        }
        else
        {
            // Changed the client after the fact: re-check against the new manifest.
            _ = RunUpdateAsync();
        }
    }

    /// <summary>
    /// Self-update first (restarting if a new launcher was installed), then the client
    /// update; ends with PLAY enabled, or with an error and Retry enabled.
    /// </summary>
    private async Task RunUpdateAsync()
    {
        CanPlay = false;
        CanRetry = false;
        IsProgressIndeterminate = true;
        SetStatus(() => Text("UiCheckingUpdates", "Checking for updates…"));

        var progress = new Progress<UpdateProgress>(OnProgress);
        try
        {
            SetStatus(() => Text("UiUpdatingLauncher", "Updating launcher…"));
            if (await _selfUpdater.TryUpdateAsync(_cancellation.Token))
            {
                _restart();
                return;
            }

            var result = await UpdateClientAsync(progress);
            _clientConfig.ApplyAfterUpdate();
            _gameVersion = result.Version;
            OnPropertyChanged(nameof(VersionText));
            IsProgressIndeterminate = false;
            ProgressValue = 100;
            SetStatus(() => result.WasUpToDate
                ? Text("UiUpToDate", "Up to date — ready to play.")
                : Format("UiUpdated", "Updated to {0} — ready to play.", result.Version));
            CanPlay = true;
        }
        catch (OperationCanceledException)
        {
            // The window is closing; no message needed.
        }
        catch (UpdateException)
        {
            IsProgressIndeterminate = false;
            SetStatus(() => Text("UiUpdateError", "Could not update. Check your connection and try again."));
            CanRetry = true;
        }
    }

    /// <summary>
    /// Updates the client. While the game is open its files can't be replaced: a popup asks the
    /// player to close every game window, and the update goes on by itself once they did.
    /// </summary>
    private async Task<UpdateResult> UpdateClientAsync(IProgress<UpdateProgress> progress)
    {
        // Non-null: StartAsync provisions before the first update, and Retry only
        // fires after that.
        var updater = _updater!;
        while (true)
        {
            try
            {
                return await updater.UpdateAsync(progress, _cancellation.Token);
            }
            catch (ClientRunningException)
            {
                await WaitForClientToCloseAsync(updater);
            }
        }
    }

    /// <summary>Shows the "close the game" popup until no game window is open.</summary>
    private async Task WaitForClientToCloseAsync(ClientUpdater updater)
    {
        IsProgressIndeterminate = true;
        SetStatus(() => Text("UiWaitingForGame", "Waiting for the game to close…"));
        IsCloseGameOpen = true;
        try
        {
            do
            {
                await Task.Delay(ClientClosedPollInterval, _cancellation.Token);
            }
            while (updater.IsClientRunning);
        }
        finally
        {
            IsCloseGameOpen = false;
        }
    }

    /// <summary>Turns updater progress into the status line and progress bar.</summary>
    private void OnProgress(UpdateProgress progress)
    {
        if (IsCloseGameOpen)
        {
            // A late report of the update that stopped for the open game.
            return;
        }

        switch (progress.Phase)
        {
            case UpdatePhase.FetchingManifest:
                IsProgressIndeterminate = true;
                SetStatus(() => Text("UiContactingServer", "Contacting update server…"));
                break;

            case UpdatePhase.CheckingFiles:
                IsProgressIndeterminate = true;
                SetStatus(() => Format("UiCheckingFiles", "Checking files… {0}/{1}",
                    progress.FilesCompleted, progress.FilesTotal));
                break;

            case UpdatePhase.Downloading:
                IsProgressIndeterminate = false;
                ProgressValue = progress.BytesTotal == 0
                    ? 0
                    : (double)progress.BytesCompleted / progress.BytesTotal * 100;
                SetStatus(() => Format("UiDownloading", "Downloading {0}/{1}  ({2} / {3})",
                    progress.FilesCompleted, progress.FilesTotal,
                    ByteSizeFormatter.Format(progress.BytesCompleted),
                    ByteSizeFormatter.Format(progress.BytesTotal))
                    + DownloadRateSuffix(progress));
                break;

            case UpdatePhase.CleaningUp:
                IsProgressIndeterminate = true;
                SetStatus(() => Format("UiCleaningUp", "Removing old files… {0}/{1}",
                    progress.FilesCompleted + 1, progress.FilesTotal));
                break;

            case UpdatePhase.Completed:
                ProgressValue = 100;
                break;
        }
    }

    /// <summary>
    /// "  ·  5.2 MB/s  ·  3 min left" after the download counters, each part only once
    /// it is known. Separate branding strings (not extra placeholders in
    /// UiDownloading), so translations made before this existed keep working.
    /// </summary>
    private static string DownloadRateSuffix(UpdateProgress progress)
    {
        var suffix = string.Empty;
        if (progress.BytesPerSecond > 0)
        {
            suffix += "  ·  " + Format("UiDownloadSpeed", "{0}/s", ByteSizeFormatter.Format((long)progress.BytesPerSecond));
        }

        if (progress.TimeRemaining is { } left)
        {
            suffix += "  ·  " + Format("UiTimeLeft", "{0} left", TimeLeftFormatter.Format(left));
        }

        return suffix;
    }

    /// <summary>Opens the settings panel with fresh values from config.ini.</summary>
    private void OpenSettings()
    {
        Settings.Load();
        IsSettingsOpen = true;
    }

    /// <summary>Opens the About panel on its main view.</summary>
    private void OpenAbout()
    {
        About.Reset();
        IsAboutOpen = true;
    }

    /// <summary>Starts the client and closes the launcher; shows an error if the client cannot start.</summary>
    private void Play()
    {
        try
        {
            // Non-null: Play is only enabled (CanPlay) after a successful update, which
            // runs after provisioning.
            _launcher!.Launch();
            _closeWindow();
        }
        catch (ClientLaunchException)
        {
            SetStatus(() => Text("UiLaunchError", "Could not start the client. On Linux, is Wine installed?"));
        }
    }

    /// <summary>
    /// Shows a status line, kept as the way to build it, so a language switch can
    /// show the same status in the new language.
    /// </summary>
    private void SetStatus(Func<string> status)
    {
        _status = status;
        StatusText = status();
    }

    /// <summary>Switches to the other language and shows the status line in it.</summary>
    private void SwitchLanguage()
    {
        _language = LauncherLanguage.Other(_language);
        _applyLanguage(_language);
        StatusText = _status();
        OnPropertyChanged(nameof(VersionText));
    }

    /// <summary>Reads a UI string from the language resources, falling back to English.</summary>
    private static string Text(string key, string fallback) =>
        Application.Current is { } app && app.TryGetResource(key, null, out var value) && value is string s
            ? s
            : fallback;

    /// <summary>Fills the placeholders of a branding UI string (see <see cref="Text"/>).</summary>
    private static string Format(string key, string fallback, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, Text(key, fallback), args);

    /// <summary>Checks the BrandTitleMode branding value (Text | Logo | None).</summary>
    private static bool IsTitleMode(string mode) =>
        string.Equals(Text("BrandTitleMode", "Text"), mode, StringComparison.OrdinalIgnoreCase);
}
