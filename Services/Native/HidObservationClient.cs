using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WoWWirelessStudio.Services.Native;

public enum HidObservationTarget : uint
{
    Mi00 = 1,
    Mi01 = 2,
    Mi02 = 3
}

public sealed record HidObservation(
    HidObservationTarget Target,
    uint Sequence,
    uint Status,
    uint MajorFunction,
    uint SourceStage,
    byte[] Data);

public sealed record HidObservationStats(
    uint BoundMi00,
    uint BoundMi01,
    uint BoundMi02,
    uint Mi00Reads,
    uint Mi01Reads,
    uint Mi02Reads,
    uint Mi00Captured,
    uint Mi01Captured,
    uint Mi02Captured,
    uint Mi00FailedCompletions,
    uint Mi01FailedCompletions,
    uint Mi02FailedCompletions,
    uint Mi00InternalIoctls,
    uint Mi01InternalIoctls,
    uint Mi02InternalIoctls,
    uint Mi00OtherIrps,
    uint Mi01OtherIrps,
    uint Mi02OtherIrps);

public sealed record HidIoctlTraceEntry(
    HidObservationTarget Target,
    uint Sequence,
    uint MajorFunction,
    uint IoControlCode,
    uint InputBufferLength,
    uint OutputBufferLength,
    uint Status,
    uint Information);

public sealed record SuppressionState(bool Enabled, uint Mask, bool Active);

public sealed record FirmwareSuppressionState(
    bool Enabled,
    uint VendorMask,
    bool Active,
    uint SuppressedReports);

/// <summary>
/// Reads the ABI 10 upper-HID observation channel of the independent
/// WowWirelessControl control device. Observations mirror the interrupt
/// reports of MI_00 (control responses), MI_01 (standard mouse), and
/// MI_02 (vendor buttons) without owning any HID handle.
/// </summary>
public sealed class HidObservationClient : IDisposable
{
    public const uint IoctlGetHidObservations = 0x00222028;
    public const uint IoctlGetHidObservationStats = 0x0022202C;
    public const uint IoctlGetHidIoctlTrace = 0x00222030;
    public const uint IoctlSetVendorSuppression = 0x00222034;
    public const uint IoctlSuppressionHeartbeat = 0x00222038;
    public const uint IoctlGetSuppressionState = 0x0022203C;
    public const uint IoctlResetControlPipe = 0x00222040;
    public const uint IoctlSetFirmwareKeySuppression = 0x00222044;
    public const uint IoctlFirmwareSuppressionHeartbeat = 0x00222048;
    public const uint IoctlGetFirmwareSuppressionState = 0x0022204C;
    public const int ObservationBatchCapacity = 128;
    public const int IoctlTraceBatchCapacity = 64;
    public const int MaxReportLength = 32;

    private const uint FileAccessReadWrite = 0xC0000000;
    private const uint FileShareReadWrite = 0x00000003;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x80;

    private readonly SafeFileHandle _handle;

    private HidObservationClient(SafeFileHandle handle)
    {
        _handle = handle;
    }

