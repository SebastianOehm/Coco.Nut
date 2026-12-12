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
        var window = new SettingsWindow { DataContext = vm };
        window.Show();
        var tabs = window.GetVisualDescendants().OfType<TabControl>().First();

        var unnamed = new List<string>();
        var checkedInputs = new HashSet<Control>();
        void Check(string where)
        {
            window.UpdateLayout();
            foreach (var input in window.GetVisualDescendants()
                         .OfType<Control>()
                         .Where(c => c is TextBox or NumericUpDown or ComboBox && c.TemplatedParent is null && c.IsEffectivelyVisible))
            {
                checkedInputs.Add(input);
                if (string.IsNullOrWhiteSpace(AutomationProperties.GetName(input)))
                {
                    unnamed.Add($"{where}: {input.GetType().Name}");
                }
            }
        }

        for (var i = 0; i < tabs.ItemCount; i++)
        {
            tabs.SelectedIndex = i;
            if (i == SettingsWindowRulesTests.RulesTabIndex)
            {
                // The rule editor shows different fields per trigger and action kind; the sample rules cover every kind.
                foreach (var rule in vm.Rules)
                {
                    vm.SelectedRule = rule;
                    Check($"rule {rule.Name}");
                }
            }
            else
            {
                Check($"tab {i}");
            }
        }

        Assert.Empty(unnamed);
        // Guards against a filter that silently matches nothing: the eight tabs and the rule editor hold well over 40 inputs.
        Assert.True(checkedInputs.Count >= 40, $"only {checkedInputs.Count} inputs were checked");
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
