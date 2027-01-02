using System;
using Microsoft.UI.Dispatching;
using Windows.Devices.Enumeration;

namespace MetroBridge.App.Services;

/// <summary>Keeps the settings of HidHide correct while the user wants that. All members are for the interface thread.</summary>
public sealed class HidHideService(BridgeService bridge, HidHideSetup setup)
{
    private const string HidInterfaces = "System.Devices.InterfaceClassGuid:=\"{4D1E55B2-F16F-11CF-88CB-001111000030}\""
        + " AND System.Devices.InterfaceEnabled:=System.StructuredQueryType.Boolean#True";

    private HidHideResult shown;
    private DeviceWatcher watcher;

    /// <summary>The result of the last check, or null while the option is off.</summary>
    public HidHideResult Result { get; private set; }
    public string Status => Result == null ? "" : Describe(Result);

    public event Action Changed;
    /// <summary>Raised with a message for the user that is not an error.</summary>
    public event Action<string> Informed;

    /// <summary>
    /// Checks again whenever an adapter is plugged in or removed, because it is a new device for HidHide on another USB port.
    /// The bridge does not notice that by itself while Hmmsim waits for the calibrated adapter.
    /// </summary>
    public void Watch(DispatcherQueue queue)
    {
        watcher = DeviceInformation.CreateWatcher(HidInterfaces);
        watcher.Added += (sender, device) => Notice(device.Id);
        watcher.Removed += (sender, device) => Notice(device.Id);
        // Without this handler the watcher may hold back the other events.
        watcher.Updated += (sender, device) => { };
        watcher.Start();

        void Notice(string id)
        {
            if (!id.Contains(Joystick.SupportedHardware, StringComparison.OrdinalIgnoreCase)) return;
            queue.TryEnqueue(() => { Check(); Announce(); });
        }
    }

    /// <summary>Checks HidHide when the option is on. The new path of an updated program and another USB port need new entries.</summary>
    public void Check()
    {
        if (!App.Preferences.HidHide) return;
        var previous = Result;
        Result = setup.Apply(App.Preferences.HidHideEntries);
        // The entries must be known later even when a step after them failed.
        if (Result.Written.Count > 0) App.Prefer(x => { });
        if (Result.Written.Count > 0 || Result.State != previous?.State) bridge.Log.Append(Strings.Current.Format("log.hidhide", ("state", Status)));
        Changed?.Invoke();
    }

    /// <summary>Tells the user about the last check unless that has already happened.</summary>
    public void Announce()
    {
        var before = shown;
        shown = Result;
        if (Result == null || Result == before) return;
        if (Result.State is not (HidHideState.Ready or HidHideState.NoAdapter))
        {
            if (Result.State != before?.State) bridge.Report(Status);
        }
        else if (Result.HidingChanged) Informed?.Invoke(Strings.Current.Get("settings.hidhide.changed"));
    }

    public void TurnOn()
    {
        App.Prefer(x => x.HidHide = true);
        Check();
        Announce();
    }

    /// <summary>Returns false when the entries could not be removed. The option then stays on, so that it can be tried again.</summary>
    public bool TurnOff(bool removeEntries)
    {
        if (removeEntries)
        {
            var removed = setup.Remove(App.Preferences.HidHideEntries);
            if (removed.State != HidHideState.Ready)
            {
                App.Prefer(x => { });
                bridge.Report(Describe(removed));
                return false;
            }
            string message = Strings.Current.Get("settings.hidhide.removed");
            bridge.Log.Append(message);
            Informed?.Invoke(message);
        }
        App.Prefer(x => x.HidHide = false);
        Result = shown = null;
        Changed?.Invoke();
        return true;
    }

    private static string Describe(HidHideResult result) => Strings.Current.Format("settings.hidhide.state." + result.State, ("reason", result.Reason));
}
