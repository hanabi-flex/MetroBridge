using System;
using System.Linq;
using System.Threading;

namespace MetroBridge.Jrets
{
    // Drives JR EAST Train Simulator through relative notch commands on a virtual Xbox 360 controller.
    internal sealed class JretsLink : IGameLink
    {
        private const int StabilizeMs = 50;
        private readonly BridgeHost host;
        private readonly Func<IJretsPad> create;
        private readonly Func<bool> gameForeground;
        private readonly NotchController controller = new NotchController();
        private readonly NotchSender sender;
        private IJretsPad pad;
        private Calibration calibration;
        private Engine engine;
        private SyncGesture gesture;
        private ButtonMapping mapping = new ButtonMapping();
        private MappedButtons mapped;
        private JretsAction lastHeld;
        private string previousPhysical;
        private bool foreground, waitingForInput;
        public LinkView View { get; private set; } = LinkView.Empty;

        public JretsLink(BridgeHost host, Func<IJretsPad> create, Func<bool> gameForeground)
        {
            this.host = host;
            this.create = create;
            this.gameForeground = gameForeground;
            sender = new NotchSender(controller, () => host.Now, gameForeground, () => !host.Wanted, host.Log);
        }

        public void Step(IController device, Snapshot snapshot, LinkRequest request)
        {
            if (!request.Wanted) Close(request);
            else if (pad == null) Open(request);
            if (snapshot == null)
            {
                ResetInput(Strings.Current.Get("log.jrets.reason.hid"));
                if (pad != null && !waitingForInput)
                {
                    host.Log(Strings.Current.Get("log.jrets.nodevice"));
                    waitingForInput = true;
                }
                View = LinkView.Empty;
                return;
            }
            waitingForInput = false;
            if (!host.Ready)
            {
                StopForLostController();
                return;
            }
            if (engine == null || calibration.Device != device.Identity)
            {
                calibration = Calibration.MeasuredHid(device.Identity);
                engine = new Engine(calibration, new Profile(), StabilizeMs);
                gesture = new SyncGesture();
                mapped = new MappedButtons(mapping);
                previousPhysical = null;
            }
            long now = host.Now;
            engine.Update(snapshot, now);
            if (pad != null) Drive(snapshot, now);
            Publish(snapshot);
        }

        // Applies the emergency brake once if the notches were synchronized, then requires a new synchronization.
        private void StopForLostController()
        {
            engine = null;
            if (pad != null)
            {
                foreground = gameForeground();
                if (lastHeld != JretsAction.None)
                {
                    pad.Send(NotchCommand.None);
                    lastHeld = JretsAction.None;
                }
                if (controller.Synchronized && foreground) sender.Advance(pad, 0, NotchController.EmergencyBrake);
                if (!foreground || controller.Brake == NotchController.EmergencyBrake) Desynchronize(Strings.Current.Get("log.jrets.reason.controller"));
            }
            View = LinkView.Empty with { Synchronized = controller.Synchronized, GameForeground = pad != null && foreground };
        }

        private void Open(LinkRequest request)
        {
            host.Log(Strings.Current.Get("log.jrets.creating"));
            pad = create();
            pad.Send(NotchCommand.None);
            mapping = request.Buttons;
            // Rebuild the gesture and button state so that nothing held before the connection is replayed.
            engine = null;
            lastHeld = JretsAction.None;
            waitingForInput = false;
            host.Connected = true;
            host.Log(Strings.Current.Get("log.jrets.created"));
            host.Log(Strings.Current.Format("log.jrets.mapping", ("mapping", string.Join(", ", Calibration.Buttons.Select(name => name + "=" + ButtonMapping.Label(mapping[name]))))));
        }

        private void Drive(Snapshot snapshot, long now)
        {
            foreground = gameForeground();
            var physicalButtons = ButtonMapping.Read(calibration, snapshot.Pattern);
            bool toggle = gesture.Update(physicalButtons, foreground, now);
            bool disarm = toggle && controller.Synchronized;
            string reason = !foreground ? Strings.Current.Get("log.jrets.reason.focus") : disarm ? Strings.Current.Get("log.jrets.reason.buttons") : !engine.Valid ? Strings.Current.Get("log.jrets.reason.position") : null;
            if (reason != null) Desynchronize(reason);
            if (toggle && !disarm) Synchronize(snapshot, now);
            if (engine.Valid)
            {
                string physical = engine.StablePower + " / " + engine.StableBrake;
                if (physical != previousPhysical)
                {
                    host.Log(Strings.Current.Format("log.jrets.physical", ("position", physical)));
                    previousPhysical = physical;
                }
            }
            bool enabled = foreground && controller.Synchronized && engine.Valid && !gesture.BlocksOutput;
            mapped.Update(physicalButtons, gesture, enabled);
            if (mapped.Held != lastHeld)
            {
                pad.Send(NotchCommand.None, mapped.Held);
                host.Log(mapped.Held == JretsAction.None ? Strings.Current.Get("log.jrets.horn.off") : Strings.Current.Format("log.jrets.horn.on", ("name", ButtonMapping.Label(mapped.Held))));
                lastHeld = mapped.Held;
            }
            if (!enabled) return;
            sender.Advance(pad, Array.IndexOf(Calibration.Power, engine.StablePower), NotchController.MapBrake(engine.Output.Item2), mapped.Held, mapped.Pulse);
            if (!controller.Synchronized && lastHeld != JretsAction.None)
            {
                pad.Send(NotchCommand.None);
                lastHeld = JretsAction.None;
            }
        }

