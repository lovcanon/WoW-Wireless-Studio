using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace WoWWirelessStudio.Services;

/// <summary>
/// Captures physical mouse buttons and keyboard keys through Raw Input
/// (RIDEV_INPUTSINK) so the test view sees presses even when another window
/// has focus. RAWINPUT is parsed from a byte buffer at fixed x64 offsets
/// instead of marshaling structs, avoiding the RAWMOUSE union alignment
/// pitfalls. All events fire on the UI thread inside the WndProc hook.
/// </summary>
public sealed class RawInputTestListener : IDisposable
{
    private const int WmInput = 0x00FF;
    private const uint RidInput = 0x10000003;
    private const uint RidevInputSink = 0x00000100;
    private const uint RidevRemove = 0x00000001;
    private const uint RidDeviceInfoName = 0x20000007;
    private const uint RimTypeMouse = 0;
    private const uint RimTypeKeyboard = 1;
    private const int HeaderSize = 24;
    private const ushort MouseLeftDown = 0x0001;
    private const ushort MouseLeftUp = 0x0002;
    private const ushort MouseRightDown = 0x0004;
    private const ushort MouseRightUp = 0x0008;
    private const ushort MouseMiddleDown = 0x0010;
    private const ushort MouseMiddleUp = 0x0020;
    private const ushort MouseButton4Down = 0x0040;
    private const ushort MouseButton4Up = 0x0080;
    private const ushort MouseButton5Down = 0x0100;
    private const ushort MouseButton5Up = 0x0200;
    private const ushort MouseWheel = 0x0400;
    private const ushort MouseHWheel = 0x0800;
    private const ushort KeyBreak = 0x02;
    private const ushort KeyE0 = 0x01;

    private static readonly (ushort DownFlag, ushort UpFlag, int Index)[] MouseButtonMap =
    {
        (MouseLeftDown, MouseLeftUp, 1),
        (MouseRightDown, MouseRightUp, 2),
        (MouseMiddleDown, MouseMiddleUp, 3),
        (MouseButton4Down, MouseButton4Up, 4),
        (MouseButton5Down, MouseButton5Up, 5)
    };

    private readonly HashSet<ushort> _pressedKeys = new();
    private readonly Dictionary<IntPtr, bool> _deviceFilterCache = new();
    private HwndSource? _source;
    private bool _registered;
    private bool _disposed;

    public event Action<int, bool, long>? MouseButton;

    public event Action<int, long>? Wheel;

    public event Action<int, long>? TiltWheel;

    public event Action<ushort, bool, bool, long>? KeyboardKey;

    public Func<IntPtr, bool>? DeviceFilter { get; set; }

    public void ClearDeviceFilterCache() => _deviceFilterCache.Clear();

