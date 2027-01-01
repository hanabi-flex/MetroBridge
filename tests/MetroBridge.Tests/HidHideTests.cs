using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using MetroBridge;

// The settings of HidHide against a simulated driver. Nothing here opens the real one.
internal static class HidHideTests
{
    private const string App = @"\Device\HarddiskVolume3\MetroBridge\MetroBridge.exe", Other = @"\Device\HarddiskVolume3\Other 게임.exe";
    private const string Hid = @"HID\VID_0925&PID_8888\7&1&0&0000", Usb = @"USB\VID_0925&PID_8888\6&1&0&8", OtherDevice = @"HID\VID_1234&PID_5678\1";

    public static IEnumerable<KeyValuePair<string, Action>> All => new Dictionary<string, Action>
    {
        ["HidHide lists are well-formed"] = Lists,
        ["HidHide setup writes what is missing in a safe order"] = Setup,
        ["HidHide setup writes nothing when it is correct"] = Unchanged,
        ["HidHide follows a new path and USB port"] = Moved,
        ["HidHide is left alone in inverse mode or when unavailable"] = LeftAlone,
        ["HidHide hiding stays off after a failed write"] = Failures,
        ["HidHide undo removes only own entries"] = Undo,
        ["HidHide entries are saved with the preferences"] = Saved
    };

    /// <summary>Returns lists like the real driver: in a buffer of about twice the size, and an empty one as a single NUL.</summary>
    private sealed class FakeDriver : IHidHideControl
    {
        public readonly List<string> Applications = [Other], Devices = [OtherDevice];
        public readonly List<HidHideItem> Written = [];
        public readonly List<byte[]> Lists = [];
        public bool Active, Inverse, Open;
        public HidHideItem? Refused, Ignored;

        public byte[] Read(HidHideItem item) => item switch
        {
            HidHideItem.Applications => Reply(Applications),
            HidHideItem.Devices => Reply(Devices),
            HidHideItem.Active => [(byte)(Active ? 1 : 0)],
            _ => [(byte)(Inverse ? 1 : 0)]
        };

        public void Write(HidHideItem item, byte[] value)
        {
            if (Refused == item) throw new Win32Exception(1450);
            Written.Add(item);
            if (Ignored == item) return;
            if (item == HidHideItem.Active) { Active = value.Single() == 1; return; }
            var list = item switch { HidHideItem.Applications => Applications, HidHideItem.Devices => Devices, _ => throw new Exception("Wrote " + item) };
            Lists.Add(value);
            list.Clear();
            list.AddRange(Strict(value));
        }

        public void Dispose() { Open = false; }

        private static byte[] Reply(List<string> list)
        {
            if (list.Count == 0) return [0, 0];
            string text = string.Concat(list.Select(x => x + "\0")) + "\0";
            return Encoding.Unicode.GetBytes(text + string.Concat(Enumerable.Repeat("x\0", text.Length / 2)));
        }

        public HidHideSetup Setup(string application = App, bool denied = false, params string[] adapter) => new(() =>
        {
            if (Open) throw new Exception("The driver was opened twice.");
            Open = true;
            return this;
        }, () => application, () => adapter, () => denied);
    }

    // Accepts only what the driver can store safely.
    private static string[] Strict(byte[] data)
    {
        True(data.Length % 2 == 0 && data.Length >= 4, "even length");
        string text = Encoding.Unicode.GetString(data);
        if (text == "\0\0") return [];
        True(text.EndsWith("\0\0", StringComparison.Ordinal) && !text.EndsWith("\0\0\0", StringComparison.Ordinal), "exactly two final NULs");
        string[] items = text[..^2].Split('\0');
        True(items.All(x => x.Length > 0), "no empty strings");
        return items;
    }

    private static void Lists()
    {
        foreach (string[] list in new[] { Array.Empty<string>(), ["a"], [App, Other, "한글 日本語"] })
        {
            byte[] data = MultiString.Encode(list);
            Equal(list, Strict(data));
            Equal(list, MultiString.Decode(data));
        }
        Equal(new byte[] { 0, 0, 0, 0 }, MultiString.Encode([]));
        Equal(new byte[] { (byte)'a', 0, 0, 0, (byte)'b', 0, 0, 0, 0, 0 }, MultiString.Encode(["a", "b"]));
        Equal(Array.Empty<string>(), MultiString.Decode([0, 0]));
        // What follows the end of the list is left over in the buffer of the driver.
        Equal(new[] { "a" }, MultiString.Decode(Encoding.Unicode.GetBytes("a\0\0junk\0\0")));
        // The entries of others survive even when they are not valid text.
        Equal(new[] { "\ud800" }, MultiString.Decode(MultiString.Encode(["\ud800"])));
        foreach (byte[] damaged in new byte[][] { [], [0], [65, 0], [65, 0, 0, 0], [65, 0, 0, 0, 0] }) Throws<InvalidDataException>(() => MultiString.Decode(damaged));
        foreach (string wrong in new[] { "", null, "a\0b" }) Throws<ArgumentException>(() => MultiString.Encode(["a", wrong]));
    }

