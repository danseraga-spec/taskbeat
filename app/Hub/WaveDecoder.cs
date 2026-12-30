using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace CoolPlayer;

// Media Foundation source reader, first audio stream -> interleaved float PCM.
static class WaveDecoder
{
    [DllImport("mfplat.dll")] static extern int MFStartup(int version, int flags);
    [DllImport("mfplat.dll")] static extern int MFShutdown();
    [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out nint type);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int MFCreateSourceReaderFromURL(string file, nint attributes, out nint reader);

    delegate int SetGuid(nint self, ref Guid key, ref Guid value);
    delegate int SetType(nint self, int stream, nint reserved, nint type);
    delegate int Read(nint self, int stream, int flags, nint actual, out int status, out long stamp, out nint sample);
    delegate int Duration(nint self, out long ticks);
    delegate int ConvertBuffer(nint self, out nint buffer);
    delegate int LockBuffer(nint self, out nint data, nint capacity, out int size);
    delegate int UnlockBuffer(nint self);

    static T Method<T>(nint self, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(self), slot * IntPtr.Size));

    public static float[]? Decode(string path, double seconds, CancellationToken stop)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") ||
            new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network || !File.Exists(path)) return null;
        const int audio = -3; // MF_SOURCE_READER_FIRST_AUDIO_STREAM
        nint reader = 0, type = 0;
        MFStartup(0x20070, 1).ThrowIfFailed();
        try
        {
            MFCreateSourceReaderFromURL(path,0,out reader).ThrowIfFailed();
            MFCreateMediaType(out type).ThrowIfFailed();
            var set = Method<SetGuid>(type,24);
            Guid major = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), sound = new("73647561-0000-0010-8000-00aa00389b71");
            Guid subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), pcm = new("00000003-0000-0010-8000-00aa00389b71");
            set(type,ref major,ref sound).ThrowIfFailed();
            set(type,ref subtype,ref pcm).ThrowIfFailed();
            Method<SetType>(reader,7)(reader,audio,0,type).ThrowIfFailed();
            var read = Method<Read>(reader,9);
            var peaks = new float[1200];
            float[] block = [];
            while (!stop.IsCancellationRequested)
            {
                read(reader,audio,0,0,out int flags,out long stamp,out var sample).ThrowIfFailed();
                if (sample == 0)
                {
                    if ((flags & 3) != 0) break;
                    continue;
                }
                nint buffer = 0;
                try
                {
                    // IMFSample::ConvertToContiguousBuffer, IMFMediaBuffer::Lock
                    Method<ConvertBuffer>(sample,41)(sample,out buffer).ThrowIfFailed();
                    Method<LockBuffer>(buffer,3)(buffer,out var ptr,0,out int bytes).ThrowIfFailed();
                    int count = bytes / 4;
                    try
                    {
                        if (block.Length < count) block = new float[count];
                        Marshal.Copy(ptr,block,0,count);
                    }
                    finally { Method<UnlockBuffer>(buffer,4)(buffer); }
                    if (Method<Duration>(sample,37)(sample,out long ticks) < 0) ticks = 0;
                    double scale = peaks.Length / (seconds * 1e7);
                    double start = stamp * scale, step = ticks * scale / Math.Max(1,count);
                    for (int j = 0; j < count; j++)
                    {
                        int i = Math.Clamp((int)(start + step*j),0,peaks.Length-1);
                        if (float.IsFinite(block[j])) peaks[i] = Math.Max(peaks[i], Math.Abs(block[j]));
                    }
                }
                finally
                {
                    if (buffer != 0) Marshal.Release(buffer);
                    Marshal.Release(sample);
                }
                if ((flags & 3) != 0) break;
            }
            return stop.IsCancellationRequested ? null : peaks;
        }
        finally
        {
            if (type != 0) Marshal.Release(type);
            if (reader != 0) Marshal.Release(reader);
            MFShutdown();
        }
    }

    static void ThrowIfFailed(this int hr) => Marshal.ThrowExceptionForHR(hr);
}
