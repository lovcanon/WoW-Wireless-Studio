using System;
using System.Buffers.Binary;

namespace WoWWirelessStudio.Services.Native;

/// <summary>
/// Byte layouts for the SteelBus control interface.
///
/// These structures were reconstructed from observed IOCTL traffic. They are
/// not a replacement for the vendor driver: the SteelBus driver must be
/// installed for the device interface to exist.
/// </summary>
public static class SteelBusProtocol
{
    public const uint DeviceInterfaceGuidData1 = 0x29CF6691;
    public const uint DeviceInterfaceGuidData2 = 0xF9D3;
    public const uint DeviceInterfaceGuidData3 = 0x42F1;

    public const uint IoctlCreateActionList = 0xC07FC004;
    public const uint IoctlAddActionToList = 0xC07FC008;
    public const uint IoctlCloseActionList = 0xC07FC00C;
    public const uint IoctlQueryEvent = 0xC07FC018;
    public const uint IoctlRegisterEvent = 0xC07FC01C;
    public const uint IoctlSetDeviceEntry = 0xC07FC024;
    public const uint IoctlEnumerateDevices = 0xC07FC028;
    public const uint IoctlGetCurrentLayer = 0xC07FC02C;
    public const uint IoctlSetCurrentLayer = 0xC07FC030;
    public const uint IoctlSendControlTransfer = 0xC07FC03C;
    public const uint IoctlGetDeviceModel = 0xC07FC050;
    public const uint IoctlSetRaw = 0xC07FC034;
    public const uint IoctlSetMeasure = 0xC07FC038;
    public const uint IoctlSetListen = 0xC07FC040;

    public const int DeviceIdBufferLength = 128;
    public const int EventBufferLength = 80;
    public const int DeviceEntryLength = 28;
    public const int ActionLength = 12;
    public const int ControlTransferLength = 83;

    public const byte StatusSelectorCharger = 0x40;
    public const byte StatusSelectorRf = 0x41;
    public const byte SettingSelectorFirmwareVersion = 0x10;
    public const byte SettingSelectorModelNumber = 0x11;
    public const byte SettingSelectorMouseResolution = 0x13;
    public const byte SettingSelectorUsbPollingRate = 0x14;
    public const byte SettingSelectorLedBrightness = 0x15;
    public const byte SettingSelectorResolutionLevel = 0x16;
    public const byte RequestTypeStatus = 0x22;
    public const byte RequestTypeCommand = 0x00;
    public const byte RequestSet = 0x09;
    public const int SettingPayloadLength = 32;

    public const ushort StatusRequestValue = 0x0200;
    public const ushort SettingRequestValue = 0x0300;
    private const uint SettingValueRecordType = 0x00000408;
    private const uint KeyEventRecordType = 0x00000402;
    private const uint KeyEventAltRecordType = 0x00000403;
    private const uint KeyEventInfoRecordType = 0x00000409;

    /// <summary>
    /// Maps the CPI values used by the application to the compact value sent
    /// to the SteelBus control endpoint. The mapping is confirmed only for
    /// values observed in the local capture; unrecognized values are rejected
    /// instead of being silently written to the device.
    /// </summary>
    public static bool TryEncodeDpi(uint cpi, out byte encoded)
    {
        switch (cpi)
        {
            case 1600:
                encoded = 5;
                return true;
            case 2000:
                encoded = 4;
                return true;
            case 2400:
                encoded = 3;
                return true;
            case 3200:
                encoded = 1;
                return true;
            default:
                encoded = 0;
                return false;
        }
    }

    public static bool TryDecodeDpi(byte encoded, out uint cpi)
    {
        switch (encoded)
        {
            case 1:
                cpi = 3200;
                return true;
            case 3:
                cpi = 2400;
                return true;
            case 4:
                cpi = 2000;
                return true;
            case 5:
                cpi = 1600;
                return true;
            default:
                cpi = 0;
                return false;
        }
    }

