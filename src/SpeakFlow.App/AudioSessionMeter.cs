using System;
using System.Runtime.InteropServices;

namespace SpeakFlow;

internal static class AudioSessionMeter
{
    // Read this process's audio session meter, not microphone or other apps' audio.
    internal static float Peak()
    {
        object enumerator = new MMDeviceEnumerator();
        IMMDevice? device = null;
        object? manager = null;
        IAudioSessionEnumerator? sessions = null;
        try
        {
            ((IMMDeviceEnumerator)enumerator).GetDefaultAudioEndpoint(0, 1, out device);
            Guid iid = typeof(IAudioSessionManager2).GUID;
            device.Activate(ref iid, 23, IntPtr.Zero, out manager);
            ((IAudioSessionManager2)manager).GetSessionEnumerator(out sessions);
            sessions.GetCount(out int count);
            float peak = 0;
            for (int i = 0; i < count; i++)
            {
                sessions.GetSession(i, out var session);
                try
                {
                    var control = (IAudioSessionControl2)session;
                    control.GetProcessId(out uint pid);
                    if (pid == Environment.ProcessId)
                    {
                        ((IAudioMeterInformation)session).GetPeakValue(out float value);
                        peak = Math.Max(peak, value);
                    }
                }
                finally { Marshal.ReleaseComObject(session); }
            }
            return peak;
        }
        finally
        {
            if (sessions != null) Marshal.ReleaseComObject(sessions);
            if (manager != null) Marshal.ReleaseComObject(manager);
            if (device != null) Marshal.ReleaseComObject(device);
            Marshal.ReleaseComObject(enumerator);
        }
    }
}

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator
{
    void EnumAudioEndpoints(int flow, uint mask, out IntPtr devices);
    void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
}
[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice { void Activate(ref Guid iid, uint context, IntPtr activation, [MarshalAs(UnmanagedType.IUnknown)] out object result); }
[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionManager2
{
    void GetAudioSessionControl(IntPtr guid, uint flags, out IntPtr control);
    void GetSimpleAudioVolume(IntPtr guid, uint flags, out IntPtr volume);
    void GetSessionEnumerator(out IAudioSessionEnumerator enumerator);
}
[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionEnumerator
{
    void GetCount(out int count);
    void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
}
[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionControl2
{
    void GetState(out int state);
    void GetDisplayName(out IntPtr name);
    void SetDisplayName(IntPtr name, IntPtr context);
    void GetIconPath(out IntPtr path);
    void SetIconPath(IntPtr path, IntPtr context);
    void GetGroupingParam(out Guid grouping);
    void SetGroupingParam(IntPtr grouping, IntPtr context);
    void RegisterAudioSessionNotification(IntPtr notification);
    void UnregisterAudioSessionNotification(IntPtr notification);
    void GetSessionIdentifier(out IntPtr identifier);
    void GetSessionInstanceIdentifier(out IntPtr identifier);
    void GetProcessId(out uint pid);
}
[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioMeterInformation { void GetPeakValue(out float peak); }
