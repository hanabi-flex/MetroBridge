using System;

namespace MetroBridge;

public enum GamePortState
{
    /// <summary>No game has opened the port.</summary>
    Waiting,
    Open,
    /// <summary>The game has the port open but does not read from it, which can happen after sleep. It has to open the port again.</summary>
    Stalled
}

/// <summary>A COM port that MetroBridge itself offers to the game. All members are called on the worker thread only.</summary>
public interface IGamePort : IDisposable
{
    /// <summary>For example COM3, or null until Windows has created the port.</summary>
    string Name { get; }
    GamePortState State { get; }
    /// <summary>Looks at the port again. Throws when it was lost or could not be created.</summary>
    void Check();
    /// <summary>Hands the newest frame to the game. Without a game it is dropped.</summary>
    void Write(string frame);
}

/// <summary>The choice of the built-in port in <see cref="Settings.Port"/>.</summary>
public static class BuiltInPort
{
    public const string Setting = "MetroBridge";

    /// <summary>False until this program has a USB ID that may be given to others.</summary>
    public static bool Available => CdcDescriptors.MayBeUsed;

    /// <summary>The COM port while it is plugged in, otherwise null.</summary>
    public static string CurrentName => UsbipController.PortName(CdcDescriptors.Serial);

    /// <summary>Hmmsim Metro offers a fixed list of ports.</summary>
    public static bool GameLists(string name) =>
        name.StartsWith("COM", StringComparison.Ordinal) && int.TryParse(name.AsSpan(3), out int number) && number is >= 2 and <= 11;
}
