using System;
using System.Collections.Generic;
using System.Linq;

namespace MetroBridge
{
    // Sends the decoded controller state to Hmmsim Metro's Arduino serial interface, through a COM port of this computer or
    // the built-in one. The built-in port stays plugged in while it is chosen, also when nothing is connected: the game would
    // lose a port that disappears, and the user would have to choose it in the game again.
    internal sealed class HmmsimLink : IGameLink
    {
        private const int RetryMs = 1000, PlugRetryMs = 5000;
        private readonly BridgeHost host;
        private readonly Func<string, IOutput> open;
        private readonly Func<IGamePort> createPort;
        private Engine engine;
        private Calibration activeCalibration;
        private Profile activeProfile;
        private int activeDelay = -1;
        private IOutput serial;
        private long nextSend, retry;
        // A notch was sent through the open port, so the game keeps it until another one arrives.
        private bool notchSent;
        private string lastFrame = "";
        private IGamePort gamePort;
        private string portName, portError;
        private long nextPlug;
        private bool wanted;
        private LinkView view = LinkView.Empty;
        public LinkView View => gamePort == null && portError == null ? view
            : view with { PortName = gamePort?.Name, PortState = gamePort?.State ?? GamePortState.Waiting, PortError = portError };

        public HmmsimLink(BridgeHost host, Func<string, IOutput> open, Func<IGamePort> createPort)
        {
            this.host = host;
            this.open = open;
            this.createPort = createPort;
        }

        // Leaves the port plugged in when the connection ends.
        private sealed class GameOutput : IOutput
        {
            private readonly IGamePort port;
            public GameOutput(IGamePort port) { this.port = port; }
            public void Write(string message) { port.Write(message); }
            public void Dispose() { }
        }

        private void UpdatePort(LinkRequest request)
        {
            bool asked = request.Wanted && !wanted;
            wanted = request.Wanted;
            if (request.Port != BuiltInPort.Setting) { Unplug(); return; }
            try
            {
                if (gamePort == null)
                {
                    if (!asked && host.Now < nextPlug) return;
                    nextPlug = host.Now + PlugRetryMs;
                    gamePort = createPort();
                }
                gamePort.Check();
                if (gamePort.Name == null) return;
                portError = null;
                if (gamePort.Name == portName) return;
                portName = gamePort.Name;
                host.Log(Strings.Current.Format("log.port.ready", ("port", portName)));
            }
            catch (Exception e)
            {
                // Repeated attempts mostly fail for the same reason.
                if (e.Message != portError) host.LogFailure(e.Message);
                long next = nextPlug;
                Unplug();
                nextPlug = Math.Max(next, host.Now + RetryMs);
                portError = e.Message;
            }
        }

        private void Unplug()
        {
            nextPlug = 0;
            portName = portError = null;
            if (gamePort == null) return;
            if (serial is GameOutput) serial = null;
            try { gamePort.Dispose(); }
            catch (Exception e) { host.LogFailure(e.Message); }
            gamePort = null;
        }

        public void Step(IController device, Snapshot snapshot, LinkRequest request)
        {
            UpdatePort(request);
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
                string name = request.Port;
                if (request.Port != BuiltInPort.Setting) serial = open(name);
                else
                {
                    if (gamePort == null) throw new InvalidOperationException(portError);
                    if (gamePort.Name == null) return;
                    name = gamePort.Name;
                    serial = new GameOutput(gamePort);
                }
                engine.DiscardPendingPulses();
                nextSend = 0;
                notchSent = false;
                host.Connected = true;
                host.Log(Strings.Current.Format("log.serial.opened", ("port", name)));
            }
            if (serial == null || now < nextSend) return;
            string frame = host.TakeManualFrame() ?? engine.Frame(request.Switches);
            if (frame != null)
            {
                serial.Write(frame);
                notchSent = true;
                lastFrame = frame;
                view = view with { LastFrame = frame };
            }
            nextSend = host.Now + request.Interval;
        }

        private void UpdateEngine(IController device, Snapshot snapshot, LinkRequest request)
        {
            if (snapshot == null || request.Profile == null || request.Calibration.Device != device.Identity)
            {
                engine = null;
                view = new LinkView { LastFrame = lastFrame };
                return;
            }
            if (engine == null || activeCalibration != request.Calibration || activeProfile != request.Profile || activeDelay != request.Filter)
            {
                engine = null;
                try { engine = new Engine(request.Calibration, request.Profile, request.Filter); }
                catch (InvalidOperationException) { view = new LinkView { LastFrame = lastFrame }; return; }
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
                view = new LinkView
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
            view = new LinkView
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
            try { if (serial != null) CloseSerial(request); }
            catch (Exception) { }
            Unplug();
        }

        public void Reset()
        {
            engine = null;
            view = LinkView.Empty;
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
