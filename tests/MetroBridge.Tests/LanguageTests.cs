using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MetroBridge;
using MetroBridge.Jrets;

// Languages, preferences and the update check. Nothing here uses the network.
internal static partial class LanguageTests
{
    public static IEnumerable<KeyValuePair<string, Action>> All => new Dictionary<string, Action>
    {
        ["language files have the same texts and placeholders"] = ShippedFiles,
        ["language choice, fallback and added files"] = Catalog,
        ["profile names follow the language"] = ProfileNames,
        ["JRETS functions held together are all named"] = Labels,
        ["preferences are saved and survive a damaged file"] = SavedPreferences,
        ["update check compares stable releases"] = UpdateCheck
    };

    public static LanguageCatalog Shipped() => LanguageCatalog.Load(Path.Combine(AppContext.BaseDirectory, "lang"));

    private static void ShippedFiles()
    {
        var languages = Shipped().Languages;
        Equal("ko-KR,en-US,ja-JP", string.Join(",", languages.Select(x => x.Locale)));
        var english = languages.Single(x => x.Locale == "en-US").Strings;
        foreach (var language in languages)
        {
            var different = english.Keys.ToHashSet();
            different.SymmetricExceptWith(language.Strings.Keys);
            True(different.Count == 0, language.Locale + " keys differ: " + string.Join(", ", different));
            foreach (var (key, text) in language.Strings)
            {
                True(Placeholders(text).SetEquals(Placeholders(english[key])), language.Locale + " placeholders of " + key);
                True(text.Count(x => x == '\n') == english[key].Count(x => x == '\n'), language.Locale + " lines of " + key);
                bool korean = text.Any(x => x is >= '가' and <= '힣'), kana = text.Any(x => x is >= 'ぁ' and <= 'ヿ' and not '・');
                True(!(korean && language.Locale != "ko-KR") && !(kana && language.Locale != "ja-JP"), language.Locale + " has another language in " + key);
            }
        }
    }

    private static void Catalog() => InFolder(folder =>
    {
        File.WriteAllText(Path.Combine(folder, "fr-FR.json"),
            """{"formatVersion":1,"locale":"fr-FR","displayName":"Français","strings":{"update.later":"Plus tard","update.body":"{latest} seulement"}}""");
        File.WriteAllText(Path.Combine(folder, "de-DE.json"), "{ damaged");
        File.WriteAllText(Path.Combine(folder, "it-IT.json"), """{"formatVersion":1,"locale":"es-ES","displayName":"Español","strings":{}}""");
        var catalog = LanguageCatalog.Load(Path.Combine(AppContext.BaseDirectory, "lang"), folder, Path.Combine(folder, "missing"));
        Equal("ko-KR,en-US,ja-JP,fr-FR", string.Join(",", catalog.Languages.Select(x => x.Locale)));
        foreach (var (culture, locale) in new[] { ("ko-KR", "ko-KR"), ("ja", "ja-JP"), ("fr-CA", "fr-FR"), ("en-GB", "en-US"), ("zh-CN", "en-US"), ("", "en-US") })
            Equal(locale, catalog.ResolveSystem(CultureInfo.GetCultureInfo(culture)).Locale);

        int raised = 0;
        var strings = new Strings(catalog, CultureInfo.GetCultureInfo("ko-KR"), Strings.SystemLanguage);
        strings.PropertyChanged += (sender, e) => raised++;
        Equal("나중에", strings.Get("update.later"));
        strings.SetLanguage("fr-FR");
        Equal(1, raised);
        Equal("Plus tard", strings.Get("update.later"));
        // A missing text and one without all the placeholders are shown in English.
        Equal("Skip this version", strings.Get("update.skip"));
        Equal("MetroBridge 2 is available. You are using 1.", strings.Format("update.body", ("latest", 2), ("current", 1)));
        Equal("no.such.key", strings.Get("no.such.key"));
        strings.SetLanguage("xx-XX");
        Equal(Strings.SystemLanguage, strings.Language);
        Equal("ko-KR", strings.Locale);
    });