    public static byte[] BuildControlTransfer(
        uint deviceId,
        byte requestType,
        byte request,
        ushort value,
        ushort index,
        ReadOnlySpan<byte> data)
    {
        if (data.Length > 64)
        {
            throw new ArgumentOutOfRangeException(nameof(data), "Control payload cannot exceed 64 bytes.");
        }

        byte[] frame = new byte[ControlTransferLength];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), deviceId);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4, 4), 0);
        frame[8] = 1;
        frame[9] = requestType;
        frame[10] = request;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(11, 2), value);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(13, 2), index);
        data.CopyTo(frame.AsSpan(15, 64));
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(79, 4), (uint)data.Length);
        return frame;
    }

    public static byte[] BuildStatusQuery(uint deviceId, byte selector)
    {
        byte[] payload = new byte[SettingPayloadLength];
        payload[0] = selector;
        return BuildControlTransfer(
            deviceId,
            RequestTypeStatus,
            RequestSet,
            StatusRequestValue,
            0,
            payload);
    }

    public static byte[] BuildSettingQuery(uint deviceId, byte selector, byte subSelector = 0)
    {
        byte[] payload = new byte[SettingPayloadLength];
        payload[0] = selector;
        payload[1] = subSelector;
        return BuildControlTransfer(
            deviceId,
            RequestTypeStatus,
            RequestSet,
            StatusRequestValue,
            0,
            payload);
    }

    public static byte[] BuildDpiCommand(uint deviceId, byte encodedDpi)
        => BuildControlTransfer(
            deviceId,
            RequestTypeCommand,
            RequestSet,
            SettingRequestValue,
            0x0001,
            new[] { encodedDpi });

    public static byte[] BuildLightIntensityCommand(uint deviceId, byte encodedIntensity)
        => BuildControlTransfer(
            deviceId,
            RequestTypeCommand,
            RequestSet,
            SettingRequestValue,
            0x0006,
            new[] { encodedIntensity });

    public static byte[] BuildLightPulsationCommand(uint deviceId, byte encodedPulsation)
        => BuildControlTransfer(
            deviceId,
            RequestTypeCommand,
            RequestSet,
            SettingRequestValue,
            0x0005,
            new[] { encodedPulsation });

    public static byte[] BuildBackColorCommand(uint deviceId, byte red, byte green, byte blue)
        => BuildControlTransfer(
            deviceId,
            RequestTypeCommand,
            RequestSet,
            SettingRequestValue,
            0x0103,
            new[] { red, green, blue });

    public static byte[] BuildAction(uint actionKind, ushort usagePage, ushort usageId, bool linkWithNext)
    {
        byte[] action = new byte[ActionLength];
        BinaryPrimitives.WriteUInt32LittleEndian(action.AsSpan(0, 4), actionKind);
        action[4] = checked((byte)usagePage);
        action[5] = checked((byte)usageId);
        BinaryPrimitives.WriteUInt32LittleEndian(action.AsSpan(8, 4), linkWithNext ? 1u : 0u);
        return action;
    }

    public static byte[] BuildDirectDeviceEntry(
        uint deviceId,
        uint layer,
        uint usagePage,
        uint usageId,
        bool isPress,
        uint targetUsagePage,
        uint targetUsageId,
        bool targetIsPress)
    {
        byte[] entry = new byte[DeviceEntryLength];
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(0, 4), deviceId);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(4, 4), layer);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(8, 4), usagePage);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(12, 4), usageId);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(16, 4), isPress ? 1u : 0u);
        entry[20] = (byte)(targetUsageId & 0xFF);
        entry[21] = (byte)((targetUsageId >> 8) & 0xFF);
        entry[22] = (byte)(targetUsagePage & 0xFF);
        entry[23] = (byte)((targetUsagePage >> 8) & 0xFF);
        entry[24] = 0;
        entry[25] = 0;
        entry[26] = 0;
        entry[27] = targetIsPress ? (byte)0x80 : (byte)0x81;
        return entry;
    }

    public static byte[] BuildHandleDeviceEntry(
        uint deviceId,
        uint layer,
        uint usagePage,
        uint usageId,
        bool isPress,
        uint actionHandle)
    {
        byte[] entry = new byte[DeviceEntryLength];
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(0, 4), deviceId);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(4, 4), layer);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(8, 4), usagePage);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(12, 4), usageId);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(16, 4), isPress ? 1u : 0u);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(20, 4), actionHandle);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(24, 4), 0);
        return entry;
    }

    public static byte[] BuildClearDeviceEntry(
        uint deviceId,
        uint layer,
        uint usagePage,
        uint usageId,
        bool isPress)
    {
        byte[] entry = new byte[DeviceEntryLength];
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(0, 4), deviceId);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(4, 4), layer);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(8, 4), usagePage);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(12, 4), usageId);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(16, 4), isPress ? 1u : 0u);
        BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(20, 2), (ushort)(usageId & 0xFFFF));
        BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(22, 2), (ushort)(usagePage & 0xFFFF));
        entry[24] = 0;
        entry[25] = 0;
        entry[26] = 0;
        entry[27] = isPress ? (byte)0x83 : (byte)0x84;
        return entry;
    }

    public static uint ReadDeviceId(ReadOnlySpan<byte> enumerateResult)
    {
        if (enumerateResult.Length < 4)
        {
            return 0;
        }

        return BinaryPrimitives.ReadUInt32LittleEndian(enumerateResult);
    }

    public static bool TryParseStatusFrame(
        ReadOnlySpan<byte> frame,
        out byte mode,
        out byte status)
    {
        mode = 0;
        status = 0;
        if (frame.Length != EventBufferLength)
        {
            return false;
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(frame.Slice(0, 4)) != SettingValueRecordType)
        {
            return false;
        }

        mode = frame[12];
        status = frame[13];
        return true;
    }

    public static bool TryParseSettingValue(
        ReadOnlySpan<byte> frame,
        uint expectedDeviceId,
        out uint value)
    {
        value = 0;
        if (frame.Length != EventBufferLength)
        {
            return false;
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(frame.Slice(0, 4)) != SettingValueRecordType)
        {
            return false;
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(frame.Slice(4, 4)) != expectedDeviceId)
        {
            return false;
        }

        value = BinaryPrimitives.ReadUInt32LittleEndian(frame.Slice(12, 4));
        return true;
    }

    public static bool TryParseKeyEvent(
        ReadOnlySpan<byte> frame,
        out SteelBusKeyEvent keyEvent)
    {
        keyEvent = default;
        if (frame.Length != EventBufferLength)
        {
            return false;
        }

        uint recordType = BinaryPrimitives.ReadUInt32LittleEndian(frame.Slice(0, 4));
        if (recordType == KeyEventRecordType || recordType == KeyEventAltRecordType)
        {
            int offset = recordType == KeyEventAltRecordType ? 4 : 8;
            uint packed = BinaryPrimitives.ReadUInt32LittleEndian(frame.Slice(offset, 4));
            keyEvent = new SteelBusKeyEvent(
                (byte)((packed >> 16) & 0xFF),
                (ushort)(packed & 0xFFF),
                ((packed >> 12) & 1) != 0);
            return true;
        }

        if (recordType == KeyEventInfoRecordType)
        {
            keyEvent = new SteelBusKeyEvent(
                BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(8, 2)),
                BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(10, 2)),
                frame[12] != 0);
            return true;
        }

        return false;
    }

    public static bool TryMapVendorUsage(ushort usageId, out int buttonIndex)
    {
        buttonIndex = usageId switch
        {
            9 => 6,
            8 => 7,
            10 => 8,
            12 => 9,
            13 => 10,
            _ => 0
        };
        return buttonIndex != 0;
    }

    public static Guid DeviceInterfaceGuid() => new(
        unchecked((int)DeviceInterfaceGuidData1),
        unchecked((short)DeviceInterfaceGuidData2),
        unchecked((short)DeviceInterfaceGuidData3),
        0x8A, 0xB6, 0x6B, 0xB4, 0xA2, 0xD9, 0xED, 0x71);
}

public readonly record struct SteelBusKeyEvent(ushort UsagePage, ushort UsageId, bool IsPress);
