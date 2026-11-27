using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Koda.Helpers;

/// <summary>
/// The wheel over a volume slider changes the volume, one notch at a time. The slider keeps
/// the pointer's wheel from reaching the page underneath, so scrolling over the volume does
/// not also move the page it sits on.
///
/// <c>helpers:VolumeWheel.Enabled="True"</c> on any volume slider.
/// </summary>
public static class VolumeWheel
{
    /// <summary>How much one wheel notch moves the slider, in its own 0-100 units.</summary>
    private const double Step = 5;

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(VolumeWheel), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);

    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs args)
    {
        if (d is not Slider slider || !(bool)args.NewValue)
        {
            return;
        }

        slider.AddHandler(
            UIElement.PointerWheelChangedEvent,
            new PointerEventHandler(OnWheel),
            handledEventsToo: true);
    }

    private static void OnWheel(object sender, PointerRoutedEventArgs args)
    {
        if (sender is not Slider { IsEnabled: true, Visibility: Visibility.Visible } slider)
        {
            return;
        }

        var point = args.GetCurrentPoint(slider);
        if (point.Properties.IsHorizontalMouseWheel)
        {
            return;
        }

        var delta = point.Properties.MouseWheelDelta;
        if (delta == 0)
        {
            return;
        }

        var next = Math.Clamp(
            slider.Value + (delta > 0 ? Step : -Step),
            slider.Minimum,
            slider.Maximum);
        if (next != slider.Value)
        {
            slider.Value = next;
        }

        // The wheel belongs to the volume while it is over it, even at either end.
        args.Handled = true;
    }
}
