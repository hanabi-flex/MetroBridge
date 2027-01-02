using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using MetroBridge;
using MetroBridge.Jrets;

// End-to-end checks of the worker with a simulated controller, serial port, virtual pad and game window.
internal static class BridgeHostTests
{
    private sealed class FakeController : IController
    {
        private readonly Rig rig;
        public string Identity { get; }
        public FakeController(Rig rig, string identity) { this.rig = rig; Identity = identity; }
        public Snapshot Read()
        {
            Thread.Sleep(2);
            if (rig.Present != Identity) throw new IOException("Simulated disconnect");
            lock (rig.Played) if (rig.Played.Count > 0) return Snapshot.FromHid(rig.Played.Dequeue());
            return Snapshot.FromHid(BitConverter.GetBytes(Interlocked.Read(ref rig.Pattern)));
        }
        public void Dispose() { }
    }

    private sealed class FakeSerial : IOutput
    {
        private readonly Rig rig;
        public FakeSerial(Rig rig) { this.rig = rig; }
        public void Write(string message)
        {
            if (rig.SerialFails) throw new IOException("Simulated write failure");
            lock (rig.Frames) rig.Frames.Add(Protocol.Validate(message));
        }
        public void Dispose() { Interlocked.Increment(ref rig.SerialClosed); }
    }

    private sealed class FakePad : IJretsPad
    {
        private readonly Rig rig;
        public FakePad(Rig rig) { this.rig = rig; }
        public void Send(NotchCommand command, JretsAction actions)
        {
            lock (rig.Sent)
            {
                rig.Last = Tuple.Create(command, actions);
                if (command != NotchCommand.None) rig.Sent.Add(command);
                rig.Actions |= actions;
            }
        }
        public void Dispose() { Interlocked.Increment(ref rig.PadClosed); }
    }

    private sealed class FakeGamePort : IGamePort
    {
        private readonly Rig rig;
        public FakeGamePort(Rig rig) { this.rig = rig; }
        public string Name => rig.PortName;
        public GamePortState State => rig.PortState;
        public void Check() { if (rig.PortLost) throw new IOException("Simulated port loss"); }
        public void Write(string frame) { lock (rig.Frames) rig.Frames.Add(Protocol.Validate(frame)); }
        public void Dispose() { Interlocked.Increment(ref rig.Unplugged); }
    }

    private sealed class Rig : IDisposable
    {
        public static readonly Calibration Measured = Calibration.MeasuredHid("one");
        public volatile string Present = "one";
        public long Pattern = (long)Measured.Samples["P0"];
        // Reports returned once, before Pattern applies again.
        public readonly Queue<byte[]> Played = new Queue<byte[]>();
        public readonly List<string> Frames = new List<string>();
        public readonly List<NotchCommand> Sent = new List<NotchCommand>();
        public JretsAction Actions;
        public Tuple<NotchCommand, JretsAction> Last;
        public int SerialOpened, SerialClosed, PadOpened, PadClosed, PlugFailures, Plugged, Unplugged;
        // The built-in port. Windows gives it a name a moment after it was plugged in.
        public volatile string PortName = "COM4";
        public volatile GamePortState PortState;
        public volatile bool PlugFails, PortLost;
        // Opening a port or pad waits for this, to check what happens while it is still opening.
        public readonly ManualResetEventSlim Opening = new ManualResetEventSlim(true);
        public volatile bool SerialFails, OpenFails, PadFails, Foreground = true;
        public readonly BridgeHost Host;
        public readonly List<string> Log = new List<string>();

