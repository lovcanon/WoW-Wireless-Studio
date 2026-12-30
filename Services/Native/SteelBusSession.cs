using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WoWWirelessStudio.Services.Native;

/// <summary>
/// Direct access to the SteelBus device interface, without the BSteelLink COM
/// wrapper. This still requires the signed SteelBus driver to be installed and
/// running; it is only a transport replacement, not a driver replacement.
/// </summary>
public sealed class SteelBusSession : IDisposable
{
    private const uint FileAccessReadWrite = 0xC0000000;
    private const uint FileShareReadWrite = 0x00000003;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x80;
    private const int ErrorNoMoreItems = 259;

    private readonly SafeFileHandle _handle;
    private readonly object _queryGate = new();
    private readonly ConcurrentQueue<byte[]> _responseFrames = new();
    private readonly ConcurrentQueue<SteelBusKeyEvent> _keyEvents = new();
    private readonly ConcurrentQueue<string> _frameTrace = new();
    private readonly HashSet<uint> _tracedRecordTypes = new();

    private SteelBusSession(SafeFileHandle handle)
    {
        _handle = handle;
    }

    public static SteelBusSession OpenFirst()
    {
        foreach (string path in EnumerateInterfacePaths())
        {
            SafeFileHandle handle = CreateFileW(
                path,
                FileAccessReadWrite,
                FileShareReadWrite,
                IntPtr.Zero,
                OpenExisting,
                FileAttributeNormal,
                IntPtr.Zero);
            if (!handle.IsInvalid && !handle.IsClosed)
            {
                return new SteelBusSession(handle);
            }

            handle.Dispose();
        }

        throw new InvalidOperationException(
            "SteelBus device interface was not found. Install the SteelBus driver first.");
    }

    public static string[] EnumerateInterfaces() => EnumerateInterfacePaths().ToArray();

    public uint EnumerateDeviceId()
    {
        byte[] result = Ioctl(SteelBusProtocol.IoctlEnumerateDevices, Array.Empty<byte>(), 128);
        return SteelBusProtocol.ReadDeviceId(result);
    }

    public uint GetDeviceModel(uint deviceId)
    {
        byte[] result = Ioctl(
            SteelBusProtocol.IoctlGetDeviceModel,
            DeviceIdPayload(deviceId),
            4);
        return BitConverter.ToUInt32(result, 0);
    }

    public uint GetCurrentLayer(uint deviceId)
    {
        byte[] result = Ioctl(
            SteelBusProtocol.IoctlGetCurrentLayer,
            DeviceIdPayload(deviceId),
            4);
        return BitConverter.ToUInt32(result, 0);
    }

    public byte[] QueryEvent()
    {
        lock (_queryGate)
        {
            byte[] frame = Ioctl(SteelBusProtocol.IoctlQueryEvent, Array.Empty<byte>(), 80);
            DispatchFrame(frame);
            return frame;
        }
    }

    public void PumpEvents()
    {
        for (int i = 0; i < 16; i++)
        {
            if (QueryEvent().Length == 0)
            {
                return;
            }
        }
    }

    public IReadOnlyList<SteelBusKeyEvent> DrainKeyEvents()
    {
        var drained = new List<SteelBusKeyEvent>();
        while (_keyEvents.TryDequeue(out SteelBusKeyEvent keyEvent))
        {
            drained.Add(keyEvent);
        }

        return drained;
    }

    public IReadOnlyList<string> DrainFrameTrace()
    {
        var drained = new List<string>();
        while (_frameTrace.TryDequeue(out string? line))
        {
            drained.Add(line);
        }

        return drained;
    }

    private void DispatchFrame(byte[] frame)
    {
        if (frame.Length != SteelBusProtocol.EventBufferLength)
        {
            return;
        }

        uint recordType = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(
            frame.AsSpan(0, 4));
        if (_tracedRecordTypes.Add(recordType))
        {
            _frameTrace.Enqueue(
                $"steelbus frame type=0x{recordType:X} head={Convert.ToHexString(frame, 0, 16)}");
        }

        if (SteelBusProtocol.TryParseKeyEvent(frame, out SteelBusKeyEvent keyEvent))
        {
            _keyEvents.Enqueue(keyEvent);
            while (_keyEvents.Count > 512 && _keyEvents.TryDequeue(out _))
            {
            }

            return;
        }

        if (SteelBusProtocol.TryParseStatusFrame(frame, out _, out _))
        {
            _responseFrames.Enqueue(frame);
            while (_responseFrames.Count > 64 && _responseFrames.TryDequeue(out _))
            {
            }
        }
    }

