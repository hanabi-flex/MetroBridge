using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MetroBridge.Jrets;
using Microsoft.UI.Dispatching;

namespace MetroBridge.App.Services;

/// <summary>Connects the bridge host to the interface: settings files, event log and status updates.</summary>
public sealed class BridgeService
{
    public const string ConnectArgument = "--connect";
    public const string DataArgument = "--data";
    private const int MaximumLines = 1000;
    private readonly string settingsPath, buttonsPath;
    private readonly Queue<string> lines = new();
    private DispatcherQueueTimer timer;
    private string lastRecord, lastFailure;

    public string Directory { get; }
    public BridgeHost Host { get; }
    public EventLog Log { get; }
    public ButtonMapping Buttons { get; private set; } = new();
    public BridgeStatus Status { get; private set; } = new();
    public IEnumerable<string> Lines => lines;
    public Settings Settings => Host.Settings;

    /// <summary>Raised on the interface thread about ten times per second.</summary>
    public event Action StatusUpdated;
    /// <summary>Raised on the interface thread when devices, profiles or other settings change.</summary>
    public event Action SettingsChanged;
    /// <summary>Raised with the old and the new name before <see cref="SettingsChanged"/> when a default profile follows the language.</summary>
    public event Action<string, string> ProfileRenamed;
    public event Action<string> LineAdded;
    public event Action<string> Failed;

    public BridgeService(string directory, Func<Settings, BridgeHost> createHost = null)
    {
        Directory = directory;
        settingsPath = Path.Combine(directory, "settings.json");
        buttonsPath = Path.Combine(directory, ButtonMapping.FileName);
        Log = new EventLog(directory);
        Log.Appended += line =>
        {
            lines.Enqueue(line);
            if (lines.Count > MaximumLines) lines.Dequeue();
            LineAdded?.Invoke(line);
        };
        var settings = LoadOrKeepAside(settingsPath, Settings.Load) ?? new Settings();
        Host = (createHost ?? (loaded => new BridgeHost(loaded)))(settings);
        Buttons = LoadOrKeepAside(buttonsPath, ButtonMapping.Load) ?? ButtonMapping.CreateDefault();
        Host.SetButtons(Buttons);
    }

    public void Start(DispatcherQueue queue)
    {
        Host.DevicesChanged += () => queue.TryEnqueue(() => SettingsChanged?.Invoke());
        Try(Host.RefreshDevices);
        Host.Start();
        timer = queue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(100);
        timer.Tick += (sender, e) => Update();
        timer.Start();
        SettingsChanged?.Invoke();
    }

    public void Stop()
    {
        timer?.Stop();
        Host.Dispose();
        DrainEvents();
    }

    public bool NeedsElevation => Settings.Target == GameTarget.Jrets && !Environment.IsPrivilegedProcess;
    public bool CanConnectAutomatically => Settings.AutoConnect && !NeedsElevation;

    public bool Connect() => Try(() =>
    {
        Settings.Device = Host.Selected?.Identity ?? Settings.Device;
        Settings.Save(EnsureDirectory(settingsPath));
        lastFailure = null;
        Host.Connect();
        Update();
    });

    public void Disconnect()
    {
        Host.Disconnect();
        Update();
    }

    /// <summary>Starts an elevated copy that connects by itself. Returns false when this copy must stay open, such as after the user declines.</summary>
    public async Task<bool> RestartElevatedAsync()
    {
        bool started = false;
        Try(() =>
        {
            Settings.Save(EnsureDirectory(settingsPath));
            try
            {
                using var process = Process.Start(new ProcessStartInfo(Edition.StartPath, new[] { ConnectArgument, DataArgument, Directory }) { UseShellExecute = true, Verb = "runas" });
                started = true;
            }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223) { }
        });
        if (!started || !Edition.IsInstalled) return started;
        // Windows starts the installed edition on its own time and needs this copy until then.
        for (int i = 0; i < 100; i++)
        {
            if (SingleInstance.IsAnotherRunning()) return true;
            await Task.Delay(200);
        }
        Report(Strings.Current.Get("drive.elevate.failed"));
        return false;
    }

    /// <summary>Changes settings while disconnected and saves them.</summary>
    public bool Change(Action<Settings> change, bool notify = true) => Try(() =>
    {
        Host.Change(change);
        // The change applies even when it cannot be saved, so the pages must show it either way.
        try { Settings.Save(EnsureDirectory(settingsPath)); }
        finally { if (notify) SettingsChanged?.Invoke(); }
    });

    public void TranslateDefaultNames()
    {
        List<(string Old, string New)> renamed = [];
        Try(() => Host.Change(x => renamed = x.TranslateDefaultNames(Strings.Current)));
        if (renamed.Count == 0) return;
        foreach (var (old, name) in renamed) ProfileRenamed?.Invoke(old, name);
        Change(x => { });
    }

    public bool SaveButtons(ButtonMapping mapping) => Try(() =>
    {
        Host.SetButtons(mapping);
        mapping.Save(buttonsPath);
        Buttons = mapping.Copy();
        SettingsChanged?.Invoke();
    });

    public bool Export(string path) => Try(() => Settings.Save(path));

    public bool Import(string path) => Try(() =>
    {
        var imported = Settings.Load(path);
        imported.TranslateDefaultNames(Strings.Current);
        Host.Replace(imported);
        Settings.Save(EnsureDirectory(settingsPath));
        SettingsChanged?.Invoke();
    });

    /// <summary>Runs an action and reports its failure instead of throwing.</summary>
    public bool Try(Action action)
    {
        try { action(); return true; }
        catch (Exception e) { Report(e.Message); return false; }
    }

    public void Report(string message)
    {
        Log.Append(message);
        Failed?.Invoke(message);
    }

    private void Update()
    {
        Status = Host.Status;
        DrainEvents();
        if (Status.Target == GameTarget.Hmmsim)
        {
            string record = (Status.Raw.Length > 0 ? Status.Raw : Status.InputError) + " | " + (Status.View.Power ?? "-") + " / " + (Status.View.Brake ?? "-") + " | " + Status.View.LastFrame;
            if (record != lastRecord)
            {
                Log.Append(record);
                lastRecord = record;
            }
        }
        StatusUpdated?.Invoke();
    }

    private void DrainEvents()
    {
        while (Host.TryTakeEvent(out var entry))
        {
            // Reconnection repeats the same failure every second; report it once.
            if (entry.IsFailure && entry.Message == lastFailure) continue;
            lastFailure = entry.IsFailure ? entry.Message : null;
            Log.Append(entry.Time, entry.Message);
            if (entry.IsFailure) Failed?.Invoke(entry.Message);
        }
    }

    private T LoadOrKeepAside<T>(string path, Func<string, T> load) where T : class
    {
        if (!File.Exists(path)) return null;
        try { return load(path); }
        catch (Exception e)
        {
            // Settings are saved on every change, so keep the unreadable file instead of overwriting it.
            string kept = Path.ChangeExtension(path, ".invalid.json");
            try { File.Copy(path, kept, true); }
            catch (IOException) { }
            startupFailures.Add(Strings.Current.Format("file.unreadable", ("file", Path.GetFileName(path)), ("reason", e.Message), ("kept", Path.GetFileName(kept))));
            return null;
        }
    }

    private readonly List<string> startupFailures = new();

    /// <summary>Reports problems found before the window could show them.</summary>
    public void ReportStartupFailures()
    {
        foreach (string failure in startupFailures) Report(failure);
        startupFailures.Clear();
    }

    private string EnsureDirectory(string path)
    {
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path));
        return path;
    }
}