    private static void ProfileNames()
    {
        var strings = new Strings(Shipped(), CultureInfo.InvariantCulture, "en-US");
        string Name(string locale, string key) => strings.Catalog.Find(locale).Strings[key];
        var settings = new Settings();
        settings.Profiles[0].Name = Name("ko-KR", "profiles.default.integer");
        settings.Profiles[1].Name = settings.ProfileName = Name("ja-JP", "profiles.default.fractional");
        settings.Profiles[2].Name = "311025";
        var renamed = settings.TranslateDefaultNames(strings);
        Equal(2, renamed.Count);
        Equal((Name("ko-KR", "profiles.default.integer"), Name("en-US", "profiles.default.integer")), renamed[0]);
        Equal(Name("en-US", "profiles.default.integer"), settings.Profiles[0].Name);
        Equal(Name("en-US", "profiles.default.fractional"), settings.ProfileName);
        Equal("311025", settings.Profiles[2].Name);
        settings.Validate();
        Equal(0, settings.TranslateDefaultNames(strings).Count);
        // Two profiles must never end up with the same name.
        settings.Profiles[2].Name = Name("ko-KR", "profiles.default.integer");
        Equal(0, settings.TranslateDefaultNames(strings).Count);
        settings.Validate();
    }

    private static void Labels()
    {
        string horns = ButtonMapping.Label(JretsAction.ElectronicHorn | JretsAction.AirHorn);
        Equal(ButtonMapping.Label(JretsAction.ElectronicHorn) + " + " + ButtonMapping.Label(JretsAction.AirHorn), horns);
        foreach (var action in Enum.GetValues<JretsAction>()) True(ButtonMapping.Label(action) != "jrets.action." + action, "name of " + action);
    }

    private static void SavedPreferences() => InFolder(folder =>
    {
        string path = Path.Combine(folder, "new", Preferences.FileName);
        var first = Preferences.Load(path);
        True(first.CheckUpdates && first.Language == Strings.SystemLanguage && first.SkippedVersion == "", "defaults");
        new Preferences { Language = "ja-JP", CheckUpdates = false, SkippedVersion = "1.2.3" }.Save(path);
        var loaded = Preferences.Load(path);
        True(!loaded.CheckUpdates && loaded.Language == "ja-JP" && loaded.SkippedVersion == "1.2.3", "saved values");
        foreach (string damaged in new[] { "", "null", "[]", "{\"CheckUpdates\":5}" })
        {
            File.WriteAllText(path, damaged);
            True(Preferences.Load(path).CheckUpdates, "defaults for " + damaged);
        }
    });

    private static void UpdateCheck()
    {
        var running = new Version(0, 4, 0, 0);
        foreach (string older in new[] { "v0.4.0", "0.4.0", "v0.3.9" }) Equal(null, Find(running, Page(older)));
        foreach (string newer in new[] { "v0.4.1", "v0.10.0", "1.0.0" })
        {
            var release = Find(running, Page(newer));
            Equal(newer.TrimStart('v'), release.Version.ToString());
            Equal(Updates.Repository + "/releases/tag/" + newer, release.Page.AbsoluteUri);
        }
        // GitHub answers with the list when there is no release, and with a new address after the repository is renamed.
        foreach (string strange in new[] { Page("v0.5.0-beta1"), Page("v0.5.0/assets"), Page("v99999999999.0.0"), Updates.Repository + "/releases", "https://example.com/a/b/releases/tag/v9.0.0" })
            Throws<InvalidDataException>(() => Find(running, strange));
        Equal(Updates.Repository + "/releases/tag/v0.5.0", Find(running, "https://github.com/hanabi-flex/renamed/releases/tag/v0.5.0").Page.AbsoluteUri);
        Throws<HttpRequestException>(() => Find(running, Page("v0.5.0"), HttpStatusCode.NotFound));
    }

    private static string Page(string tag) => Updates.Repository + "/releases/tag/" + tag;

    private static Release Find(Version running, string page, HttpStatusCode status = HttpStatusCode.OK) =>
        Updates.FindNewerAsync(running, new FakeGitHub(new Uri(page), status)).GetAwaiter().GetResult();

    /// <summary>Answers like HttpClientHandler after it followed the redirects.</summary>
    private sealed class FakeGitHub(Uri page, HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation) =>
            Task.FromResult(new HttpResponseMessage(status) { RequestMessage = new HttpRequestMessage(request.Method, page) });
    }

    private static void InFolder(Action<string> test)
    {
        string folder = Directory.CreateTempSubdirectory("metrobridge-test-").FullName;
        try { test(folder); }
        finally { Directory.Delete(folder, true); }
    }

    private static HashSet<string> Placeholders(string text) => Placeholder().Matches(text).Select(x => x.Value).ToHashSet();
    private static void True(bool condition, string description) { if (!condition) throw new Exception(description); }
    private static void Equal(object expected, object actual) { if (!Equals(expected, actual)) throw new Exception("Expected " + expected + ", got " + actual); }
    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }

    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex Placeholder();
}
