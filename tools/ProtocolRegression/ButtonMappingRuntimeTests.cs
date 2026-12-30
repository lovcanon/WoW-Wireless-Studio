using System;
using System.Collections.Generic;
using System.Linq;
using WoWWirelessStudio.Models;
using WoWWirelessStudio.Services.Native;

internal static class ButtonMappingRuntimeTests
{
    public static void Run(Action<bool, string> check)
    {
        DiffProducesPressAndRelease(check);
        SequencePressOrderAndReverseRelease(check);
        DisabledButtonEmitsNothing(check);
        SharedOutputReferenceCounting(check);
        SharedModifierAcrossSequences(check);
        TimeoutReleasesEverything(check);
        BounceWithinDebounceWindowIsIgnored(check);
        SessionInvalidationReleasesInReverse(check);
        SequenceMigrationWhileHeld(check);
        VendorParserObservedLayout(check);
        VendorParserExplicitBitMap(check);
        VendorSuppressionMask(check);
        InterceptMask(check);
        ObservationBatchParsing(check);
        ObservationStatsParsing(check);
        IoctlTraceParsing(check);
        KeyboardUsageToVirtualKey(check);
    }

    private static ButtonMapping Key(int index, uint usage) =>
        new(index, $"Button {index}", 7, usage, true);

    private static ButtonMapping Mouse(int index, uint usage) =>
        new(index, $"Button {index}", 1, usage, true);

    private static ButtonMapping Disabled(int index) =>
        new(index, $"Button {index}", 0, 0, false);

    private static ButtonMapping Sequence(int index, params uint[] usages) =>
        new(index, $"Button {index}", 7, usages[0], true, usages);

    private static HidObservation Mi01(byte buttons) =>
        new(HidObservationTarget.Mi01, 1, 0, 0, 0,
            new byte[] { buttons, 0, 0, 0, 0, 0, 0 });

    private static HidObservation Mi02(byte firstByte) =>
        new(HidObservationTarget.Mi02, 1, 0, 0, 0,
            new byte[] { firstByte, 0, 0 });

    private static void DiffProducesPressAndRelease(Action<bool, string> check)
    {
        var runtime = new ButtonMappingRuntime(new[] { Mouse(1, 1) });
        runtime.Process(Mi01(0x01));
        MappedInputAction[] press = runtime.DrainActions().ToArray();
        check(press.Length == 1 &&
            press[0] is { UsagePage: 1, UsageId: 1, IsPress: true, ButtonIndex: 1 },
            "mapping diff emits press on rising bit");

        runtime.Process(Mi01(0x01));
        check(runtime.DrainActions().Count == 0,
            "mapping diff ignores unchanged report");

        runtime.Process(Mi01(0x00));
        MappedInputAction[] release = runtime.DrainActions().ToArray();
        check(release.Length == 1 &&
            release[0] is { UsagePage: 1, UsageId: 1, IsPress: false },
            "mapping diff emits release on falling bit");
    }

    private static void VendorSuppressionMask(Action<bool, string> check)
    {
        var passthrough = new ButtonMappingRuntime(new[]
        {
            Mouse(6, 6), Mouse(7, 7), Mouse(8, 8), Mouse(9, 9), Mouse(10, 10)
        });
        check(passthrough.GetVendorSuppressionMask() == 0,
            "default vendor mappings request no suppression");

        var empty = new ButtonMappingRuntime(Array.Empty<ButtonMapping>());
        check(empty.GetVendorSuppressionMask() == 0,
            "absent vendor mappings request no suppression");

        var remapped = new ButtonMappingRuntime(new[] { Key(6, 0x04) });
        check(remapped.GetVendorSuppressionMask() == 0x08,
            "remapping key 6 masks bit 3 only");

        remapped.UpdateMapping(Disabled(9));
        check(remapped.GetVendorSuppressionMask() == 0x48,
            "disabling key 9 adds bit 6 to the mask");

        remapped.UpdateMapping(Sequence(10, 0xE2, 0x04));
        check(remapped.GetVendorSuppressionMask() == 0xC8,
            "sequencing key 10 adds bit 7 to the mask");

        remapped.RemoveMapping(6);
        check(remapped.GetVendorSuppressionMask() == 0xC0,
            "restoring the default mapping clears the button's mask bit");

        var all = new ButtonMappingRuntime(new[]
        {
            Disabled(6), Disabled(7), Disabled(8), Disabled(9), Disabled(10)
        });
        check(all.GetVendorSuppressionMask() == 0xDC,
            "disabling every vendor key masks bits 2/3/4/6/7");
    }

