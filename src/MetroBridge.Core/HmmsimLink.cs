using System;
using System.Collections.Generic;
using System.Linq;

namespace MetroBridge
{
    // Sends the decoded controller state to Hmmsim Metro's Arduino serial interface.
    internal sealed class HmmsimLink : IGameLink
    {
        private const int RetryMs = 1000;
        private readonly BridgeHost host;
        private readonly Func<string, IOutput> open;
        private Engine engine;
        private Calibration activeCalibration;
        private Profile activeProfile;
        private int activeDelay = -1;
        private IOutput serial;
        private long nextSend, retry;
        // A notch was sent through the open port, so the game keeps it until another one arrives.
        private bool notchSent;
        private string lastFrame = "";
        public LinkView View { get; private set; } = LinkView.Empty;

        public HmmsimLink(BridgeHost host, Func<string, IOutput> open) { this.host = host; this.open = open; }

        public void Step(IController device, Snapshot snapshot, LinkRequest request)
        {
            UpdateEngine(device, snapshot, request);
            if (!request.Wanted || engine == null)
            {
                if (serial != null) CloseSerial(request);
                bool lost = host.Connected;
                if (lost && snapshot == null) host.LogFailure(Strings.Current.Get("log.input.lost"));
                else if (lost) host.Log(Strings.Current.Get("log.serial.closed"));
                host.Connected = false;
                if (request.Wanted && !request.Reconnect)
                {
                    if (!lost) host.LogFailure(Strings.Current.Get("log.input.none"));
                    host.CancelRequest();
                }
                return;
            }
            long now = host.Now;
            if (serial == null && now >= retry)
            {
                serial = open(request.Port);
                engine.DiscardPendingPulses();
                nextSend = 0;
                notchSent = false;
                host.Connected = true;
                host.Log(Strings.Current.Format("log.serial.opened", ("port", request.Port)));
            }
            if (serial == null || now < nextSend) return;
            string frame = host.TakeManualFrame() ?? engine.Frame(request.Switches);
            if (frame != null)
            {
                serial.Write(frame);
                notchSent = true;
                lastFrame = frame;
                View = View with { LastFrame = frame };
            }
            nextSend = host.Now + request.Interval;
        }

        private void UpdateEngine(IController device, Snapshot snapshot, LinkRequest request)
        {
            if (snapshot == null || request.Profile == null || request.Calibration.Device != device.Identity)
            {
                engine = null;
                View = new LinkView { LastFrame = lastFrame };
                return;
            }
            if (engine == null || activeCalibration != request.Calibration || activeProfile != request.Profile || activeDelay != request.Filter)
            {
                engine = null;
                try { engine = new Engine(request.Calibration, request.Profile, request.Filter); }
                catch (InvalidOperationException) { View = new LinkView { LastFrame = lastFrame }; return; }
                activeCalibration = request.Calibration;
                activeProfile = request.Profile;
                activeDelay = request.Filter;
                if (host.ControllerLost) engine.Detach(host.Now, false);
            }
            if (!host.Ready)
            {
                if (request.Sync.HasValue) host.LogFailure(Strings.Current.Get("error.sync.changed"));
                if (host.ControllerLost)
                {
                    // Send the emergency brake at once; it is repeated until the controller returns.
                    if (engine.Brake != null) nextSend = 0;
                    engine.Detach(host.Now, serial != null && notchSent);
                }
                View = new LinkView
                {
                    OutputPower = Text(engine.Output?.Item1), OutputBrake = Text(engine.Output?.Item2),
                    NeedsPowerSync = engine.NeedsPowerSync, LastFrame = lastFrame
                };
                return;
            }
            if (request.Sync.HasValue)
            {
                try
                {
                    if (request.Sync.Value != snapshot.Pattern) throw new InvalidOperationException(Strings.Current.Get("error.sync.changed"));
                    engine.SynchronizeP0(snapshot, host.Now);
                    host.ControllerLost = false;
                    host.Log(Strings.Current.Get("log.sync.p0"));
                }
                catch (InvalidOperationException e) { host.LogFailure(e.Message); }
            }
            engine.Update(snapshot, host.Now);
            View = new LinkView
            {
                Power = engine.Power ?? (engine.RawPower == "P0/P4" ? "P0/P4" : null),
                Brake = engine.Brake,
                PowerIndex = Array.IndexOf(Calibration.Power, engine.Power),
                BrakeIndex = Array.IndexOf(Calibration.Brake, Array.IndexOf(Calibration.Brake, engine.Brake) >= 0 ? engine.Brake : engine.StableBrake),
                OutputPower = Text(engine.Output?.Item1),
                OutputBrake = Text(engine.Output?.Item2),
                Pressed = Calibration.Buttons.Where(name => request.Calibration.Pressed(snapshot.Pattern, name)).ToArray(),
                NeedsPowerSync = engine.NeedsPowerSync,
                LastFrame = lastFrame
            };
        }

        private static string Text(IFormattable value) { return value?.ToString(null, System.Globalization.CultureInfo.InvariantCulture); }

        public void Fail(Exception error, LinkRequest request)
        {
            try { serial?.Dispose(); }
            catch (Exception) { }
            serial = null;
            retry = host.Now + RetryMs;
            host.Connected = false;
            host.LogFailure(error.Message);
            if (!request.Reconnect) host.CancelRequest();
        }

        public void Close(LinkRequest request)
        {
            if (serial == null) return;
            try { CloseSerial(request); }
            catch (Exception) { }
        }

        public void Reset()
        {
            engine = null;
            View = LinkView.Empty;
        }

        private void CloseSerial(LinkRequest request)
        {
            try
            {
                if (request.SendOnDisconnect)
                    serial.Write(Protocol.Frame(request.DisconnectPower, request.DisconnectBrake, new Dictionary<string, string>()));
            }
            finally
            {
                serial.Dispose();
                serial = null;
            }
        }
    }
}
