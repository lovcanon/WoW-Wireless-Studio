using System;
using System.Collections.Generic;
using System.Diagnostics;
using WoWWirelessStudio.Models;

namespace WoWWirelessStudio.Services.Native;

public readonly record struct ButtonState(int ButtonIndex, bool IsDown);

public readonly record struct MappedInputAction(
    uint UsagePage,
    uint UsageId,
    bool IsPress,
    int ButtonIndex);

public interface IButtonReportParser
{
    bool TryParse(HidObservation observation, out IReadOnlyList<ButtonState> states);
}

/// <summary>
/// Standard boot-style mouse report on MI_01: byte 0 carries buttons in
/// bits 0..4 (HID usages 1..5) followed by movement bytes. Buttons 1..5
/// follow the official software's numbering; the physical side-button
/// order of usages 4/5 still needs on-device confirmation.
/// </summary>
public sealed class StandardMouseReportParser : IButtonReportParser
{
    public const int MinimumReportLength = 3;
    public const int ButtonCount = 5;

    public bool TryParse(HidObservation observation, out IReadOnlyList<ButtonState> states)
    {
        states = Array.Empty<ButtonState>();
        if (observation.Target != HidObservationTarget.Mi01 ||
            observation.Status != 0 ||
            observation.Data.Length < MinimumReportLength)
        {
            return false;
        }

        var parsed = new ButtonState[ButtonCount];
        for (int usage = 1; usage <= ButtonCount; usage++)
        {
            parsed[usage - 1] = new ButtonState(
                usage,
                (observation.Data[0] & (1 << (usage - 1))) != 0);
        }

        states = parsed;
        return true;
    }
}

/// <summary>
/// Vendor button report on MI_02. Layout observed on the physical device
/// (USB interrupt endpoint 0x83, 2-byte on-wire payload, byte 0 bitmap):
/// bit 2 -> logical 7, bit 3 -> logical 6, bit 4 -> logical 8,
/// bit 6 -> logical 9, bit 7 -> logical 10. Bits 0/1/5 unused.
/// </summary>
public sealed class VendorButtonReportParser : IButtonReportParser
{
    public const int MinimumReportLength = 2;

    public static IReadOnlyList<int> ObservedBitToButtonIndex { get; } =
        new[] { 7, 6, 8, 9, 10 };

    public static IReadOnlyList<int> ObservedBitPositions { get; } =
        new[] { 2, 3, 4, 6, 7 };

    private readonly IReadOnlyList<int> _bitToButtonIndex;
    private readonly IReadOnlyList<int> _bitPositions;

    public VendorButtonReportParser()
        : this(ObservedBitToButtonIndex, ObservedBitPositions)
    {
    }

    public VendorButtonReportParser(IReadOnlyList<int> bitToButtonIndex)
        : this(bitToButtonIndex, null)
    {
    }

    public VendorButtonReportParser(
        IReadOnlyList<int> bitToButtonIndex,
        IReadOnlyList<int>? bitPositions)
    {
        _bitToButtonIndex = bitToButtonIndex ??
            throw new ArgumentNullException(nameof(bitToButtonIndex));
        foreach (int buttonIndex in bitToButtonIndex)
        {
            if (buttonIndex is < 1 or > 14)
            {
                throw new ArgumentOutOfRangeException(nameof(bitToButtonIndex));
            }
        }

        if (bitPositions is null)
        {
            var sequential = new int[_bitToButtonIndex.Count];
            for (int bit = 0; bit < sequential.Length; bit++)
            {
                sequential[bit] = bit;
            }

            _bitPositions = sequential;
        }
        else
        {
            if (bitPositions.Count != _bitToButtonIndex.Count)
            {
                throw new ArgumentException(
                    "Bit positions must match the bit map length.",
                    nameof(bitPositions));
            }

            foreach (int position in bitPositions)
            {
                if (position is < 0 or > 63)
                {
                    throw new ArgumentOutOfRangeException(nameof(bitPositions));
                }
            }

            _bitPositions = bitPositions;
        }
    }

    public bool IsInferredLayout => false;

