using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal static class Program
{
    private static void Main()
    {
        HidD_GetHidGuid(out Guid hidGuid);
        IntPtr set = SetupDiGetClassDevsW(ref hidGuid, IntPtr.Zero, IntPtr.Zero, 0x12);
        if (set == new IntPtr(-1))
        {
            Console.WriteLine("SetupDiGetClassDevs failed");
            return;
        }

        try
        {
            for (uint index = 0; index < 1000; index++)
            {
                var data = new SpDeviceInterfaceData
                {
                    Size = (uint)Marshal.SizeOf<SpDeviceInterfaceData>()
                };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, index, ref data))
                {
                    break;
                }

                uint required = 0;
                SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, ref required, IntPtr.Zero);
                if (required == 0)
                {
                    continue;
                }

                IntPtr detail = Marshal.AllocHGlobal((int)required);
                string? path;
                try
                {
                    Marshal.WriteInt32(detail, 8);
                    if (!SetupDiGetDeviceInterfaceDetailW(set, ref data, detail, required, ref required, IntPtr.Zero))
                    {
                        continue;
                    }

                    path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                }
                finally
                {
                    Marshal.FreeHGlobal(detail);
                }

                if (path == null ||
                    !path.Contains("vid_1038", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                Console.WriteLine(path);
                using SafeFileHandle handle = CreateFileW(
                    path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (handle.IsInvalid)
                {
                    Console.WriteLine($"  open failed: {Marshal.GetLastWin32Error()}");
                    continue;
                }

                if (HidD_GetPreparsedData(handle, out IntPtr preparsed))
                {
                    try
                    {
                        byte[] caps = new byte[64];
                        int status = HidP_GetCaps(preparsed, caps);
                        if (status == 0x00110000)
                        {
                            ushort usagePage = BitConverter.ToUInt16(caps, 0);
                            ushort usage = BitConverter.ToUInt16(caps, 2);
                            ushort inputLength = BitConverter.ToUInt16(caps, 4);
                            Console.WriteLine(
                                $"  caps status=OK usagePage=0x{usagePage:X} usage=0x{usage:X} inputReportBytes={inputLength}");
                        }
                        else
                        {
                            Console.WriteLine($"  HidP_GetCaps status=0x{status:X8}");
                        }
                    }
                    finally
                    {
                        HidD_FreePreparsedData(preparsed);
                    }
                }
                else
                {
                    Console.WriteLine("  HidD_GetPreparsedData failed");
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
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
    private static extern bool HidD_GetHidGuid(out Guid guid);

    [DllImport("hid.dll")]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr preparsed);

    [DllImport("hid.dll")]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsed);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsed, byte[] caps);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, IntPtr enumerator, IntPtr window, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid guid, uint index, ref SpDeviceInterfaceData data);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref SpDeviceInterfaceData data, IntPtr detail, uint detailSize, ref uint required, IntPtr info);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
}