    public void Attach(IntPtr hwnd)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_source is not null)
        {
            return;
        }

        _source = HwndSource.FromHwnd(hwnd)
            ?? throw new InvalidOperationException("No HwndSource is associated with the given window handle.");
        _source.AddHook(WndProc);

        RawInputDevice[] devices =
        {
            new() { UsagePage = 1, Usage = 2, Flags = RidevInputSink, Target = hwnd },
            new() { UsagePage = 1, Usage = 6, Flags = RidevInputSink, Target = hwnd }
        };
        if (!RegisterRawInputDevices(devices, (uint)devices.Length, Marshal.SizeOf<RawInputDevice>()))
        {
            _source.RemoveHook(WndProc);
            _source = null;
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }

        _registered = true;
    }

    public static bool TryGetDeviceVidPid(IntPtr device, out ushort vid, out ushort pid)
    {
        vid = 0;
        pid = 0;

        uint size = 0;
        if (GetRawInputDeviceInfoW(device, RidDeviceInfoName, IntPtr.Zero, ref size) != 0 || size == 0)
        {
            return false;
        }

        IntPtr buffer = Marshal.AllocHGlobal((int)(size * 2));
        string deviceName;
        try
        {
            if (GetRawInputDeviceInfoW(device, RidDeviceInfoName, buffer, ref size) == unchecked((uint)-1))
            {
                return false;
            }

            deviceName = Marshal.PtrToStringUni(buffer) ?? string.Empty;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        int vidPos = deviceName.IndexOf("VID_", StringComparison.OrdinalIgnoreCase);
        int pidPos = deviceName.IndexOf("PID_", StringComparison.OrdinalIgnoreCase);
        if (vidPos < 0 || pidPos < 0 ||
            vidPos + 8 > deviceName.Length || pidPos + 8 > deviceName.Length)
        {
            return false;
        }

        return ushort.TryParse(
                   deviceName.AsSpan(vidPos + 4, 4),
                   System.Globalization.NumberStyles.HexNumber,
                   System.Globalization.CultureInfo.InvariantCulture,
                   out vid) &&
               ushort.TryParse(
                   deviceName.AsSpan(pidPos + 4, 4),
                   System.Globalization.NumberStyles.HexNumber,
                   System.Globalization.CultureInfo.InvariantCulture,
                   out pid);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _source?.RemoveHook(WndProc);
        _source = null;

        if (_registered)
        {
            RawInputDevice[] devices =
            {
                new() { UsagePage = 1, Usage = 2, Flags = RidevRemove, Target = IntPtr.Zero },
                new() { UsagePage = 1, Usage = 6, Flags = RidevRemove, Target = IntPtr.Zero }
            };
            RegisterRawInputDevices(devices, (uint)devices.Length, Marshal.SizeOf<RawInputDevice>());
            _registered = false;
        }

        _pressedKeys.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmInput)
        {
            return IntPtr.Zero;
        }

        ProcessRawInput(lParam);
        return IntPtr.Zero;
    }

    private void ProcessRawInput(IntPtr rawInputHandle)
    {
        uint size = 0;
        if (GetRawInputData(rawInputHandle, RidInput, IntPtr.Zero, ref size, HeaderSize) != 0 ||
            size < HeaderSize + 8)
        {
            return;
        }

        byte[] buffer = new byte[size];
        GCHandle pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        uint read;
        try
        {
            read = GetRawInputData(rawInputHandle, RidInput, pin.AddrOfPinnedObject(), ref size, HeaderSize);
        }
        finally
        {
            pin.Free();
        }

        if (read == unchecked((uint)-1) || read < HeaderSize + 8)
        {
            return;
        }

        uint deviceType = BitConverter.ToUInt32(buffer, 0);
        IntPtr device = (IntPtr)BitConverter.ToInt64(buffer, 8);
        if (DeviceFilter is { } filter)
        {
            if (!_deviceFilterCache.TryGetValue(device, out bool allowed))
            {
                allowed = filter(device);
                _deviceFilterCache[device] = allowed;
            }

            if (!allowed)
            {
                return;
            }
        }

        long timestamp = Stopwatch.GetTimestamp();
        if (deviceType == RimTypeMouse)
        {
            HandleMouse(buffer, timestamp);
        }
        else if (deviceType == RimTypeKeyboard)
        {
            HandleKeyboard(buffer, timestamp);
        }
    }

    private void HandleMouse(byte[] buffer, long timestamp)
    {
        ushort buttonFlags = BitConverter.ToUInt16(buffer, 28);
        short buttonData = BitConverter.ToInt16(buffer, 30);

        foreach ((ushort downFlag, ushort upFlag, int index) in MouseButtonMap)
        {
            if ((buttonFlags & downFlag) != 0)
            {
                MouseButton?.Invoke(index, true, timestamp);
            }

            if ((buttonFlags & upFlag) != 0)
            {
                MouseButton?.Invoke(index, false, timestamp);
            }
        }

        if ((buttonFlags & MouseWheel) != 0 && buttonData != 0)
        {
            Wheel?.Invoke(Math.Sign(buttonData), timestamp);
        }

        if ((buttonFlags & MouseHWheel) != 0 && buttonData != 0)
        {
            TiltWheel?.Invoke(Math.Sign(buttonData), timestamp);
        }
    }

    private void HandleKeyboard(byte[] buffer, long timestamp)
    {
        ushort flags = BitConverter.ToUInt16(buffer, 26);
        ushort virtualKey = BitConverter.ToUInt16(buffer, 30);
        bool isDown = (flags & KeyBreak) == 0;
        bool isExtended = (flags & KeyE0) != 0;

        if (isDown)
        {
            if (!_pressedKeys.Add(virtualKey))
            {
                return;
            }
        }
        else
        {
            _pressedKeys.Remove(virtualKey);
        }

        KeyboardKey?.Invoke(virtualKey, isDown, isExtended, timestamp);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(
        RawInputDevice[] devices,
        uint deviceCount,
        int deviceSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(
        IntPtr rawInput,
        uint command,
        IntPtr data,
        ref uint size,
        int headerSize);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint GetRawInputDeviceInfoW(
        IntPtr device,
        uint command,
        IntPtr data,
        ref uint size);
}