    private static void InterceptMask(Action<bool, string> check)
    {
        var runtime = new ButtonMappingRuntime(new[]
        {
            Mouse(1, 1),
            Key(2, 0x04),
            Disabled(3),
            Sequence(4, 0xE0, 0x06),
            Mouse(6, 6),
            Key(7, 0x24)
        });

        check(!runtime.IsIntercepted(1),
            "factory mouse mapping is not intercepted");
        check(runtime.IsIntercepted(2),
            "remapped mouse button is intercepted");
        check(runtime.IsIntercepted(3),
            "disabled button is intercepted");
        check(runtime.IsIntercepted(4),
            "sequence button is intercepted");
        check(!runtime.IsIntercepted(5),
            "unmapped button is not intercepted");
        check(!runtime.IsIntercepted(6),
            "factory vendor mapping is not intercepted");
        check(runtime.IsIntercepted(7),
            "remapped vendor button is intercepted");
        check(runtime.GetInterceptMask() ==
            ((1 << 2) | (1 << 3) | (1 << 4) | (1 << 7)),
            "intercept mask covers exactly the non-passthrough buttons");

        runtime.UpdateMapping(Mouse(2, 2));
        check(!runtime.IsIntercepted(2) &&
            runtime.GetInterceptMask() == ((1 << 3) | (1 << 4) | (1 << 7)),
            "restoring the factory mapping clears the intercept bit");

        runtime.RemoveMapping(7);
        check(!runtime.IsIntercepted(7) &&
            runtime.GetInterceptMask() == ((1 << 3) | (1 << 4)),
            "removing a mapping clears the intercept bit");
    }

    private static void SequencePressOrderAndReverseRelease(Action<bool, string> check)
    {
        var runtime = new ButtonMappingRuntime(
            new[] { Sequence(6, 0xE0, 0xE1, 0x04) });
        runtime.Process(Mi02(0x08));
        MappedInputAction[] press = runtime.DrainActions().ToArray();
        check(press.Length == 3 &&
            press[0].UsageId == 0xE0 && press[1].UsageId == 0xE1 &&
            press[2].UsageId == 0x04 &&
            press.All(action => action.IsPress),
            "key sequence presses modifiers before primary key");

        runtime.Process(Mi02(0x00));
        MappedInputAction[] release = runtime.DrainActions().ToArray();
        check(release.Length == 3 &&
            release[0].UsageId == 0x04 && release[1].UsageId == 0xE1 &&
            release[2].UsageId == 0xE0 &&
            release.All(action => !action.IsPress),
            "key sequence releases in reverse press order");
    }

    private static void DisabledButtonEmitsNothing(Action<bool, string> check)
    {
        var runtime = new ButtonMappingRuntime(new[] { Disabled(2) });
        runtime.Process(Mi01(0x02));
        runtime.Process(Mi01(0x00));
        check(runtime.DrainActions().Count == 0,
            "disabled button emits no output on press or release");
    }

    private static void SharedOutputReferenceCounting(Action<bool, string> check)
    {
        var runtime = new ButtonMappingRuntime(
            new[] { Key(6, 0x04), Key(7, 0x04) });
        runtime.Process(Mi02(0x08));
        MappedInputAction[] first = runtime.DrainActions().ToArray();
        check(first.Length == 1 && first[0].IsPress,
            "shared output presses once for first holder");

        runtime.Process(Mi02(0x0C));
        check(runtime.DrainActions().Count == 0,
            "shared output stays down for second holder");

        runtime.Process(Mi02(0x04));
        check(runtime.DrainActions().Count == 0,
            "shared output stays down while any holder remains");

        runtime.Process(Mi02(0x00));
        MappedInputAction[] last = runtime.DrainActions().ToArray();
        check(last.Length == 1 && !last[0].IsPress && last[0].UsageId == 0x04,
            "shared output releases exactly once after last holder");
    }

