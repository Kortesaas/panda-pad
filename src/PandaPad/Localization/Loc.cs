using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;
using PandaPad.Core.Keys;

namespace PandaPad.Localization
{
    /// <summary>
    /// Runtime-switchable string table. XAML binds through <see cref="T"/>, which
    /// listens for language changes so the whole UI updates without restarting.
    /// </summary>
    public sealed class Loc : INotifyPropertyChanged
    {
        public static Loc Instance { get; } = new();

        public UiLanguage Language { get; private set; } = UiLanguage.English;

        public event PropertyChangedEventHandler? PropertyChanged;
        public event EventHandler? LanguageChanged;

        public string this[string key] => Get(key);

        public void SetLanguage(UiLanguage language)
        {
            if (Language == language)
                return;
            Language = language;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }

        public string Get(string key)
        {
            var table = Language == UiLanguage.German ? Strings.German : Strings.English;
            if (table.TryGetValue(key, out var s))
                return s;
            return Strings.English.TryGetValue(key, out var en) ? en : "⟨" + key + "⟩";
        }

        public string Format(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, Get(key), args);

        public static string T(string key) => Instance.Get(key);
        public static string F(string key, params object[] args) => Instance.Format(key, args);

        public static UiLanguage SystemLanguage() =>
            CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de" ? UiLanguage.German : UiLanguage.English;
    }

    /// <summary>XAML: Text="{loc:T Apply}"</summary>
    [MarkupExtensionReturnType(typeof(object))]
    public sealed class TExtension : MarkupExtension
    {
        public string Key { get; set; }

        public TExtension(string key) { Key = key; }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            var binding = new Binding($"[{Key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay };
            return binding.ProvideValue(serviceProvider);
        }
    }
}
