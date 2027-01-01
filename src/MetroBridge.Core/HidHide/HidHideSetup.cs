using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;

namespace MetroBridge
{
    public enum HidHideState
    {
        /// <summary>The adapter is hidden and MetroBridge may open it.</summary>
        Ready,
        /// <summary>MetroBridge is allowed, but there is no adapter to hide.</summary>
        NoAdapter,
        /// <summary>The settings are correct and the adapter still cannot be opened (HidHide issue 28).</summary>
        Denied,
        NotInstalled,
        /// <summary>Another program has the settings open.</summary>
        InUse,
        /// <summary>The application list names the blocked programs, so nothing is changed.</summary>
        Inverse,
        Failed
    }

    /// <summary>What MetroBridge added itself. Only these entries are removed again.</summary>
    public sealed class HidHideEntries
    {
        private List<string> applications = new(), devices = new();
        public List<string> Applications { get => applications; set => applications = value ?? new(); }
        public List<string> Devices { get => devices; set => devices = value ?? new(); }
        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsEmpty => applications.Count == 0 && devices.Count == 0;
    }

    /// <param name="Written">What was changed in HidHide, also when a later step failed.</param>
    public sealed record HidHideResult(HidHideState State, IReadOnlyList<HidHideItem> Written, string Reason = "")
    {
        /// <summary>Programs that already had the adapter open keep it until it is plugged in again.</summary>
        public bool HidingChanged => Written.Contains(HidHideItem.Devices) || Written.Contains(HidHideItem.Active);
    }

    /// <summary>Hides the adapter from other programs with the settings of HidHide. It writes only what differs and keeps the entries of others.</summary>
    /// <param name="findApplication">Returns the NT path of MetroBridge.exe.</param>
    /// <param name="findAdapter">Returns the device instance ids of the adapters that are plugged in.</param>
    /// <param name="isDenied">Whether Windows refuses access to an adapter that is plugged in.</param>
    public sealed class HidHideSetup(Func<IHidHideControl> open, Func<string> findApplication, Func<IReadOnlyList<string>> findAdapter, Func<bool> isDenied)
    {
        public static HidHideSetup Create() => new(HidHideDriver.Open, AdapterNodes.ApplicationPath, AdapterNodes.Find, AdapterNodes.IsDenied);

        /// <summary>Adds what is missing. New entries are noted in <paramref name="own"/>.</summary>
        public HidHideResult Apply(HidHideEntries own) => Run((control, written) =>
        {
            string application = findApplication();
            if (!application.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(Strings.Current.Get("error.hidhide.path"));
            // MetroBridge comes first and hiding last, so a failure in between cannot lock it out.
            Add(control, HidHideItem.Applications, [application], own.Applications, written);
            var adapter = findAdapter();
            if (adapter.Count == 0) return HidHideState.NoAdapter;
            Add(control, HidHideItem.Devices, adapter, own.Devices, written);
            if (!ReadSwitch(control, HidHideItem.Active))
            {
                control.Write(HidHideItem.Active, [1]);
                written.Add(HidHideItem.Active);
            }
            return isDenied() ? HidHideState.Denied : HidHideState.Ready;
        });

        /// <summary>Removes the entries noted in <paramref name="own"/>. Hiding stays on, because other programs may depend on it.</summary>
        public HidHideResult Remove(HidHideEntries own) => Run((control, written) =>
        {
            Remove(control, HidHideItem.Devices, own.Devices, written);
            Remove(control, HidHideItem.Applications, own.Applications, written);
            return HidHideState.Ready;
        });

        private HidHideResult Run(Func<IHidHideControl, List<HidHideItem>, HidHideState> change)
        {
            var written = new List<HidHideItem>();
            try
            {
                using var control = open();
                return new HidHideResult(ReadSwitch(control, HidHideItem.Inverse) ? HidHideState.Inverse : change(control, written), written);
            }
            catch (HidHideUnavailableException e) { return new HidHideResult(e.State, written); }
            catch (Exception e) when (e is Win32Exception or IOException or InvalidDataException or ArgumentException)
            {
                return new HidHideResult(HidHideState.Failed, written, e.Message);
            }
        }

        private static void Add(IHidHideControl control, HidHideItem item, IReadOnlyList<string> wanted, List<string> own, List<HidHideItem> written)
        {
            var list = MultiString.Decode(control.Read(item));
            // The driver compares without regard to case.
            string[] missing = wanted.Except(list, StringComparer.OrdinalIgnoreCase).ToArray();
            if (missing.Length == 0) return;
            string[] changed = [.. list, .. missing];
            control.Write(item, MultiString.Encode(changed));
            written.Add(item);
            own.AddRange(missing.Except(own, StringComparer.OrdinalIgnoreCase).ToArray());
            Verify(control, item, changed);
        }

        private static void Remove(IHidHideControl control, HidHideItem item, List<string> own, List<HidHideItem> written)
        {
            var list = MultiString.Decode(control.Read(item));
            string[] kept = list.Where(x => !own.Contains(x, StringComparer.OrdinalIgnoreCase)).ToArray();
            if (kept.Length < list.Count)
            {
                control.Write(item, MultiString.Encode(kept));
                written.Add(item);
                Verify(control, item, kept);
            }
            own.Clear();
        }

        private static void Verify(IHidHideControl control, HidHideItem item, string[] expected)
        {
            if (!MultiString.Decode(control.Read(item)).SequenceEqual(expected)) throw new InvalidDataException(Strings.Current.Get("error.hidhide.list"));
        }

        private static bool ReadSwitch(IHidHideControl control, HidHideItem item) =>
            control.Read(item) is [var value] ? value != 0 : throw new InvalidDataException(Strings.Current.Get("error.hidhide.list"));
    }
}
