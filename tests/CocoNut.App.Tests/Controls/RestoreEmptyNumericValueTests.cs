using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using CocoNut.App.Views;
using CocoNut.Core.Settings;

namespace CocoNut.App.Tests.Controls;

/// <summary>An emptied number field in Settings must not look empty while the previous value is kept and saved.</summary>
public class RestoreEmptyNumericValueTests
{
    [AvaloniaFact]
    public void An_emptied_field_shows_the_bound_value_again_when_it_loses_focus()
    {
        var vm = SettingsWindowRulesTests.CreateViewModel(new AppSettings());
        var window = new SettingsWindow { DataContext = vm };
        window.Show();

        var port = window.GetVisualDescendants().OfType<NumericUpDown>().First();
        var portText = port.GetVisualDescendants().OfType<TextBox>().First();
        Assert.Equal(vm.Port, port.Value);
        var original = vm.Port;

        Assert.True(portText.Focus());
        port.Value = null;
        Assert.Equal(original, vm.Port); // the null never reaches the non-nullable view model property

        Assert.True(window.GetVisualDescendants().OfType<TextBox>().First(t => t != portText).Focus());

        Assert.Equal(original, port.Value);
        Assert.Equal(original, vm.Port);
    }

    [AvaloniaFact]
    public void A_field_with_a_value_is_left_alone_when_it_loses_focus()
    {
        var vm = SettingsWindowRulesTests.CreateViewModel(new AppSettings());
        var window = new SettingsWindow { DataContext = vm };
        window.Show();

        var port = window.GetVisualDescendants().OfType<NumericUpDown>().First();
        var portText = port.GetVisualDescendants().OfType<TextBox>().First();

        Assert.True(portText.Focus());
        port.Value = 1234;
        Assert.True(window.GetVisualDescendants().OfType<TextBox>().First(t => t != portText).Focus());

        Assert.Equal(1234m, port.Value);
        Assert.Equal(1234m, vm.Port);
    }
}
