using System.Windows;
using System.Windows.Media;

namespace VentoyToolkitSetup.Wpf.Infrastructure;

/// <summary>The line icon shown beside a navigation rail entry.</summary>
public static class NavigationIcon
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.RegisterAttached(
        "Data", typeof(Geometry), typeof(NavigationIcon), new FrameworkPropertyMetadata(null));

    public static Geometry? GetData(DependencyObject element) => (Geometry?)element.GetValue(DataProperty);

    public static void SetData(DependencyObject element, Geometry? value) => element.SetValue(DataProperty, value);
}
