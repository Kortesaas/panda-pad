using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace PandaPad.Infrastructure
{
    public sealed class BoolToVisibility : IValueConverter
    {
        public bool Invert { get; set; }
        public object Convert(object value, Type t, object p, CultureInfo c) => (value is true) ^ Invert ? Visibility.Visible : Visibility.Collapsed;
        public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
    }

    public sealed class NullToVisibility : IValueConverter
    {
        public bool Invert { get; set; }
        public object Convert(object value, Type t, object p, CultureInfo c)
        {
            bool has = value != null && !(value is string s && s.Length == 0);
            return has ^ Invert ? Visibility.Visible : Visibility.Collapsed;
        }
        public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
    }

    public sealed class ColorToBrush : IValueConverter
    {
        public object Convert(object value, Type t, object p, CultureInfo c) => value is Color col ? new SolidColorBrush(col) : Brushes.Transparent;
        public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
    }

    /// <summary>Resource key (e.g. "I.Music") → Geometry.</summary>
    public sealed class IconKeyToGeometry : IValueConverter
    {
        public object? Convert(object value, Type t, object p, CultureInfo c) =>
            value is string key ? Application.Current.TryFindResource(key) as Geometry : null;
        public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
    }

    public sealed class EqualsToBool : IValueConverter
    {
        public object Convert(object value, Type t, object p, CultureInfo c) => Equals(value?.ToString(), p?.ToString());
        public object? ConvertBack(object value, Type t, object p, CultureInfo c) => value is true ? Enum.Parse(t, p.ToString()) : Binding.DoNothing;
    }
}

namespace PandaPad.Infrastructure
{
    public sealed class Neg : System.Windows.Data.IValueConverter
    {
        public static readonly Neg Instance = new();
        public object Convert(object value, System.Type t, object p, System.Globalization.CultureInfo c) => !(value is true);
        public object ConvertBack(object value, System.Type t, object p, System.Globalization.CultureInfo c) => !(value is true);
    }

    public sealed class ExpandAngle : System.Windows.Data.IValueConverter
    {
        public static readonly ExpandAngle Instance = new();
        public object Convert(object value, System.Type t, object p, System.Globalization.CultureInfo c) => value is true ? 90.0 : 0.0;
        public object ConvertBack(object value, System.Type t, object p, System.Globalization.CultureInfo c) => throw new System.NotSupportedException();
    }
}