    private static void SharedModifierAcrossSequences(Action<bool, string> check)
    {
        var runtime = new ButtonMappingRuntime(
            new[]
            {
                Sequence(6, 0xE0, 0x04),
                Sequence(7, 0xE0, 0x05)
            });
        runtime.Process(Mi02(0x08));
        runtime.Process(Mi02(0x0C));
        MappedInputAction[] presses = runtime.DrainActions().ToArray();
        check(presses.Length == 3 &&
            presses.Count(action => action.UsageId == 0xE0 && action.IsPress) == 1,
            "shared modifier across sequences presses once");

        runtime.Process(Mi02(0x04));
        MappedInputAction[] partial = runtime.DrainActions().ToArray();
        check(partial.Length == 1 && partial[0].UsageId == 0x04 && !partial[0].IsPress,
            "releasing one sequence keeps shared modifier held");

        runtime.Process(Mi02(0x00));
        MappedInputAction[] final = runtime.DrainActions().ToArray();
        check(final.Length == 2 &&
            final[0].UsageId == 0x05 && !final[0].IsPress &&
            final[1].UsageId == 0xE0 && !final[1].IsPress,
            "shared modifier releases after last sequence");
    }

    private static void BounceWithinDebounceWindowIsIgnored(Action<bool, string> check)
    {
        var runtime = new ButtonMappingRuntime(new[] { Key(8, 0x25) });

        runtime.ApplyStates(new[] { new ButtonState(8, true) });
        MappedInputAction[] press = runtime.DrainActions().ToArray();
        check(press.Length == 1 && press[0].IsPress,
            "bounce test accepts the first press");

        runtime.ApplyStates(new[] { new ButtonState(8, false) });
        MappedInputAction[] release = runtime.DrainActions().ToArray();
        check(release.Length == 1 && !release[0].IsPress,
            "bounce test accepts the release");

        runtime.ApplyStates(new[] { new ButtonState(8, true) });
        check(runtime.DrainActions().Count == 0,
            "bounce press within the debounce window is ignored");
    }

    private static void TimeoutReleasesEverything(Action<bool, string> check)
    {
        var runtime = new ButtonMappingRuntime(
            new[] { Key(6, 0x04), Sequence(7, 0xE0, 0x05) });
        runtime.Process(Mi02(0x08));
        runtime.Process(Mi02(0x0C));
        runtime.DrainActions();

        check(!runtime.IsHeartbeatExpired(TimeSpan.FromMilliseconds(50),
                TimeSpan.FromMilliseconds(200)),
            "heartbeat within window is not expired");
        check(runtime.IsHeartbeatExpired(TimeSpan.FromMilliseconds(250),
                TimeSpan.FromMilliseconds(200)),
            "heartbeat beyond window with held keys is expired");

        MappedInputAction[] released = runtime.InvalidateSession().ToArray();
        check(released.Length == 3 &&
            released.All(action => !action.IsPress) &&
            released[0].UsageId == 0x05 &&
            released[1].UsageId == 0xE0 &&
            released[2].UsageId == 0x04,
            "timeout releases all held outputs newest first");
        check(runtime.PressedButtons.Count == 0,
            "timeout clears all pressed button state");
        check(!runtime.IsHeartbeatExpired(TimeSpan.FromMilliseconds(500),
                TimeSpan.FromMilliseconds(200)),
            "idle runtime never reports heartbeat expiry");
    }

    private static void SessionInvalidationReleasesInReverse(Action<bool, string> check)
    {
        var runtime = new ButtonMappingRuntime(
            new[] { Key(1, 0x04), Key(6, 0x05) });
        runtime.Process(Mi01(0x01));
        runtime.Process(Mi02(0x08));
        runtime.DrainActions();

        MappedInputAction[] released = runtime.InvalidateSession().ToArray();
        check(released.Length == 2 &&
            released[0].UsageId == 0x05 && released[1].UsageId == 0x04 &&
            released.All(action => !action.IsPress),
            "session invalidation releases across interfaces in reverse order");

        runtime.Process(Mi01(0x01));
        MappedInputAction[] rearm = runtime.DrainActions().ToArray();
        check(rearm.Length == 1 && rearm[0].IsPress,
            "same report after invalidation re-presses cleared buttons");
    }