    public void RegisterEvent(IntPtr win32EventHandle)
    {
        if (win32EventHandle == IntPtr.Zero)
        {
            throw new ArgumentException("A valid Win32 event handle is required.", nameof(win32EventHandle));
        }

        byte[] payload = BitConverter.GetBytes(win32EventHandle.ToInt64());
        Ioctl(SteelBusProtocol.IoctlRegisterEvent, payload, 0);
    }

    public void UnregisterEvent()
    {
        Ioctl(SteelBusProtocol.IoctlRegisterEvent, new byte[8], 0);
    }

    public void SendStatusQuery(uint deviceId, byte selector)
    {
        byte[] frame = SteelBusProtocol.BuildStatusQuery(deviceId, selector);
        Ioctl(SteelBusProtocol.IoctlSendControlTransfer, frame, 0);
    }

    public void EnableKeyEvents(uint deviceId, bool enable = true)
    {
        byte[] payload = new byte[5];
        BitConverter.GetBytes(deviceId).CopyTo(payload, 0);
        payload[4] = 0;
        Ioctl(SteelBusProtocol.IoctlSetListen, payload, 0);
        Ioctl(SteelBusProtocol.IoctlSetRaw, payload, 0);
        payload[4] = enable ? (byte)1 : (byte)0;
        Ioctl(SteelBusProtocol.IoctlSetMeasure, payload, 0);
    }

    public void SetMeasureMode(uint deviceId, bool enable)
    {
        byte[] payload = new byte[5];
        BitConverter.GetBytes(deviceId).CopyTo(payload, 0);
        payload[4] = enable ? (byte)1 : (byte)0;
        Ioctl(SteelBusProtocol.IoctlSetMeasure, payload, 0);
    }

    public void SendSettingQuery(uint deviceId, byte selector, byte subSelector = 0)
    {
        byte[] frame = SteelBusProtocol.BuildSettingQuery(deviceId, selector, subSelector);
        Ioctl(SteelBusProtocol.IoctlSendControlTransfer, frame, 0);
    }

    public void SendDpi(uint deviceId, byte encodedDpi)
    {
        byte[] frame = SteelBusProtocol.BuildDpiCommand(deviceId, encodedDpi);
        Ioctl(SteelBusProtocol.IoctlSendControlTransfer, frame, 0);
    }

    public void SendLightIntensity(uint deviceId, byte encodedIntensity)
    {
        byte[] frame = SteelBusProtocol.BuildLightIntensityCommand(deviceId, encodedIntensity);
        Ioctl(SteelBusProtocol.IoctlSendControlTransfer, frame, 0);
    }

    public void SendLightPulsation(uint deviceId, byte encodedPulsation)
    {
        byte[] frame = SteelBusProtocol.BuildLightPulsationCommand(deviceId, encodedPulsation);
        Ioctl(SteelBusProtocol.IoctlSendControlTransfer, frame, 0);
    }

    public void SendBackColor(uint deviceId, byte red, byte green, byte blue)
    {
        byte[] frame = SteelBusProtocol.BuildBackColorCommand(deviceId, red, green, blue);
        Ioctl(SteelBusProtocol.IoctlSendControlTransfer, frame, 0);
    }

    public bool TryWaitForStatus(
        uint deviceId,
        byte selector,
        TimeSpan timeout,
        out byte mode,
        out byte status)
    {
        mode = 0;
        status = 0;
        if (_waitEvent == IntPtr.Zero)
        {
            throw new InvalidOperationException("Call SetWaitEvent before waiting for status.");
        }

        DrainQueuedEvents();
        ResetEvent(_waitEvent);
        SendStatusQuery(deviceId, selector);
        uint wait = WaitForSingleObject(_waitEvent, (uint)Math.Max(1, timeout.TotalMilliseconds));
        if (wait != 0)
        {
            PumpEvents();
            while (_responseFrames.TryDequeue(out byte[]? lateFrame))
            {
                if (SteelBusProtocol.TryParseStatusFrame(lateFrame, out mode, out status))
                {
                    return true;
                }
            }

            return false;
        }

        return TryReadStatus(TimeSpan.FromMilliseconds(250), out mode, out status);
    }

    public bool TryWaitForSettingValue(
        uint deviceId,
        byte selector,
        byte subSelector,
        TimeSpan timeout,
        out uint value)
    {
        value = 0;
        if (_waitEvent == IntPtr.Zero)
        {
            throw new InvalidOperationException("Call SetWaitEvent before waiting for a setting value.");
        }

        DrainQueuedEvents();
        ResetEvent(_waitEvent);
        SendSettingQuery(deviceId, selector, subSelector);
        uint wait = WaitForSingleObject(_waitEvent, (uint)Math.Max(1, timeout.TotalMilliseconds));
        if (wait != 0)
        {
            PumpEvents();
            while (_responseFrames.TryDequeue(out byte[]? lateFrame))
            {
                if (SteelBusProtocol.TryParseSettingValue(lateFrame, deviceId, out value))
                {
                    return true;
                }
            }

            return false;
        }

        return TryReadSettingValue(
            deviceId,
            TimeSpan.FromMilliseconds(250),
            out value);
    }

