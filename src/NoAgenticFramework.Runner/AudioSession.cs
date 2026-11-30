using System.Runtime.InteropServices;

namespace NoAgenticFramework.Runner;

/// <summary>
/// A group's guard over Windows' per-app mute. A bare peer has no plugin to set AudioListener.volume, so it is muted through
/// its own Windows audio sessions, found by PID on every active render device (Core Audio). When a session whose mute was set
/// ends, Windows saves that mute for the exe's next launch on that device, the last such session to end winning (measured: an
/// untouched session saves nothing, so a single-player run or launch session, whose session nobody sets, can't change it). So
/// each device's first session seen gives the player's saved mute there, every framework peer's sessions are set to it, and
/// the runner ends a bare peer before the framework peers: in its teardown, where <see cref="HandBack"/> covers a bare peer
/// left last, and through a bare peer's earlier <c>-closeafter</c> when the runner died (Program's Args).
/// </summary>
internal static class AudioSession
{
    /// <summary>
    /// One look at the sessions of every running peer: a bare peer's are muted on every look, so a session it opens late or on
    /// another device is muted too, and a framework peer's are set to the player's mute, so whichever ends saves that back. A
    /// session's meter reads what its process plays before the session's mute (measured), so a peak counts as heard only on a
    /// session that was unmuted when read.
    /// </summary>
    public static void Look(IReadOnlyList<RunPeer> peers)
    {
        if (Sessions(peers) is not { } sessions)
        {
            // A device removed mid-enumeration, or no audio service: the next tick looks again.
            return;
        }

        var looks = new Dictionary<RunPeer, (int Sessions, bool Muted, float Peak)>();
        foreach (var (device, peer, volume, meter) in sessions)
        {
            volume.GetMute(out bool muted);
            peer.Audio.Player.TryAdd(device, muted);
            float peak = 0;
            if (!muted)
            {
                meter?.GetPeakValue(out peak);
            }

            muted = peer.Bare || PlayerMute(peers, device) == true;
            volume.SetMute(muted, IntPtr.Zero);
            var (held, all, loudest) = looks.GetValueOrDefault(peer, (0, true, 0f));
            looks[peer] = (held + 1, all && muted, Math.Max(loudest, peak));
        }

        foreach (var (peer, (count, muted, peak)) in looks)
        {
            peer.Audio.Saw(SinceLaunch(peer), count, muted, peak);
        }
    }

    /// <summary>
    /// Right before <paramref name="peer"/> ends: sets its sessions to the player's mute on each device where no other running
    /// framework peer holds a session, since the last session there to end is the one Windows saves. A bare peer sharing a
    /// device with a framework peer stays muted; the last one standing turns audible until it exits.
    /// </summary>
    public static void HandBack(RunPeer peer, IReadOnlyList<RunPeer> peers)
    {
        if (Sessions(peers) is not { } sessions)
        {
            return;
        }

        var kept = sessions.Where(s => !s.Peer.Bare && s.Peer != peer).Select(s => s.Device).ToHashSet();
        foreach (var (device, _, volume, _) in sessions.Where(s => s.Peer == peer && !kept.Contains(s.Device)))
        {
            if (PlayerMute(peers, device) is { } mute)
            {
                volume.SetMute(mute, IntPtr.Zero);
                peer.Audio.HandedBack(SinceLaunch(peer));
            }
        }
    }

    /// <summary>The player's saved mute on a device: the first sight of the first peer, the host first, that had a session there.</summary>
    static bool? PlayerMute(IReadOnlyList<RunPeer> peers, string device) =>
        peers.Select(p => p.Audio.Player.TryGetValue(device, out bool muted) ? muted : (bool?)null).FirstOrDefault(m => m is not null);

    static double SinceLaunch(RunPeer peer) => Math.Round((DateTime.Now - peer.Game!.StartTime).TotalSeconds, 1);

    /// <summary>Every session of a running peer on every active render device, with the device's id; null when Core Audio failed.</summary>
    static List<(string Device, RunPeer Peer, ISimpleAudioVolume Volume, IAudioMeterInformation? Meter)>? Sessions(IReadOnlyList<RunPeer> peers)
    {
        var running = peers.Where(p => p.Game is { HasExited: false }).ToDictionary(p => p.Game!.Id);
        var found = new List<(string, RunPeer, ISimpleAudioVolume, IAudioMeterInformation?)>();
        try
        {
            ((IMMDeviceEnumerator)new MMDeviceEnumerator()).EnumAudioEndpoints(DataFlowRender, DeviceStateActive, out var devices);
            devices.GetCount(out int deviceCount);
            for (int d = 0; d < deviceCount; d++)
            {
                devices.Item(d, out var device);
                device.GetId(out string id);
                var iid = typeof(IAudioSessionManager2).GUID;
                device.Activate(ref iid, ClsctxAll, IntPtr.Zero, out object manager);
                ((IAudioSessionManager2)manager).GetSessionEnumerator(out var sessions);
                sessions.GetCount(out int count);
                for (int s = 0; s < count; s++)
                {
                    sessions.GetSession(s, out object session);
                    ((IAudioSessionControl2)session).GetProcessId(out int owner);
                    if (running.TryGetValue(owner, out var peer) && session is ISimpleAudioVolume volume)
                    {
                        found.Add((id, peer, volume, session as IAudioMeterInformation));
                    }
                }
            }
        }
        catch (COMException)
        {
            return null;
        }

        return found;
    }

    const int DataFlowRender = 0, DeviceStateActive = 1, ClsctxAll = 0x17;

    // Each interface lists its vtable in order up to the last method used; _VtblGap<n>_<count> stands for unused slots.
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        void GetCount(out int count);
        void Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        void Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        void _VtblGap1_1(); // OpenPropertyStore
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        void _VtblGap1_2(); // GetAudioSessionControl, GetSimpleAudioVolume
        void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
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
        void _VtblGap1_11(); // IAudioSessionControl's nine methods, GetSessionIdentifier, GetSessionInstanceIdentifier
        void GetProcessId(out int pid);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume
    {
        void _VtblGap1_2(); // SetMasterVolume, GetMasterVolume
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr eventContext);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation
    {
        void GetPeakValue(out float peak);
    }
}

/// <summary>
/// A peer's Windows audio as <see cref="AudioSession.Look"/> saw it, run.json's <c>peers[].audio</c>, in wall seconds after the
/// peer's launch, null for never: when its first session showed, when every session it held was muted, the most sessions it
/// held at once, and the first time and loudest peak (0 to 1) of sound read on an unmuted session, which reached the speakers;
/// then the guard's part: the mute its first session on each device (by Core Audio id) showed, the player's saved one, and
/// when <see cref="AudioSession.HandBack"/> set that on its sessions right before it ended.
/// </summary>
public sealed class PeerAudio
{
    public double? SessionS { get; private set; }
    public double? MutedS { get; private set; }
    public int Sessions { get; private set; }
    public double? HeardS { get; private set; }
    public float Peak { get; private set; }
    public Dictionary<string, bool> Player { get; } = new();
    public double? HandedBackS { get; private set; }

    internal void Saw(double t, int sessions, bool muted, float peak)
    {
        SessionS ??= t;
        MutedS ??= muted ? t : null;
        Sessions = Math.Max(Sessions, sessions);
        HeardS ??= peak > 0 ? t : null;
        Peak = Math.Max(Peak, peak);
    }

    internal void HandedBack(double t) => HandedBackS ??= t;
}