    private static void SequenceMigrationWhileHeld(Action<bool, string> check)
    {
        var first = new ButtonMappingRuntime(
            new[] { Sequence(6, 0xE0, 0x04) });
        first.Process(Mi02(0x08));
        first.DrainActions();
        MappedInputAction[] migrated = first.InvalidateSession().ToArray();
        check(migrated.Length == 2 &&
            migrated[0].UsageId == 0x04 && migrated[1].UsageId == 0xE0,
            "mapping migration releases the old held sequence");

        var second = new ButtonMappingRuntime(
            new[] { Sequence(6, 0xE2, 0x05) });
        second.Process(Mi02(0x08));
        MappedInputAction[] next = second.DrainActions().ToArray();
        check(next.Length == 2 &&
            next[0].UsageId == 0xE2 && next[1].UsageId == 0x05 &&
            next.All(action => action.IsPress),
            "mapping migration presses the new sequence from clean state");
    }

    private static void VendorParserObservedLayout(Action<bool, string> check)
    {
        var parser = new VendorButtonReportParser();
        check(!parser.IsInferredLayout,
            "observed vendor bit layout is not inferred");
        check(parser.TryParse(Mi02(0x08), out IReadOnlyList<ButtonState> states) &&
            states.Count == 5 &&
            states[0] is { ButtonIndex: 7, IsDown: false } &&
            states[1] is { ButtonIndex: 6, IsDown: true } &&
            states[2] is { ButtonIndex: 8, IsDown: false } &&
            states[3] is { ButtonIndex: 9, IsDown: false } &&
            states[4] is { ButtonIndex: 10, IsDown: false },
            "observed vendor parser maps bit 3 to button 6");
        check(parser.TryParse(Mi02(0xC0), out IReadOnlyList<ButtonState> wide) &&
            wide[3] is { ButtonIndex: 9, IsDown: true } &&
            wide[4] is { ButtonIndex: 10, IsDown: true },
            "observed vendor parser maps bits 6/7 to buttons 9/10");
        check(parser.TryParse(
                new HidObservation(HidObservationTarget.Mi02, 1, 0, 0, 0,
                    new byte[] { 0x10, 0 }),
                out IReadOnlyList<ButtonState> twoByte) &&
            twoByte[2] is { ButtonIndex: 8, IsDown: true },
            "observed vendor parser accepts 2-byte on-wire report");
        check(!parser.TryParse(Mi01(0x01), out _),
            "vendor parser rejects MI_01 observations");
        check(!parser.TryParse(
                new HidObservation(HidObservationTarget.Mi02, 1, 0xC0000001, 0, 0,
                    new byte[] { 1, 0, 0 }),
                out _),
            "vendor parser rejects failed completions");
    }

    private static void VendorParserExplicitBitMap(Action<bool, string> check)
    {
        var parser = new VendorButtonReportParser(new[] { 14, 6, 10 });
        check(!parser.IsInferredLayout,
            "explicit vendor bit layout is not inferred");
        check(parser.TryParse(Mi02(0x05), out IReadOnlyList<ButtonState> states) &&
            states[0] is { ButtonIndex: 14, IsDown: true } &&
            states[1] is { ButtonIndex: 6, IsDown: false } &&
            states[2] is { ButtonIndex: 10, IsDown: true },
            "explicit vendor bit map is honored");
    }

    private static void ObservationBatchParsing(Action<bool, string> check)
    {
        byte[] buffer = new byte[8 + 2 * 64];
        BitConverter.GetBytes(2u).CopyTo(buffer, 0);
        BitConverter.GetBytes(2u).CopyTo(buffer, 8);
        BitConverter.GetBytes(7u).CopyTo(buffer, 12);
        BitConverter.GetBytes(7u).CopyTo(buffer, 16);
        BitConverter.GetBytes(0u).CopyTo(buffer, 20);
        buffer[36] = 0x11;
        buffer[37] = 0x22;
        BitConverter.GetBytes(3u).CopyTo(buffer, 72);
        BitConverter.GetBytes(1u).CopyTo(buffer, 72);
        BitConverter.GetBytes(3u).CopyTo(buffer, 80);
        buffer[100] = 0x05;

        IReadOnlyList<HidObservation> observations =
            HidObservationClient.ParseObservationBatch(buffer);
        check(observations.Count == 2 &&
            observations[0].Target == HidObservationTarget.Mi01 &&
            observations[0].Sequence == 7 &&
            observations[0].Data.Length == 7 &&
            observations[0].Data[0] == 0x11 &&
            observations[1].Target == HidObservationTarget.Mi00 &&
            observations[1].Data.Length == 3 &&
            observations[1].Data[0] == 0x05,
            "observation batch parser trims data to reported length");

        bool rejected = false;
        try
        {
            byte[] bad = new byte[8];
            BitConverter.GetBytes(129u).CopyTo(bad, 0);
            HidObservationClient.ParseObservationBatch(bad);
        }
        catch (System.IO.InvalidDataException)
        {
            rejected = true;
        }

        check(rejected, "observation batch parser rejects count above capacity");
    }

