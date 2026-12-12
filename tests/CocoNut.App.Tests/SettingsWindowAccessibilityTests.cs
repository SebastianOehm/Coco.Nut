using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using CocoNut.App.Views;
using CocoNut.Localization;

namespace CocoNut.App.Tests;

/// <summary>Every input in Settings has a name a screen reader can announce; a label above it is not enough.</summary>
public class SettingsWindowAccessibilityTests
{
    public SettingsWindowAccessibilityTests() => Strings.Culture = CultureInfo.GetCultureInfo("en");

    [AvaloniaFact]
    public void Every_input_on_every_tab_has_an_accessible_name()
    {
        var vm = SettingsWindowRulesTests.CreateViewModel(SettingsWindowRulesTests.SettingsWithSampleRules());
        vm.SelectedRule = vm.Rules[0];
        var window = new SettingsWindow { DataContext = vm };
        window.Show();
        var tabs = window.GetVisualDescendants().OfType<TabControl>().First();

        var unnamed = new List<string>();
        for (var i = 0; i < tabs.ItemCount; i++)
        {
            tabs.SelectedIndex = i;
            window.UpdateLayout();
            unnamed.AddRange(
                window.GetVisualDescendants()
                    .OfType<Control>()
                    .Where(c => c is TextBox or NumericUpDown or ComboBox && c.TemplatedParent is null && c.IsEffectivelyVisible)
                    .Where(c => string.IsNullOrWhiteSpace(AutomationProperties.GetName(c)))
                    .Select(c => $"tab {i}: {c.GetType().Name}"));
        }

        Assert.Empty(unnamed);
    }

    [AvaloniaFact]
    public void A_calibration_field_is_named_after_its_row_and_column()
    {
        var vm = SettingsWindowRulesTests.CreateViewModel(new CocoNut.Core.Settings.AppSettings());
        var window = new SettingsWindow { DataContext = vm };
        window.Show();
        window.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = 1;
        window.UpdateLayout();

        var names = window.GetVisualDescendants().OfType<NumericUpDown>().Select(AutomationProperties.GetName).ToList();

        Assert.Contains($"{Strings.Prefs_Calibration_InputVoltage}, {Strings.Prefs_Calibration_Min}", names);
        Assert.Contains($"{Strings.Prefs_Calibration_Load}, {Strings.Prefs_Calibration_Max}", names);
    }
}
