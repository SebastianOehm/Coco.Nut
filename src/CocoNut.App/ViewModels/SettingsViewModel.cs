using System.Collections.ObjectModel;
using System.Globalization;
using CocoNut.App.Services;
using CocoNut.Core.Abstractions;
using CocoNut.Core.Actions;
using CocoNut.Core.History;
using CocoNut.Core.Logging;
using CocoNut.Core.Settings;
using CocoNut.Core.Shutdown;
using CocoNut.Core.Ups;
using CocoNut.Core.Updates;
using CocoNut.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace CocoNut.App.ViewModels;

/// <summary>
/// View model of the Settings window (WinNUT's <c>Pref_Gui.vb</c>, eight tabs: Connection, Calibration, Logging,
/// Power, Rules, History, Misc, Update). Edits a private <see cref="AppSettingsExtensions.Clone"/> of <see cref="ISettingsService.Current"/>
/// so nothing is persisted until Save/Apply, validates it with <see cref="AppSettingsValidator"/> on every change,
/// and on a successful save restarts the UPS monitor when connection-relevant settings changed.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settingsService;
    private readonly IUpsMonitorEvents _monitor;
    private readonly IPowerActions _powerActions;
    private readonly IAutoStartService _autoStartService;
    private readonly IShellLauncher _shellLauncher;
    private readonly FileLoggerProvider _fileLoggerProvider;
    private readonly UpdateChecker _updateChecker;
    private readonly IWindowNavigator _navigator;
    private readonly INotificationService _notifications;
    private readonly IHistoryStore _historyStore;
    private readonly ILogger<SettingsViewModel> _logger;

    private readonly AppSettings _working;
    private readonly string? _originalLanguage;
    private ConnectionSettings _lastAppliedConnection;
    private int _lastAppliedNominalFrequency;
    private bool _isLoading;

    public SettingsViewModel(
        ISettingsService settingsService,
        IUpsMonitorEvents monitor,
        IPowerActions powerActions,
        IAutoStartService autoStartService,
        IShellLauncher shellLauncher,
        FileLoggerProvider fileLoggerProvider,
        UpdateChecker updateChecker,
        IWindowNavigator navigator,
        INotificationService notifications,
        IHistoryStore historyStore,
        ILogger<SettingsViewModel> logger)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _powerActions = powerActions ?? throw new ArgumentNullException(nameof(powerActions));
        _autoStartService = autoStartService ?? throw new ArgumentNullException(nameof(autoStartService));
        _shellLauncher = shellLauncher ?? throw new ArgumentNullException(nameof(shellLauncher));
        _fileLoggerProvider = fileLoggerProvider ?? throw new ArgumentNullException(nameof(fileLoggerProvider));
        _updateChecker = updateChecker ?? throw new ArgumentNullException(nameof(updateChecker));
        _navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _historyStore = historyStore ?? throw new ArgumentNullException(nameof(historyStore));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        var current = _settingsService.Current;
        _working = current.Clone();
        _lastAppliedConnection = current.Clone().Connection;
        _lastAppliedNominalFrequency = current.Calibration.InputFrequencyNominal;
        _originalLanguage = current.General.Language;

        LogLevelOptions =
        [
            new LogLevelOption(LogLevel.Debug, Strings.Log_Level_Debug),
            new LogLevelOption(LogLevel.Information, Strings.Log_Level_Notice),
            new LogLevelOption(LogLevel.Warning, Strings.Log_Level_Warning),
            new LogLevelOption(LogLevel.Error, Strings.Log_Level_Error),
        ];

        StopActionOptions =
        [.. new[]
            {
                new StopActionOption(StopAction.Shutdown, Strings.StopAction_Shutdown),
                new StopActionOption(StopAction.Suspend, Strings.StopAction_Suspend),
                new StopActionOption(StopAction.Hibernate, Strings.StopAction_Hibernate),
            }
            .Where(option => _powerActions.IsSupported(option.Value))];
        if (StopActionOptions.Count == 0)
        {
            // Every platform's IPowerActions implementation supports at least Shutdown; this is a defensive
            // fallback so the combo box is never left empty (e.g. a test double that reports nothing supported).
            StopActionOptions = [new StopActionOption(StopAction.Shutdown, Strings.StopAction_Shutdown)];
        }

        ChannelOptions =
        [
            new UpdateChannelOption(UpdateChannel.Stable, Strings.UpdateChannel_Stable),
            new UpdateChannelOption(UpdateChannel.PreRelease, Strings.UpdateChannel_PreRelease),
        ];

        CheckIntervalOptions =
        [
            new UpdateIntervalOption(1, Strings.UpdateInterval_Daily),
            new UpdateIntervalOption(7, Strings.UpdateInterval_Weekly),
            new UpdateIntervalOption(30, Strings.UpdateInterval_Monthly),
        ];

        ThemeOptions =
        [
            new ThemeOption(AppTheme.System, Strings.Theme_System),
            new ThemeOption(AppTheme.Light, Strings.Theme_Light),
            new ThemeOption(AppTheme.Dark, Strings.Theme_Dark),
        ];

        DisplayStyleOptions =
        [
            new DisplayStyleOption(DisplayStyle.Gauges, Strings.DisplayStyle_Gauges),
            new DisplayStyleOption(DisplayStyle.Digital, Strings.DisplayStyle_Digital),
        ];

        LanguageOptions =
        [
            new LanguageOption(null, Strings.Language_System),
            new LanguageOption("en", Strings.Language_en),
            new LanguageOption("de-DE", Strings.Language_de_DE),
            new LanguageOption("fr-FR", Strings.Language_fr_FR),
            new LanguageOption("ru-RU", Strings.Language_ru_RU),
            new LanguageOption("uk-UA", Strings.Language_uk_UA),
            new LanguageOption("zh-CN", Strings.Language_zh_CN),
            new LanguageOption("zh-TW", Strings.Language_zh_TW),
        ];

        NominalFrequencyOptions = [50, 60];

        RuleOptions = new RuleOptions(StopActionOptions, LogLevelOptions);
        Rules.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasRules));

        IsStartWithSystemSupported = _autoStartService.IsSupported;

        var importFiles = WinNutSettingsImporter.FindWinNutConfigFiles().ToArray();
        _latestImportFile = importFiles.Length > 0 ? importFiles[0] : null;
        ShowImportButton = OperatingSystem.IsWindows() && _latestImportFile is not null;

        LoadFromWorking();

        // After loading, so that anything loading the fields writes back into the working copy does not count as a change.
        _saved = _working.Clone();
    }

    private readonly string? _latestImportFile;

    /// <summary>The settings as last loaded or saved; <see cref="HasUnsavedChanges"/> compares the working copy with it.</summary>
    private AppSettings _saved;

    /// <summary>Delegate used by the "Delete log files" button to ask for confirmation; wired by whoever shows the
    /// window (it needs the window as the confirmation dialog's owner). Defaults to "never confirmed", so a caller
    /// that forgets to wire it cannot accidentally delete files.</summary>
    public Func<string, string, Task<bool>> ConfirmAsync { get; set; } = (_, _) => Task.FromResult(false);

    /// <summary><see langword="true"/> once at least one Save/Apply has completed successfully. Read by first-run setup.</summary>
    public bool WasSaved { get; private set; }

    /// <summary>Raised once a save/cancel means the window hosting this view model should close itself.</summary>
    public event EventHandler? CloseRequested;

    // ---- Options -----------------------------------------------------------------------------------------------

    public IReadOnlyList<LogLevelOption> LogLevelOptions { get; }

    public IReadOnlyList<StopActionOption> StopActionOptions { get; }

    public IReadOnlyList<UpdateChannelOption> ChannelOptions { get; }

    public IReadOnlyList<UpdateIntervalOption> CheckIntervalOptions { get; }

    public IReadOnlyList<LanguageOption> LanguageOptions { get; }

    /// <summary>Options of the theme combo box (System / Light / Dark); applied immediately on save.</summary>
    public IReadOnlyList<ThemeOption> ThemeOptions { get; }

    /// <summary>Options of the main-window display combo box (Gauges / Digital); applied immediately on save.</summary>
    public IReadOnlyList<DisplayStyleOption> DisplayStyleOptions { get; }

    public IReadOnlyList<int> NominalFrequencyOptions { get; }

    // ---- Connection ----------------------------------------------------------------------------------------------

    [ObservableProperty]
    private string _host = string.Empty;

    partial void OnHostChanged(string value)
    {
        _working.Connection.Host = value;
        Revalidate();
    }

    [ObservableProperty]
    private decimal _port;

    partial void OnPortChanged(decimal value)
    {
        _working.Connection.Port = (int)value;
        Revalidate();
    }

    [ObservableProperty]
    private string _upsName = string.Empty;

    partial void OnUpsNameChanged(string value) => _working.Connection.UpsName = value;

    [ObservableProperty]
    private decimal _pollIntervalSeconds;

    partial void OnPollIntervalSecondsChanged(decimal value)
    {
        _working.Connection.PollIntervalMs = (int)Math.Round(value * 1000m, MidpointRounding.AwayFromZero);
        Revalidate();
    }

    [ObservableProperty]
    private string _username = string.Empty;

    partial void OnUsernameChanged(string value) => _working.Connection.Username = string.IsNullOrEmpty(value) ? null : value;

    [ObservableProperty]
    private string _password = string.Empty;

    partial void OnPasswordChanged(string value) => _working.Connection.Password = string.IsNullOrEmpty(value) ? null : value;

    [ObservableProperty]
    private bool _showPassword;

    [ObservableProperty]
    private bool _autoReconnect;

    partial void OnAutoReconnectChanged(bool value) => _working.Connection.AutoReconnect = value;

    [ObservableProperty]
    private string? _hostError;

    [ObservableProperty]
    private string? _portError;

    [ObservableProperty]
    private string? _pollIntervalError;

    // ---- Calibration ---------------------------------------------------------------------------------------------

    [ObservableProperty]
    private decimal _inputVoltageMin;

    partial void OnInputVoltageMinChanged(decimal value)
    {
        _working.Calibration.InputVoltageMin = (int)value;
        Revalidate();
    }

    [ObservableProperty]
    private decimal _inputVoltageMax;

    partial void OnInputVoltageMaxChanged(decimal value)
    {
        _working.Calibration.InputVoltageMax = (int)value;
        Revalidate();
    }

    [ObservableProperty]
    private decimal _outputVoltageMin;

    partial void OnOutputVoltageMinChanged(decimal value)
    {
        _working.Calibration.OutputVoltageMin = (int)value;
        Revalidate();
    }

    [ObservableProperty]
    private decimal _outputVoltageMax;

    partial void OnOutputVoltageMaxChanged(decimal value)
    {
        _working.Calibration.OutputVoltageMax = (int)value;
        Revalidate();
    }

    [ObservableProperty]
    private decimal _inputFrequencyMin;

    partial void OnInputFrequencyMinChanged(decimal value)
    {
        _working.Calibration.InputFrequencyMin = (int)value;
        Revalidate();
    }

    [ObservableProperty]
    private decimal _inputFrequencyMax;

    partial void OnInputFrequencyMaxChanged(decimal value)
    {
        _working.Calibration.InputFrequencyMax = (int)value;
        Revalidate();
    }

    [ObservableProperty]
    private int _inputFrequencyNominal;

    partial void OnInputFrequencyNominalChanged(int value) => _working.Calibration.InputFrequencyNominal = value;

    [ObservableProperty]
    private decimal _loadMin;

    partial void OnLoadMinChanged(decimal value)
    {
        _working.Calibration.LoadMin = (int)value;
        Revalidate();
    }

    [ObservableProperty]
    private decimal _loadMax;

    partial void OnLoadMaxChanged(decimal value)
    {
        _working.Calibration.LoadMax = (int)value;
        Revalidate();
    }

    [ObservableProperty]
    private decimal _batteryVoltageMin;

    partial void OnBatteryVoltageMinChanged(decimal value)
    {
        _working.Calibration.BatteryVoltageMin = (int)value;
        Revalidate();
    }

    [ObservableProperty]
    private decimal _batteryVoltageMax;

    partial void OnBatteryVoltageMaxChanged(decimal value)
    {
        _working.Calibration.BatteryVoltageMax = (int)value;
        Revalidate();
    }

    [ObservableProperty]
    private string? _inputVoltageRangeError;

    [ObservableProperty]
    private string? _outputVoltageRangeError;

    [ObservableProperty]
    private string? _inputFrequencyRangeError;

    [ObservableProperty]
    private string? _loadRangeError;

    [ObservableProperty]
    private string? _batteryVoltageRangeError;

    // ---- Logging -------------------------------------------------------------------------------------------------

    [ObservableProperty]
    private bool _logToFile;

    partial void OnLogToFileChanged(bool value) => _working.Logging.LogToFile = value;

    [ObservableProperty]
    private LogLevelOption _selectedLogLevel = null!;

    partial void OnSelectedLogLevelChanged(LogLevelOption value) => _working.Logging.MinimumLevel = value.Value;

    /// <summary>Whether "Open log file" is enabled: <see cref="FileLoggerProvider.CurrentLogFilePath"/> exists.</summary>
    public bool CanOpenLogFile => File.Exists(_fileLoggerProvider.CurrentLogFilePath);

    [RelayCommand]
    private void OpenLogFile()
    {
        try
        {
            _shellLauncher.OpenFile(_fileLoggerProvider.CurrentLogFilePath);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            _logger.LogWarning(ex, "Failed to open the log file.");
        }
    }

    [RelayCommand]
    private async Task DeleteLogFilesAsync()
    {
        var confirmed = await ConfirmAsync(Strings.Prefs_Logging_DeleteLog, Strings.Prefs_Logging_DeleteLog_ConfirmMessage).ConfigureAwait(true);
        if (!confirmed)
        {
            return;
        }

        _fileLoggerProvider.DeleteLogFiles();
        OnPropertyChanged(nameof(CanOpenLogFile));
    }

    // ---- Power ----------------------------------------------------------------------------------------------------

    [ObservableProperty]
    private decimal _batteryChargeFloor;

    partial void OnBatteryChargeFloorChanged(decimal value)
    {
        _working.Power.BatteryChargeFloor = (int)value;
        Revalidate();
    }

    [ObservableProperty]
    private decimal _runtimeFloorSeconds;

    partial void OnRuntimeFloorSecondsChanged(decimal value)
    {
        _working.Power.RuntimeFloorSeconds = (int)value;
        Revalidate();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStopDelayEnabled))]
    private bool _stopImmediately;

    partial void OnStopImmediatelyChanged(bool value)
    {
        _working.Power.StopImmediately = value;
        Revalidate();
    }

    /// <summary>WinNUT disabled the stop-delay field while "immediate" is checked (a delay makes no sense then).</summary>
    public bool IsStopDelayEnabled => !StopImmediately;

    [ObservableProperty]
    private bool _respectFsd;

    partial void OnRespectFsdChanged(bool value) => _working.Power.RespectFsd = value;

    [ObservableProperty]
    private StopActionOption _selectedStopAction = null!;

    partial void OnSelectedStopActionChanged(StopActionOption value) => _working.Power.StopAction = value.Value;

    [ObservableProperty]
    private decimal _stopDelaySeconds;

    partial void OnStopDelaySecondsChanged(decimal value)
    {
        _working.Power.StopDelaySeconds = (int)value;
        Revalidate();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExtendDelayEnabled))]
    private bool _allowExtendDelay;

    partial void OnAllowExtendDelayChanged(bool value)
    {
        _working.Power.AllowExtendDelay = value;
        Revalidate();
    }

    /// <summary>WinNUT only enabled the grace-time field while the extension is actually allowed.</summary>
    public bool IsExtendDelayEnabled => AllowExtendDelay;

    [ObservableProperty]
    private decimal _extendDelaySeconds;

    partial void OnExtendDelaySecondsChanged(decimal value)
    {
        _working.Power.ExtendDelaySeconds = (int)value;
        Revalidate();
    }

    [ObservableProperty]
    private string? _batteryChargeFloorError;

    [ObservableProperty]
    private string? _runtimeFloorError;

    [ObservableProperty]
    private string? _stopDelayError;

    [ObservableProperty]
    private string? _extendDelayError;

    // ---- Rules ----------------------------------------------------------------------------------------------------

    /// <summary>The localized option lists of the rule editor.</summary>
    public RuleOptions RuleOptions { get; }

    /// <summary>The user rules in priority order; each wraps the matching element of the working copy's rule list.</summary>
    public ObservableCollection<RuleViewModel> Rules { get; } = [];

    /// <summary>Whether there is at least one user rule.</summary>
    public bool HasRules => Rules.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedRule))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateRuleCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteRuleCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveRuleUpCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveRuleDownCommand))]
    private RuleViewModel? _selectedRule;

    /// <summary>Whether a rule is selected (shows the rule editor).</summary>
    public bool HasSelectedRule => SelectedRule is not null;

    [RelayCommand]
    private void AddRule()
    {
        var rule = new ActionRule
        {
            Id = Guid.NewGuid(),
            Name = Strings.Prefs_Rules_NewName,
            Enabled = true,
            UpsName = null,
            ShutdownReason = ShutdownReason.CustomRule,
            Trigger = new RuleTrigger { Kind = TriggerKind.FlagsBecameActive, Flags = UpsStatus.OB },
            Actions = [RuleAction.Notify(RuleOptions.DefaultMessage)],
        };

        _working.Actions.Rules.Add(rule);
        var item = new RuleViewModel(rule, RuleOptions, Revalidate);
        Rules.Add(item);
        SelectedRule = item;
        Revalidate();
    }

    [RelayCommand(CanExecute = nameof(HasSelectedRule))]
    private void DuplicateRule()
    {
        if (SelectedRule is not { } selected)
        {
            return;
        }

        var source = selected.Rule;
        var copy = new ActionRule
        {
            Id = Guid.NewGuid(),
            Name = string.Format(CultureInfo.CurrentCulture, Strings.Prefs_Rules_CopyName, source.Name),
            Enabled = source.Enabled,
            UpsName = source.UpsName,
            ShutdownReason = ShutdownReason.CustomRule,
            DelaySeconds = source.DelaySeconds,
            Trigger = new RuleTrigger
            {
                Kind = source.Trigger.Kind,
                Flags = source.Trigger.Flags,
                Metric = source.Trigger.Metric,
                Threshold = source.Trigger.Threshold,
                OnBatteryOnly = source.Trigger.OnBatteryOnly,
                DurationSeconds = source.Trigger.DurationSeconds,
            },
            Actions = [.. source.Actions.Select(a => new RuleAction
            {
                Kind = a.Kind,
                StopAction = a.StopAction,
                Message = a.Message,
                LogLevel = a.LogLevel,
                Command = a.Command,
                Arguments = [.. a.Arguments],
                TimeoutSeconds = a.TimeoutSeconds,
                Url = a.Url,
            })],
        };

        var index = Rules.IndexOf(selected) + 1;
        _working.Actions.Rules.Insert(index, copy);
        var item = new RuleViewModel(copy, RuleOptions, Revalidate);
        Rules.Insert(index, item);
        SelectedRule = item;
        Revalidate();
    }

    [RelayCommand(CanExecute = nameof(HasSelectedRule))]
    private async Task DeleteRuleAsync()
    {
        if (SelectedRule is not { } selected)
        {
            return;
        }

        var confirmed = await ConfirmAsync(
            Strings.Prefs_Rules_Delete_ConfirmTitle,
            string.Format(CultureInfo.CurrentCulture, Strings.Prefs_Rules_Delete_ConfirmMessage, selected.Name)).ConfigureAwait(true);
        if (!confirmed)
        {
            return;
        }

        var index = Rules.IndexOf(selected);
        if (index < 0)
        {
            return;
        }

        _working.Actions.Rules.RemoveAt(index);
        Rules.RemoveAt(index);
        SelectedRule = Rules.Count == 0 ? null : Rules[Math.Min(index, Rules.Count - 1)];
        Revalidate();
    }

    private bool CanMoveRuleUp() => SelectedRule is { } selected && Rules.IndexOf(selected) > 0;

    private bool CanMoveRuleDown() => SelectedRule is { } selected && Rules.IndexOf(selected) is var i && i >= 0 && i < Rules.Count - 1;

    [RelayCommand(CanExecute = nameof(CanMoveRuleUp))]
    private void MoveRuleUp() => MoveSelectedRule(-1);

    [RelayCommand(CanExecute = nameof(CanMoveRuleDown))]
    private void MoveRuleDown() => MoveSelectedRule(1);

    private void MoveSelectedRule(int offset)
    {
        if (SelectedRule is not { } selected)
        {
            return;
        }

        var from = Rules.IndexOf(selected);
        var to = from + offset;
        if (from < 0 || to < 0 || to >= Rules.Count)
        {
            return;
        }

        var rule = _working.Actions.Rules[from];
        _working.Actions.Rules.RemoveAt(from);
        _working.Actions.Rules.Insert(to, rule);
        Rules.Move(from, to);
        MoveRuleUpCommand.NotifyCanExecuteChanged();
        MoveRuleDownCommand.NotifyCanExecuteChanged();
        Revalidate();
    }

    private void LoadRules()
    {
        _working.Actions ??= new ActionsSettings();
        _working.Actions.Rules ??= [];
        _working.Actions.Rules.RemoveAll(rule => rule is null);

        SelectedRule = null;
        Rules.Clear();
        foreach (var rule in _working.Actions.Rules)
        {
            Rules.Add(new RuleViewModel(rule, RuleOptions, Revalidate));
        }

        SelectedRule = Rules.FirstOrDefault();
    }

    private static int RuleIndexOf(string path)
    {
        const string prefix = "Actions.Rules[";
        if (!path.StartsWith(prefix, StringComparison.Ordinal))
        {
            return -1;
        }

        var end = path.IndexOf(']', prefix.Length);
        return end > prefix.Length
            && int.TryParse(path.AsSpan(prefix.Length, end - prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                ? index
                : -1;
    }

    // ---- History --------------------------------------------------------------------------------------------------

#pragma warning disable CA1822 // Instance members: they are bound from XAML, which cannot bind to static properties.
    /// <summary>Bounds of the retention field, from <see cref="AppSettingsValidator"/>.</summary>
    public decimal HistoryRetentionMinimum => AppSettingsValidator.MinHistoryRetentionDays;

    /// <inheritdoc cref="HistoryRetentionMinimum"/>
    public decimal HistoryRetentionMaximum => AppSettingsValidator.MaxHistoryRetentionDays;

    /// <summary>Bounds of the sample interval field, from <see cref="AppSettingsValidator"/>.</summary>
    public decimal HistorySampleIntervalMinimum => AppSettingsValidator.MinHistorySampleIntervalSeconds;

    /// <inheritdoc cref="HistorySampleIntervalMinimum"/>
    public decimal HistorySampleIntervalMaximum => AppSettingsValidator.MaxHistorySampleIntervalSeconds;
#pragma warning restore CA1822

    [ObservableProperty]
    private bool _historyEnabled;

    partial void OnHistoryEnabledChanged(bool value) => _working.History.Enabled = value;

    [ObservableProperty]
    private decimal _historyRetentionDays;

    partial void OnHistoryRetentionDaysChanged(decimal value)
    {
        _working.History.RetentionDays = (int)value;
        Revalidate();
    }

    [ObservableProperty]
    private decimal _historySampleIntervalSeconds;

    partial void OnHistorySampleIntervalSecondsChanged(decimal value)
    {
        _working.History.SampleIntervalSeconds = (int)value;
        Revalidate();
    }

    [ObservableProperty]
    private string? _historyRetentionError;

    [ObservableProperty]
    private string? _historySampleIntervalError;

    /// <summary>Deletes the recorded history of every UPS right away (not part of Save/Apply), after confirmation.</summary>
    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        var confirmed = await ConfirmAsync(Strings.Prefs_History_Clear_ConfirmTitle, Strings.Prefs_History_Clear_ConfirmMessage).ConfigureAwait(true);
        if (!confirmed)
        {
            return;
        }

        try
        {
            await _historyStore.ClearAsync(null).ConfigureAwait(true);
            _notifications.Notify(Strings.Notify_Title_Info, Strings.Prefs_History_Cleared, NotificationKind.Info);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to clear the history.");
            _notifications.Notify(
                Strings.Notify_Title_Error,
                string.Format(CultureInfo.CurrentCulture, Strings.Prefs_History_ClearFailed, ex.Message),
                NotificationKind.Error);
        }
    }

    // ---- Misc -----------------------------------------------------------------------------------------------------

    /// <summary>Whether the "start with system" checkbox is shown at all (<see cref="IAutoStartService.IsSupported"/>).</summary>
    public bool IsStartWithSystemSupported { get; }

    [ObservableProperty]
    private bool _startWithSystem;

    partial void OnStartWithSystemChanged(bool value) => _working.General.StartWithOs = value;

    [ObservableProperty]
    private bool _minimizeOnStart;

    partial void OnMinimizeOnStartChanged(bool value) => _working.General.MinimizeOnStart = value;

    [ObservableProperty]
    private bool _minimizeToTray;

    partial void OnMinimizeToTrayChanged(bool value) => _working.General.MinimizeToTray = value;

    [ObservableProperty]
    private bool _closeToTray;

    partial void OnCloseToTrayChanged(bool value) => _working.General.CloseToTray = value;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLanguageRestartHintVisible))]
    private LanguageOption _selectedLanguage = null!;

    partial void OnSelectedLanguageChanged(LanguageOption value) => _working.General.Language = value.CultureCode;

    [ObservableProperty]
    private ThemeOption _selectedTheme = null!;

    partial void OnSelectedThemeChanged(ThemeOption value) => _working.General.Theme = value.Value;

    [ObservableProperty]
    private DisplayStyleOption _selectedDisplayStyle = null!;

    partial void OnSelectedDisplayStyleChanged(DisplayStyleOption value) => _working.General.DisplayStyle = value.Value;

    /// <summary>Shown once the selected language differs from the one the app is actually running with.</summary>
    public bool IsLanguageRestartHintVisible => !_isLoading && !string.Equals(SelectedLanguage?.CultureCode, _originalLanguage, StringComparison.Ordinal);

    /// <summary>Whether the "Import WinNUT settings…" button is shown: Windows only, and only if a file was found.</summary>
    public bool ShowImportButton { get; }

    [RelayCommand]
    private void ImportWinNutSettings()
    {
        if (_latestImportFile is null)
        {
            _notifications.Notify(Strings.Notify_Title_Info, Strings.Prefs_Import_NotFound, NotificationKind.Info);
            return;
        }

        try
        {
            var imported = WinNutSettingsImporter.Import(_latestImportFile, _working);
            CopyInto(_working, imported);
            LoadFromWorking();
            _notifications.Notify(
                Strings.Notify_Title_Info,
                string.Format(CultureInfo.CurrentCulture, Strings.Prefs_Import_Success, _latestImportFile),
                NotificationKind.Info);
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Failed to import WinNUT settings from {Path}.", _latestImportFile);
            _notifications.Notify(Strings.Notify_Title_Error, Strings.Prefs_Import_NotFound, NotificationKind.Error);
        }
    }

    // ---- Update ---------------------------------------------------------------------------------------------------

    [ObservableProperty]
    private bool _checkAtStart;

    partial void OnCheckAtStartChanged(bool value) => _working.Update.CheckAtStart = value;

    [ObservableProperty]
    private UpdateIntervalOption _selectedCheckInterval = null!;

    partial void OnSelectedCheckIntervalChanged(UpdateIntervalOption value) => _working.Update.AutoCheckIntervalDays = value.Days;

    [ObservableProperty]
    private UpdateChannelOption _selectedChannel = null!;

    partial void OnSelectedChannelChanged(UpdateChannelOption value) => _working.Update.Channel = value.Value;

    [RelayCommand]
    private async Task CheckNowAsync()
    {
        var currentVersion = ReleaseVersion.FromAssembly(typeof(SettingsViewModel).Assembly);
        var result = await _updateChecker.CheckAsync(currentVersion, SelectedChannel.Value).ConfigureAwait(true);

        if (result.Error is not null)
        {
            _notifications.Notify(
                Strings.Notify_Title_Error,
                string.Format(CultureInfo.CurrentCulture, Strings.Update_CheckFailed, result.Error),
                NotificationKind.Error);
        }
        else if (result.IsUpdateAvailable)
        {
            await _navigator.ShowUpdateAvailableAsync(result).ConfigureAwait(true);
        }
        else
        {
            _notifications.Notify(Strings.Notify_Title_Info, Strings.Update_NoUpdate, NotificationKind.Info);
        }
    }

    // ---- Validation / Save / Apply / Cancel ------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private bool _hasErrors;

    private bool CanSaveOrApply() => !HasErrors;

    /// <summary>The Connection tab has a validation problem (its header shows a marker).</summary>
    [ObservableProperty]
    private bool _hasConnectionErrors;

    /// <summary>The Calibration tab has a validation problem.</summary>
    [ObservableProperty]
    private bool _hasCalibrationErrors;

    /// <summary>The Shutdown options (Power) tab has a validation problem.</summary>
    [ObservableProperty]
    private bool _hasPowerErrors;

    /// <summary>The Rules tab has a validation problem.</summary>
    [ObservableProperty]
    private bool _hasRulesErrors;

    /// <summary>The History tab has a validation problem.</summary>
    [ObservableProperty]
    private bool _hasHistoryErrors;

    /// <summary>
    /// Shown next to the disabled OK/Apply buttons: why they are disabled and on which tabs the problems are, since the
    /// tab that is open may not be one of them. <see langword="null"/> while the settings are valid.
    /// </summary>
    [ObservableProperty]
    private string? _invalidSettingsText;

    private void UpdateTabErrors(IReadOnlyList<SettingsValidationProblem> problems)
    {
        bool Any(string prefix) => problems.Any(p => p.PropertyPath.StartsWith(prefix, StringComparison.Ordinal));

        HasConnectionErrors = Any("Connection.");
        HasCalibrationErrors = Any("Calibration.");
        HasPowerErrors = Any("Power.");
        HasRulesErrors = Any("Actions.");
        HasHistoryErrors = Any("History.");

        if (problems.Count == 0)
        {
            InvalidSettingsText = null;
            return;
        }

        var tabs = new List<string>();
        if (HasConnectionErrors)
        {
            tabs.Add(Strings.Prefs_Connection_Tab);
        }

        if (HasCalibrationErrors)
        {
            tabs.Add(Strings.Prefs_Calibration_Tab);
        }

        if (HasPowerErrors)
        {
            tabs.Add(Strings.Prefs_Power_Tab);
        }

        if (HasRulesErrors)
        {
            tabs.Add(Strings.Prefs_Rules_Tab);
        }

        if (HasHistoryErrors)
        {
            tabs.Add(Strings.Prefs_History_Tab);
        }

        InvalidSettingsText = tabs.Count == 0
            ? Strings.Prefs_InvalidSettings
            : string.Format(
                CultureInfo.CurrentCulture,
                Strings.Prefs_InvalidSettings_Tabs,
                tabs.Aggregate((names, next) => string.Format(CultureInfo.CurrentCulture, Strings.Prefs_InvalidSettings_TabJoin, names, next)));
    }

    [RelayCommand(CanExecute = nameof(CanSaveOrApply))]
    private async Task SaveAsync()
    {
        await CommitAsync().ConfigureAwait(true);
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand(CanExecute = nameof(CanSaveOrApply))]
    private async Task ApplyAsync() => await CommitAsync().ConfigureAwait(true);

    /// <summary>Whether the working copy differs from the settings as last loaded or saved (Save/Apply).</summary>
    public bool HasUnsavedChanges => !_working.ContentEquals(_saved);

    /// <summary>
    /// Whether the window may close without saving: <see langword="true"/> right away if nothing changed, otherwise only
    /// if the user confirms discarding the changes (through <see cref="ConfirmAsync"/>). Used by Cancel, Escape and the
    /// window's own close button.
    /// </summary>
    public async Task<bool> ConfirmDiscardChangesAsync() =>
        !HasUnsavedChanges
        || await ConfirmAsync(Strings.Prefs_DiscardChanges_Title, Strings.Prefs_DiscardChanges_Message).ConfigureAwait(true);

    [RelayCommand]
    private async Task CancelAsync()
    {
        if (await ConfirmDiscardChangesAsync().ConfigureAwait(true))
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task CommitAsync()
    {
        var toSave = _working.Clone();
        _settingsService.Save(toSave);
        WasSaved = true;
        _saved = toSave.Clone();

        if (IsStartWithSystemSupported)
        {
            // A Linux AppImage runs from a per-run mount point, so ProcessPath is not stable there; APPIMAGE is the
            // .AppImage file itself (which Velopack replaces in place on update). Windows installs run from
            // %LocalAppData%\CocoNut\current\, a path that stays the same across updates.
            var appImagePath = Environment.GetEnvironmentVariable("APPIMAGE");
            var executablePath = string.IsNullOrEmpty(appImagePath) ? Environment.ProcessPath ?? string.Empty : appImagePath;
            _autoStartService.SetEnabled(toSave.General.StartWithOs, executablePath);
        }

        var connectionChanged = !ConnectionEquals(_lastAppliedConnection, toSave.Connection)
            || _lastAppliedNominalFrequency != toSave.Calibration.InputFrequencyNominal;

        if (connectionChanged)
        {
            if (string.IsNullOrWhiteSpace(toSave.Connection.Host))
            {
                await _monitor.StopAsync().ConfigureAwait(true);
            }
            else
            {
                try
                {
                    await _monitor.StartAsync(toSave.Connection, toSave.Calibration.InputFrequencyNominal).ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to restart the UPS monitor after a settings change.");
                }
            }

            _lastAppliedConnection = toSave.Clone().Connection;
            _lastAppliedNominalFrequency = toSave.Calibration.InputFrequencyNominal;
        }
    }

    private static bool ConnectionEquals(ConnectionSettings a, ConnectionSettings b) =>
        string.Equals(a.Host, b.Host, StringComparison.Ordinal)
        && a.Port == b.Port
        && string.Equals(a.UpsName, b.UpsName, StringComparison.Ordinal)
        && a.PollIntervalMs == b.PollIntervalMs
        && string.Equals(a.Username, b.Username, StringComparison.Ordinal)
        && string.Equals(a.Password, b.Password, StringComparison.Ordinal)
        && a.AutoReconnect == b.AutoReconnect;

    private static void CopyInto(AppSettings target, AppSettings source)
    {
        target.Connection = source.Connection;
        target.Calibration = source.Calibration;
        target.Power = source.Power;
        target.General = source.General;
        target.Logging = source.Logging;
        target.Update = source.Update;
        target.History = source.History;
    }

    private void Revalidate()
    {
        var problems = AppSettingsValidator.Validate(_working);

        string? Find(string propertyPath)
        {
            foreach (var problem in problems)
            {
                if (string.Equals(problem.PropertyPath, propertyPath, StringComparison.Ordinal))
                {
                    return Strings.ResourceManager.GetString(problem.ErrorKey, Strings.Culture) ?? problem.ErrorKey;
                }
            }

            return null;
        }

        HostError = Find("Connection.Host");
        PortError = Find("Connection.Port");
        PollIntervalError = Find("Connection.PollIntervalMs");
        InputVoltageRangeError = Find("Calibration.InputVoltageMin");
        InputFrequencyRangeError = Find("Calibration.InputFrequencyMin");
        OutputVoltageRangeError = Find("Calibration.OutputVoltageMin");
        LoadRangeError = Find("Calibration.LoadMin");
        BatteryVoltageRangeError = Find("Calibration.BatteryVoltageMin");
        BatteryChargeFloorError = Find("Power.BatteryChargeFloor");
        RuntimeFloorError = Find("Power.RuntimeFloorSeconds");
        StopDelayError = Find("Power.StopDelaySeconds");
        ExtendDelayError = Find("Power.ExtendDelaySeconds");
        HistoryRetentionError = Find("History.RetentionDays");
        HistorySampleIntervalError = Find("History.SampleIntervalSeconds");

        var ruleProblems = new List<string>?[Rules.Count];
        foreach (var problem in problems)
        {
            var index = RuleIndexOf(problem.PropertyPath);
            if (index >= 0 && index < ruleProblems.Length)
            {
                var message = Strings.ResourceManager.GetString(problem.ErrorKey, Strings.Culture) ?? problem.ErrorKey;
                var list = ruleProblems[index] ??= [];
                if (!list.Contains(message))
                {
                    list.Add(message);
                }
            }
        }

        for (var i = 0; i < Rules.Count; i++)
        {
            IReadOnlyList<string> messages = (IReadOnlyList<string>?)ruleProblems[i] ?? [];
            if (!Rules[i].Problems.SequenceEqual(messages))
            {
                Rules[i].Problems = messages;
            }
        }

        UpdateTabErrors(problems);
        HasErrors = problems.Count > 0;
    }

    private void LoadFromWorking()
    {
        _isLoading = true;
        try
        {
            LoadRules();

            Host = _working.Connection.Host;
            Port = _working.Connection.Port;
            UpsName = _working.Connection.UpsName;
            PollIntervalSeconds = _working.Connection.PollIntervalMs / 1000m;
            Username = _working.Connection.Username ?? string.Empty;
            Password = _working.Connection.Password ?? string.Empty;
            AutoReconnect = _working.Connection.AutoReconnect;

            InputVoltageMin = _working.Calibration.InputVoltageMin;
            InputVoltageMax = _working.Calibration.InputVoltageMax;
            OutputVoltageMin = _working.Calibration.OutputVoltageMin;
            OutputVoltageMax = _working.Calibration.OutputVoltageMax;
            InputFrequencyMin = _working.Calibration.InputFrequencyMin;
            InputFrequencyMax = _working.Calibration.InputFrequencyMax;
            InputFrequencyNominal = _working.Calibration.InputFrequencyNominal;
            LoadMin = _working.Calibration.LoadMin;
            LoadMax = _working.Calibration.LoadMax;
            BatteryVoltageMin = _working.Calibration.BatteryVoltageMin;
            BatteryVoltageMax = _working.Calibration.BatteryVoltageMax;

            LogToFile = _working.Logging.LogToFile;
            SelectedLogLevel = LogLevelOptions.FirstOrDefault(o => o.Value == _working.Logging.MinimumLevel) ?? LogLevelOptions[0];

            BatteryChargeFloor = _working.Power.BatteryChargeFloor;
            RuntimeFloorSeconds = _working.Power.RuntimeFloorSeconds;
            StopImmediately = _working.Power.StopImmediately;
            RespectFsd = _working.Power.RespectFsd;
            SelectedStopAction = StopActionOptions.FirstOrDefault(o => o.Value == _working.Power.StopAction) ?? StopActionOptions[0];
            StopDelaySeconds = _working.Power.StopDelaySeconds;
            AllowExtendDelay = _working.Power.AllowExtendDelay;
            ExtendDelaySeconds = _working.Power.ExtendDelaySeconds;

            HistoryEnabled = _working.History.Enabled;
            HistoryRetentionDays = _working.History.RetentionDays;
            HistorySampleIntervalSeconds = _working.History.SampleIntervalSeconds;

            StartWithSystem = _working.General.StartWithOs;
            MinimizeOnStart = _working.General.MinimizeOnStart;
            MinimizeToTray = _working.General.MinimizeToTray;
            CloseToTray = _working.General.CloseToTray;
            SelectedLanguage = LanguageOptions.FirstOrDefault(o => o.CultureCode == _working.General.Language) ?? LanguageOptions[0];
            SelectedTheme = ThemeOptions.FirstOrDefault(o => o.Value == _working.General.Theme) ?? ThemeOptions[0];
            SelectedDisplayStyle = DisplayStyleOptions.FirstOrDefault(o => o.Value == _working.General.DisplayStyle) ?? DisplayStyleOptions[0];

            CheckAtStart = _working.Update.CheckAtStart;
            SelectedCheckInterval = CheckIntervalOptions.FirstOrDefault(o => o.Days == _working.Update.AutoCheckIntervalDays) ?? CheckIntervalOptions[1];
            SelectedChannel = ChannelOptions.FirstOrDefault(o => o.Value == _working.Update.Channel) ?? ChannelOptions[0];
        }
        finally
        {
            _isLoading = false;
        }

        Revalidate();
        OnPropertyChanged(nameof(IsLanguageRestartHintVisible));
    }
}