    public static HidObservationClient Open()
    {
        SafeFileHandle handle = CreateFileW(
            @"\\.\WowWirelessControl",
            FileAccessReadWrite,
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

        var client = new HidObservationClient(handle);
        uint abi = client.GetAbiVersion();
        if (abi != WowWirelessControlProtocol.SupportedAbiVersion)
        {
            client.Dispose();
            throw new InvalidOperationException(
                $"Unsupported WowWirelessControl ABI {abi}; expected " +
                $"{WowWirelessControlProtocol.SupportedAbiVersion}.");
        }

        return client;
    }

    public uint GetAbiVersion()
    {
        byte[] output = Ioctl(
            WowWirelessControlProtocol.IoctlGetAbiVersion,
            sizeof(uint));
        return BitConverter.ToUInt32(output, 0);
    }

    public IReadOnlyList<HidObservation> ReadObservations()
    {
        byte[] output = Ioctl(
            IoctlGetHidObservations,
            Marshal.SizeOf<ObservationBatchLayout>());
        return ParseObservationBatch(output);
    }

    public HidObservationStats ReadStats()
    {
        byte[] output = Ioctl(
            IoctlGetHidObservationStats,
            Marshal.SizeOf<ObservationStatsLayout>());
        return ParseStats(output);
    }

    public IReadOnlyList<HidIoctlTraceEntry> ReadIoctlTrace()
    {
        byte[] output = Ioctl(
            IoctlGetHidIoctlTrace,
            Marshal.SizeOf<IoctlTraceBatchLayout>());
        return ParseIoctlTrace(output);
    }

    public void SetVendorSuppression(bool enabled, uint mask)
    {
        byte[] input = new byte[8];
        BitConverter.GetBytes(enabled ? 1u : 0u).CopyTo(input, 0);
        BitConverter.GetBytes(mask).CopyTo(input, 4);
        Ioctl(IoctlSetVendorSuppression, 0, input);
    }

    public void SendSuppressionHeartbeat()
    {
        Ioctl(IoctlSuppressionHeartbeat, 0);
    }

    public void ResetControlPipe()
    {
        Ioctl(IoctlResetControlPipe, 0);
    }

    public SuppressionState GetSuppressionState()
    {
        byte[] output = Ioctl(IoctlGetSuppressionState, 12);
        return new SuppressionState(
            BitConverter.ToUInt32(output, 0) != 0,
            BitConverter.ToUInt32(output, 4),
            BitConverter.ToUInt32(output, 8) != 0);
    }

    public void SetFirmwareKeySuppression(bool enabled, uint vendorMask)
    {
        byte[] input = new byte[8];
        BitConverter.GetBytes(enabled ? 1u : 0u).CopyTo(input, 0);
        BitConverter.GetBytes(vendorMask).CopyTo(input, 4);
        Ioctl(IoctlSetFirmwareKeySuppression, 0, input);
    }

    public void SendFirmwareSuppressionHeartbeat()
    {
        Ioctl(IoctlFirmwareSuppressionHeartbeat, 0);
    }

    public FirmwareSuppressionState GetFirmwareSuppressionState()
    {
        byte[] output = Ioctl(IoctlGetFirmwareSuppressionState, 16);
        return new FirmwareSuppressionState(
            BitConverter.ToUInt32(output, 0) != 0,
            BitConverter.ToUInt32(output, 4),
            BitConverter.ToUInt32(output, 8) != 0,
            BitConverter.ToUInt32(output, 12));
    }

    public static IReadOnlyList<HidObservation> ParseObservationBatch(byte[] buffer)
    {
        int headerLength = Marshal.SizeOf<BatchHeaderLayout>();
        int recordLength = Marshal.SizeOf<ObservationLayout>();
        int recordOffset = Marshal.OffsetOf<ObservationBatchLayout>(
            nameof(ObservationBatchLayout.Records)).ToInt32();
        if (buffer.Length < headerLength)
        {
            throw new InvalidDataException(
                "The HID observation batch is shorter than its header.");
        }

        uint count = BitConverter.ToUInt32(buffer, 0);
        if (count > ObservationBatchCapacity)
        {
            throw new InvalidDataException(
                $"The HID observation batch reported {count} records; " +
                $"capacity is {ObservationBatchCapacity}.");
        }

        var observations = new List<HidObservation>((int)count);
        for (int index = 0; index < count; index++)
        {
            int offset = recordOffset + index * recordLength;
            if (offset + recordLength > buffer.Length)
            {
                throw new InvalidDataException(
                    "The HID observation batch is shorter than its record count.");
            }

            uint length = BitConverter.ToUInt32(buffer, offset + 8);
            if (length > MaxReportLength)
            {
                throw new InvalidDataException(
                    $"HID observation {index} reported {length} data bytes; " +
                    $"maximum is {MaxReportLength}.");
            }

            byte[] data = new byte[length];
            Buffer.BlockCopy(buffer, offset + 28, data, 0, (int)length);
            observations.Add(new HidObservation(
                (HidObservationTarget)BitConverter.ToUInt32(buffer, offset),
                BitConverter.ToUInt32(buffer, offset + 4),
                BitConverter.ToUInt32(buffer, offset + 12),
                BitConverter.ToUInt32(buffer, offset + 16),
                BitConverter.ToUInt32(buffer, offset + 20),
                data));
        }

        return observations;
    }

    public static HidObservationStats ParseStats(byte[] buffer)
    {
        int statsLength = Marshal.SizeOf<ObservationStatsLayout>();
        if (buffer.Length < statsLength)
        {
            throw new InvalidDataException(
                "The HID observation stats record is shorter than 18 counters.");
        }

        var layout = MemoryMarshal.Read<ObservationStatsLayout>(buffer);
        uint[] counters =
        {
            layout.BoundMi00, layout.BoundMi01, layout.BoundMi02,
            layout.Mi00Reads, layout.Mi01Reads, layout.Mi02Reads,
            layout.Mi00Captured, layout.Mi01Captured, layout.Mi02Captured,
            layout.Mi00FailedCompletions, layout.Mi01FailedCompletions,
            layout.Mi02FailedCompletions,
            layout.Mi00InternalIoctls, layout.Mi01InternalIoctls,
            layout.Mi02InternalIoctls,
            layout.Mi00OtherIrps, layout.Mi01OtherIrps, layout.Mi02OtherIrps
        };

        return new HidObservationStats(
            counters[0], counters[1], counters[2],
            counters[3], counters[4], counters[5],
            counters[6], counters[7], counters[8],
            counters[9], counters[10], counters[11],
            counters[12], counters[13], counters[14],
            counters[15], counters[16], counters[17]);
    }

    public static IReadOnlyList<HidIoctlTraceEntry> ParseIoctlTrace(byte[] buffer)
    {
        int headerLength = Marshal.SizeOf<BatchHeaderLayout>();
        int entryLength = Marshal.SizeOf<IoctlTraceEntryLayout>();
        int entryOffset = Marshal.OffsetOf<IoctlTraceBatchLayout>(
            nameof(IoctlTraceBatchLayout.Entries)).ToInt32();
        if (buffer.Length < headerLength)
        {
            throw new InvalidDataException(
                "The HID IOCTL trace batch is shorter than its header.");
        }

        uint count = BitConverter.ToUInt32(buffer, 0);
        if (count > IoctlTraceBatchCapacity)
        {
            throw new InvalidDataException(
                $"The HID IOCTL trace batch reported {count} entries; " +
                $"capacity is {IoctlTraceBatchCapacity}.");
        }

        var entries = new List<HidIoctlTraceEntry>((int)count);
        for (int index = 0; index < count; index++)
        {
            int offset = entryOffset + index * entryLength;
            if (offset + entryLength > buffer.Length)
            {
                throw new InvalidDataException(
                    "The HID IOCTL trace batch is shorter than its entry count.");
            }

            entries.Add(new HidIoctlTraceEntry(
                (HidObservationTarget)BitConverter.ToUInt32(buffer, offset),
                BitConverter.ToUInt32(buffer, offset + 4),
                BitConverter.ToUInt32(buffer, offset + 8),
                BitConverter.ToUInt32(buffer, offset + 12),
                BitConverter.ToUInt32(buffer, offset + 16),
                BitConverter.ToUInt32(buffer, offset + 20),
                BitConverter.ToUInt32(buffer, offset + 24),
                BitConverter.ToUInt32(buffer, offset + 28)));
        }

        return entries;
    }

    private byte[] Ioctl(uint ioctl, int outputLength, byte[]? input = null)
    {
        byte[] output = new byte[outputLength];
        bool ok = DeviceIoControl(
            _handle,
            ioctl,
            input,
            (uint)(input?.Length ?? 0),
            outputLength == 0 ? null : output,
            (uint)output.Length,
            out uint returned,
            IntPtr.Zero);
        if (!ok)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        if (outputLength > 0 && returned != output.Length)
        {
            Array.Resize(ref output, checked((int)returned));
        }

        return output;
    }

    public void Dispose() => _handle.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct BatchHeaderLayout
    {
        public uint Count;
        public uint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ObservationLayout
    {
        public uint Target;
        public uint Sequence;
        public uint Length;
        public uint Status;
        public uint MajorFunction;
        public uint SourceStage;
        public uint Reserved0;
        public uint Reserved1;
        public ulong Data0;
        public ulong Data1;
        public ulong Data2;
        public ulong Data3;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ObservationBatchLayout
    {
        public BatchHeaderLayout Header;
        public ObservationArray128 Records;
    }

    [StructLayout(LayoutKind.Sequential, Size = 64 * ObservationBatchCapacity)]
    private struct ObservationArray128
    {
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ObservationStatsLayout
    {
        public uint BoundMi00;
        public uint BoundMi01;
        public uint BoundMi02;
        public uint Mi00Reads;
        public uint Mi01Reads;
        public uint Mi02Reads;
        public uint Mi00Captured;
        public uint Mi01Captured;
        public uint Mi02Captured;
        public uint Mi00FailedCompletions;
        public uint Mi01FailedCompletions;
        public uint Mi02FailedCompletions;
        public uint Mi00InternalIoctls;
        public uint Mi01InternalIoctls;
        public uint Mi02InternalIoctls;
        public uint Mi00OtherIrps;
        public uint Mi01OtherIrps;
        public uint Mi02OtherIrps;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoctlTraceEntryLayout
    {
        public uint Target;
        public uint Sequence;
        public uint MajorFunction;
        public uint IoControlCode;
        public uint InputBufferLength;
        public uint OutputBufferLength;
        public uint Status;
        public uint Information;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoctlTraceBatchLayout
    {
        public BatchHeaderLayout Header;
        public IoctlTraceArray64 Entries;
    }

    [StructLayout(LayoutKind.Sequential, Size = 32 * IoctlTraceBatchCapacity)]
    private struct IoctlTraceArray64
    {
    }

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
