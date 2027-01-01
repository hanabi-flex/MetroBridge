using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace MetroBridge.Jrets
{
    // For virtual-input tests only. The command file contains "sync 4",
    // "2 4", or "stop". Brake numbers include HB: 0=N, 1=HB, 2=B1, ..., 9=EB.
    internal static class JretsDiagnostic
    {
        private static volatile bool stopping;

        public static int Run(string path)
        {
            Console.CancelKeyPress += (sender, eventArgs) => { eventArgs.Cancel = true; stopping = true; };
            using (var pad = new XboxPad())
            {
                pad.Send(NotchCommand.None);
                Console.WriteLine("가상 Xbox 360 컨트롤러 생성 완료.");
                try { Follow(pad, path); }
                finally { pad.Send(NotchCommand.None); }
            }
            return 0;
        }

        private static void Follow(IJretsPad pad, string path)
        {
            var controller = new NotchController();
            var clock = Stopwatch.StartNew();
            var sender = new NotchSender(controller, () => clock.ElapsedMilliseconds, GameWindow.IsForeground, () => stopping, Console.WriteLine);
            int power = 0, brake = 0;
            string previous = "";
            while (!stopping)
            {
                string command;
                try
                {
                    using (var input = new StreamReader(File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
                        command = input.ReadToEnd().Trim();
                }
                catch (IOException) { Thread.Sleep(10); continue; }
                if (command.Length == 0) { Thread.Sleep(10); continue; }
                if (command == "stop") break;
                if (!GameWindow.IsForeground())
                {
                    controller.Invalidate(); previous = "";
                    Thread.Sleep(30); continue;
                }
                if (command != previous)
                {
                    var fields = command.Split(' ');
                    if (fields.Length == 2 && fields[0] == "sync" && int.TryParse(fields[1], out brake))
                    {
                        pad.Send(NotchCommand.None); power = 0;
                        controller.Synchronize(brake); sender.Hold(clock.ElapsedMilliseconds);
                        Console.WriteLine("SYNC " + NotchController.BrakeName(brake));
                    }
                    else if (fields.Length == 2 && int.TryParse(fields[0], out power) && int.TryParse(fields[1], out brake))
                    {
                        if (power < 0 || power > NotchController.MaximumPower || brake < 0 || brake > NotchController.EmergencyBrake)
                            throw new ArgumentException("Invalid diagnostic target");
                        Console.WriteLine("TARGET P" + power + " " + NotchController.BrakeName(brake));
                    }
                    else throw new ArgumentException("Invalid diagnostic command");
                    previous = command;
                }
                sender.Advance(pad, power, brake);
                Thread.Sleep(10);
            }
        }
    }
}
