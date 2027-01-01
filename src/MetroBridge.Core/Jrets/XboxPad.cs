using System;
using HIDMaestro;

namespace MetroBridge.Jrets
{
    public interface IJretsPad : IDisposable
    {
        void Send(NotchCommand command, JretsAction actions = JretsAction.None);
    }

    // Virtual Xbox 360 controller on HIDMaestro's USB/IP backend. Creating it needs administrator rights.
    public sealed class XboxPad : IJretsPad
    {
        private readonly HMContext context;
        private readonly HMController pad;

        public XboxPad()
        {
            if (!HMContext.IsUsbipBackendAvailable)
                throw new InvalidOperationException(Strings.Current.Get("error.usbip"));
            context = new HMContext(HMBackend.Usbip);
            try
            {
                context.LoadDefaultProfiles();
                pad = context.CreateController(context.GetProfile("xbox-360-wired"), "metrobridge-jrets-211", HMBackend.Usbip);
            }
            catch { context.Dispose(); throw; }
        }

        public void Send(NotchCommand command, JretsAction actions = JretsAction.None)
        {
            pad.SubmitState(XboxOutput.Compose(pad.Profile, command, actions));
        }

        public void Dispose()
        {
            try { pad.Dispose(); }
            finally { context.Dispose(); }
        }
    }
}
