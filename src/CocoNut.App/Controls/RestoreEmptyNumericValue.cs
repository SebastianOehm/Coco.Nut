using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace CocoNut.App.Controls;

/// <summary>
/// Attached behavior: when a <see cref="NumericUpDown"/> with <c>RestoreEmptyNumericValue.IsEnabled="True"</c> loses
/// the keyboard focus while its field is empty, it shows its last value again.
/// </summary>
/// <remarks>
/// The settings view models bind every field to a non-nullable number, so the null an emptied field produces never
/// reaches the view model: it keeps the previous value and saves it, while the field looks empty and shows no error.
/// Showing that value again makes the field match what will be saved. The behavior remembers the last non-empty value
/// itself: re-reading the binding does not work, because the binding sees no change in its source. Enabled for every
/// NumericUpDown by a style in <c>App.axaml</c>.
/// </remarks>
public static class RestoreEmptyNumericValue
{
    /// <summary>Turns the behavior on for a NumericUpDown.</summary>
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<NumericUpDown, bool>("IsEnabled", typeof(RestoreEmptyNumericValue));

    private static readonly AttachedProperty<decimal?> LastValueProperty =
        AvaloniaProperty.RegisterAttached<NumericUpDown, decimal?>("LastValue", typeof(RestoreEmptyNumericValue));

    static RestoreEmptyNumericValue()
    {
        IsEnabledProperty.Changed.AddClassHandler<NumericUpDown>(OnIsEnabledChanged);
        NumericUpDown.ValueProperty.Changed.AddClassHandler<NumericUpDown>(OnValueChanged);
    }

    public static bool GetIsEnabled(NumericUpDown control) => control.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(NumericUpDown control, bool value) => control.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(NumericUpDown control, AvaloniaPropertyChangedEventArgs e)
    {
        control.LostFocus -= OnLostFocus;
        if (e.NewValue is true)
        {
            control.LostFocus += OnLostFocus;
            control.SetValue(LastValueProperty, control.Value);
        }
    }

    private static void OnValueChanged(NumericUpDown control, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.NewValue is decimal value && GetIsEnabled(control))
        {
            control.SetValue(LastValueProperty, value);
        }
    }

    private static void OnLostFocus(object? sender, RoutedEventArgs e)
    {
        // LostFocus bubbles up from the inner text box; focus may only have moved within the control.
        if (sender is NumericUpDown control && !control.IsKeyboardFocusWithin)
        {
            Restore(control);
        }
    }

    private static void Restore(NumericUpDown control)
    {
        if (control.Value is null && control.GetValue(LastValueProperty) is { } lastValue)
        {
            control.Value = lastValue;
        }
    }
}
