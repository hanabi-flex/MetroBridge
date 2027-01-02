using System.Globalization;
using System.Text;

namespace SerialPrototype;

/// <summary>
/// Test frames in the format of docs/PROTOCOL.md. All 410 combinations of power and brake take turns, so a reader notices a
/// missing, repeated or damaged frame.
/// </summary>
internal static class Frames
{
    public const int Count = 410;

    public static byte[] Numbered(int number) => Frame(number % 41 / 10m, number / 41 % 10);

    /// <summary>For watching in the game: every step stays for two seconds.</summary>
    public static byte[] Slow(TimeSpan time)
    {
        int step = (int)(time.TotalSeconds / 2) % 16;
        return step < 8 ? Frame(0, step) : Frame((step - 8) * 0.5m, 0);
    }

    private static byte[] Frame(decimal power, int brake) =>
        Encoding.ASCII.GetBytes($"PowerNotch={power.ToString("0.0", CultureInfo.InvariantCulture)},BrakeNotch={brake};");

    /// <summary>The number of a frame without its semicolon, or -1 for damaged text.</summary>
    public static int Number(string frame)
    {
        string[] parts = frame.Split(',', '=');
        if (parts is not ["PowerNotch", { Length: 3 }, "BrakeNotch", { Length: 1 }]) return -1;
        if (!decimal.TryParse(parts[1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal power) || power is < 0 or > 4) return -1;
        return int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out int brake) ? brake * 41 + (int)(power * 10) : -1;
    }
}

/// <summary>Checks what a program receives.</summary>
internal sealed class FrameCheck
{
    private readonly StringBuilder rest = new();
    private int last = -1;

    public int Good { get; private set; }
    public int Damaged { get; private set; }
    public int Missing { get; private set; }
    public int Repeated { get; private set; }
    public string Partial => rest.ToString();
    public Action<int> Received { get; set; }

    public void Add(string text)
    {
        foreach (char character in text)
        {
            if (character != ';') { rest.Append(character); continue; }
            int number = Frames.Number(rest.ToString());
            if (number < 0) { Damaged++; Console.WriteLine($"  damaged: '{rest}'"); }
            else
            {
                Good++;
                int step = last < 0 ? 1 : (number - last + Frames.Count) % Frames.Count;
                if (step == 0) Repeated++; else Missing += step - 1;
                last = number;
                Received?.Invoke(number);
            }
            rest.Clear();
        }
    }

    public override string ToString() => $"{Good} good, {Missing} missing, {Repeated} repeated, {Damaged} damaged{(rest.Length > 0 ? $", rest '{rest}'" : "")}";
}
