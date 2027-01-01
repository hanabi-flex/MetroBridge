using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MetroBridge.App.Services;

/// <summary>
/// The Windows default font follows the Windows language, so Japanese on a Korean computer would use the kana of a Korean
/// font. This order gives Latin, Japanese and Korean characters their own font in every language.
/// </summary>
internal static class AppFont
{
    public static FontFamily Family { get; } = new("Segoe UI Variable, Segoe UI, Yu Gothic UI, Malgun Gothic");

    /// <summary>Must run before the first window is created.</summary>
    public static void Apply(ResourceDictionary resources)
    {
        resources["ContentControlThemeFontFamily"] = Family;
        // The text styles name their font directly and are sealed, so each is replaced by one based on it.
        foreach (string key in new[] { "CaptionTextBlockStyle", "BodyTextBlockStyle", "BodyStrongTextBlockStyle", "SubtitleTextBlockStyle", "TitleTextBlockStyle", "PageTitle", "Secondary" })
            resources[key] = new Style(typeof(TextBlock)) { BasedOn = (Style)resources[key], Setters = { new Setter(TextBlock.FontFamilyProperty, Family) } };
    }
}
