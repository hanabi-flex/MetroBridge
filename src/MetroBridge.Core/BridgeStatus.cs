using System;
using System.Collections.Generic;
using MetroBridge.Jrets;

namespace MetroBridge
{
    // What the active game link last decoded or sent. Published by the worker, read by the interface.
    public sealed record LinkView
    {
        public static readonly LinkView Empty = new LinkView();
        public string Power { get; init; }
        public string Brake { get; init; }
        // Positions in Calibration.Power and Calibration.Brake, or -1 while unknown.
        public int PowerIndex { get; init; } = -1;
        public int BrakeIndex { get; init; } = -1;
        public string OutputPower { get; init; }
        public string OutputBrake { get; init; }
        public IReadOnlyList<string> Pressed { get; init; } = Array.Empty<string>();
        public bool NeedsPowerSync { get; init; }
        public string LastFrame { get; init; } = "";
        public bool Synchronized { get; init; }
        public bool GameForeground { get; init; }
        // The built-in port: its COM name once Windows has created it, what the game does with it, and why it is missing.
        public string PortName { get; init; }
        public GamePortState PortState { get; init; }
        public string PortError { get; init; }
    }

    public sealed record BridgeEvent(DateTime Time, string Message, bool IsFailure);

    public sealed record BridgeStatus
    {
        public GameTarget Target { get; init; }
        public bool Requested { get; init; }
        public bool Connected { get; init; }
        // True until the worker has closed everything the connection opened.
        public bool Busy { get; init; }
        // True while the controller itself is attached and its reports have settled.
        public bool InputPresent { get; init; }
        public string InputError { get; init; } = "";
        public string Raw { get; init; } = "";
        public LinkView View { get; init; } = LinkView.Empty;
    }

    // Settings captured under the host lock for one worker iteration.
    internal sealed class LinkRequest
    {
        public GameTarget Target;
        public bool Wanted, Reconnect, SendOnDisconnect;
        public string Port;
        public int Interval, Filter, DisconnectBrake;
        public decimal DisconnectPower;
        public Calibration Calibration;
        public Profile Profile;
        public Dictionary<string, string> Switches;
        public ulong? Sync;
        public ButtonMapping Buttons;
    }

    // All members are called on the worker thread only.
    internal interface IGameLink
    {
        LinkView View { get; }
        // A null snapshot means that the adapter could not be read. While the host reports that the
        // controller is not ready, the snapshot does not describe the handles and must not be decoded.
        void Step(IController device, Snapshot snapshot, LinkRequest request);
        void Fail(Exception error, LinkRequest request);
        void Close(LinkRequest request);
        // Forgets handle positions, which go stale while the other game is selected.
        void Reset();
    }
}
