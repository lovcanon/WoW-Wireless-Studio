using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace WoWWirelessStudio.Services.Native;

/// <summary>
/// Reads vendor button reports directly from the MI_02 HID interface of
/// VID_1038&amp;PID_1332. On-wire reports are 3 bytes: report ID 0, button
/// bitmap, trailing zero. The report ID is stripped before parsing so the
/// VendorButtonReportParser sees the bitmap as Data[0]. ReadFile failures
/// (typically device removal) surface through Failed for reconnect logic.
/// </summary>
public sealed class VendorHidButtonReader : IDisposable
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareReadWrite = 0x00000003;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x80;
    private const int ReportLength = 2;
    private const int ReadBufferLength = 64;

    private readonly SafeFileHandle _handle;
    private readonly VendorButtonReportParser _parser = new();
    private readonly ConcurrentQueue<ButtonState> _states = new();
    private readonly ConcurrentQueue<byte[]> _rawReports = new();
    private int[]? _bitMapOverride;
    private int[]? _bitPositionsOverride;
    private readonly Thread _thread;
    private uint _sequence;
    private volatile bool _disposed;

    private VendorHidButtonReader(SafeFileHandle handle, string devicePath)
    {
        _handle = handle;
        DevicePath = devicePath;
        _thread = new Thread(ReadLoop)
        {
            IsBackground = true,
            Name = "WowWireless vendor HID button reader"
        };
        _thread.Start();
    }

    public string DevicePath { get; }

    public event Action<IReadOnlyList<ButtonState>>? StatesChanged;

    public event Action<Exception>? Failed;

    public static VendorHidButtonReader Open()
    {
        string? path = FindMi02Path();
        if (path == null)
        {
            throw new InvalidOperationException(
                "The MI_02 HID interface for the target mouse was not found.");
        }

        SafeFileHandle handle = CreateFileW(
            path,
            GenericRead,
            FileShareReadWrite,
            IntPtr.Zero,
            OpenExisting,
            0,
            IntPtr.Zero);
        if (handle.IsInvalid || handle.IsClosed)
        {
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(error);
        }

        return new VendorHidButtonReader(handle, path);
    }

    public IReadOnlyList<ButtonState> DrainStates()
    {
        var drained = new List<ButtonState>();
        while (_states.TryDequeue(out ButtonState state))
        {
            drained.Add(state);
        }

        return drained;
    }

    public IReadOnlyList<byte[]> DrainRawReports()
    {
        var drained = new List<byte[]>();
        while (_rawReports.TryDequeue(out byte[]? report))
        {
            drained.Add(report);
        }

        return drained;
    }

    public void SetBitMap(int[] bitToButtonIndex)
    {
        _bitMapOverride = (int[])bitToButtonIndex.Clone();
    }

    public void SetBitMap(int[] bitToButtonIndex, int[] bitPositions)
    {
        _bitMapOverride = (int[])bitToButtonIndex.Clone();
        _bitPositionsOverride = (int[])bitPositions.Clone();
    }

    public void ResetStates() => _states.Clear();

    public bool TryParseReport(byte[] report, out IReadOnlyList<ButtonState> states)
    {
        states = Array.Empty<ButtonState>();
        if (report.Length < ReportLength || report[0] != 0)
        {
            return false;
        }

        var payload = new byte[report.Length - 1];
        Array.Copy(report, 1, payload, 0, payload.Length);
        var observation = new HidObservation(
            HidObservationTarget.Mi02,
            ++_sequence,
            0,
            0,
            0,
            payload);
        return _parser.TryParse(observation, out states);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelIoEx(_handle, IntPtr.Zero);
        _handle.Dispose();
        if (_thread.IsAlive && Thread.CurrentThread != _thread)
        {
            _thread.Join(TimeSpan.FromSeconds(1));
        }
    }

    private void ReadLoop()
    {
        while (!_disposed)
        {
            byte[] report = new byte[ReadBufferLength];
            if (!ReadFile(
                _handle,
                report,
                (uint)report.Length,
                out uint bytesRead,
                IntPtr.Zero))
            {
                if (!_disposed)
                {
                    Failed?.Invoke(new Win32Exception(Marshal.GetLastWin32Error()));
                }

                return;
            }

            if (_disposed)
            {
                return;
            }

            if (bytesRead < report.Length)
            {
                Array.Resize(ref report, (int)bytesRead);
            }

            _rawReports.Enqueue((byte[])report.Clone());
            while (_rawReports.Count > 512 && _rawReports.TryDequeue(out _))
            {
            }

            if (!TryParseReport(report, out IReadOnlyList<ButtonState> states))
            {
                continue;
            }

            if (_bitMapOverride is { } bitMap)
            {
                states = DecodeWithMap(report, bitMap, _bitPositionsOverride);
            }

            foreach (ButtonState state in states)
            {
                _states.Enqueue(state);
            }

            try
            {
                StatesChanged?.Invoke(states);
            }
            catch (Exception exception)
            {
                Failed?.Invoke(exception);
            }
        }
    }

    private static string? FindMi02Path()
    {
        HidD_GetHidGuid(out Guid hidGuid);
        IntPtr set = SetupDiGetClassDevsW(
            ref hidGuid,
            IntPtr.Zero,
            IntPtr.Zero,
            0x12);
        if (set == new IntPtr(-1))
        {
            return null;
        }

        try
        {
            for (uint index = 0; index < 500; index++)
            {
                var data = new SpDeviceInterfaceData
                {
                    Size = (uint)Marshal.SizeOf<SpDeviceInterfaceData>()
                };
                if (!SetupDiEnumDeviceInterfaces(
                    set,
                    IntPtr.Zero,
                    ref hidGuid,
                    index,
                    ref data))
                {
                    break;
                }

                uint required = 0;
                SetupDiGetDeviceInterfaceDetailW(
                    set,
                    ref data,
                    IntPtr.Zero,
                    0,
                    ref required,
                    IntPtr.Zero);
                if (required == 0)
                {
                    continue;
                }

                IntPtr detail = Marshal.AllocHGlobal((int)required);
                try
                {
                    Marshal.WriteInt32(detail, 8);
                    if (!SetupDiGetDeviceInterfaceDetailW(
                        set,
                        ref data,
                        detail,
                        required,
                        ref required,
                        IntPtr.Zero))
                    {
                        continue;
                    }

                    string? path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                    if (path != null &&
                        path.Contains("&mi_02", StringComparison.OrdinalIgnoreCase) &&
                        (path.Contains("vid_1038&pid_1332", StringComparison.OrdinalIgnoreCase) ||
                         path.Contains("vid_1038&pid_1330", StringComparison.OrdinalIgnoreCase)))
                    {
                        return path;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detail);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }

        return null;
    }

    private static IReadOnlyList<ButtonState> DecodeWithMap(
        byte[] report, int[] bitMap, int[]? bitPositions)
    {
        var states = new List<ButtonState>(bitMap.Length);
        for (int slot = 0; slot < bitMap.Length; slot++)
        {
            int bit = bitPositions != null && slot < bitPositions.Length ? bitPositions[slot] : slot;
            int byteIndex = 1 + bit / 8;
            if (byteIndex >= report.Length)
            {
                break;
            }

            bool down = (report[byteIndex] & (1 << (bit % 8))) != 0;
            states.Add(new ButtonState(bitMap[slot], down));
        }

        return states;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceData
    {
        public uint Size;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [DllImport("hid.dll")]
    private static extern bool HidD_GetHidGuid(out Guid hidGuid);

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
        IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(
        SafeFileHandle file,
        byte[] buffer,
        uint numberOfBytesToRead,
        out uint numberOfBytesRead,
        IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(
        SafeFileHandle file,
        IntPtr overlapped);
}
