using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MetroBridge
{
    /// <summary>The languages found in the lang folders.</summary>
    public sealed class LanguageCatalog
    {
        public const string DefaultLocale = "en-US";
        private static readonly string[] BuiltIn = ["ko-KR", "en-US", "ja-JP"];

        private LanguageCatalog(IReadOnlyList<LanguageFile> languages) { Languages = languages; }

        /// <summary>The included languages first, then added ones by name.</summary>
        public IReadOnlyList<LanguageFile> Languages { get; }

        /// <summary>A language in a later folder replaces the same language in an earlier one.</summary>
        public static LanguageCatalog Load(params string[] folders) => new(folders
            .SelectMany(GetFiles)
            .Select(LanguageFile.TryLoad)
            .Where(file => file != null)
            .GroupBy(file => file.Locale, StringComparer.OrdinalIgnoreCase)
            .Select(files => files.Last())
            .OrderBy(file => BuiltInOrder(file.Locale))
            .ThenBy(file => file.DisplayName, StringComparer.InvariantCultureIgnoreCase)
            .ToList());

        public LanguageFile Find(string locale) =>
            Languages.FirstOrDefault(file => string.Equals(file.Locale, locale, StringComparison.OrdinalIgnoreCase));

        /// <summary>The closest language to the Windows display language, or English.</summary>
        public LanguageFile ResolveSystem(CultureInfo culture)
        {
            for (var current = culture; current.Name.Length > 0; current = current.Parent)
            {
                var match = Find(current.Name) ?? Languages.FirstOrDefault(file => IsSameOrChild(file.Locale, current.Name));
                if (match != null) return match;
            }
            return Find(DefaultLocale);
        }

        private static string[] GetFiles(string folder)
        {
            try { return Directory.GetFiles(folder, "*.json"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        }

        private static bool IsSameOrChild(string locale, string ancestor)
        {
            try
            {
                for (var current = CultureInfo.GetCultureInfo(locale); current.Name.Length > 0; current = current.Parent)
                    if (string.Equals(current.Name, ancestor, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch (CultureNotFoundException) { }
            return false;
        }

        private static int BuiltInOrder(string locale)
        {
            int index = Array.FindIndex(BuiltIn, name => string.Equals(name, locale, StringComparison.OrdinalIgnoreCase));
            return index < 0 ? BuiltIn.Length : index;
        }
    }
}
