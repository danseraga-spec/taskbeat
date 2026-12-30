using System.Runtime.InteropServices;

namespace CoolPlayer;

static class SensorStats
{
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [StructLayout(LayoutKind.Sequential)]
    struct Memory
    {
        public uint Size, Load;
        public ulong Total, Available, Page, PageFree, Virtual, VirtualFree, Extended;
    }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory info);

    internal static List<string> Read(ProfilePreferences o)
    {
        var result = new List<string>();
        if (o.Cpu && GetSystemTimes(out var idle, out var kernel, out var user))
        {
            Thread.Sleep(350);
            if (GetSystemTimes(out var i, out var k, out var u))
            {
                long total = k - kernel + u - user;
                if (total > 0) result.Add($"CPU {Math.Clamp(100d - (i - idle) * 100d / total, 0, 100):0}%");
            }
        }
        var memory = new Memory { Size = (uint)Marshal.SizeOf<Memory>() };
        if (o.Ram && GlobalMemoryStatusEx(ref memory)) result.Add($"RAM {memory.Load}%");
        if (o.Gpu || o.Temperature)
        {
            uint? gpu = null, temp = null;
            Nvidia(o, ref gpu, ref temp);
            if (o.Gpu && (gpu ?? BusyEngine()) is uint load) result.Add($"GPU {load}%");
            if (o.Temperature)
            {
                if (temp is > 0 and < 150) AppendTemperature("GPU", temp.Value);
                if (CpuTemperature() is double cpu) AppendTemperature("CPU", cpu);
            }
        }
        return result;

        void AppendTemperature(string device, double value)
        {
            int index = result.FindIndex(s => s.StartsWith(device, StringComparison.Ordinal));
            if (index < 0) result.Add($"{device} {value:0}°C");
            else result[index] += $" {value:0}°C";
        }
    }

    static double? CpuTemperature()
    {
        double? peak = null;
        Query(@"root\LibreHardwareMonitor", "SELECT Identifier, Value FROM Sensor WHERE SensorType='Temperature'", row =>
        {
            string id = row.Identifier;
            if (!id.Contains("cpu/", StringComparison.OrdinalIgnoreCase)) return;
            double value = Convert.ToDouble(row.Value);
            if (value is > 0 and < 150) peak = Math.Max(peak ?? 0, value);
        });
        return peak;
    }

    // WDDM reports one counter per process and engine. Sum shared engines before picking the busiest.
    static uint? BusyEngine()
    {
        var engines = new Dictionary<string, uint>();
        Query(@"root\cimv2", "SELECT Name, UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine", row =>
        {
            string name = row.Name;
            int index = name.IndexOf("_luid_", StringComparison.OrdinalIgnoreCase);
            if (index < 0) return;
            string id = name[index..];
            engines[id] = engines.GetValueOrDefault(id) + Convert.ToUInt32(row.UtilizationPercentage);
        });
        return engines.Count == 0 ? null : Math.Min(100u, engines.Values.Max());
    }

    static void Query(string path, string query, Action<dynamic> read)
    {
        object? locator = null, service = null, rows = null;
        static void Release(object? obj)
        {
            if (obj != null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
        }
        try
        {
            locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator")!);
            service = ((dynamic)locator!).ConnectServer(".", path);
            rows = ((dynamic)service!).ExecQuery(query);
            foreach (object row in (dynamic)rows!)
            {
                try { read(row); }
                finally { Release(row); }
            }
        }
        catch (Exception) { /* Optional WMI provider unavailable. */ }
        finally { Release(rows); Release(service); Release(locator); }
    }

    static bool missing;
    static void Nvidia(ProfilePreferences o, ref uint? gpu, ref uint? temp)
    {
        if (missing) return;
        try
        {
            if (nvmlInit_v2() != 0) return;
            try
            {
                if (nvmlDeviceGetHandleByIndex_v2(0, out var device) != 0) return;
                if (o.Gpu && nvmlDeviceGetUtilizationRates(device, out var rates) == 0) gpu = rates.Gpu;
                if (o.Temperature && nvmlDeviceGetTemperature(device, 0, out var t) == 0) temp = t;
            }
            finally { nvmlShutdown(); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { missing = true; }
    }

    [StructLayout(LayoutKind.Sequential)] struct Rates { public uint Gpu, Memory; }
    const string Lib = "nvml.dll";
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlInit_v2();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlShutdown();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out nint device);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetTemperature(nint device, uint sensor, out uint value);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetUtilizationRates(nint device, out Rates rates);
}
