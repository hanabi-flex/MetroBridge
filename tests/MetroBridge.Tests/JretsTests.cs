using System;
using System.IO;
using System.Linq;
using HIDMaestro;

namespace MetroBridge.Jrets
{
    internal static class JretsTests
    {
        private static void Check(bool result, string description)
        {
            if (!result) throw new InvalidOperationException("FAIL JRETS button mapping: " + description);
        }

        public static void Buttons()
        {
            var calibration = Calibration.MeasuredHid("test");
            var mapping = new ButtonMapping();
            var actions = Enum.GetValues<JretsAction>();
            for (int i = 0; i < Calibration.Buttons.Length; i++)
            {
                string name = Calibration.Buttons[i];
                var physical = (PhysicalButton)(1 << i);
                Check(ButtonMapping.Read(calibration, calibration.Samples[name]) == physical, "physical " + name);
                foreach (var action in actions)
                {
                    mapping[name] = action;
                    var gesture = new SyncGesture();
                    var mapped = new MappedButtons(mapping);
                    gesture.Update(physical, true, 0);
                    mapped.Update(physical, gesture, true);
                    var first = mapped.Held | mapped.Pulse;
                    gesture.Update(physical, true, 200);
                    mapped.Update(physical, gesture, true);
                    Check((first | mapped.Held | mapped.Pulse) == action, name + " -> " + action);
                    gesture.Update(physical, true, 400);
                    mapped.Update(physical, gesture, true);
                    bool horn = action == JretsAction.ElectronicHorn || action == JretsAction.AirHorn;
                    Check(mapped.Pulse == JretsAction.None && mapped.Held == (horn ? action : JretsAction.None), "hold " + name + " -> " + action);
                    gesture.Update(PhysicalButton.None, true, 410);
                    mapped.Update(PhysicalButton.None, gesture, true);
                    Check((mapped.Held | mapped.Pulse) == JretsAction.None, "release " + name);
                }
                mapping[name] = JretsAction.None;
            }
            mapping["A"] = JretsAction.ElectronicHorn;
            mapping["B"] = JretsAction.AirHorn;
            mapping["C"] = JretsAction.EbReset;
            mapping["SELECT"] = JretsAction.AtsConfirm;
            mapping["START"] = JretsAction.CruiseControl;
            var sync = new SyncGesture();
            var buttons = new MappedButtons(mapping);
            const PhysicalButton chord = PhysicalButton.Select | PhysicalButton.Start;
            Check(!sync.Update(PhysicalButton.Select, true, 0) && sync.Active == PhysicalButton.None, "chord arbitration");
            Check(!sync.Update(chord, true, 80) && sync.BlocksOutput, "chord start");
            Check(sync.Update(chord, true, 1080), "chord toggle");
            Check(!sync.Update(chord, true, 1500), "chord toggles once");
            Check(!sync.Update(PhysicalButton.Start, true, 1510) && sync.BlocksOutput && sync.Active == PhysicalButton.None, "release skew");
            Check(!sync.Update(PhysicalButton.None, true, 1520) && !sync.BlocksOutput && sync.Tap == PhysicalButton.None, "chord release");
            sync.Update(PhysicalButton.Select, true, 1600);
            buttons.Update(PhysicalButton.Select, sync, true);
            sync.Update(PhysicalButton.None, true, 1700);
            buttons.Update(PhysicalButton.None, sync, true);
            Check(buttons.Pulse == JretsAction.AtsConfirm, "short SELECT tap");
            sync.Update(PhysicalButton.Start, true, 1800);
            buttons.Update(PhysicalButton.Start, sync, true);
            sync.Update(PhysicalButton.None, true, 1850);
            buttons.Update(PhysicalButton.None, sync, true);
            Check(buttons.Pulse == JretsAction.CruiseControl, "short START tap");
            var combined = PhysicalButton.A | PhysicalButton.C;
            sync.Update(combined, true, 1860);
            buttons.Update(combined, sync, true);
            Check(buttons.Held == JretsAction.ElectronicHorn && buttons.Pulse == JretsAction.EbReset, "simultaneous buttons");
            buttons.Update(combined, sync, true);
            Check(buttons.Held == JretsAction.ElectronicHorn && buttons.Pulse == JretsAction.None, "no repeated pulse");
            buttons.Update(combined, sync, false);
            buttons.Update(combined, sync, true);
            Check((buttons.Held | buttons.Pulse) == JretsAction.None, "invalidation and no stale presses");
            buttons.Update(PhysicalButton.None, sync, true);
            buttons.Update(combined, sync, true);
            Check(buttons.Held == JretsAction.ElectronicHorn && buttons.Pulse == JretsAction.EbReset, "press again after invalidation");
            sync.Update(chord, false, 2000);
            Check(!sync.Update(chord, true, 2100) && !sync.Update(chord, true, 3300), "no focus-restored chord");
            sync.Update(PhysicalButton.None, true, 3310);

            string settings = Path.Combine(Path.GetTempPath(), "jrets-buttons-test-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                mapping.Save(settings);
                var loaded = ButtonMapping.Load(settings);
                Check(Calibration.Buttons.All(name => mapping[name] == loaded[name]), "settings round trip");
                loaded["A"] = JretsAction.AlarmContinuation;
                loaded.Save(settings);
                Check(ButtonMapping.Load(settings)["A"] == JretsAction.AlarmContinuation, "settings overwrite");
            }
            finally { if (File.Exists(settings)) File.Delete(settings); }

            using var context = new HMContext(HMBackend.Usbip);
            context.LoadDefaultProfiles();
            var profile = context.GetProfile("xbox-360-wired");
            var neutral = XboxOutput.Compose(profile, NotchCommand.None, JretsAction.None);
            var electronic = XboxOutput.Compose(profile, NotchCommand.PowerUp, JretsAction.ElectronicHorn);
            var all = XboxOutput.Compose(profile, NotchCommand.BrakeDown,
                JretsAction.ElectronicHorn | JretsAction.AirHorn | JretsAction.EbReset | JretsAction.AtsConfirm | JretsAction.AlarmContinuation | JretsAction.CruiseControl);
            Check(electronic.Hat == HMHat.South && electronic.Buttons == HMButton.None, "horn with power");
            Check(all.Buttons == (HMButton.X | HMButton.LeftBumper | HMButton.RightBumper | HMButton.B), "buttons with brake release");
            Check(electronic.Axes.SequenceEqual(HMGamepadStateHelpers.StandardAxes(profile, leftTrigger: 0.5f)), "half left trigger");
            Check(all.Axes.SequenceEqual(HMGamepadStateHelpers.StandardAxes(profile, leftTrigger: 1f, rightTrigger: 1f)), "full triggers");
            Check(neutral.Buttons == HMButton.None && neutral.Hat == HMHat.None, "neutral output");
        }

