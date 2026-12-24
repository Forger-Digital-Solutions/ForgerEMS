using System;
using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using ForgerEMS.Linux.ViewModels;
using VentoyToolkitSetup.Wpf.Models;

namespace ForgerEMS.Linux.Views;

public static class Converters
{
    public static readonly IValueConverter Status =
        new FuncValueConverter<StatusKind, IBrush?>(kind => Brush(kind switch
        {
            StatusKind.Good => "GoodBrush",
            StatusKind.Attention => "AttentionBrush",
            StatusKind.Problem => "ProblemBrush",
            StatusKind.Busy => "BusyBrush",
            _ => "TextSecondaryBrush"
        }));

    public static readonly IValueConverter Severity =
        new FuncValueConverter<LogSeverity, IBrush?>(severity => Brush(severity switch
        {
            LogSeverity.Success => "GoodBrush",
            LogSeverity.Warning => "AttentionBrush",
            LogSeverity.Error => "ProblemBrush",
            _ => "TextSecondaryBrush"
        }));

    public static readonly IValueConverter Icon =
        new FuncValueConverter<string?, Geometry?>(key => key is null ? null : Find(key) as Geometry);

    public static readonly IValueConverter Bytes =
        new FuncValueConverter<long, string>(value => UsbTargetInfo.FormatBytes(value));

    private static IBrush? Brush(string key) => Find(key) as IBrush;

    private static object? Find(string key) =>
        Application.Current is { } app && app.TryGetResource(key, app.ActualThemeVariant, out var value) ? value : null;
}
