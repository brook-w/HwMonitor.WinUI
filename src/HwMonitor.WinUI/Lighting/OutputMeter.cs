using System.Runtime.InteropServices;

namespace HwMonitor;

// Only playback peaks and last activity timestamps are read.
internal sealed class OutputMeter : IDisposable
{
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices
    {
        void EnumAudioEndpoints(int flow, int mask, out ICollection devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICollection
    {
        void GetCount(out uint count);
        void Item(uint index, out IDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        void Activate(in Guid iid, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object meter);
    }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMeter { void GetPeakValue(out float level); }
    private readonly List<IMeter> meters = [];
    private long refreshAt;
    private double ceiling = .02, envelope;
    private uint? lastPulse;

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput info);
    [DllImport("kernel32.dll")] private static extern uint GetTickCount();

    public double InputPulse(int speed)
    {
        var input = new LastInput { Size = 8 };
        if (!GetLastInputInfo(ref input)) throw new InvalidOperationException("无法读取本次登录的键鼠活动。");
        // LASTINPUTINFO uses Windows uptime, including suspend. Environment.TickCount may exclude sleep.
        uint now = GetTickCount();
        uint age = unchecked(now - input.Time);
        if (age > 2000) { lastPulse = null; return 0; }
        uint spacing = (uint)(440 - 2 * speed);
        if (lastPulse is not uint previous || unchecked(input.Time - previous) >= spacing)
            lastPulse = input.Time;
        uint elapsed = unchecked(now - lastPulse.Value);
        double fade = Math.Clamp((elapsed - 100.0) / (spacing * .88), 0, 1);
        return 1 - fade * fade * (3 - 2 * fade);
    }

    private void Refresh()
    {
        var type = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), true)!;
        var devices = (IDevices)Activator.CreateInstance(type)!;
        try
        {
            devices.EnumAudioEndpoints(0, 1, out var outputs);
            try
            {
                outputs.GetCount(out uint count);
                Dispose();
                for (uint i = 0; i < count; i++)
                {
                    try
                    {
                        outputs.Item(i, out var device);
                        try
                        {
                            device.Activate(typeof(IMeter).GUID, 23, 0, out object result);
                            meters.Add((IMeter)result);
                        }
                        finally { Marshal.ReleaseComObject(device); }
                    }
                    catch (COMException) { } // An endpoint may have disconnected during enumeration.
                }
            }
            finally { Marshal.ReleaseComObject(outputs); }
        }
        finally { Marshal.ReleaseComObject(devices); }
        refreshAt = Environment.TickCount64 + 5000;
    }

    public float Peak()
    {
        if (Environment.TickCount64 >= refreshAt) Refresh();
        float maximum = 0;
        bool found = false;
        foreach (var meter in meters)
        {
            try
            {
                meter.GetPeakValue(out float level);
                maximum = Math.Max(maximum, level);
                found = true;
            }
            catch (COMException) { refreshAt = 0; }
        }
        if (!found) throw new InvalidOperationException("没有可读取的播放设备，请连接耳机或扬声器。");
        return Math.Clamp(maximum, 0, 1);
    }

    public double AudioPulse()
    {
        double peak = Peak();
        ceiling = Math.Max(.008, Math.Max(peak, ceiling * .988));
        double level = Math.Clamp((peak - .00025) / ceiling, 0, 1);
        envelope = Math.Max(level, envelope * .63);
        return envelope < .005 ? 0 : envelope;
    }

    public void Dispose()
    {
        foreach (var meter in meters) Marshal.ReleaseComObject(meter);
        meters.Clear();
    }
}
