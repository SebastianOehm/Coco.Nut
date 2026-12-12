using Avalonia.Controls;
using Avalonia.Threading;
using CocoNut.App.ViewModels;

namespace CocoNut.App.Views;

/// <summary>
/// Settings window (WinNUT's <c>Pref_Gui.vb</c>). The code-behind only wires
/// <see cref="SettingsViewModel.ConfirmAsync"/> to a real <see cref="ConfirmDialogWindow"/> owned by this window
/// (the view model cannot reference a window itself and stay unit testable), closes this window when the view model
/// asks to, and asks before the window's own close button discards unsaved changes; every other behaviour lives in
/// <see cref="SettingsViewModel"/>.
/// </summary>
public partial class SettingsWindow : Window
{
    /// <summary>Set once the user has agreed to discard the changes, so the close that follows is not asked about again.</summary>
    private bool _discardConfirmed;

    public SettingsWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Closing += OnClosing;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is not SettingsViewModel viewModel)
        {
            return;
        }

        viewModel.ConfirmAsync = (title, message) => ConfirmDialogWindow.ShowAsync(this, title, message);
        viewModel.CloseRequested += (_, _) => Close();
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        // Only the user's own close (the title bar button, Alt+F4): Cancel, Escape and Save close programmatically after
        // the view model has decided, and an application or OS shutdown must never be held up by a dialog.
        if (_discardConfirmed
            || e.IsProgrammatic
            || e.CloseReason != WindowCloseReason.WindowClosing
            || DataContext is not SettingsViewModel { HasUnsavedChanges: true } viewModel)
        {
            return;
        }

        e.Cancel = true;
        Dispatcher.UIThread.Post(async () =>
        {
            if (await viewModel.ConfirmDiscardChangesAsync().ConfigureAwait(true))
            {
                _discardConfirmed = true;
                Close();
            }
        });
    }
}
