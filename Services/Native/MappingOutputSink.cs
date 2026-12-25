using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace WoWWirelessStudio.Services.Native;

public interface IOutputSink
{
    void Send(MappedInputAction action);
}

public sealed class RecordingOutputSink : IOutputSink
{
    private readonly List<MappedInputAction> _actions = new();

    public IReadOnlyList<MappedInputAction> Actions => _actions;

    public void Send(MappedInputAction action) => _actions.Add(action);

    public void Clear() => _actions.Clear();
}

/// <summary>
/// Injects mapped actions through SendInput. Keyboard page 7 usages are
/// converted to virtual keys with a derived US-layout table, then to
/// hardware scan codes via MapVirtualKey so games reading raw scan codes
/// still see the key. Mouse page 1 usages 1..5 become mouse button events
/// (usage 4/5 = XBUTTON1/2, matching the official back/forward mapping).
/// </summary>
public sealed class SendInputOutputSink : IOutputSink
{
    private const uint InputMouse = 0;
    private const uint InputKeyboard = 1;
    private const uint MouseEventLeftDown = 0x0002;
    private const uint MouseEventLeftUp = 0x0004;
    private const uint MouseEventRightDown = 0x0008;
    private const uint MouseEventRightUp = 0x0010;
    private const uint MouseEventMiddleDown = 0x0020;
    private const uint MouseEventMiddleUp = 0x0040;
    private const uint MouseEventXDown = 0x0080;
    private const uint MouseEventXUp = 0x0100;
    private const uint KeyEventExtended = 0x0001;
    private const uint KeyEventKeyUp = 0x0002;
    private const uint KeyEventScancode = 0x0008;
    private const uint MapVirtualKeyVkToVsc = 0;
    private const uint XButton1 = 0x0001;
    private const uint XButton2 = 0x0002;

    public void Send(MappedInputAction action)
    {
        Input input = action.UsagePage switch
        {
            1 => BuildMouseInput(action),
            7 => BuildKeyboardInput(action),
            _ => throw new NotSupportedException(
                $"HID usage page {action.UsagePage} has no SendInput mapping.")
        };

        uint sent = SendInput(1, new[] { input }, Marshal.SizeOf<Input>());
        if (sent != 1)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    public static bool TryGetVirtualKey(uint usage, out ushort virtualKey)
    {
        virtualKey = usage switch
        {
            >= 0x04 and <= 0x1D => (ushort)('A' + usage - 0x04),
            >= 0x1E and <= 0x26 => (ushort)('1' + usage - 0x1E),
            0x27 => '0',
            0x28 => 0x0D,
            0x29 => 0x1B,
            0x2A => 0x08,
            0x2B => 0x09,
            0x2C => 0x20,
            0x2D => 0xBD,
            0x2E => 0xBB,
            0x2F => 0xDB,
            0x30 => 0xDD,
            0x31 => 0xDC,
            0x33 => 0xBA,
            0x34 => 0xDE,
            0x35 => 0xC0,
            0x36 => 0xBC,
            0x37 => 0xBE,
            0x38 => 0xBF,
            0x39 => 0x14,
            >= 0x3A and <= 0x45 => (ushort)(0x70 + usage - 0x3A),
            0x46 => 0x2C,
            0x47 => 0x91,
            0x48 => 0x13,
            0x49 => 0x2D,
            0x4A => 0x24,
            0x4B => 0x21,
            0x4C => 0x2E,
            0x4D => 0x23,
            0x4E => 0x22,
            0x4F => 0x27,
            0x50 => 0x25,
            0x51 => 0x28,
            0x52 => 0x26,
            0x53 => 0x90,
            0x54 => 0x6F,
            0x55 => 0x6A,
            0x56 => 0x6D,
            0x57 => 0x6B,
            0x58 => 0x0D,
            >= 0x59 and <= 0x61 => (ushort)(0x61 + usage - 0x59),
            0x62 => 0x60,
            0x63 => 0x6E,
            0x65 => 0x5D,
            0xE0 => 0xA2,
            0xE1 => 0xA0,
            0xE2 => 0xA4,
            0xE3 => 0x5B,
            0xE4 => 0xA3,
            0xE5 => 0xA1,
            0xE6 => 0xA5,
            0xE7 => 0x5C,
            _ => 0
        };
        return virtualKey != 0;
    }

    public static bool IsExtendedUsage(uint usage) => usage is
        0x46 or 0x48 or 0x49 or 0x4A or 0x4B or 0x4C or 0x4D or 0x4E or
        0x4F or 0x50 or 0x51 or 0x52 or 0x53 or 0x54 or 0x58 or
        0x65 or 0xE3 or 0xE4 or 0xE6 or 0xE7;

    private static Input BuildMouseInput(MappedInputAction action)
    {
        uint flags;
        uint mouseData = 0;
        switch (action.UsageId)
        {
            case 1:
                flags = action.IsPress ? MouseEventLeftDown : MouseEventLeftUp;
                break;
            case 2:
                flags = action.IsPress ? MouseEventRightDown : MouseEventRightUp;
                break;
            case 3:
                flags = action.IsPress ? MouseEventMiddleDown : MouseEventMiddleUp;
                break;
            case 4:
                flags = action.IsPress ? MouseEventXDown : MouseEventXUp;
                mouseData = XButton1;
                break;
            case 5:
                flags = action.IsPress ? MouseEventXDown : MouseEventXUp;
                mouseData = XButton2;
                break;
            default:
                throw new NotSupportedException(
                    $"Mouse usage {action.UsageId} has no SendInput mapping.");
        }

        return new Input
        {
            Type = InputMouse,
            Data = new InputUnion
            {
                Mouse = new MouseInput { Flags = flags, MouseData = mouseData }
            }
        };
    }

    private static Input BuildKeyboardInput(MappedInputAction action)
    {
        if (!TryGetVirtualKey(action.UsageId, out ushort virtualKey))
        {
            throw new NotSupportedException(
                $"Keyboard usage 0x{action.UsageId:X2} has no virtual key mapping.");
        }

        ushort scanCode = (ushort)MapVirtualKeyW(virtualKey, MapVirtualKeyVkToVsc);
        uint flags = KeyEventScancode;
        if (!action.IsPress)
        {
            flags |= KeyEventKeyUp;
        }

        if (IsExtendedUsage(action.UsageId))
        {
            flags |= KeyEventExtended;
        }

        return new Input
        {
            Type = InputKeyboard,
            Data = new InputUnion
            {
                Keyboard = new KeyboardInput
                {
                    VirtualKey = virtualKey,
                    ScanCode = scanCode,
                    Flags = flags
                }
            }
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MouseInput Mouse;

        [FieldOffset(0)]
        public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int DeltaX;
        public int DeltaY;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(
        uint inputCount,
        Input[] inputs,
        int inputSize);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyW(uint code, uint mapType);
}
