using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WoWWirelessStudio.Services.Native;

/// <summary>
/// Direct client for the independent WowWirelessControl control device.
/// Responses are delivered by the MI_00 HID interrupt endpoint rather than by
/// these IOCTLs, so callers pair SendReadOnlyQuery with HidResponseReader.
/// </summary>
public sealed class WowWirelessControlSession : IDisposable
{
    private const uint FileAccessReadWrite = 0xC0000000;
    private const uint FileShareReadWrite = 0x00000003;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x80;

    private readonly SafeFileHandle _handle;

    private WowWirelessControlSession(SafeFileHandle handle)
    {
        _handle = handle;
    }

    public static WowWirelessControlSession Open()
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

        var session = new WowWirelessControlSession(handle);
        uint abi = session.GetAbiVersion();
        if (abi != WowWirelessControlProtocol.SupportedAbiVersion)
        {
            session.Dispose();
            throw new InvalidOperationException(
                $"Unsupported WowWirelessControl ABI {abi}; expected " +
                $"{WowWirelessControlProtocol.SupportedAbiVersion}.");
        }

        return session;
    }

    public uint GetAbiVersion()
    {
        byte[] output = Ioctl(
            WowWirelessControlProtocol.IoctlGetAbiVersion,
            Array.Empty<byte>(),
            sizeof(uint));
        return BitConverter.ToUInt32(output, 0);
    }

    public void SendReadOnlyQuery(byte selector, byte subselector = 0)
    {
        SendFrame(
            WowWirelessControlProtocol.IoctlSendReadOnlyFrame,
            WowWirelessControlProtocol.BuildReadOnlyQuery(selector, subselector));
    }

    public void SendKkdSetting(byte setting, byte channel, byte value)
    {
        SendFrame(
            WowWirelessControlProtocol.IoctlSendKkdSettingFrame,
            WowWirelessControlProtocol.BuildKkdSetting(setting, channel, value));
    }

    public byte[] GetLastUrbStatus()
    {
        return Ioctl(
            WowWirelessControlProtocol.IoctlGetLastUrbStatus,
            Array.Empty<byte>(),
            WowWirelessControlProtocol.LastUrbStatusLength);
    }

    private void SendFrame(uint ioctl, byte[] frame)
    {
        byte[] output = Array.Empty<byte>();
        bool ok = DeviceIoControl(
            _handle,
            ioctl,
            frame,
            (uint)frame.Length,
            output,
            0,
            out _,
            IntPtr.Zero);
        if (!ok)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    private byte[] Ioctl(uint ioctl, byte[] input, int outputLength)
    {
        byte[] output = new byte[outputLength];
        bool ok = DeviceIoControl(
            _handle,
            ioctl,
            input.Length > 0 ? input : null,
            (uint)input.Length,
            output,
            (uint)output.Length,
            out uint returned,
            IntPtr.Zero);
        if (!ok)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        if (returned != output.Length)
        {
            Array.Resize(ref output, checked((int)returned));
        }

        return output;
    }

    public void Dispose() => _handle.Dispose();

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