        public Rig(GameTarget target, Action<Settings> configure = null, Action<Rig> prepare = null)
        {
            prepare?.Invoke(this);
            var plain = new Profile();
            var settings = new Settings { Target = target, Port = "COM-TEST", Profiles = new List<Profile> { plain }, ProfileName = plain.Name };
            configure?.Invoke(settings);
            Host = new BridgeHost(settings,
                () => Present == null ? new IController[0] : new IController[] { new FakeController(this, Present) },
                port =>
                {
                    Interlocked.Increment(ref SerialOpened);
                    Opening.Wait();
                    if (OpenFails) throw new IOException("Simulated open failure");
                    return new FakeSerial(this);
                },
                () =>
                {
                    if (PadFails) throw new InvalidOperationException("Simulated driver failure");
                    Interlocked.Increment(ref PadOpened);
                    Opening.Wait();
                    return new FakePad(this);
                },
                () => Foreground,
                () =>
                {
                    if (PlugFails) { Interlocked.Increment(ref PlugFailures); throw new IOException("Simulated plug failure"); }
                    Interlocked.Increment(ref Plugged);
                    return new FakeGamePort(this);
                });
            Host.RefreshDevices();
            Host.Start();
        }

        // Positions are combined the way the adapter reports them: the differences from neutral add up.
        public void Move(params string[] positions)
        {
            ulong neutral = Measured.Neutral.Value, value = neutral;
            foreach (string position in positions) value ^= Measured.Samples[position] ^ neutral;
            Interlocked.Exchange(ref Pattern, (long)value);
        }

        // The reports measured while the controller was unplugged from the adapter and plugged in again
        // with both handles at rest (measurements/hid-reattach.md). The third line is identical to P3.
        public void Reattach(int absentReports = 60)
        {
            Move("P0");
            lock (Played)
                foreach (var (report, count) in new[]
                {
                    ("00-00-F0-7F-7F-7F-7F-FF", absentReports), ("00-F0-F0-7F-00-7F-7F-41", 2), ("00-B1-F0-00-00-7F-7F-41", 2)
                })
                    for (int i = 0; i < count; i++) Played.Enqueue(report.Split('-').Select(x => Convert.ToByte(x, 16)).ToArray());
        }

        public string LastFrame { get { lock (Frames) return Frames.LastOrDefault(); } }
        public NotchCommand[] Commands { get { lock (Sent) return Sent.ToArray(); } }

        public bool Logged(string text)
        {
            while (Host.TryTakeEvent(out var entry)) Log.Add(entry.Message);
            return Log.Any(line => line.Contains(text));
        }

        public void Dispose() { Host.Dispose(); }
    }

