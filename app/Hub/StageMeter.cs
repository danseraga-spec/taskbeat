using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace CoolPlayer;

// Rolling peak history of the default multimedia render endpoint.
sealed class StageMeter : FrameworkElement
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Devices { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices
    {
        void EnumAudioEndpoints();
        void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        void Activate(ref Guid iid, int context, nint args, [MarshalAs(UnmanagedType.IUnknown)] out object value);
    }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMeter { void GetPeakValue(out float peak); }

    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    readonly double[] levels = new double[88];
    IMeter? meter;
    long reconnect;

    public StageMeter()
    {
        IsHitTestVisible = false;
        timer.Tick += (_,_) => Tick();
        Loaded += (_,_) => timer.Start();
        Unloaded += (_,_) => { timer.Stop(); Release(); reconnect = 0; };
    }

    void Release()
    {
        if (meter != null) Marshal.ReleaseComObject(meter);
        meter = null;
    }

    void Tick()
    {
        float peak = 0;
        try
        {
            if (Environment.TickCount64 >= reconnect)
            {
                reconnect = Environment.TickCount64 + 5000;
                Release();
                var devices = (IDevices)new Devices();
                try
                {
                    devices.GetDefaultAudioEndpoint(0,1,out var device);
                    try
                    {
                        var id = typeof(IMeter).GUID;
                        device.Activate(ref id,23,0,out var value);
                        meter = (IMeter)value;
                    }
                    finally { Marshal.ReleaseComObject(device); }
                }
                finally { Marshal.ReleaseComObject(devices); }
            }
            meter?.GetPeakValue(out peak);
        }
        catch (COMException) { Release(); }
        Array.Copy(levels,1,levels,0,levels.Length-1);
        levels[^1] = Math.Sqrt(Math.Clamp(peak,0,1));
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double step = ActualWidth / levels.Length;
        for (int i = 0; i < levels.Length; i++)
        {
            double h = 2 + levels[i] * (ActualHeight-2);
            dc.DrawRoundedRectangle(Brushes.White,null,new(i*step,(ActualHeight-h)/2,step*.6,h),2,2);
        }
    }
}
