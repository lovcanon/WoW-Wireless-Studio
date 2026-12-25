using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal static class Program
{
    private const uint IoctlGetAbiVersion = 0x00222000;
    private const uint IoctlGetInputReports = 0x00222020;
    private const uint IoctlGetHidObservationStats = 0x0022202C;
    private const uint IoctlGetSuppressionState = 0x0022203C;
    private const uint IoctlGetLastUrbStatus = 0x0022200C;
    private const uint IoctlGetFirmwareSuppressionState = 0x0022204C;

    private static int Main(string[] args)
    {
        using SafeFileHandle handle = CreateFileW(
            @"\\.\WowWirelessControl",
            0xC0000000,
            3,
            IntPtr.Zero,
            3,
            0x80,
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            Console.WriteLine($"open failed: {Marshal.GetLastWin32Error()}");
            return 1;
        }

        byte[] abi = Ioctl(handle, IoctlGetAbiVersion, 4);
        Console.WriteLine($"ABI={BitConverter.ToUInt32(abi)}");

        byte[] stats = Ioctl(handle, IoctlGetHidObservationStats, 88);
        string[] names =
        {
            "BoundMi00", "BoundMi01", "BoundMi02",
            "Mi00Reads", "Mi01Reads", "Mi02Reads",
            "Mi00Captured", "Mi01Captured", "Mi02Captured",
            "Mi00Failed", "Mi01Failed", "Mi02Failed",
            "Mi00Ioctl", "Mi01Ioctl", "Mi02Ioctl",
            "Mi00Other", "Mi01Other", "Mi02Other",
            "RingPushes", "RingReads", "RingCount", "Reserved"
        };
        for (int index = 0; index < names.Length; index++)
        {
            Console.WriteLine($"{names[index]}={BitConverter.ToUInt32(stats, index * 4)}");
        }

        byte[] suppression = Ioctl(handle, IoctlGetSuppressionState, 12);
        Console.WriteLine(
            $"Suppression enabled={BitConverter.ToUInt32(suppression, 0)} " +
            $"mask=0x{BitConverter.ToUInt32(suppression, 4):X2} " +
            $"active={BitConverter.ToUInt32(suppression, 8)}");

        try
        {
            byte[] firmware = Ioctl(handle, IoctlGetFirmwareSuppressionState, 16);
            Console.WriteLine(
                $"FirmwareSuppression enabled={BitConverter.ToUInt32(firmware, 0)} " +
                $"mask=0x{BitConverter.ToUInt32(firmware, 4):X2} " +
                $"active={BitConverter.ToUInt32(firmware, 8)} " +
                $"suppressedReports={BitConverter.ToUInt32(firmware, 12)}");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Console.WriteLine($"FirmwareSuppression unsupported by loaded driver: {ex.Message}");
        }

        byte[] urb = Ioctl(handle, IoctlGetLastUrbStatus, 24);
        Console.WriteLine(
            $"LastUrb call=0x{BitConverter.ToUInt32(urb, 0):X8} " +
            $"irp=0x{BitConverter.ToUInt32(urb, 4):X8} " +
            $"urb=0x{BitConverter.ToUInt32(urb, 8):X8} " +
            $"op=0x{BitConverter.ToUInt32(urb, 12):X} " +
            $"final=0x{BitConverter.ToUInt32(urb, 20):X8}");

        bool dumpReports = args.Contains("--reports");
        if (dumpReports)
        {
            byte[] batch = Ioctl(handle, IoctlGetInputReports, 4104);
            uint count = BitConverter.ToUInt32(batch, 0);
            Console.WriteLine($"input reports count={count}");
            int shown = 0;
            for (int index = 0; index < count; index++)
            {
                int offset = 8 + index * 32;
                uint iface = BitConverter.ToUInt32(batch, offset);
                uint sequence = BitConverter.ToUInt32(batch, offset + 4);
                uint length = BitConverter.ToUInt32(batch, offset + 8);
                uint status = BitConverter.ToUInt32(batch, offset + 12);
                byte[] data = new byte[Math.Min(length, 16u)];
                Buffer.BlockCopy(batch, offset + 16, data, 0, data.Length);
                bool interesting = iface == 2 || (data.Length > 0 && data[0] != 0);
                if (!interesting)
                {
                    continue;
                }

                Console.WriteLine(
                    $"  seq={sequence} mi={iface} len={length} status=0x{status:X} " +
                    $"data={Convert.ToHexString(data)}");
                if (++shown >= 200)
                {
                    Console.WriteLine("  (truncated)");
                    break;
                }
            }
        }

        return 0;
    }

    private static byte[] Ioctl(SafeFileHandle handle, uint ioctl, int outputLength)
    {
        byte[] output = new byte[outputLength];
        if (!DeviceIoControl(handle, ioctl, null, 0, output, (uint)outputLength, out uint returned, IntPtr.Zero))
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }

        if (returned != outputLength)
        {
            Array.Resize(ref output, (int)returned);
        }

        return output;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint ioctl, byte[]? input, uint inputLength, byte[]? output, uint outputLength, out uint returned, IntPtr overlapped);
}
