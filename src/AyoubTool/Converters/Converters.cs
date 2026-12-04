using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using AyoubTool.Models;

namespace AyoubTool.Converters;

public class ModuleToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is OperationModule active && parameter is string targetName &&
            Enum.TryParse<OperationModule>(targetName, out var target))
        {
            return active == target ? Visibility.Visible : Visibility.Collapsed;
        }
        return Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public class LogLevelToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is LogLevel lvl ? lvl switch
        {
            LogLevel.Success => new SolidColorBrush((Color)ColorConverter.ConvertFromString("#10B981")),
            LogLevel.Warning => new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F59E0B")),
            LogLevel.Error => new SolidColorBrush((Color)ColorConverter.ConvertFromString("#EF4444")),
            LogLevel.Command => new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00D9D6")),
            LogLevel.Output => new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CBD5E1")),
            _ => new SolidColorBrush((Color)ColorConverter.ConvertFromString("#93C5FD"))
        } : Brushes.White;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public class BoolToInstalledBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool ok = value is true;
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(ok ? "#10B981" : "#F59E0B"));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