    public bool TryParse(HidObservation observation, out IReadOnlyList<ButtonState> states)
    {
        states = Array.Empty<ButtonState>();
        if (observation.Target != HidObservationTarget.Mi02 ||
            observation.Status != 0 ||
            observation.Data.Length < MinimumReportLength)
        {
            return false;
        }

        var parsed = new List<ButtonState>(_bitToButtonIndex.Count);
        for (int entry = 0; entry < _bitToButtonIndex.Count; entry++)
        {
            int bit = _bitPositions[entry];
            parsed.Add(new ButtonState(
                _bitToButtonIndex[entry],
                (observation.Data[bit / 8] & (1 << (bit % 8))) != 0));
        }

        states = parsed;
        return true;
    }
}

/// <summary>
/// Pure mapping engine: consumes parsed button states from the observation
/// stream and emits mapped output actions. Handles bit diffing, disabled
/// keys, key sequences (press in order, release in reverse), reference
/// counting for outputs shared by several buttons, and full release on
/// session loss or heartbeat timeout. No P/Invoke lives here.
/// </summary>
public sealed class ButtonMappingRuntime
{
    private sealed class HeldSequence
    {
        public required uint[] Usages { get; init; }
        public List<MappedInputAction> PressActions { get; } = new();
    }

    private readonly Dictionary<int, ButtonMapping> _mappings = new();
    private readonly Dictionary<int, bool> _buttonStates = new();
    private readonly Dictionary<int, HeldSequence> _heldSequences = new();
    private readonly Dictionary<(uint Page, uint Usage), int> _outputRefCounts = new();
    private readonly List<int> _pressOrder = new();
    private readonly List<MappedInputAction> _pending = new();
    private readonly IButtonReportParser[] _parsers;

    public ButtonMappingRuntime(
        IEnumerable<ButtonMapping> mappings,
        params IButtonReportParser[] parsers)
    {
        foreach (ButtonMapping mapping in mappings)
        {
            if (mapping.Index is < 1 or > 14)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(mappings),
                    $"Button index {mapping.Index} is outside 1..14.");
            }

