using System;
using System.Collections.Generic;
using System.Windows.Input;

namespace WoWWirelessStudio.Services;

public readonly record struct HidKeyOption(uint Usage, string Name);

public static class HidKeyCatalog
{
    public static IReadOnlyList<HidKeyOption> CommonKeys { get; } = Build();

    public static IReadOnlyList<uint> ModifierUsages(ModifierKeys modifiers)
    {
        var usages = new List<uint>(4);
        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            usages.Add(0xE0);
        }

        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            usages.Add(0xE1);
        }

        if (modifiers.HasFlag(ModifierKeys.Alt))
        {
            usages.Add(0xE2);
        }

        if (modifiers.HasFlag(ModifierKeys.Windows))
        {
            usages.Add(0xE3);
        }

        return usages;
    }

    public static uint? UsageForWpfKey(Key key) => key switch
    {
        >= Key.A and <= Key.Z => 0x04 + (uint)(key - Key.A),
        >= Key.D0 and <= Key.D9 => 0x1E + (uint)(key - Key.D0),
        Key.Return => 0x28,
        Key.Escape => 0x29,
        Key.Back => 0x2A,
        Key.Tab => 0x2B,
        Key.Space => 0x2C,
        Key.OemMinus => 0x2D,
        Key.OemPlus => 0x2E,
        Key.OemOpenBrackets => 0x2F,
        Key.OemCloseBrackets => 0x30,
        Key.OemBackslash or Key.OemPipe => 0x31,
        Key.OemSemicolon => 0x33,
        Key.OemQuotes => 0x34,
        Key.OemTilde => 0x35,
        Key.OemComma => 0x36,
        Key.OemPeriod => 0x37,
        Key.OemQuestion => 0x38,
        Key.CapsLock => 0x39,
        Key.F1 => 0x3A,
        Key.F2 => 0x3B,
        Key.F3 => 0x3C,
        Key.F4 => 0x3D,
        Key.F5 => 0x3E,
        Key.F6 => 0x3F,
        Key.F7 => 0x40,
        Key.F8 => 0x41,
        Key.F9 => 0x42,
        Key.F10 => 0x43,
        Key.F11 => 0x44,
        Key.F12 => 0x45,
        Key.Snapshot => 0x46,
        Key.Scroll => 0x47,
        Key.Pause => 0x48,
        Key.Insert => 0x49,
        Key.Home => 0x4A,
        Key.PageUp => 0x4B,
        Key.Delete => 0x4C,
        Key.End => 0x4D,
        Key.PageDown => 0x4E,
        Key.Right => 0x4F,
        Key.Left => 0x50,
        Key.Down => 0x51,
        Key.Up => 0x52,
        Key.NumLock => 0x53,
        Key.Divide => 0x54,
        Key.Multiply => 0x55,
        Key.Subtract => 0x56,
        Key.Add => 0x57,
        Key.NumPad0 => 0x62,
        Key.NumPad1 => 0x59,
        Key.NumPad2 => 0x5A,
        Key.NumPad3 => 0x5B,
        Key.NumPad4 => 0x5C,
        Key.NumPad5 => 0x5D,
        Key.NumPad6 => 0x5E,
        Key.NumPad7 => 0x5F,
        Key.NumPad8 => 0x60,
        Key.NumPad9 => 0x61,
        Key.Decimal => 0x63,
        Key.LeftCtrl => 0xE0,
        Key.LeftShift => 0xE1,
        Key.LeftAlt => 0xE2,
        Key.LWin => 0xE3,
        Key.RightCtrl => 0xE4,
        Key.RightShift => 0xE5,
        Key.RightAlt => 0xE6,
        Key.RWin => 0xE7,
        _ => null
    };

    public static string KeyName(uint usage)
    {
        foreach (var option in CommonKeys)
        {
            if (option.Usage == usage)
            {
                return option.Name;
            }
        }

        return Localization.Format("Mapping.KeyboardUsage", usage);
    }

    public static bool TryBuildSequence(Key key, ModifierKeys modifiers, out uint[] sequence)
    {
        sequence = Array.Empty<uint>();

        var modifiersList = ModifierUsages(modifiers);
        var usage = UsageForWpfKey(key);
        if (!usage.HasValue)
        {
            return false;
        }

        // A modifier key pressed on its own is itself the action (e.g. Left Ctrl),
        // not an empty combination with no primary key.
        if (IsModifierKey(key))
        {
            sequence = new[] { usage.Value };
            return true;
        }

        var result = new List<uint>(modifiersList.Count + 1);
        result.AddRange(modifiersList);
        result.Add(usage.Value);
        sequence = result.ToArray();
        return sequence.Length > 0;
    }

    public static bool IsModifierKey(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;

    private static IReadOnlyList<HidKeyOption> Build()
    {
        var keys = new List<HidKeyOption>();

        for (uint index = 0; index < 26; index++)
        {
            keys.Add(new HidKeyOption(0x04 + index, ((char)('A' + index)).ToString()));
        }

        for (uint digit = 1; digit <= 9; digit++)
        {
            keys.Add(new HidKeyOption(0x1D + digit, digit.ToString()));
        }

        keys.Add(new HidKeyOption(0x27, "0"));
        keys.Add(new HidKeyOption(0x28, "Enter"));
        keys.Add(new HidKeyOption(0x29, "Esc"));
        keys.Add(new HidKeyOption(0x2A, "Backspace"));
        keys.Add(new HidKeyOption(0x2B, "Tab"));
        keys.Add(new HidKeyOption(0x2C, "Space"));
        keys.Add(new HidKeyOption(0x2D, "Minus"));
        keys.Add(new HidKeyOption(0x2E, "Equal"));
        keys.Add(new HidKeyOption(0x2F, "Left Bracket"));
        keys.Add(new HidKeyOption(0x30, "Right Bracket"));
        keys.Add(new HidKeyOption(0x31, "Backslash"));
        keys.Add(new HidKeyOption(0x33, "Semicolon"));
        keys.Add(new HidKeyOption(0x34, "Quote"));
        keys.Add(new HidKeyOption(0x35, "Grave"));
        keys.Add(new HidKeyOption(0x36, "Comma"));
        keys.Add(new HidKeyOption(0x37, "Period"));
        keys.Add(new HidKeyOption(0x38, "Slash"));
        keys.Add(new HidKeyOption(0x39, "Caps Lock"));

        for (uint fn = 1; fn <= 12; fn++)
        {
            keys.Add(new HidKeyOption(0x39 + fn, $"F{fn}"));
        }

        keys.Add(new HidKeyOption(0x46, "Print Screen"));
        keys.Add(new HidKeyOption(0x47, "Scroll Lock"));
        keys.Add(new HidKeyOption(0x48, "Pause"));
        keys.Add(new HidKeyOption(0x49, "Insert"));
        keys.Add(new HidKeyOption(0x4A, "Home"));
        keys.Add(new HidKeyOption(0x4B, "Page Up"));
        keys.Add(new HidKeyOption(0x4C, "Delete"));
        keys.Add(new HidKeyOption(0x4D, "End"));
        keys.Add(new HidKeyOption(0x4E, "Page Down"));
        keys.Add(new HidKeyOption(0x4F, "Right Arrow"));
        keys.Add(new HidKeyOption(0x50, "Left Arrow"));
        keys.Add(new HidKeyOption(0x51, "Down Arrow"));
        keys.Add(new HidKeyOption(0x52, "Up Arrow"));
        keys.Add(new HidKeyOption(0x53, "Num Lock"));
        keys.Add(new HidKeyOption(0x54, "Num /"));
        keys.Add(new HidKeyOption(0x55, "Num *"));
        keys.Add(new HidKeyOption(0x56, "Num -"));
        keys.Add(new HidKeyOption(0x57, "Num +"));
        keys.Add(new HidKeyOption(0x58, "Num Enter"));

        for (uint num = 1; num <= 9; num++)
        {
            keys.Add(new HidKeyOption(0x58 + num, $"Num {num}"));
        }

        keys.Add(new HidKeyOption(0x62, "Num 0"));
        keys.Add(new HidKeyOption(0x63, "Num ."));
        keys.Add(new HidKeyOption(0xE0, "Left Ctrl"));
        keys.Add(new HidKeyOption(0xE1, "Left Shift"));
        keys.Add(new HidKeyOption(0xE2, "Left Alt"));
        keys.Add(new HidKeyOption(0xE3, "Left Win"));
        keys.Add(new HidKeyOption(0xE4, "Right Ctrl"));
        keys.Add(new HidKeyOption(0xE5, "Right Shift"));
        keys.Add(new HidKeyOption(0xE6, "Right Alt"));
        keys.Add(new HidKeyOption(0xE7, "Right Win"));

        return keys;
    }
}
