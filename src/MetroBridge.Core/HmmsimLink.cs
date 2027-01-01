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
                if (lost && snapshot == null) host.LogFailure("입력 연결 해제");
                else if (lost) host.Log("시리얼 연결 해제");
                host.Connected = false;
                if (request.Wanted && !request.Reconnect)
                {
                    if (!lost) host.LogFailure("연결 취소: 사용할 수 있는 컨트롤러 입력이 없습니다.");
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
                host.Connected = true;
                host.Log("시리얼 연결: " + request.Port);
            }
            if (serial == null || now < nextSend) return;
            string frame = host.TakeManualFrame() ?? engine.Frame(request.Switches);
            if (frame != null)
            {
                serial.Write(frame);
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
            }
            if (request.Sync.HasValue)
            {
                try
                {
                    if (request.Sync.Value != snapshot.Pattern) throw new InvalidOperationException("동기화 중 입력이 변경되었습니다.");
                    engine.SynchronizeP0(snapshot, host.Now);
                    host.Log("P0 동기화 완료");
                }
                catch (InvalidOperationException e) { host.LogFailure(e.Message); }
            }
            engine.Update(snapshot, host.Now);
            View = new LinkView
            {
                Power = engine.Power ?? (engine.NeedsPowerSync ? "P0/P4" : null),
                Brake = engine.Brake,
                PowerIndex = Array.IndexOf(Calibration.Power, engine.Power),
                BrakeIndex = Array.IndexOf(Calibration.Brake, Array.IndexOf(Calibration.Brake, engine.Brake) >= 0 ? engine.Brake : engine.StableBrake),
                OutputPower = engine.Output?.Item1.ToString(System.Globalization.CultureInfo.InvariantCulture),
                OutputBrake = engine.Output?.Item2.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Pressed = Calibration.Buttons.Where(name => request.Calibration.Pressed(snapshot.Pattern, name)).ToArray(),
                NeedsPowerSync = engine.NeedsPowerSync,
                LastFrame = lastFrame
            };
        }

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