            _mappings[mapping.Index] = mapping;
        }

        _parsers = parsers.Length > 0
            ? parsers
            : new IButtonReportParser[]
            {
                new StandardMouseReportParser(),
                new VendorButtonReportParser()
            };
    }

    public IReadOnlyList<int> PressedButtons => _pressOrder;

    public bool HasMapping(int buttonIndex) => _mappings.ContainsKey(buttonIndex);

    public bool IsPassthrough(int buttonIndex) =>
        !_mappings.TryGetValue(buttonIndex, out ButtonMapping? mapping) ||
        (!mapping.IsDisabled &&
        !mapping.IsKeySequence &&
        mapping.TargetUsagePage == 1 &&
        mapping.TargetUsageId == (uint)buttonIndex);

    public bool IsPassthrough(int buttonIndex, ButtonMapping mapping) =>
        !mapping.IsDisabled &&
        !mapping.IsKeySequence &&
        mapping.TargetUsagePage == 1 &&
        mapping.TargetUsageId == (uint)buttonIndex;

    public bool IsIntercepted(int buttonIndex) =>
        _mappings.TryGetValue(buttonIndex, out ButtonMapping? mapping) &&
        !IsPassthrough(buttonIndex, mapping);

    public int GetInterceptMask()
    {
        int mask = 0;
        foreach ((int index, ButtonMapping mapping) in _mappings)
        {
            if (!IsPassthrough(index, mapping))
            {
                mask |= 1 << index;
            }
        }

        return mask;
    }

    public uint GetVendorSuppressionMask()
    {
        uint mask = 0;
        IReadOnlyList<int> indices = VendorButtonReportParser.ObservedBitToButtonIndex;
        IReadOnlyList<int> positions = VendorButtonReportParser.ObservedBitPositions;
        for (int entry = 0; entry < indices.Count; entry++)
        {
            if (!IsPassthrough(indices[entry]))
            {
                mask |= 1u << positions[entry];
            }
        }

        return mask;
    }

    public void UpdateMapping(ButtonMapping mapping)
    {
        if (mapping.Index is < 1 or > 14)
        {
            throw new ArgumentOutOfRangeException(nameof(mapping));
        }

        if (_buttonStates.TryGetValue(mapping.Index, out bool down) && down)
        {
            ReleaseButton(mapping.Index);
            _buttonStates.Remove(mapping.Index);
        }

        _mappings[mapping.Index] = mapping;
    }

    public void RemoveMapping(int buttonIndex)
    {
        if (_buttonStates.TryGetValue(buttonIndex, out bool down) && down)
        {
            ReleaseButton(buttonIndex);
            _buttonStates.Remove(buttonIndex);
        }

        _mappings.Remove(buttonIndex);
    }

    public void Process(HidObservation observation)
    {
        foreach (IButtonReportParser parser in _parsers)
        {
            if (parser.TryParse(observation, out IReadOnlyList<ButtonState> states))
            {
                ApplyStates(states);
                return;
            }
        }
    }

    public void ApplyStates(IReadOnlyList<ButtonState> states)
    {
        long now = Stopwatch.GetTimestamp();
        foreach (ButtonState state in states)
        {
            if (state.ButtonIndex is < 1 or > 14)
            {
                continue;
            }

            bool wasDown = _buttonStates.TryGetValue(state.ButtonIndex, out bool previous) &&
                previous;
            if (wasDown == state.IsDown)
            {
                continue;
            }

            if (state.IsDown &&
                _lastReleaseTicks.TryGetValue(state.ButtonIndex, out long releasedAt) &&
                now - releasedAt < DebounceTicks)
            {
                continue;
            }

            _buttonStates[state.ButtonIndex] = state.IsDown;
            if (state.IsDown)
            {
                PressButton(state.ButtonIndex);
            }
            else
            {
                _lastReleaseTicks[state.ButtonIndex] = now;
                ReleaseButton(state.ButtonIndex);
            }
        }
    }

    private static readonly long DebounceTicks =
        (long)(Stopwatch.Frequency * 0.050);
    private readonly Dictionary<int, long> _lastReleaseTicks = new();

    public IReadOnlyList<MappedInputAction> DrainActions()
    {
        MappedInputAction[] actions = _pending.ToArray();
        _pending.Clear();
        return actions;
    }

    public IReadOnlyList<MappedInputAction> InvalidateSession()
    {
        for (int index = _pressOrder.Count - 1; index >= 0; index--)
        {
            ReleaseButton(_pressOrder[index]);
        }

        _buttonStates.Clear();
        _heldSequences.Clear();
        _outputRefCounts.Clear();
        _pressOrder.Clear();
        return DrainActions();
    }

    public bool IsHeartbeatExpired(
        TimeSpan lastObservationAge,
        TimeSpan heartbeatTimeout) =>
        _pressOrder.Count > 0 && lastObservationAge > heartbeatTimeout;

    private void PressButton(int buttonIndex)
    {
        _pressOrder.Add(buttonIndex);
        if (!_mappings.TryGetValue(buttonIndex, out ButtonMapping? mapping) ||
            mapping.IsDisabled)
        {
            return;
        }

        if (mapping.IsKeySequence)
        {
            var held = new HeldSequence { Usages = mapping.KeySequence! };
            _heldSequences[buttonIndex] = held;
            foreach (uint usage in held.Usages)
            {
                EmitRefCounted(7, usage, isPress: true, buttonIndex, held.PressActions);
            }

            return;
        }

        EmitRefCounted(
            mapping.TargetUsagePage,
            mapping.TargetUsageId,
            isPress: true,
            buttonIndex,
            record: null);
    }

    private void ReleaseButton(int buttonIndex)
    {
        _pressOrder.Remove(buttonIndex);
        if (_heldSequences.TryGetValue(buttonIndex, out HeldSequence? held))
        {
            _heldSequences.Remove(buttonIndex);
            for (int index = held.Usages.Length - 1; index >= 0; index--)
            {
                EmitRefCounted(
                    7,
                    held.Usages[index],
                    isPress: false,
                    buttonIndex,
                    record: null);
            }

            return;
        }

        if (!_mappings.TryGetValue(buttonIndex, out ButtonMapping? mapping) ||
            mapping.IsDisabled)
        {
            return;
        }

        EmitRefCounted(
            mapping.TargetUsagePage,
            mapping.TargetUsageId,
            isPress: false,
            buttonIndex,
            record: null);
    }

    private void EmitRefCounted(
        uint page,
        uint usage,
        bool isPress,
        int buttonIndex,
        List<MappedInputAction>? record)
    {
        var key = (page, usage);
        _outputRefCounts.TryGetValue(key, out int count);
        if (isPress)
        {
            _outputRefCounts[key] = count + 1;
            if (count > 0)
            {
                return;
            }
        }
        else
        {
            if (count <= 1)
            {
                _outputRefCounts.Remove(key);
            }
            else
            {
                _outputRefCounts[key] = count - 1;
                return;
            }
        }

        var action = new MappedInputAction(page, usage, isPress, buttonIndex);
        _pending.Add(action);
        record?.Add(action);
    }
}
