using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using MetroBridge.Jrets;

namespace MetroBridge
{
    // Owns the controller and the connection to the selected game. One worker thread reads the
    // controller and drives the game link; the public members are for the interface thread.
    public sealed class BridgeHost : IDisposable
    {
        private const int StableMs = 200;
        private const int DiscoveryMs = 1000;
        // The adapter sends false positions for up to 40 ms after the controller is plugged in.
        private const int SettleMs = 500;
        private readonly object gate = new object();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly ConcurrentQueue<BridgeEvent> events = new ConcurrentQueue<BridgeEvent>();
        private readonly Func<IReadOnlyList<IController>> discover;
        private readonly IGameLink hmmsim, jrets;
        private readonly Thread thread;
        private volatile bool closing;

        // Guarded by gate.
        private Settings settings;
        private ButtonMapping buttons = new ButtonMapping();
        private IReadOnlyList<IController> devices = Array.Empty<IController>();
        private IController selected, latestDevice;
        private Snapshot latest;
        private ulong latestPattern;
        private long stableSince, attachedSince = -1;
        private bool ready;
        private ulong? syncPattern;
        private string inputError = "", manualFrame;
        private Dictionary<string, string> switches = new Dictionary<string, string>();
        // engaged covers the time the worker needs to open and close a link, also after a cancelled request.
        private bool requested, connected, engaged;
        private LinkView view = LinkView.Empty;

        // Raised on any thread when the device list or the selected device changes.
        public event Action DevicesChanged;

        public BridgeHost(Settings settings, Func<IReadOnlyList<IController>> discover = null, Func<string, IOutput> openSerial = null,
            Func<IJretsPad> createPad = null, Func<bool> gameForeground = null, Func<IGamePort> createPort = null)
        {
            this.settings = settings;
            this.discover = discover ?? Joystick.Discover;
            hmmsim = new HmmsimLink(this, openSerial ?? (port => new SerialOutput(port)), createPort ?? VirtualPort.Create);
            jrets = new JretsLink(this, createPad ?? (() => new XboxPad()), gameForeground ?? GameWindow.IsForeground);
            thread = new Thread(Work) { IsBackground = true, Name = "Input and game link" };
        }

        public void Start() { thread.Start(); }

        // The interface thread may read settings freely and must change them through Change.
        public Settings Settings { get { lock (gate) return settings; } }

        public IReadOnlyList<IController> Devices { get { lock (gate) return devices; } }
        public IController Selected { get { lock (gate) return selected; } }

        public BridgeStatus Status
        {
            get
            {
                lock (gate)
                    return new BridgeStatus
                    {
                        Target = settings.Target, Requested = requested, Connected = connected, Busy = Active, InputPresent = ready,
                        InputError = inputError, Raw = latest?.ToString() ?? "", View = view
                    };
            }
        }

        public bool TryTakeEvent(out BridgeEvent entry) { return events.TryDequeue(out entry); }

        public void Change(Action<Settings> change)
        {
            lock (gate)
            {
                EnsureIdle();
                change(settings);
                ApplyMeasured();
            }
        }

        public void Replace(Settings replacement)
        {
            replacement.Validate();
            lock (gate)
            {
                EnsureIdle();
                settings = replacement;
                // The next device scan applies the imported device choice.
                selected = null;
                latest = null;
                ready = false;
                view = LinkView.Empty;
            }
            RefreshDevices();
        }

        public void SetButtons(ButtonMapping mapping)
        {
            lock (gate)
            {
                EnsureIdle();
                buttons = mapping.Copy();
            }
        }

        public void SetSwitches(Dictionary<string, string> values)
        {
            lock (gate) switches = new Dictionary<string, string>(values);
        }

        public void RefreshDevices()
        {
            lock (gate) EnsureIdle();
            Scan(false);
        }

        public void Select(IController device)
        {
            lock (gate)
            {
                EnsureIdle();
                if (selected?.Identity == device?.Identity) return;
                SelectLocked(device);
            }
            DevicesChanged?.Invoke();
        }

