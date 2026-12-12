using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CocoNut.App.Views;

namespace CocoNut.App.Tests;

/// <summary>Cancel, Escape and the close button ask before discarding changes, and only when there are any; a shutdown never asks.</summary>
public class SettingsWindowUnsavedChangesTests
{
    [AvaloniaFact]
    public void Opening_the_window_and_looking_at_every_tab_is_not_a_change()
    {
        // The bindings of the real window (drop-downs, number fields, the rule editor) must not write anything back
        // on their own, or Cancel would ask about changes nobody made.
        var vm = SettingsWindowRulesTests.CreateViewModel(SettingsWindowRulesTests.SettingsWithSampleRules());
        var window = new SettingsWindow { DataContext = vm };
        window.Show();
        var tabs = window.GetVisualDescendants().OfType<TabControl>().First();

        for (var i = 0; i < tabs.ItemCount; i++)
        {
            tabs.SelectedIndex = i;
            window.UpdateLayout();
        }

        foreach (var rule in vm.Rules)
        {
            vm.SelectedRule = rule;
            window.UpdateLayout();
        }

        Assert.False(vm.HasUnsavedChanges);
    }

    [AvaloniaFact]
    public void Escape_with_changes_asks_and_keeps_the_window_open_when_declined()
    {
        var vm = SettingsWindowRulesTests.CreateViewModel(new CocoNut.Core.Settings.AppSettings());
        var window = new SettingsWindow { DataContext = vm };
        window.Show();
        var asked = 0;
        vm.ConfirmAsync = (_, _) => { asked++; return Task.FromResult(false); };

        vm.Host = "edited";
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);

        Assert.Equal(1, asked);
        Assert.True(window.IsVisible);
    }

    [AvaloniaFact]
    public void Escape_without_changes_closes_without_asking()
    {
        var vm = SettingsWindowRulesTests.CreateViewModel(new CocoNut.Core.Settings.AppSettings());
        var window = new SettingsWindow { DataContext = vm };
        window.Show();
        var asked = 0;
        vm.ConfirmAsync = (_, _) => { asked++; return Task.FromResult(false); };

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);

        Assert.Equal(0, asked);
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public void Close_button_with_changes_asks_and_keeps_the_window_open_when_declined()
    {
        var (window, vm) = Show();
        var asked = 0;
        vm.ConfirmAsync = (_, _) => { asked++; return Task.FromResult(false); };
        vm.Host = "edited";

        var cancelled = CloseAsTheUserWould(window, WindowCloseReason.WindowClosing);
        Dispatcher.UIThread.RunJobs();

        Assert.True(cancelled);
        Assert.Equal(1, asked);
        Assert.True(window.IsVisible);
    }

    [AvaloniaFact]
    public void Close_button_with_changes_closes_after_one_confirmation()
    {
        var (window, vm) = Show();
        var asked = 0;
        vm.ConfirmAsync = (_, _) => { asked++; return Task.FromResult(true); };
        vm.Host = "edited";

        CloseAsTheUserWould(window, WindowCloseReason.WindowClosing);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, asked);
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public void Close_button_without_changes_closes_without_asking()
    {
        var (window, vm) = Show();
        var asked = 0;
        vm.ConfirmAsync = (_, _) => { asked++; return Task.FromResult(false); };

        var cancelled = CloseAsTheUserWould(window, WindowCloseReason.WindowClosing);
        Dispatcher.UIThread.RunJobs();

        Assert.False(cancelled);
        Assert.Equal(0, asked);
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public void Application_shutdown_closes_with_changes_without_asking()
    {
        var (window, vm) = Show();
        var asked = 0;
        vm.ConfirmAsync = (_, _) => { asked++; return Task.FromResult(false); };
        vm.Host = "edited";

        var cancelled = CloseAsTheUserWould(window, WindowCloseReason.ApplicationShutdown);
        Dispatcher.UIThread.RunJobs();

        Assert.False(cancelled);
        Assert.Equal(0, asked);
    }

    private static (SettingsWindow Window, CocoNut.App.ViewModels.SettingsViewModel ViewModel) Show()
    {
        var vm = SettingsWindowRulesTests.CreateViewModel(new CocoNut.Core.Settings.AppSettings());
        var window = new SettingsWindow { DataContext = vm };
        window.Show();
        return (window, vm);
    }

    /// <summary>
    /// Raises a close the way the platform does when the user clicks the title bar's close button (or the OS shuts
    /// down): through the window implementation's internal Closing callback, so the close is not programmatic, unlike
    /// <see cref="Window.Close()"/>. Returns whether the window cancelled it.
    /// </summary>
    private static bool CloseAsTheUserWould(Window window, WindowCloseReason reason)
    {
        var property = typeof(IWindowImpl).GetProperty(
            "Closing", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        var closing = Assert.IsType<Func<WindowCloseReason, bool>>(property?.GetValue(window.PlatformImpl));
        return closing(reason);
    }
}