    private static void Setup()
    {
        var driver = new FakeDriver();
        var own = new HidHideEntries();
        var result = driver.Setup(adapter: [Hid, Usb]).Apply(own);
        Equal(HidHideState.Ready, result.State);
        Equal(new[] { HidHideItem.Applications, HidHideItem.Devices, HidHideItem.Active }, driver.Written);
        Equal(driver.Written, result.Written);
        True(result.HidingChanged && driver.Active && !driver.Open, "hiding is on and the driver is closed");
        Equal(new[] { Other, App }, driver.Applications);
        Equal(new[] { OtherDevice, Hid, Usb }, driver.Devices);
        Equal(new[] { App }, own.Applications);
        Equal(new[] { Hid, Usb }, own.Devices);

        // Also from empty lists. Without an adapter nothing is hidden yet.
        driver = new FakeDriver();
        driver.Applications.Clear();
        driver.Devices.Clear();
        Equal(HidHideState.NoAdapter, driver.Setup().Apply(own = new()).State);
        True(!driver.Active && own.Devices.Count == 0, "hiding stays off without an adapter");
        Equal(HidHideState.Denied, driver.Setup(denied: true, adapter: [Hid]).Apply(own).State);
        True(driver.Active && driver.Devices.Count == 1 && driver.Applications.Count == 1, "denied access keeps the settings");
    }

    private static void Unchanged()
    {
        var driver = new FakeDriver { Active = true };
        driver.Applications.Add(App.ToUpperInvariant());
        driver.Devices.AddRange([Usb.ToLowerInvariant(), Hid]);
        var own = new HidHideEntries();
        var result = driver.Setup(adapter: [Hid, Usb]).Apply(own);
        True(result.State == HidHideState.Ready && result.Written.Count == 0 && !result.HidingChanged && driver.Written.Count == 0, "no writes");
        // The user added these, so undoing must not remove them.
        True(own.IsEmpty, "no own entries");
    }