        public void Connect()
        {
            lock (gate)
            {
                if (requested) return;
                settings.Validate();
                if (settings.Target == GameTarget.Hmmsim)
                {
                    settings.Calibration.Validate();
                    if (selected == null || settings.Calibration.Device != selected.Identity || string.IsNullOrEmpty(settings.Port))
                        throw new InvalidOperationException(Strings.Current.Get("error.connect.setup"));
                }
                manualFrame = null;
                requested = true;
            }
        }

        public void Disconnect() { lock (gate) requested = false; }

        public void SynchronizeP0()
        {
            lock (gate)
            {
                if (!ready || selected == null || latestDevice != selected || Now - stableSince < StableMs)
                    throw new InvalidOperationException(Strings.Current.Get("error.sync.hold"));
                settings.Calibration.Validate();
                if (settings.Calibration.Decode(latest.Pattern, Calibration.Power) != "P0/P4")
                    throw new InvalidOperationException(Strings.Current.Get("error.sync.notp0"));
                syncPattern = latest.Pattern;
            }
        }

        // Returns the controller pattern once it has been still long enough to register.
        public ulong CapturePattern(out string device)
        {
            lock (gate)
            {
                if (!ready || selected == null || latestDevice != selected || Now - stableSince < Math.Max(StableMs, settings.Filter))
                    throw new InvalidOperationException(Strings.Current.Get("error.capture.unstable"));
                device = selected.Identity;
                return latest.Pattern;
            }
        }

        public void SendManual(string frame)
        {
            frame = Protocol.Validate(frame);
            lock (gate)
            {
                if (!connected || settings.Target != GameTarget.Hmmsim) throw new InvalidOperationException(Strings.Current.Get("error.connect.first"));
                manualFrame = frame;
            }
        }

        public void Dispose()
        {
            closing = true;
            Disconnect();
            // Removing the virtual controller can take several seconds.
            if (thread.IsAlive) thread.Join(15000);
        }

        internal long Now => clock.ElapsedMilliseconds;
        // Worker thread only: whether the last snapshot describes the handles.
        internal bool Ready => ready;
        // Worker thread only: the controller was lost and the handle position has not been confirmed since.
        internal bool ControllerLost { get; set; }
        internal bool Wanted { get { lock (gate) return requested && !closing; } }
        internal bool Connected
        {
            get { lock (gate) return connected; }
            set { lock (gate) { connected = value; if (!value) manualFrame = null; } }
        }
        internal void Log(string message) { events.Enqueue(new BridgeEvent(DateTime.Now, message, false)); }
        internal void LogFailure(string message) { events.Enqueue(new BridgeEvent(DateTime.Now, message, true)); }
        internal void CancelRequest() { lock (gate) requested = false; }
        internal string TakeManualFrame()
        {
            lock (gate)
            {
                string frame = manualFrame;
                manualFrame = null;
                return frame;
            }
        }

        private bool Active => requested || connected || engaged;

        private void EnsureIdle()
        {
            if (Active) throw new InvalidOperationException(Strings.Current.Get("error.connect.busy"));
        }

        private void SelectLocked(IController device)
        {
            selected = device;
            latest = null;
            latestDevice = null;
            ready = false;
            syncPattern = null;
            ApplyMeasured();
        }

        // Only Hmmsim uses the stored calibration, so JRETS must not replace one the user registered.
        private void ApplyMeasured()
        {
            var calibration = settings.Calibration;
            if (selected == null || calibration.Device == selected.Identity && calibration.HidLeftPriority) return;
            if (settings.Target == GameTarget.Hmmsim || calibration.Samples.Count == 0)
                settings.Calibration = Calibration.MeasuredHid(selected.Identity);
        }