    private static void Wait(Func<bool> condition, string description, int timeout = 4000)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > timeout) throw new Exception("Timed out: " + description);
            Thread.Sleep(5);
        }
    }

    private static void True(bool condition, string description) { if (!condition) throw new Exception(description); }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }

    private static void SynchronizeHmmsim(Rig rig)
    {
        Wait(() => rig.Host.Status.View.NeedsPowerSync, "ambiguous P0/P4");
        Wait(() => { try { rig.Host.SynchronizeP0(); return true; } catch (InvalidOperationException) { return false; } }, "stable P0");
        Wait(() => rig.Host.Status.View.PowerIndex == 0, "P0 synchronized");
    }

    private static void SynchronizeJrets(Rig rig, string brake)
    {
        Wait(() => rig.Host.Status.Connected, "virtual pad");
        rig.Move(brake);
        Thread.Sleep(150);
        rig.Move(brake, "SELECT", "START");
        Wait(() => rig.Host.Status.View.Synchronized, "chord synchronizes");
        rig.Move(brake);
        Thread.Sleep(50);
    }

    public static readonly Dictionary<string, Action> All = new Dictionary<string, Action>
    {
        ["host Hmmsim frames, manual frame and disconnect notch"] = () =>
        {
            using var rig = new Rig(GameTarget.Hmmsim, s => { s.SendOnDisconnect = true; s.Interval = 50; });
            SynchronizeHmmsim(rig);
            rig.Host.SetSwitches(new Dictionary<string, string> { ["DSD"] = "On" });
            rig.Host.Connect();
            Wait(() => rig.LastFrame == "DSD=On,PowerNotch=0,BrakeNotch=0;", "first frame");
            Throws<InvalidOperationException>(() => rig.Host.Change(s => s.Filter = 10));
            rig.Move("P1", "B3");
            Wait(() => rig.LastFrame == "DSD=On,PowerNotch=1,BrakeNotch=3;", "P1/B3 frame");
            Throws<FormatException>(() => rig.Host.SendManual("PowerNotch=9;"));
            rig.Host.SendManual("PowerNotch=2,BrakeNotch=1;");
            Wait(() => { lock (rig.Frames) return rig.Frames.Contains("PowerNotch=2,BrakeNotch=1;"); }, "manual frame");
            rig.Host.Disconnect();
            Wait(() => !rig.Host.Status.Busy, "disconnected");
            True(rig.LastFrame == "PowerNotch=0,BrakeNotch=9;" && rig.SerialClosed == 1, "disconnect notch and closed port");
        },
        ["host Hmmsim input loss without reconnect"] = () =>
        {
            using var rig = new Rig(GameTarget.Hmmsim);
            SynchronizeHmmsim(rig);
            rig.Host.Connect();
            Wait(() => rig.LastFrame != null, "frame");
            rig.Present = null;
            Wait(() => !rig.Host.Status.Busy, "request cancelled");
            True(rig.SerialClosed == 1 && !rig.Host.Status.InputPresent, "port closed after input loss");
        },
        ["host Hmmsim reconnect blocks frames until P0 is synchronized"] = () =>
        {
            using var rig = new Rig(GameTarget.Hmmsim, s => s.Reconnect = true);
            SynchronizeHmmsim(rig);
            rig.Host.Connect();
            Wait(() => rig.LastFrame != null, "frame");
            rig.Present = null;
            Wait(() => rig.SerialClosed == 1 && rig.Host.Status.Requested, "waiting for input");
            lock (rig.Frames) rig.Frames.Clear();
            rig.Present = "one";
            Wait(() => rig.Host.Status.Connected, "reconnected");
            Thread.Sleep(300);
            True(rig.LastFrame == null, "no frame before synchronization");
            SynchronizeHmmsim(rig);
            Wait(() => rig.LastFrame != null, "frame after synchronization");
        },
        ["host Hmmsim controller unplugged from the adapter"] = () =>
        {
            // One report is the shortest dropout that was measured.
            foreach (int absent in new[] { 60, 1 })
            {
                using var rig = new Rig(GameTarget.Hmmsim);
                rig.Host.Change(s => s.Profiles.First(x => x.Name == s.ProfileName).Mappings["A"] = new Mapping { Key = "Klaxon" });
                SynchronizeHmmsim(rig);
                rig.Host.Connect();
                rig.Move("P1", "A");
                Wait(() => rig.LastFrame == "Klaxon=On,PowerNotch=1,BrakeNotch=0;", "P1 with horn");
                lock (rig.Frames) rig.Frames.Clear();
                rig.Reattach(absent);
                Wait(() => rig.LastFrame != null && rig.LastFrame.Contains("BrakeNotch=9"), "emergency brake");
                Throws<InvalidOperationException>(() => rig.Host.SynchronizeP0());
                Wait(() => rig.Host.Status.InputPresent, "controller settled");
                Thread.Sleep(300);
                lock (rig.Frames) True(rig.Frames.All(x => x == "Klaxon=Off,PowerNotch=0,BrakeNotch=9;" || x == "Klaxon=On,PowerNotch=1,BrakeNotch=0;" ), "frames " + string.Join(" ", rig.Frames));
                True(rig.LastFrame == "Klaxon=Off,PowerNotch=0,BrakeNotch=9;", "emergency brake is the last frame");
                True(rig.Host.Status.Connected && rig.SerialClosed == 0 && rig.Host.Status.View.NeedsPowerSync, "port kept and synchronization required");
                // A position that can be told apart is not enough either.
                rig.Move("P2");
                Wait(() => rig.Host.Status.View.PowerIndex == 2, "P2 shown");
                Thread.Sleep(200);
                True(rig.Host.Status.View.NeedsPowerSync && rig.LastFrame.Contains("BrakeNotch=9"), "no output at P2");
                // Nor is a profile or filter change, which rebuilds the decoder.
                rig.Host.Disconnect();
                Wait(() => !rig.Host.Status.Busy, "disconnected");
                rig.Host.Change(s => s.Filter = 40);
                lock (rig.Frames) rig.Frames.Clear();
                rig.Host.Connect();
                Wait(() => rig.Host.Status.Connected, "connected again");
                Thread.Sleep(200);
                True(rig.LastFrame == null, "still blocked after a settings change");
                rig.Move("P0");
                Wait(() => rig.Host.Status.View.Power == "P0/P4", "back at P0");
                Wait(() => { try { rig.Host.SynchronizeP0(); return true; } catch (InvalidOperationException) { return false; } }, "stable P0");
                Wait(() => rig.LastFrame == "Klaxon=Off,PowerNotch=0,BrakeNotch=0;", "output after synchronization");
            }
        },
        ["host Hmmsim brakes after a lost controller even if the output was suspended"] = () =>
        {
            using var rig = new Rig(GameTarget.Hmmsim);
            rig.Move("P2");
            Wait(() => rig.Host.Status.View.PowerIndex == 2, "P2 without synchronization");
            rig.Host.Connect();
            Wait(() => rig.LastFrame == "PowerNotch=2,BrakeNotch=0;", "traction");
            rig.Move("P0");
            Wait(() => rig.Host.Status.View.NeedsPowerSync, "position unknown");
            rig.Reattach();
            Wait(() => rig.LastFrame == "PowerNotch=0,BrakeNotch=9;", "emergency brake");
        },
        ["host JRETS controller unplugged from the adapter"] = () =>
        {
            using var rig = new Rig(GameTarget.Jrets);
            rig.Host.SetButtons(new ButtonMapping { ["A"] = JretsAction.AirHorn });
            rig.Host.Connect();
            SynchronizeJrets(rig, "B2");
            rig.Move("P1", "B2", "A");
            Wait(() => rig.Host.Status.View.OutputPower == "P1" && rig.Last.Item2 == JretsAction.AirHorn, "P1 with horn");
            lock (rig.Sent) rig.Sent.Clear();
            rig.Reattach();
            Wait(() => !rig.Host.Status.View.Synchronized && !rig.Host.Status.InputPresent, "synchronization released");
            Wait(() => rig.Host.Status.InputPresent, "controller settled");
            Thread.Sleep(500);
            True(rig.Commands.SequenceEqual(new[] { NotchCommand.BrakeEmergency }), "commands " + string.Join(",", rig.Commands));
            lock (rig.Sent) True(rig.Last.Item1 == NotchCommand.None && rig.Last.Item2 == JretsAction.None, "buttons released");
            True(rig.Host.Status.Connected && rig.PadClosed == 0 && !rig.Host.Status.View.Synchronized, "pad kept");
            SynchronizeJrets(rig, "B2");
            True(rig.Commands.Length == 1 && rig.Host.Status.View.OutputPower == "N", "no command at the new synchronized position");
        },
        ["host ignores false positions after the controller is plugged in at launch"] = () =>
        {
            using var rig = new Rig(GameTarget.Hmmsim);
            rig.Reattach(5);
            Wait(() => rig.Host.Status.InputPresent, "controller settled");
            Thread.Sleep(100);
            True(rig.Host.Status.View.Power == "P0/P4" && rig.Host.Status.View.NeedsPowerSync, "position unknown, not " + rig.Host.Status.View.Power);
        },
        ["host Hmmsim port failure and retry"] = () =>
        {
            using var rig = new Rig(GameTarget.Hmmsim) { OpenFails = true };
            SynchronizeHmmsim(rig);
            rig.Host.Connect();
            Wait(() => !rig.Host.Status.Busy, "cancelled");
            Wait(() => rig.Logged("Simulated open failure"), "failure reported");
            rig.Host.Change(s => s.Reconnect = true);
            rig.Host.Connect();
            Wait(() => rig.SerialOpened >= 2, "retried");
            rig.OpenFails = false;
            Wait(() => rig.Host.Status.Connected, "connected after retry");
            rig.SerialFails = true;
            Wait(() => !rig.Host.Status.Connected, "write failure closes port");
            rig.SerialFails = false;
            Wait(() => rig.Host.Status.Connected, "connected after write failure");
        },
        ["host built-in port stays plugged in while it is chosen"] = () =>
        {
            using var rig = new Rig(GameTarget.Hmmsim, s => { s.Port = BuiltInPort.Setting; s.SendOnDisconnect = true; }, x => x.PortName = null);
            Wait(() => rig.Plugged == 1, "plugged in without a connection");
            SynchronizeHmmsim(rig);
            rig.Host.Connect();
            Thread.Sleep(150);
            True(!rig.Host.Status.Connected && rig.Host.Status.Busy && rig.Host.Status.View.PortName == null, "waits for the name");
            rig.PortName = "COM4";
            Wait(() => rig.LastFrame == "PowerNotch=0,BrakeNotch=0;", "frame");
            True(rig.Host.Status.View.PortName == "COM4" && rig.Host.Status.View.PortState == GamePortState.Waiting && rig.Logged("COM4"), "name shown");
            foreach (var state in new[] { GamePortState.Open, GamePortState.Stalled })
            {
                rig.PortState = state;
                Wait(() => rig.Host.Status.View.PortState == state, state + " shown");
            }
            rig.Host.Disconnect();
            Wait(() => !rig.Host.Status.Busy, "disconnected");
            True(rig.LastFrame == "PowerNotch=0,BrakeNotch=9;" && rig.Unplugged == 0 && rig.SerialOpened == 0, "disconnect notch, and the game keeps its port");
            rig.Host.Connect();
            Wait(() => rig.Host.Status.Connected, "connected again");
            rig.Present = null;
            Wait(() => !rig.Host.Status.Busy, "input lost");
            Thread.Sleep(150);
            True(rig.Plugged == 1 && rig.Unplugged == 0 && rig.Host.Status.View.PortName == "COM4", "kept without a controller");
            rig.Host.Change(s => s.Target = GameTarget.Jrets);
            Wait(() => rig.Unplugged == 1, "unplugged for JRETS");
            rig.Host.Change(s => s.Target = GameTarget.Hmmsim);
            Wait(() => rig.Plugged == 2, "plugged in again");
            rig.Host.Change(s => s.Port = "COM-TEST");
            Wait(() => rig.Unplugged == 2 && rig.Host.Status.View.PortName == null, "unplugged for another port");
            rig.Host.Change(s => s.Port = BuiltInPort.Setting);
            Wait(() => rig.Plugged == 3, "chosen again");
            rig.Host.Dispose();
            True(rig.Unplugged == 3, "unplugged at the end");
        },
        ["host built-in port failure, loss and retry"] = () =>
        {
            using var rig = new Rig(GameTarget.Hmmsim, s => s.Port = BuiltInPort.Setting, x => x.PlugFails = true);
            Wait(() => rig.Host.Status.View.PortError == "Simulated plug failure", "failure shown without a connection");
            SynchronizeHmmsim(rig);
            int failures = rig.PlugFailures;
            rig.Host.Connect();
            Wait(() => !rig.Host.Status.Busy && rig.PlugFailures > failures, "tried at once and cancelled", 2000);
            rig.Host.Change(s => s.Reconnect = true);
            rig.PlugFails = false;
            rig.Host.Connect();
            Wait(() => rig.LastFrame != null && rig.Host.Status.View.PortError == null, "connected");
            rig.PortLost = true;
            Wait(() => !rig.Host.Status.Connected && rig.Host.Status.View.PortError == "Simulated port loss" && rig.Logged("Simulated port loss"), "loss shown");
            rig.PortLost = false;
            lock (rig.Frames) rig.Frames.Clear();
            Wait(() => rig.Host.Status.Connected && rig.LastFrame != null, "connected again", 8000);
            rig.Host.Dispose();
            True(rig.Plugged >= 2 && rig.Plugged == rig.Unplugged, "every port was unplugged");
        },
        ["host target switch is blocked while connected"] = () =>
        {
            using var rig = new Rig(GameTarget.Hmmsim);
            SynchronizeHmmsim(rig);
            rig.Host.Connect();
            Wait(() => rig.Host.Status.Connected, "connected");
            Throws<InvalidOperationException>(() => rig.Host.Change(s => s.Target = GameTarget.Jrets));
            rig.Host.Disconnect();
            Wait(() => !rig.Host.Status.Busy, "disconnected");
            rig.Host.Change(s => s.Target = GameTarget.Jrets);
            rig.Host.Connect();
            Wait(() => rig.Host.Status.Connected && rig.PadOpened == 1, "JRETS connected in the same process");
            rig.Host.Disconnect();
            Wait(() => !rig.Host.Status.Busy, "JRETS disconnected");
            True(rig.PadClosed == 1, "pad removed");
        },
        ["host stays busy until a cancelled connection has closed"] = () =>
        {
            foreach (var target in new[] { GameTarget.Hmmsim, GameTarget.Jrets })
            {
                using var rig = new Rig(target);
                Wait(() => rig.Host.Status.InputPresent, "input");
                rig.Opening.Reset();
                rig.Host.Connect();
                Wait(() => rig.SerialOpened + rig.PadOpened == 1, "opening");
                rig.Host.Disconnect();
                True(rig.Host.Status.Busy, "busy while opening");
                Throws<InvalidOperationException>(() => rig.Host.Change(s => s.Target = target == GameTarget.Jrets ? GameTarget.Hmmsim : GameTarget.Jrets));
                Throws<InvalidOperationException>(() => rig.Host.SetButtons(new ButtonMapping()));
                rig.Opening.Set();
                Wait(() => !rig.Host.Status.Busy, "closed");
                True(rig.SerialClosed + rig.PadClosed == 1, "nothing left open");
            }
        },
        ["host forgets Hmmsim handle history while JRETS is selected"] = () =>
        {
            using var rig = new Rig(GameTarget.Hmmsim);
            SynchronizeHmmsim(rig);
            foreach (int notch in new[] { 1, 2, 3 })
            {
                rig.Move("P" + notch);
                Wait(() => rig.Host.Status.View.PowerIndex == notch, "P" + notch);
            }
            rig.Host.Change(s => s.Target = GameTarget.Jrets);
            Wait(() => rig.Host.Status.View.PowerIndex == 3 || rig.Host.Status.View.Power == null, "JRETS selected");
            rig.Move("P0");
            Thread.Sleep(150);
            rig.Host.Change(s => s.Target = GameTarget.Hmmsim);
            rig.Host.Connect();
            Wait(() => rig.Host.Status.Connected && rig.Host.Status.View.NeedsPowerSync, "synchronization required");
            Thread.Sleep(200);
            True(rig.LastFrame == null, "no frame from stale history");
        },
        ["host JRETS keeps a registered Hmmsim calibration"] = () =>
        {
            var registered = Calibration.MeasuredHid("one");
            using var rig = new Rig(GameTarget.Jrets, s => s.Calibration = registered);
            Wait(() => rig.Host.Status.InputPresent, "input");
            rig.Present = "two";
            Wait(() => rig.Host.Selected?.Identity == "two" && rig.Host.Status.InputPresent, "controller on another port");
            True(ReferenceEquals(rig.Host.Settings.Calibration, registered), "calibration kept");
            rig.Host.Change(s => s.Target = GameTarget.Hmmsim);
            True(rig.Host.Settings.Calibration.Device == "two", "measured calibration for the new port");
        },
        ["host JRETS sync, notches, buttons and focus loss"] = () =>
        {
            using var rig = new Rig(GameTarget.Jrets);
            var mapping = new ButtonMapping { ["A"] = JretsAction.EbReset, ["B"] = JretsAction.AirHorn };
            rig.Host.SetButtons(mapping);
            rig.Host.Connect();
            SynchronizeJrets(rig, "B8");
            True(rig.Commands.Length == 0 && rig.Host.Status.View.OutputBrake == "B7", "no command at the synchronized position");
            rig.Move("P1", "B8");
            Wait(() => rig.Host.Status.View.OutputPower == "P1", "P1");
            rig.Move("P2", "B7");
            Wait(() => rig.Host.Status.View.OutputPower == "P2" && rig.Host.Status.View.OutputBrake == "B6", "P2/B6");
            // Either handle can settle first when both move at once.
            True(rig.Commands[0] == NotchCommand.PowerUp && rig.Commands.Skip(1).OrderBy(x => x).SequenceEqual(new[] { NotchCommand.PowerUp, NotchCommand.BrakeDown }.OrderBy(x => x)), "commands " + string.Join(",", rig.Commands));
            rig.Move("P2", "B7", "A");
            Wait(() => { lock (rig.Sent) return (rig.Actions & JretsAction.EbReset) != 0; }, "EB reset pulse");
            rig.Move("P2", "B7", "B");
            Wait(() => { lock (rig.Sent) return rig.Last.Item2 == JretsAction.AirHorn; }, "horn held");
            rig.Foreground = false;
            Wait(() => !rig.Host.Status.View.Synchronized, "focus loss");
            Wait(() => { lock (rig.Sent) return rig.Last.Item1 == NotchCommand.None && rig.Last.Item2 == JretsAction.None; }, "neutral after focus loss");
            int sent = rig.Commands.Length;
            rig.Foreground = true;
            rig.Move("P1", "B7");
            Thread.Sleep(300);
            True(rig.Commands.Length == sent, "no command before synchronizing again");
        },
        ["host JRETS emergency brake and chord release"] = () =>
        {
            using var rig = new Rig(GameTarget.Jrets);
            rig.Host.Connect();
            SynchronizeJrets(rig, "B2");
            rig.Move("EB");
            Wait(() => rig.Host.Status.View.OutputBrake == "EB", "EB");
            rig.Move("EB", "SELECT", "START");
            Wait(() => !rig.Host.Status.View.Synchronized, "chord desynchronizes");
            True(rig.Commands.SequenceEqual(new[] { NotchCommand.BrakeEmergency }), "single emergency command");
        },
        ["host JRETS keeps the pad when the controller moves to another port"] = () =>
        {
            using var rig = new Rig(GameTarget.Jrets);
            rig.Host.Connect();
            SynchronizeJrets(rig, "B8");
            rig.Present = null;
            Wait(() => !rig.Host.Status.InputPresent, "input lost");
            True(rig.Host.Status.Connected && rig.PadClosed == 0, "pad kept");
            rig.Present = "two";
            Wait(() => rig.Host.Status.InputPresent && rig.Host.Selected.Identity == "two", "controller found again");
            True(!rig.Host.Status.View.Synchronized && rig.PadOpened == 1, "synchronization required");
            SynchronizeJrets(rig, "B8");
        },
        ["host JRETS waits for a controller and reports driver failure"] = () =>
        {
            using var rig = new Rig(GameTarget.Jrets) { PadFails = true };
            rig.Host.Connect();
            Wait(() => !rig.Host.Status.Busy, "cancelled");
            Wait(() => rig.Logged("Simulated driver failure"), "failure reported");
            rig.PadFails = false;
            rig.Present = null;
            Wait(() => !rig.Host.Status.InputPresent, "no input");
            rig.Host.Connect();
            Wait(() => rig.Host.Status.Connected, "pad without controller");
        },
        ["settings from v0.2.0 load with both games' data"] = () =>
        {
            string directory = Path.Combine(Path.GetTempPath(), "metrobridge-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string path = Path.Combine(directory, "settings.json");
                new Settings { Port = "COM10", Filter = 70, Target = GameTarget.Jrets }.Save(path);
                string json = File.ReadAllText(path);
                True(json.Contains("\"Target\":1"), "target is stored");
                File.WriteAllText(path, json.Replace("\"Target\":1,", "").Replace(",\"Target\":1", ""));
                True(!File.ReadAllText(path).Contains("Target"), "v0.2.0 layout");
                var loaded = Settings.Load(path);
                True(loaded.Target == GameTarget.Hmmsim && loaded.Port == "COM10" && loaded.Filter == 70 && loaded.Profiles.Count == 3, "v0.2.0 settings");
                string buttons = Path.Combine(directory, ButtonMapping.FileName);
                File.WriteAllText(buttons, "{\"A\":\"EbReset\",\"B\":\"CruiseControl\",\"C\":\"AirHorn\",\"SELECT\":\"AtsConfirm\",\"START\":\"AlarmContinuation\"}");
                True(ButtonMapping.Load(buttons)["C"] == JretsAction.AirHorn, "v0.2.0 buttons");
            }
            finally { Directory.Delete(directory, true); }
        },
        ["a new user starts with usable profiles and buttons"] = () =>
        {
            var settings = new Settings();
            settings.Validate();
            True(settings.Port == "" && settings.Device == "" && settings.Calibration.Samples.Count == 0, "nothing from another computer");
            True(settings.Profiles.Single(x => x.Name == settings.ProfileName).Power[2] == 1.8m, "selected profile");
            foreach (var profile in settings.Profiles)
                True(string.Join(" ", Calibration.Buttons.Select(x => profile.Mappings[x].Key)) == "HLpS Klaxon HLpDS ADS ELBCOS", profile.Name);
            settings.Profiles[0].Mappings["A"].Key = "";
            True(settings.Profiles[1].Mappings["A"].Key == "HLpS" && new Settings().Profiles[0].Mappings["A"].Key == "HLpS", "profiles do not share mappings");
            var buttons = ButtonMapping.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), ButtonMapping.FileName));
            True(string.Join(" ", Calibration.Buttons.Select(x => buttons[x])) == "EbReset CruiseControl AirHorn AtsConfirm AlarmContinuation", "JRETS buttons");
        },
        ["settings reject files that are not settings"] = () =>
        {
            string path = Path.Combine(Path.GetTempPath(), "metrobridge-test-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                new ButtonMapping { ["A"] = JretsAction.EbReset }.Save(path);
                string buttons = File.ReadAllText(path);
                new Settings { Port = "COM10" }.Save(path);
                string settings = File.ReadAllText(path);
                foreach (string content in new[]
                {
                    buttons, "", "{}", "null", "[]", "3", "text", "{\"Settings\":" + settings + "}", settings.Substring(0, settings.Length / 2),
                    settings.Replace("\"Profiles\":", "\"Other\":"), settings.Replace("\"Interval\":100", "\"Interval\":\"fast\""), settings.Replace("\"Interval\":100", "\"Interval\":5")
                })
                {
                    File.WriteAllText(path, content);
                    try { Settings.Load(path); }
                    catch (InvalidOperationException) { continue; }
                    throw new Exception("accepted " + content.Substring(0, Math.Min(60, content.Length)));
                }
                File.WriteAllText(path, settings);
                True(Settings.Load(path).Port == "COM10", "the unchanged file is accepted");
            }
            finally { File.Delete(path); }
        },
        ["event log rotation"] = () =>
        {
            string directory = Path.Combine(Path.GetTempPath(), "metrobridge-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                var log = new EventLog(directory);
                log.Append("first");
                File.AppendAllText(log.FilePath, new string('x', 1100000));
                log.Append("second");
                True(new FileInfo(log.FilePath).Length < 100 && File.Exists(Path.Combine(directory, "events.previous.log")), "rotated");
            }
            finally { Directory.Delete(directory, true); }
        }
    };
}