    private static void Moved()
    {
        var driver = new FakeDriver();
        var own = new HidHideEntries();
        driver.Setup(adapter: [Hid]).Apply(own);
        driver.Written.Clear();
        string updated = App.Replace(@"\MetroBridge\", @"\MetroBridge 2\");
        var result = driver.Setup(updated, adapter: [Hid]).Apply(own);
        Equal(new[] { HidHideItem.Applications }, driver.Written);
        True(!result.HidingChanged, "other programs are not affected");
        driver.Setup(updated, adapter: [Hid + "B"]).Apply(own);
        Equal(new[] { App, updated }, own.Applications);
        Equal(new[] { Hid, Hid + "B" }, own.Devices);
        driver.Setup(updated).Remove(own);
        Equal(new[] { Other }, driver.Applications);
        Equal(new[] { OtherDevice }, driver.Devices);
    }

    private static void LeftAlone()
    {
        var driver = new FakeDriver { Inverse = true };
        var own = new HidHideEntries { Applications = [Other], Devices = [OtherDevice] };
        Equal(HidHideState.Inverse, driver.Setup(adapter: [Hid]).Apply(own).State);
        Equal(HidHideState.Inverse, driver.Setup(adapter: [Hid]).Remove(own).State);
        True(driver.Written.Count == 0 && own.Applications.Count == 1 && own.Devices.Count == 1, "nothing changed in inverse mode");
        foreach (var state in new[] { HidHideState.NotInstalled, HidHideState.InUse })
        {
            var setup = new HidHideSetup(() => throw new HidHideUnavailableException(state), () => App, () => [Hid], () => false);
            Equal(state, setup.Apply(own).State);
            Equal(state, setup.Remove(own).State);
        }
    }

    private static void Failures()
    {
        foreach (var item in new[] { HidHideItem.Applications, HidHideItem.Devices })
        {
            var driver = new FakeDriver { Refused = item };
            var own = new HidHideEntries();
            var result = driver.Setup(adapter: [Hid]).Apply(own);
            True(result.State == HidHideState.Failed && result.Reason.Length > 0 && !driver.Active, item + " refused");
            Equal(item == HidHideItem.Devices ? 1 : 0, own.Applications.Count);
            Equal(0, own.Devices.Count);
            driver = new FakeDriver { Ignored = item };
            True(driver.Setup(adapter: [Hid]).Apply(new()).State == HidHideState.Failed && !driver.Active, item + " not stored");
        }
        // Only a kernel path can match.
        var untouched = new FakeDriver();
        Equal(HidHideState.Failed, untouched.Setup(@"D:\MetroBridge.exe", adapter: [Hid]).Apply(new()).State);
        Equal(0, untouched.Written.Count);
    }

    private static void Undo()
    {
        var driver = new FakeDriver();
        // The user had already hidden one of the two devices.
        driver.Devices.Add(Usb);
        var own = new HidHideEntries();
        var setup = driver.Setup(adapter: [Hid, Usb]);
        setup.Apply(own);
        driver.Written.Clear();
        Equal(HidHideState.Ready, setup.Remove(own).State);
        // The device goes first, so that MetroBridge is not locked out if the second step fails.
        Equal(new[] { HidHideItem.Devices, HidHideItem.Applications }, driver.Written);
        Equal(new[] { Other }, driver.Applications);
        Equal(new[] { OtherDevice, Usb }, driver.Devices);
        True(driver.Active && own.IsEmpty, "hiding stays on");
        driver.Written.Clear();
        setup.Remove(own);
        Equal(0, driver.Written.Count);

        // The last entry leaves an empty list.
        driver.Applications.Clear();
        driver.Devices.Clear();
        setup.Apply(own);
        setup.Remove(own);
        True(driver.Applications.Count == 0 && driver.Devices.Count == 0, "empty lists");
        Equal(new byte[] { 0, 0, 0, 0 }, driver.Lists[^1]);
    }

    private static void Saved()
    {
        string folder = Directory.CreateTempSubdirectory("metrobridge-test-").FullName;
        try
        {
            string path = Path.Combine(folder, Preferences.FileName);
            True(!Preferences.Load(path).HidHide && Preferences.Load(path).HidHideEntries.IsEmpty, "off at first");
            new Preferences { HidHide = true, HidHideEntries = new() { Applications = [App], Devices = [Hid, Usb] } }.Save(path);
            var loaded = Preferences.Load(path);
            True(loaded.HidHide, "option");
            Equal(new[] { App }, loaded.HidHideEntries.Applications);
            Equal(new[] { Hid, Usb }, loaded.HidHideEntries.Devices);
            foreach (string missing in new[] { "{}", """{"HidHideEntries":null}""", """{"HidHideEntries":{"Devices":null}}""" })
            {
                File.WriteAllText(path, missing);
                True(Preferences.Load(path).HidHideEntries.IsEmpty, "no entries in " + missing);
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    /// <summary>Shows what MetroBridge would change in the real HidHide. Reads only.</summary>
    public static int Preview()
    {
        var preview = new PreviewControl();
        var result = new HidHideSetup(() => { preview.Real = HidHideDriver.Open(); return preview; }, AdapterNodes.ApplicationPath, AdapterNodes.Find, AdapterNodes.IsDenied).Apply(new());
        Console.WriteLine("Result " + result.State + " " + result.Reason);
        Console.WriteLine("Nothing was written.");
        return result.State == HidHideState.Failed ? 1 : 0;
    }

    private sealed class PreviewControl : IHidHideControl
    {
        private readonly Dictionary<HidHideItem, byte[]> changed = [];
        public IHidHideControl Real;
        public byte[] Read(HidHideItem item)
        {
            if (changed.TryGetValue(item, out byte[] value)) return value;
            value = Real.Read(item);
            Console.WriteLine("Read " + Describe(item, value));
            return value;
        }
        public void Write(HidHideItem item, byte[] value)
        {
            changed[item] = value;
            Console.WriteLine("Would write " + Describe(item, value));
        }
        public void Dispose() { Real.Dispose(); }
        private static string Describe(HidHideItem item, byte[] value) => item + " (" + value.Length + " bytes): " +
            (item is HidHideItem.Active or HidHideItem.Inverse ? value[0].ToString() : string.Concat(MultiString.Decode(value).Select(x => Environment.NewLine + "  " + x)));
    }

    private static void True(bool condition, string description) { if (!condition) throw new Exception(description); }
    private static void Equal<T>(IEnumerable<T> expected, IEnumerable<T> actual)
    {
        if (!expected.SequenceEqual(actual)) throw new Exception("Expected " + string.Join(", ", expected) + "; got " + string.Join(", ", actual));
    }
    private static void Equal(object expected, object actual) { if (!Equals(expected, actual)) throw new Exception("Expected " + expected + ", got " + actual); }
    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
}