        public static void Decoding()
        {
            var calibration = Calibration.MeasuredHid("test");
            var engine = new Engine(calibration, new Profile(), 0);
            var neutral = Snapshot.FromHid(BitConverter.GetBytes(calibration.Samples["P0"]));
            engine.SynchronizeP0(neutral, 0);
            for (int p = 0; p < Calibration.Power.Length; p++)
            {
                var sample = Snapshot.FromHid(BitConverter.GetBytes(calibration.Samples[Calibration.Power[p]]));
                engine.Update(sample, p * 20);
                engine.Update(sample, p * 20 + 10);
                if (!engine.Valid || Array.IndexOf(Calibration.Power, engine.StablePower) != p) throw new InvalidOperationException("FAIL JRETS notch check 1");
            }
            var model = new NotchController();
            if (model.Next(4, 8) != NotchCommand.None) throw new InvalidOperationException("FAIL JRETS notch check 2");
            for (int initial = 0; initial <= NotchController.EmergencyBrake; initial++)
            for (int power = 0; power <= NotchController.MaximumPower; power++)
            for (int brake = 0; brake <= NotchController.EmergencyBrake; brake++)
            {
                model.Synchronize(initial);
                for (int step = 0; step < 20; step++)
                {
                    var command = model.Next(power, brake);
                    if (command == NotchCommand.None) break;
                    model.Sent(command);
                }
                if (model.Power != (brake == NotchController.EmergencyBrake ? 0 : power) || model.Brake != brake) throw new InvalidOperationException("FAIL JRETS notch check 3");
                model.Invalidate();
                if (model.Next(0, 0) != NotchCommand.None) throw new InvalidOperationException("FAIL JRETS notch check 4");
            }
            engine.SynchronizeP0(neutral, 190);
            for (int physicalBrake = 0; physicalBrake <= NotchController.EmergencyBrake; physicalBrake++)
            {
                var sample = Snapshot.FromHid(BitConverter.GetBytes(calibration.Samples[Calibration.Brake[physicalBrake]]));
                engine.Update(sample, 200 + physicalBrake * 20);
                engine.Update(sample, 210 + physicalBrake * 20);
                if (engine.StableBrake != Calibration.Brake[physicalBrake] || NotchController.MapBrake(engine.Output.Item2) != physicalBrake) throw new InvalidOperationException("FAIL JRETS notch check 5");
            }
            model.Synchronize(8);
            for (int i = 0; i < 5; i++) { if (model.Next(5, 8) != NotchCommand.PowerUp) throw new InvalidOperationException("FAIL JRETS notch check 6"); model.Sent(NotchCommand.PowerUp); }
            for (int i = 0; i < 5; i++) { if (model.Next(0, 8) != NotchCommand.PowerDown) throw new InvalidOperationException("FAIL JRETS notch check 7"); model.Sent(NotchCommand.PowerDown); }
            if (model.Power != 0 || model.Brake != 8) throw new InvalidOperationException("FAIL JRETS notch check 8");
            model.Synchronize(0);
            if (model.Next(0, NotchController.MapBrake(1)) != NotchCommand.BrakeUp) throw new InvalidOperationException("FAIL JRETS notch check 9");
            model.Sent(NotchCommand.BrakeUp);
            if (model.Brake != NotchController.HoldingBrake || model.Next(0, NotchController.MapBrake(1)) != NotchCommand.None) throw new InvalidOperationException("FAIL JRETS notch check 10");
            if (model.Next(0, NotchController.MapBrake(2)) != NotchCommand.BrakeUp) throw new InvalidOperationException("FAIL JRETS notch check 11");
            model.Sent(NotchCommand.BrakeUp);
            if (model.Next(0, NotchController.MapBrake(2)) != NotchCommand.None) throw new InvalidOperationException("FAIL JRETS notch check 12");
            model.Synchronize(NotchController.MapBrake(8));
            if (model.Brake != 8 || model.Next(0, NotchController.MapBrake(8)) != NotchCommand.None) throw new InvalidOperationException("FAIL JRETS notch check 13");
            if (model.Next(5, NotchController.MapBrake(9)) != NotchCommand.BrakeEmergency) throw new InvalidOperationException("FAIL JRETS notch check 14");
            model.Sent(NotchCommand.BrakeEmergency);
            if (model.Next(0, NotchController.MapBrake(8)) != NotchCommand.BrakeDown) throw new InvalidOperationException("FAIL JRETS notch check 15");
            model.Sent(NotchCommand.BrakeDown);
            if (model.Next(0, NotchController.MapBrake(8)) != NotchCommand.None) throw new InvalidOperationException("FAIL JRETS notch check 16");
        }
    }
}
