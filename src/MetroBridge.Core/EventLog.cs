using System;
using System.IO;

namespace MetroBridge
{
    // Appends events to events.log and keeps one previous file once it passes about 1 MiB.
    public sealed class EventLog
    {
        private const long MaximumSize = 1024 * 1024;
        private readonly object gate = new object();
        private readonly string directory;
        private string failure;
        public event Action<string> Appended;
        public string FilePath { get; }

        public EventLog(string directory)
        {
            this.directory = directory;
            FilePath = Path.Combine(directory, "events.log");
        }

        public void Append(string message) { Append(DateTime.Now, message); }

        public void Append(DateTime time, string message)
        {
            string entry = time.ToString("HH:mm:ss.fff") + " " + message;
            string error = null;
            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(directory);
                    if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaximumSize)
                        File.Move(FilePath, Path.Combine(directory, "events.previous.log"), true);
                    File.AppendAllText(FilePath, entry + Environment.NewLine);
                    failure = null;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    if (failure != e.Message) error = Strings.Current.Format("log.file.error", ("reason", e.Message));
                    failure = e.Message;
                }
            }
            Appended?.Invoke(entry);
            if (error != null) Appended?.Invoke(error);
        }
    }
}