        private void Scan(bool keepMissing)
        {
            var found = discover();
            bool changed;
            lock (gate)
            {
                string preferred = selected?.Identity ?? settings.Device;
                changed = !devices.Select(x => x.Identity).SequenceEqual(found.Select(x => x.Identity));
                devices = found;
                var match = found.FirstOrDefault(x => x.Identity == preferred) ?? (found.Count == 1 ? found[0] : null);
                if (match?.Identity != selected?.Identity && !(match == null && keepMissing))
                {
                    SelectLocked(match);
                    changed = true;
                }
            }
            if (changed) DevicesChanged?.Invoke();
        }

        private LinkRequest Capture(out IController device)
        {
            lock (gate)
            {
                device = selected;
                var request = new LinkRequest
                {
                    Target = settings.Target, Wanted = requested && !closing, Reconnect = settings.Reconnect, Port = settings.Port,
                    Interval = settings.Interval, Filter = settings.Filter, SendOnDisconnect = settings.SendOnDisconnect,
                    DisconnectPower = settings.DisconnectPower, DisconnectBrake = settings.DisconnectBrake,
                    Calibration = settings.Calibration, Profile = settings.Profiles.FirstOrDefault(x => x.Name == settings.ProfileName),
                    Switches = new Dictionary<string, string>(switches), Sync = syncPattern, Buttons = buttons
                };
                syncPattern = null;
                if (request.Wanted) engaged = true;
                return request;
            }
        }

        private Snapshot Read(IController device)
        {
            try
            {
                var snapshot = device?.Read();
                lock (gate)
                {
                    if (selected != device) { attachedSince = -1; return null; }
                    if (snapshot == null || latest == null || latestPattern != snapshot.Pattern) stableSince = Now;
                    latest = snapshot;
                    latestDevice = device;
                    if (snapshot != null) latestPattern = snapshot.Pattern;
                    Settle(snapshot);
                }
                return snapshot;
            }
            catch (Exception e)
            {
                lock (gate) { latest = null; ready = false; attachedSince = -1; ControllerLost = true; inputError = e.Message; }
                return null;
            }
        }

        // Called with the gate held. The adapter stays readable when only the controller is unplugged.
        private void Settle(Snapshot snapshot)
        {
            inputError = "";
            if (snapshot != null && snapshot.ControllerAttached)
            {
                if (attachedSince < 0) attachedSince = Now;
                ready = Now - attachedSince >= SettleMs;
                if (!ready) inputError = Strings.Current.Get("input.settling");
                return;
            }
            if (ready && snapshot != null) LogFailure(Strings.Current.Get("log.controller.lost"));
            attachedSince = -1;
            ready = false;
            if (snapshot == null) return;
            ControllerLost = true;
            inputError = Strings.Current.Get("input.detached");
        }

        private void Work()
        {
            IController active = null;
            LinkRequest request = null;
            IGameLink link = hmmsim;
            long nextDiscovery = DiscoveryMs;
            try
            {
                while (!closing)
                {
                    request = Capture(out var device);
                    if (device != active)
                    {
                        active?.Dispose();
                        active = device;
                        lock (gate) { attachedSince = -1; ready = false; }
                    }
                    var snapshot = Read(device);
                    var target = request.Target == GameTarget.Jrets ? jrets : hmmsim;
                    if (target != link)
                    {
                        link.Close(request);
                        link.Reset();
                        link = target;
                    }
                    try { link.Step(device, snapshot, request); }
                    catch (Exception e) { link.Fail(e, request); }
                    lock (gate)
                    {
                        view = link.View;
                        // A step that was not wanted has closed the link.
                        if (!request.Wanted) engaged = false;
                    }
                    if (snapshot != null) continue;
                    if (Now >= nextDiscovery && (device == null || request.Target == GameTarget.Jrets))
                    {
                        // JRETS follows a controller that returns on another USB port; Hmmsim keeps the calibrated one.
                        try { Scan(true); }
                        catch (Exception e) { lock (gate) inputError = e.Message; }
                        nextDiscovery = Now + DiscoveryMs;
                    }
                    Thread.Sleep(100);
                }
            }
            finally
            {
                if (request != null) link.Close(request);
                active?.Dispose();
            }
        }
    }
}