    private void DrainQueuedEvents()
    {
        PumpEvents();
        while (_responseFrames.TryDequeue(out _))
        {
        }
    }

    public void SetWaitEvent(IntPtr win32EventHandle)
    {
        if (win32EventHandle == IntPtr.Zero)
        {
            throw new ArgumentException("A valid Win32 event handle is required.", nameof(win32EventHandle));
        }

        _waitEvent = win32EventHandle;
    }

    public bool TryReadStatus(
        TimeSpan timeout,
        out byte mode,
        out byte status)
    {
        mode = 0;
        status = 0;
        DateTime deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            PumpEvents();
            while (_responseFrames.TryDequeue(out byte[]? frame))
            {
                if (SteelBusProtocol.TryParseStatusFrame(frame, out mode, out status))
                {
                    return true;
                }
            }

            if (DateTime.UtcNow > deadline)
            {
                return false;
            }

            System.Threading.Thread.Sleep(25);
        }
    }

    public bool TryReadSettingValue(
        uint expectedDeviceId,
        TimeSpan timeout,
        out uint value)
    {
        value = 0;
        DateTime deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            PumpEvents();
            while (_responseFrames.TryDequeue(out byte[]? frame))
            {
                if (SteelBusProtocol.TryParseSettingValue(frame, expectedDeviceId, out value))
                {
                    return true;
                }
            }

            if (DateTime.UtcNow > deadline)
            {
                return false;
            }

            System.Threading.Thread.Sleep(25);
        }
    }

    private byte[] Ioctl(uint code, byte[] input, int outputLength)
    {
        lock (_ioGate)
        {
            byte[] output = outputLength > 0 ? new byte[outputLength] : Array.Empty<byte>();
            bool ok = DeviceIoControl(
                _handle,
                code,
                input.Length > 0 ? input : null,
                (uint)input.Length,
                output.Length > 0 ? output : null,
                (uint)output.Length,
                out uint returned,
                IntPtr.Zero);
            if (!ok)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            if (returned < output.Length)
            {
                Array.Resize(ref output, checked((int)returned));
            }

            return output;
        }
    }

    private static byte[] DeviceIdPayload(uint deviceId) => BitConverter.GetBytes(deviceId);
    private IntPtr _waitEvent;
    private readonly object _ioGate = new();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ResetEvent(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    private static string[] EnumerateInterfacePaths()
    {
        Guid guid = SteelBusProtocol.DeviceInterfaceGuid();
        IntPtr set = SetupDiGetClassDevsW(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12);
        if (set == new IntPtr(-1))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        try
        {
            var paths = new System.Collections.Generic.List<string>();
            for (uint index = 0; ; index++)
            {
                var data = new SpDeviceInterfaceData
                {
                    Size = (uint)Marshal.SizeOf<SpDeviceInterfaceData>()
                };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, index, ref data))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == ErrorNoMoreItems)
                    {
                        break;
                    }

                    throw new Win32Exception(error);
                }

                uint required = 0;
                SetupDiGetDeviceInterfaceDetailW(
                    set, ref data, IntPtr.Zero, 0, ref required, IntPtr.Zero);
                if (required == 0)
                {
                    continue;
                }

                IntPtr detail = Marshal.AllocHGlobal((int)required);
                try
                {
                    Marshal.WriteInt32(detail, 8);
                    if (!SetupDiGetDeviceInterfaceDetailW(
                            set, ref data, detail, required, ref required, IntPtr.Zero))
                    {
                        continue;
                    }

                    string? path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        paths.Add(path);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detail);
                }
            }

            return paths.ToArray();
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    public void Dispose() => _handle.Dispose();

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct SpDeviceInterfaceData
    {
        public uint Size;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(
        ref Guid classGuid,
        IntPtr enumerator,
        IntPtr window,
        uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet,
        IntPtr deviceInfoData,
        ref Guid interfaceClassGuid,
        uint memberIndex,
        ref SpDeviceInterfaceData deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(
        IntPtr deviceInfoSet,
        ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData,
        uint deviceInterfaceDetailDataSize,
        ref uint requiredSize,
        IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device,
        uint ioControlCode,
        byte[]? inBuffer,
        uint inBufferSize,
        byte[]? outBuffer,
        uint outBufferSize,
        out uint bytesReturned,
        IntPtr overlapped);
}
