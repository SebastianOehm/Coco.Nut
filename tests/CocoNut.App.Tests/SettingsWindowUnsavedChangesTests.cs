using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using CocoNut.App.Views;

namespace CocoNut.App.Tests;

/// <summary>Cancel, Escape and the close button ask before discarding changes, and only when there are any.</summary>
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
}
