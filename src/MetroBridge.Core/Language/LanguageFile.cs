using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MetroBridge
{
    /// <summary>One lang\*.json file. docs/guide/translate.md describes the format.</summary>
    public sealed partial record LanguageFile(string Locale, string DisplayName, IReadOnlyDictionary<string, string> Strings)
    {
        public const int SupportedFormatVersion = 1;

        /// <summary>Returns null for a file that cannot be read or breaks the rules, which leaves it out of the list.</summary>
        public static LanguageFile TryLoad(string path)
        {
            try
            {
                using var stream = File.OpenRead(path);
                using var document = JsonDocument.Parse(stream);
                var root = document.RootElement;
                string locale = root.GetProperty("locale").GetString(), displayName = root.GetProperty("displayName").GetString();
                if (root.GetProperty("formatVersion").GetInt32() != SupportedFormatVersion || locale is null || !LocalePattern().IsMatch(locale)
                    || !string.Equals(locale, Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase)
                    || string.IsNullOrWhiteSpace(displayName)) return null;
                var strings = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var entry in root.GetProperty("strings").EnumerateObject())
                    // Anything but text counts as missing, so the English text is shown instead.
                    if (entry.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(entry.Value.GetString()))
                        strings[entry.Name] = entry.Value.GetString();
                return new LanguageFile(locale, displayName, strings);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException
                or InvalidOperationException or FormatException)
            {
                return null;
            }
        }

        [GeneratedRegex("^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*$")]
        private static partial Regex LocalePattern();
    }
}
