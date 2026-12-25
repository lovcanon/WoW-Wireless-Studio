using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace WoWWirelessStudio.Services.Native;

public readonly record struct HidResponse(byte[] Report)
{
    public bool IsValid =>
        Report is { Length: >= 33 }
        && Report[0] == 0;

    public ReadOnlySpan<byte> Payload =>
        Report is { Length: >= 1 } ? Report.AsSpan(1) : ReadOnlySpan<byte>.Empty;

    public byte Value => Report is { Length: >= 2 } ? Report[1] : (byte)0;

    public byte StatusValue => Report is { Length: >= 3 } ? Report[2] : (byte)0;
}

internal interface IHidResponseSource : IDisposable
{
    void Drain();

    bool TryReadNext(TimeSpan timeout, out HidResponse response);
}

/// <summary>
/// Opens the target MI_00 HID interface and reads 33-byte interrupt reports.
/// The independent filter driver does not carry response data in its IOCTL;
/// the receiver delivers responses through this HID input endpoint.
/// </summary>
public sealed class HidResponseReader : IHidResponseSource, IDisposable
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareReadWrite = 0x00000003;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x80;
    private const int ReportLength = 33;
    private const int ReadBufferLength = 64;

    private readonly SafeFileHandle _handle;
    private readonly object _gate = new();
    private readonly Queue<HidResponse> _responses = new();
    private readonly Thread _thread;
    private volatile bool _disposed;
    private volatile bool _failed;

    private HidResponseReader(SafeFileHandle handle)
    {
        _handle = handle;
        _thread = new Thread(ReadLoop)
        {
            IsBackground = true,
            Name = "WowWireless HID response reader"
        };
        _thread.Start();
    }

    public static HidResponseReader Open()
    {
        string? path = FindMi00Path();
        if (path == null)
        {
            throw new InvalidOperationException(
                "The MI_00 HID interface for the target receiver was not found.");
        }

        SafeFileHandle handle = CreateFileW(
            path,
            GenericRead | GenericWrite,
            FileShareReadWrite,
            IntPtr.Zero,
            OpenExisting,
            FileAttributeNormal,
            IntPtr.Zero);
        if (handle.IsInvalid || handle.IsClosed)
        {
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(error);
        }

        return new HidResponseReader(handle);
    }

    public void Drain()
    {
        lock (_gate)
        {
            _responses.Clear();
        }
    }

    internal void InjectForTests(byte[] report)
    {
        lock (_gate)
        {
            _responses.Enqueue(new HidResponse(report));
            Monitor.PulseAll(_gate);
        }
    }

    public bool TryReadNext(TimeSpan timeout, out HidResponse response)
    {
        long deadline = Stopwatch.GetTimestamp()
            + (long)(timeout.TotalSeconds * Stopwatch.Frequency);
        lock (_gate)
        {
            while (true)
            {
                while (_responses.Count > 0)
                {
                    HidResponse candidate = _responses.Dequeue();
                    if (candidate.IsValid)
                    {
                        response = candidate;
                        return true;
                    }
                }

                if (_disposed || _failed || Stopwatch.GetTimestamp() >= deadline)
                {
                    response = default;
                    return false;
                }

                long remainingTicks = deadline - Stopwatch.GetTimestamp();
                int waitMilliseconds = (int)Math.Ceiling(
                    remainingTicks * 1000.0 / Stopwatch.Frequency);
                Monitor.Wait(_gate, Math.Clamp(waitMilliseconds, 1, 100));
            }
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
                    _failed = true;
                }
                return;
            }

            if (bytesRead == 0 || _disposed)
            {
                if (!_disposed)
                {
                    _failed = true;
                }
                return;
            }

            if (bytesRead < ReportLength)
            {
                continue;
            }

            if (bytesRead < report.Length)
            {
                Array.Resize(ref report, (int)bytesRead);
            }

            lock (_gate)
            {
                _responses.Enqueue(new HidResponse(report));
                while (_responses.Count > 64)
                {
                    _responses.Dequeue();
                }
                Monitor.PulseAll(_gate);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (_gate)
        {
            Monitor.PulseAll(_gate);
        }
        CancelIoEx(_handle, IntPtr.Zero);
        _handle.Dispose();
        if (_thread.IsAlive && Thread.CurrentThread != _thread)
        {
            _thread.Join(TimeSpan.FromSeconds(1));
        }
    }

    private static string? FindMi00Path()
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
                        path.Contains(
                            "vid_1038&pid_1332&mi_00",
                            StringComparison.OrdinalIgnoreCase))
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