        private void Synchronize(Snapshot snapshot, long now)
        {
            controller.Invalidate();
            int brake = Array.IndexOf(Calibration.Brake, engine.StableBrake);
            if (engine.RawPower == "P0/P4" && engine.Brake == engine.StableBrake && brake >= 0)
            {
                engine.SynchronizeP0(snapshot, now);
                host.ControllerLost = false;
                controller.Synchronize(NotchController.MapBrake(brake));
                sender.Hold(now);
                host.Log(Strings.Current.Format("log.jrets.sync", ("brake", NotchController.BrakeName(controller.Brake))));
            }
            else host.LogFailure(Strings.Current.Get("log.jrets.sync.failed"));
        }

        private void Desynchronize(string reason)
        {
            if (controller.Synchronized) host.Log(Strings.Current.Format("log.jrets.unsync", ("reason", reason)));
            controller.Invalidate();
        }

        private void ResetInput(string reason)
        {
            Desynchronize(reason);
            if (engine == null) return;
            engine = null;
            lastHeld = JretsAction.None;
            pad?.Send(NotchCommand.None);
        }

        private void Publish(Snapshot snapshot)
        {
            bool measured = Array.IndexOf(Calibration.Brake, engine.Brake) >= 0;
            View = new LinkView
            {
                Power = engine.Power ?? (engine.RawPower == "P0/P4" ? "P0/P4" : null),
                Brake = engine.Brake,
                PowerIndex = Array.IndexOf(Calibration.Power, engine.Power),
                BrakeIndex = Array.IndexOf(Calibration.Brake, measured ? engine.Brake : engine.StableBrake),
                OutputPower = controller.Synchronized ? (controller.Power == 0 ? "N" : "P" + controller.Power) : null,
                OutputBrake = controller.Synchronized ? NotchController.BrakeName(controller.Brake) : null,
                Pressed = Calibration.Buttons.Where(name => calibration.Pressed(snapshot.Pattern, name)).ToArray(),
                NeedsPowerSync = engine.NeedsPowerSync,
                Synchronized = controller.Synchronized,
                GameForeground = pad != null && foreground
            };
        }

        public void Fail(Exception error, LinkRequest request)
        {
            host.LogFailure(Strings.Current.Format("log.jrets.error", ("reason", error.Message)));
            host.CancelRequest();
            Close(request);
        }

        public void Close(LinkRequest request)
        {
            if (pad == null) { host.Connected = false; return; }
            Desynchronize(Strings.Current.Get("log.jrets.reason.closed"));
            lastHeld = JretsAction.None;
            foreground = false;
            var closing = pad;
            pad = null;
            try { closing.Send(NotchCommand.None); }
            catch (Exception e) { host.Log(Strings.Current.Format("log.jrets.release.failed", ("reason", e.Message))); }
            try { closing.Dispose(); }
            catch (Exception e) { host.Log(Strings.Current.Format("log.jrets.remove.failed", ("reason", e.Message))); }
            host.Connected = false;
            host.Log(Strings.Current.Get("log.jrets.removed"));
        }

        public void Reset()
        {
            engine = null;
            View = LinkView.Empty;
        }
    }

    // Sends one notch command or button pulse at a time with the press and release times JRETS needs.
    public sealed class NotchSender
    {
        public const int PressMs = 40;
        public const int ReleaseMs = 100;
        private readonly NotchController controller;
        private readonly Func<long> clock;
        private readonly Func<bool> gameForeground, stopping;
        private readonly Action<string> log;
        private long next;

        public NotchSender(NotchController controller, Func<long> clock, Func<bool> gameForeground, Func<bool> stopping, Action<string> log)
        {
            this.controller = controller;
            this.clock = clock;
            this.gameForeground = gameForeground;
            this.stopping = stopping;
            this.log = log;
        }

        public void Hold(long now) { next = now + ReleaseMs; }

        public void Advance(IJretsPad pad, int power, int brake, JretsAction held = JretsAction.None, JretsAction pulse = JretsAction.None)
        {
            var command = clock() < next ? NotchCommand.None : controller.Next(power, brake);
            if (command == NotchCommand.None && pulse == JretsAction.None) return;
            pad.Send(command, held | pulse);
            // Finish a short pulse before another HID read, which can block on disconnect.
            bool foregroundAfterPulse = false;
            try { Thread.Sleep(PressMs); }
            finally
            {
                foregroundAfterPulse = !stopping() && gameForeground();
                pad.Send(NotchCommand.None, foregroundAfterPulse ? held : JretsAction.None);
            }
            if (!foregroundAfterPulse) { controller.Invalidate(); return; }
            if (pulse != JretsAction.None) log(Strings.Current.Format("log.jrets.button", ("name", ButtonMapping.Label(pulse))));
            if (command == NotchCommand.None) return;
            controller.Sent(command);
            next = clock() + ReleaseMs;
            log(command + " → P" + controller.Power + " / " + NotchController.BrakeName(controller.Brake));
        }
    }
}