    private static void ObservationStatsParsing(Action<bool, string> check)
    {
        byte[] buffer = new byte[72];
        for (uint index = 0; index < 18; index++)
        {
            BitConverter.GetBytes(index + 1).CopyTo(buffer, (int)index * 4);
        }

        HidObservationStats stats = HidObservationClient.ParseStats(buffer);
        check(stats.BoundMi00 == 1 && stats.Mi00Reads == 4 &&
            stats.Mi02Captured == 9 && stats.Mi01FailedCompletions == 11 &&
            stats.Mi00InternalIoctls == 13 && stats.Mi02OtherIrps == 18,
            "observation stats parser maps all 18 counters in order");
    }

    private static void IoctlTraceParsing(Action<bool, string> check)
    {
        byte[] buffer = new byte[8 + 64 * 32];
        BitConverter.GetBytes(1u).CopyTo(buffer, 0);
        BitConverter.GetBytes(2u).CopyTo(buffer, 8);
        BitConverter.GetBytes(9u).CopyTo(buffer, 12);
        BitConverter.GetBytes(0x0Eu).CopyTo(buffer, 16);
        BitConverter.GetBytes(0x002A0003u).CopyTo(buffer, 20);
        BitConverter.GetBytes(0u).CopyTo(buffer, 24);
        BitConverter.GetBytes(33u).CopyTo(buffer, 28);
        BitConverter.GetBytes(0u).CopyTo(buffer, 32);
        BitConverter.GetBytes(33u).CopyTo(buffer, 36);

        IReadOnlyList<HidIoctlTraceEntry> trace =
            HidObservationClient.ParseIoctlTrace(buffer);
        check(trace.Count == 1 &&
            trace[0].Target == HidObservationTarget.Mi01 &&
            trace[0].Sequence == 9 &&
            trace[0].MajorFunction == 0x0E &&
            trace[0].IoControlCode == 0x002A0003 &&
            trace[0].OutputBufferLength == 33 &&
            trace[0].Information == 33,
            "IOCTL trace parser maps all eight entry fields");
    }

    private static void KeyboardUsageToVirtualKey(Action<bool, string> check)
    {
        check(SendInputOutputSink.TryGetVirtualKey(0x04, out ushort vkA) && vkA == 'A' &&
            SendInputOutputSink.TryGetVirtualKey(0x1E, out ushort vk1) && vk1 == '1' &&
            SendInputOutputSink.TryGetVirtualKey(0x27, out ushort vk0) && vk0 == '0' &&
            SendInputOutputSink.TryGetVirtualKey(0x28, out ushort vkEnter) && vkEnter == 0x0D &&
            SendInputOutputSink.TryGetVirtualKey(0x3A, out ushort vkF1) && vkF1 == 0x70 &&
            SendInputOutputSink.TryGetVirtualKey(0xE0, out ushort vkCtrl) && vkCtrl == 0xA2 &&
            SendInputOutputSink.TryGetVirtualKey(0xE7, out ushort vkRWin) && vkRWin == 0x5C,
            "keyboard usage table converts letters digits and modifiers");
        check(!SendInputOutputSink.TryGetVirtualKey(0x03, out _),
            "unknown keyboard usage has no virtual key");
        check(SendInputOutputSink.IsExtendedUsage(0x4F) &&
            SendInputOutputSink.IsExtendedUsage(0xE4) &&
            !SendInputOutputSink.IsExtendedUsage(0xE0) &&
            !SendInputOutputSink.IsExtendedUsage(0x04),
            "extended-key flag follows navigation and right modifiers");
    }
}
