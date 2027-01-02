using System;
using System.IO;
using System.Text.Json;

namespace MetroBridge
{
    /// <summary>
    /// Choices about the program itself. They are kept apart from <see cref="Settings"/>, which cannot change while
    /// connected and is exported to other computers.
    /// </summary>
    public sealed class Preferences
    {
        public const string FileName = "preferences.json";
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        public string Language { get; set; } = Strings.SystemLanguage;
        public bool CheckUpdates { get; set; } = true;
        /// <summary>The release the user does not want to hear about again.</summary>
        public string SkippedVersion { get; set; } = "";
        /// <summary>Whether the settings of HidHide are checked at every start. Off until the user asks for it.</summary>
        public bool HidHide { get; set; }
        public HidHideEntries HidHideEntries { get => hidHideEntries; set => hidHideEntries = value ?? new(); }
        private HidHideEntries hidHideEntries = new();

        /// <summary>Starts with the defaults when the file is missing or unreadable, because nothing in it is hard to choose again.</summary>
        public static Preferences Load(string path)
        {
            try { return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path)) ?? new Preferences(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new Preferences(); }
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(temp, path, true);
        }
    }
}
