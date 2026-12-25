using System;
using System.Buffers.Binary;

namespace WoWWirelessStudio.Services.Native;

/// <summary>
/// Frames and value mappings for the independent WowWirelessControl filter
/// driver. The control endpoint accepts a compact firmware protocol, while
/// the desktop UI stores human-readable CPI, polling, lift, and light values.
/// </summary>
public static class WowWirelessControlProtocol
{
    public const uint IoctlGetAbiVersion = 0x00222000;
    public const uint IoctlSendReadOnlyFrame = 0x00222004;
    public const uint IoctlGetLastUrbStatus = 0x0022200C;
    public const uint IoctlSendKkdSettingFrame = 0x0022201C;

    public const uint SupportedAbiVersion = 13;
    public const int FrameLength = 83;
    public const int PayloadLength = 32;
    public const int LastUrbStatusLength = 24;

    public const byte RequestTypeStatus = 0x22;
    public const byte RequestTypeProfile = 0x21;
    public const byte RequestSet = 0x09;
    public const ushort StatusRequestValue = 0x0200;

    public const byte SelectorFirmwareVersion = 0x10;
    public const byte SelectorModelNumber = 0x11;
    public const byte SelectorMouseResolution = 0x13;
    public const byte SelectorUsbPollingRate = 0x14;
    public const byte SelectorLedBrightness = 0x15;
    public const byte SelectorResolutionLevel = 0x16;
    public const byte SelectorCharger = 0x40;
    public const byte SelectorRf = 0x41;

    public const byte SettingDpi = 0x03;
    public const byte SettingPollingRate = 0x04;
    public const byte SettingBrightness = 0x05;
    public const byte SettingPulsation = 0x07;
    public const byte SettingLiftDistance = 0x0B;

    public static bool TryParseStatus(
        byte selector,
        HidResponse response,
        out byte mode,
        out byte status)
    {
        mode = 0;
        status = 0;
        if (!response.IsValid ||
            selector is not (SelectorCharger or SelectorRf))
        {
            return false;
        }

        ReadOnlySpan<byte> payload = response.Payload;
        if (payload.Length < 2)
        {
            return false;
        }

        mode = payload[0];
        status = payload[1];
        return true;
    }

    public static bool TryParseSettingByte(
        byte selector,
        byte subselector,
        HidResponse response,
        out byte value)
    {
        value = 0;
        if (!response.IsValid ||
            !TryParseReadOnlyResponse(selector, response, out byte first, out _))
        {
            return false;
        }

        if (selector == SelectorMouseResolution && subselector == 2)
        {
            value = first;
            return true;
        }

        if (selector == SelectorMouseResolution)
        {
            value = first;
            return subselector == 1;
        }

        value = first;
        return true;
    }

    public static byte[] BuildReadOnlyQuery(byte selector, byte subselector = 0)
    {
        return BuildFrame(
            RequestTypeStatus,
            settingQueryIndex: 0,
            payload =>
            {
                payload[0] = selector;
                payload[1] = subselector;
            });
    }

    public static byte[] BuildKkdSetting(byte setting, byte channel, byte value)
    {
        return BuildFrame(
            RequestTypeProfile,
            settingQueryIndex: 0,
            payload =>
            {
                payload[0] = setting;
                payload[1] = channel;
                payload[2] = value;
            });
    }

    public static bool TryConvertDpiToFirmware(uint cpi, out byte value)
    {
        if (cpi >= 100 && cpi <= 10000 && cpi % 100 == 0)
        {
            value = (byte)(cpi / 100);
            return true;
        }

        value = 0;
        return false;
    }

    public static bool TryConvertDpiFromFirmware(byte value, out uint cpi)
    {
        if (value >= 1 && value <= 100)
        {
            cpi = value * 100u;
            return true;
        }

        cpi = 0;
        return false;
    }

    public static bool TryConvertPollingToFirmware(uint hertz, out byte value)
    {
        switch (hertz)
        {
            case 125:
                value = 4;
                return true;
            case 250:
                value = 3;
                return true;
            case 500:
                value = 2;
                return true;
            case 1000:
                value = 1;
                return true;
            default:
                value = 0;
                return false;
        }
    }

    public static bool TryConvertPollingFromFirmware(byte value, out uint hertz)
    {
        switch (value)
        {
            case 1:
                hertz = 1000;
                return true;
            case 2:
                hertz = 500;
                return true;
            case 3:
                hertz = 250;
                return true;
            case 4:
                hertz = 125;
                return true;
            default:
                hertz = 0;
                return false;
        }
    }

    public static bool TryConvertLiftToFirmware(uint lift, out byte value)
    {
        if (lift >= 1 && lift <= 5)
        {
            value = (byte)lift;
            return true;
        }

        value = 0;
        return false;
    }

    public static bool TryParseReadOnlyResponse(
        byte selector,
        HidResponse response,
        out byte first,
        out byte second)
    {
        first = 0;
        second = 0;
        if (!response.IsValid)
        {
            return false;
        }

        bool validSelector = selector switch
        {
            SelectorFirmwareVersion or SelectorModelNumber
                or SelectorUsbPollingRate or SelectorLedBrightness
                or SelectorResolutionLevel or SelectorCharger or SelectorRf
                => true,
            SelectorMouseResolution => true,
            _ => false
        };
        if (!validSelector)
        {
            return false;
        }

        first = response.Report[1];
        second = response.Report[2];
        return true;
    }

    public static byte[] BuildKkdSettingFromUi(
        byte setting,
        uint channel,
        uint value)
    {
        byte encoded;
        byte firmwareChannel;
        switch (setting)
        {
            case SettingDpi:
                if (channel is < 1 or > 2 ||
                    !TryConvertDpiToFirmware(value, out encoded))
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }
                firmwareChannel = (byte)channel;
                break;
            case SettingPollingRate:
                if (channel != 0 ||
                    !TryConvertPollingToFirmware(value, out encoded))
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }
                firmwareChannel = 0;
                break;
            case SettingLiftDistance:
                if (channel != 0 ||
                    !TryConvertLiftToFirmware(value, out encoded))
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }
                firmwareChannel = 0;
                break;
            case SettingBrightness:
            case SettingPulsation:
                if (channel is < 1 or > 2 || value is < 1 or > 4)
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }
                encoded = (byte)value;
                firmwareChannel = (byte)channel;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(setting));
        }

        return BuildKkdSetting(setting, firmwareChannel, encoded);
    }

    private static byte[] BuildFrame(
        byte requestType,
        ushort settingQueryIndex,
        Action<byte[]> fillPayload)
    {
        byte[] frame = new byte[FrameLength];
        frame[8] = 1;
        frame[9] = requestType;
        frame[10] = RequestSet;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(11, 2), StatusRequestValue);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(13, 2), settingQueryIndex);

        byte[] payload = new byte[PayloadLength];
        fillPayload(payload);
        payload.CopyTo(frame, 15);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(79, 4), PayloadLength);
        return frame;
    }
}
