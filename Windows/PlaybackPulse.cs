// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../LICENSE-DESIGN.md.
using System.Runtime.InteropServices;

namespace Veil.Windows;

// Only the output device's scalar peak is read. There is no capture stream.
internal sealed class PlaybackPulse
{
    internal readonly record struct Sample(double Level, double Beat);

    RenderMeter? meter;
    Envelope envelope;

    internal Sample Advance(double seconds)
    {
        meter ??= new RenderMeter();
        return envelope.Advance(meter.TakePeak(), seconds);
    }

    internal void Stop()
    {
        meter?.Stop();
        meter = null;
        envelope = default;
    }

    // Advance on the render clock, including frames between device readings.
    // The short follower detects an onset; a held tone should not retrigger.
    internal struct Envelope
    {
        double input, level, recent, impulse, beat, cooldown, age;

        internal Sample Advance(float? peak, double seconds)
        {
            double dt = Math.Clamp(seconds, 0, .1);
            if (peak is float value)
            {
                input = float.IsFinite(value) ? Math.Clamp((value - .002) / .998, 0, 1) : 0;
                age = 0;
            }
            else if ((age += dt) > .075)
                input *= Math.Exp(-dt / .18);

            double target = Math.Sqrt(input);
            level += (target - level) * (1 - Math.Exp(-dt / (target > level ? .065 : .25)));

            cooldown -= dt;
            double rise = input - recent;
            if (cooldown <= 0 && rise > .012 + .14 * recent)
            {
                impulse = Math.Clamp(rise / (.10 + .42 * recent), .2, 1);
                cooldown = .16;
            }
            recent += rise * (1 - Math.Exp(-dt / .05));
            beat += (impulse - beat) * (1 - Math.Exp(-dt / .04));
            impulse *= Math.Exp(-dt / .12);
            return new(level, beat);
        }
    }

    // One background reader per visible, connected window. Never activate a
    // driver on the UI thread. Disposing the timer wakes the single waiter,
    // which releases its own COM objects even if the UI has already stopped.
    sealed class RenderMeter
    {
        readonly PeriodicTimer timer = new(TimeSpan.FromMilliseconds(16));
        float pending = -1;

        internal RenderMeter() => _ = Task.Run(Poll);
        internal void Stop() => timer.Dispose();

        internal float? TakePeak()
        {
            float value = Interlocked.Exchange(ref pending, -1);
            return value >= 0 ? value : null;
        }

        // Keep short accents that fall between two render frames.
        void Publish(float value)
        {
            float prior;
            do
            {
                prior = Volatile.Read(ref pending);
                if (prior >= value) return;
            } while (Interlocked.CompareExchange(ref pending, value, prior) != prior);
        }

        async Task Poll()
        {
            IAudioMeterInformation? endpoint = null;
            try
            {
                long refreshAt = 0;
                while (await timer.WaitForNextTickAsync().ConfigureAwait(false))
                {
                    try
                    {
                        // Follow a change of default speakers/headphones even
                        // when the former device remains plugged in and valid.
                        if (endpoint == null || Environment.TickCount64 >= refreshAt)
                        {
                            if (endpoint != null) Marshal.ReleaseComObject(endpoint);
                            endpoint = null;
                            endpoint = OpenDefaultOutput();
                            refreshAt = Environment.TickCount64 + 3000;
                        }
                        if (endpoint != null && endpoint.GetPeakValue(out float peak) >= 0)
                        {
                            Publish(peak);
                            continue;
                        }
                    }
                    catch (Exception error) when (error is COMException or InvalidCastException
                        or UnauthorizedAccessException or NotSupportedException or ArgumentException)
                    {
                        // COM is optional. A disabled audio service can reject activation.
                    }
                    if (endpoint != null) Marshal.ReleaseComObject(endpoint);
                    endpoint = null;
                    Publish(0);
                    await Task.Delay(2000).ConfigureAwait(false);
                }
            }
            finally
            {
                if (endpoint != null) Marshal.ReleaseComObject(endpoint);
            }
        }

        static IAudioMeterInformation? OpenDefaultOutput()
        {
            const int render = 0, multimedia = 1, allContexts = 23;
            var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            try
            {
                if (devices.GetDefaultAudioEndpoint(render, multimedia, out var output) < 0) return null;
                try
                {
                    var iid = typeof(IAudioMeterInformation).GUID;
                    return output.Activate(ref iid, allContexts, IntPtr.Zero, out var meter) >= 0 ? meter : null;
                }
                finally { Marshal.ReleaseComObject(output); }
            }
            finally { Marshal.ReleaseComObject(devices); }
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, uint mask, out IntPtr collection);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice output);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int contexts, IntPtr parameters, out IAudioMeterInformation meter);
        }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioMeterInformation
        {
            [PreserveSig] int GetPeakValue(out float peak);
        }
    }
}
