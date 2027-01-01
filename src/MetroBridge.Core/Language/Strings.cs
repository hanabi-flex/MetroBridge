using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace MetroBridge
{
    /// <summary>
    /// Finds text by key in the chosen language. XAML binds with {x:Bind Strings.Get('key'), Mode=OneWay}; changing the
    /// language raises PropertyChanged, which evaluates every binding again. Reading is safe on any thread.
    /// </summary>
    public sealed partial class Strings : INotifyPropertyChanged
    {
        /// <summary>The language setting that follows the Windows display language.</summary>
        public const string SystemLanguage = "system";
        private readonly CultureInfo systemCulture;
        private readonly LanguageFile fallback;
        private volatile LanguageFile current;

        /// <summary>Used by the whole program, also for errors and log entries. Shows keys until the program loads its languages.</summary>
        public static Strings Current { get; set; } = new(LanguageCatalog.Load(), CultureInfo.InvariantCulture, SystemLanguage);

        public Strings(LanguageCatalog catalog, CultureInfo systemCulture, string language)
        {
            Catalog = catalog;
            this.systemCulture = systemCulture;
            fallback = catalog.Find(LanguageCatalog.DefaultLocale);
            Apply(language);
        }

        public event PropertyChangedEventHandler PropertyChanged;
        public LanguageCatalog Catalog { get; }
        /// <summary>The chosen setting: "system" or a language code.</summary>
        public string Language { get; private set; }
        /// <summary>The code of the language that is shown.</summary>
        public string Locale => current?.Locale ?? LanguageCatalog.DefaultLocale;

        public void SetLanguage(string language)
        {
            Apply(language);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }

        /// <summary>A missing text, or one whose placeholders differ from the English one, is shown in English. Without that the key is shown.</summary>
        public string Get(string key)
        {
            var shown = current;
            string english = null;
            fallback?.Strings.TryGetValue(key, out english);
            if (shown != null && shown.Strings.TryGetValue(key, out string text)
                && (english == null || ReferenceEquals(shown, fallback) || Names(text).SetEquals(Names(english)))) return text;
            return english ?? key;
        }

        /// <summary>Replaces placeholders such as {port} by name. A placeholder without a value stays as it is.</summary>
        public string Format(string key, params (string Name, object Value)[] values) => Placeholder().Replace(Get(key), match =>
        {
            foreach (var (name, value) in values)
                if (name == match.Groups[1].Value) return value?.ToString() ?? "";
            return match.Value;
        });

        private void Apply(string language)
        {
            // A language whose file is gone falls back to the system language.
            var chosen = language == SystemLanguage ? null : Catalog.Find(language);
            Language = chosen?.Locale ?? SystemLanguage;
            current = chosen ?? Catalog.ResolveSystem(systemCulture);
        }

        private static HashSet<string> Names(string text) => Placeholder().Matches(text).Select(match => match.Groups[1].Value).ToHashSet();

        [GeneratedRegex(@"\{([^{}]*)\}")]
        private static partial Regex Placeholder();
    }
}
