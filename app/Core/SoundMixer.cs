using System.Diagnostics;
using System.Runtime.InteropServices;
using static System.Runtime.InteropServices.ComInterfaceType;

namespace CoolPlayer;

static class SoundMixer
{
    internal record Device(string Id, string Name, bool Input, bool Selected);
    internal record Channel(string Id, string Name, float Level, bool Muted, Action<float> Volume, Action<bool> Mute);
    internal record Snapshot(List<Device> Devices, List<Channel> Channels, bool Error);

    static T Create<T>(string clsid) => (T)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(clsid), true)!)!;
    static T Activate<T>(IEndpoint d)
    {
        var id = typeof(T).GUID;
        d.Activate(ref id, 23, 0, out var obj);
        return (T)obj;
    }

    // PolicyConfig changes the console and multimedia defaults. Keep the calls device intact.
    public static void Select(Device device)
    {
        var policy = Create<IPolicy>("870af99c-171d-4f9e-af0d-e63df40c2bc9");
        policy.SetDefaultEndpoint(device.Id, 0);
        policy.SetDefaultEndpoint(device.Id, 1);
    }

    public static Snapshot Read(bool mixer = true)
    {
        List<Device> devices = [];
        List<Channel> channels = [];
        bool error = false;
        try
        {
            var en = Create<IEnumeratorMM>("BCDE0395-E52F-467C-8E3D-C4579291692E");
            for (int flow = 0; flow < 2; flow++)
            {
                en.EnumAudioEndpoints(flow, 1, out var all);
                all.GetCount(out int count);
                if (count == 0) continue;
                string? current = null;
                if (en.GetDefaultAudioEndpoint(flow, 1, out var def) >= 0) def.GetId(out current);
                for (int i = 0; i < count; i++)
                {
                    try
                    {
                        all.Item(i, out var d);
                        d.GetId(out var id);
                        var name = FriendlyName(d);
                        devices.Add(new(id, name, flow == 1, id == current));
                        if (!mixer || flow != 0 || id != current) continue;
                        var master = Activate<IMaster>(d);
                        master.GetLevel(out float level);
                        master.GetMute(out bool mute);
                        channels.Add(new(id, L.En ? "Master volume" : "Общая громкость", level, mute,
                            v => master.SetLevel(v, 0), m => master.SetMute(m, 0)));
                        Sessions(d, channels);
                    }
                    catch (Exception ex) { Debug.WriteLine(ex); error = true; }
                }
            }
        }
        catch (Exception ex) { Debug.WriteLine(ex); error = true; }
        return new(devices, channels, error);
    }

    static void Sessions(IEndpoint d, List<Channel> rows)
    {
        var mgr = Activate<ISessions>(d);
        mgr.GetSessionEnumerator(out var sessions);
        sessions.GetCount(out int count);
        for (int i = 0; i < count; i++)
        {
            try
            {
                sessions.GetSession(i, out var obj);
                var control = (IControl2)obj;
                control.GetState(out int state);
                if (state == 2) continue;
                control.GetSessionInstanceIdentifier(out var id);
                control.GetProcessId(out int pid);
                string name;
                if (control.IsSystemSoundsSession() == 0) name = L.En ? "System sounds" : "Системные звуки";
                else
                {
                    using var process = Process.GetProcessById(pid);
                    name = process.ProcessName;
                    if (name.Length > 0) name = char.ToUpperInvariant(name[0]) + name[1..];
                }
                var volume = (ISimple)obj;
                volume.GetLevel(out float level);
                volume.GetMute(out bool mute);
                rows.Add(new(id, name, level, mute, v => volume.SetLevel(v, 0), m => volume.SetMute(m, 0)));
            }
            catch (Exception ex) { Debug.WriteLine(ex); } // process exited during enumeration
        }
    }

    static string FriendlyName(IEndpoint d)
    {
        d.OpenPropertyStore(0, out var store);
        PropertyKey key = new() { Format = new("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
        store.GetValue(ref key, out var value);
        try { return Marshal.PtrToStringUni(value.Text) ?? ""; }
        finally { PropVariantClear(ref value); }
    }

    [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Format; public int Id; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] struct Variant { [FieldOffset(8)] public nint Text; }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref Variant value);

    // Unused methods retain the exact vtable positions. HRESULT failures become COM exceptions.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(InterfaceIsIUnknown)]
    interface IEnumeratorMM
    {
        void EnumAudioEndpoints(int flow, int mask, out ICollectionMM devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IEndpoint device);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(InterfaceIsIUnknown)]
    interface ICollectionMM { void GetCount(out int n); void Item(int index, out IEndpoint device); }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(InterfaceIsIUnknown)]
    interface IEndpoint
    {
        void Activate(ref Guid iid, int context, nint args, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
        void OpenPropertyStore(int mode, out IStore store);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(InterfaceIsIUnknown)]
    interface IStore { void Count(); void At(); void GetValue(ref PropertyKey key, out Variant value); }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(InterfaceIsIUnknown)]
    interface IMaster
    {
        void Register(); void Unregister(); void Count(); void SetDb();
        void SetLevel(float level, nint ctx); void GetDb(); void GetLevel(out float level);
        void SetChannelDb(); void SetChannel(); void GetChannelDb(); void GetChannel();
        void SetMute(bool mute, nint ctx); void GetMute(out bool mute);
    }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(InterfaceIsIUnknown)]
    interface ISessions { void Control(); void Simple(); void GetSessionEnumerator(out ISessionList sessions); }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(InterfaceIsIUnknown)]
    interface ISessionList
    {
        void GetCount(out int count);
        void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object control);
    }
    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(InterfaceIsIUnknown)]
    interface IControl2
    {
        void GetState(out int state); void GetName(); void SetName(); void GetIcon(); void SetIcon();
        void GetGroup(); void SetGroup(); void Register(); void Unregister(); void GetIdentifier();
        void GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetProcessId(out int pid);
        [PreserveSig] int IsSystemSoundsSession();
    }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(InterfaceIsIUnknown)]
    interface ISimple
    {
        void SetLevel(float level, nint ctx); void GetLevel(out float level);
        void SetMute(bool mute, nint ctx); void GetMute(out bool mute);
    }
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(InterfaceIsIUnknown)]
    interface IPolicy
    {
        void Mix(); void Format(); void Reset(); void SetFormat(); void Period(); void SetPeriod();
        void Mode(); void SetMode(); void Property(); void SetProperty();
        void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }
}
