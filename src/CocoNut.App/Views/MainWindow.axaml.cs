using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CocoNut.App.Services;

namespace CocoNut.App.Views;

/// <summary>
/// Main window code-behind: the close-to-tray/minimize-to-tray window plumbing from <c>AppSettings.General</c>
/// (WinNUT's <c>WinNUT.vb</c> had the same close/minimize-to-tray behaviour) and keeping keyboard focus inside the
/// window; every other behaviour lives in <see cref="CocoNut.App.ViewModels.MainWindowViewModel"/>.
/// </summary>
public partial class MainWindow : Window
{
    private readonly ISettingsService? _settingsService;
    private readonly Action? _requestExit;

    /// <summary>Parameterless constructor for the XAML loader/previewer only; behaves as if closing always exits.</summary>
    public MainWindow() : this(null, null)
    {
    }

    public MainWindow(ISettingsService? settingsService, Action? requestExit)
    {
        _settingsService = settingsService;
        _requestExit = requestExit;
        InitializeComponent();
        Closing += OnClosing;
        Opened += (_, _) => EnsureFocusInside();
        Activated += (_, _) => EnsureFocusInside();
    }

    /// <summary>
    /// Gives the layout root the keyboard focus when nothing inside the window has it. Avalonia only handles Alt and the
    /// menu access keys (Alt+D for "Datei") while a descendant of the window is focused, and on its own nothing in this
    /// window is, so they never fired. The root is not a tab stop and shows no focus frame when focused from code.
    /// </summary>
    private void EnsureFocusInside()
    {
        if (FocusManager?.GetFocusedElement() is Visual focused && this.IsVisualAncestorOf(focused))
        {
            return;
        }

        LayoutRoot.Focus();
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        var closeToTray = _settingsService?.Current.General.CloseToTray ?? false;
        if (closeToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        // Not closing to tray: route through the app's single exit path (menu Exit/tray Exit use the same one)
        // instead of letting this Close() proceed directly, so AppHost disposal always happens the same way.
        e.Cancel = true;
        _requestExit?.Invoke();
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property != WindowStateProperty || WindowState != WindowState.Minimized)
        {
            return;
        }

        if (_settingsService?.Current.General.MinimizeToTray ?? false)
        {
            Hide();
        }
    }
}
