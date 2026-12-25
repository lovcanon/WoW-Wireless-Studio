using System;
using System.Collections.Generic;
using System.Linq;
using WoWWirelessStudio.Models;
using WoWWirelessStudio.Services.Native;

internal static class LowLevelMappingTests
{
    private const uint WmMouseMove = 0x0200;
    private const uint WmLButtonDown = 0x0201;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmRButtonDown = 0x0204;
    private const uint WmRButtonUp = 0x0205;
    private const uint WmMButtonDown = 0x0207;
    private const uint WmMButtonUp = 0x0208;
    private const uint WmXButtonDown = 0x020B;
    private const uint WmXButtonUp = 0x020C;
    private const uint LlmhfInjected = 0x00000001;
    private const uint LlmhfLowerIntegrityInjected = 0x00000002;

    public static void Run(Action<bool, string> check)
    {
        MessageTranslation(check);
        XButtonHighWord(check);
        NonButtonMessages(check);
        InjectedFlags(check);
        OwnInjectionMagic(check);
        SuppressionMatchesRuntime(check);
        InjectedEventsNeverSuppressed(check);
        VendorReportParsing(check);
    }

    private static void MessageTranslation(Action<bool, string> check)
    {
        (uint Message, int Button, bool Down)[] cases =
        {
            (WmLButtonDown, 1, true),
            (WmLButtonUp, 1, false),
            (WmRButtonDown, 2, true),
            (WmRButtonUp, 2, false),
            (WmMButtonDown, 3, true),
            (WmMButtonUp, 3, false)
        };

        foreach ((uint message, int button, bool down) in cases)
        {
            bool ok = LowLevelMouseHook.TryTranslate(message, 0, out ButtonState state);
            check(ok && state.ButtonIndex == button && state.IsDown == down,
                $"hook 0x{message:X4} -> button {button} {(down ? "down" : "up")}");
        }
    }

    private static void XButtonHighWord(Action<bool, string> check)
    {
        check(LowLevelMouseHook.TryTranslate(WmXButtonDown, 1, out ButtonState backDown) &&
            backDown == new ButtonState(4, true),
            "hook XBUTTONDOWN high word 1 -> button 4 down");
        check(LowLevelMouseHook.TryTranslate(WmXButtonUp, 1, out ButtonState backUp) &&
            backUp == new ButtonState(4, false),
            "hook XBUTTONUP high word 1 -> button 4 up");
        check(LowLevelMouseHook.TryTranslate(WmXButtonDown, 2, out ButtonState fwdDown) &&
            fwdDown == new ButtonState(5, true),
            "hook XBUTTONDOWN high word 2 -> button 5 down");
        check(LowLevelMouseHook.TryTranslate(WmXButtonUp, 2, out ButtonState fwdUp) &&
            fwdUp == new ButtonState(5, false),
            "hook XBUTTONUP high word 2 -> button 5 up");
        check(!LowLevelMouseHook.TryTranslate(WmXButtonDown, 0, out _),
            "hook XBUTTONDOWN with zero high word is ignored");
        check(!LowLevelMouseHook.TryTranslate(WmXButtonDown, 3, out _),
            "hook XBUTTONDOWN with unknown high word is ignored");
    }

    private static void NonButtonMessages(Action<bool, string> check)
    {
        check(!LowLevelMouseHook.TryTranslate(WmMouseMove, 0, out _),
            "hook WM_MOUSEMOVE produces no button state");
        check(!LowLevelMouseHook.TryTranslate(0x020A, 0x0078, out _),
            "hook WM_MOUSEWHEEL produces no button state");
    }

    private static void InjectedFlags(Action<bool, string> check)
    {
        check(!LowLevelMouseHook.IsInjected(0), "physical event is not injected");
        check(LowLevelMouseHook.IsInjected(LlmhfInjected),
            "LLMHF_INJECTED flag detected");
        check(LowLevelMouseHook.IsInjected(LlmhfLowerIntegrityInjected),
            "LLMHF_LOWER_IL_INJECTED flag detected");
        check(LowLevelMouseHook.IsInjected(
            LlmhfInjected | LlmhfLowerIntegrityInjected),
            "combined injected flags detected");
    }

    private static void OwnInjectionMagic(Action<bool, string> check)
    {
        check(LowLevelMouseHook.IsOwnInjection(
            LlmhfInjected,
            LowLevelMouseHook.InjectionExtraInfoMagic),
            "own injection magic recognized");
        check(!LowLevelMouseHook.IsOwnInjection(0, LowLevelMouseHook.InjectionExtraInfoMagic),
            "magic without injected flag is not own injection");
        check(!LowLevelMouseHook.IsOwnInjection(LlmhfInjected, 0),
            "injected event without magic is foreign injection");
    }

    private static void SuppressionMatchesRuntime(Action<bool, string> check)
    {
        var runtime = new ButtonMappingRuntime(new[]
        {
            new ButtonMapping(2, "Button 2", 7, 0x04, true),
            new ButtonMapping(3, "Button 3", 0, 0, false),
            new ButtonMapping(4, "Button 4", 1, 4, true),
            new ButtonMapping(5, "Button 5", 7, 0xE2, true, new uint[] { 0xE2, 0x04 })
        });

        (uint Message, uint HighWord, int Button)[] events =
        {
            (WmLButtonDown, 0, 1),
            (WmRButtonDown, 0, 2),
            (WmMButtonUp, 0, 3),
            (WmXButtonDown, 1, 4),
            (WmXButtonUp, 2, 5)
        };

        foreach ((uint message, uint highWord, int button) in events)
        {
            bool suppressed = LowLevelMouseHook.ShouldSuppressButton(
                message,
                highWord,
                0,
                index => !runtime.IsPassthrough(index));
            check(suppressed == !runtime.IsPassthrough(button),
                $"hook suppression for button {button} matches runtime passthrough");
        }

        check(!LowLevelMouseHook.ShouldSuppressButton(
            WmMouseMove, 0, 0, _ => true),
            "hook never suppresses non-button messages");
    }

    private static void InjectedEventsNeverSuppressed(Action<bool, string> check)
    {
        check(!LowLevelMouseHook.ShouldSuppressButton(
            WmLButtonDown, 0, LlmhfInjected, _ => true),
            "injected left button always passes through");
        check(!LowLevelMouseHook.ShouldSuppressButton(
            WmXButtonDown, 2, LlmhfLowerIntegrityInjected, _ => true),
            "lower-integrity injected XBUTTON always passes through");
        check(!LowLevelMouseHook.ShouldSuppressButton(
            WmRButtonUp,
            0,
            LlmhfInjected,
            _ => throw new InvalidOperationException("must not be queried")),
            "injected events skip the suppression query entirely");
    }

    private static void VendorReportParsing(Action<bool, string> check)
    {
        var parser = new VendorButtonReportParser();
        byte[] bitmapDown = { 0x04 | 0x08 | 0x10 | 0x40 | 0x80, 0 };
        check(parser.TryParse(
            new HidObservation(HidObservationTarget.Mi02, 1, 0, 0, 0, bitmapDown),
            out IReadOnlyList<ButtonState> down) &&
            down.SequenceEqual(new[]
            {
                new ButtonState(7, true),
                new ButtonState(6, true),
                new ButtonState(8, true),
                new ButtonState(9, true),
                new ButtonState(10, true)
            }),
            "MI_02 stripped report all-down bitmap parses to buttons 6..10");

        byte[] bitmapMixed = { 0x08 | 0x40, 0 };
        check(parser.TryParse(
            new HidObservation(HidObservationTarget.Mi02, 2, 0, 0, 0, bitmapMixed),
            out IReadOnlyList<ButtonState> mixed) &&
            mixed.Single(state => state.ButtonIndex == 6).IsDown &&
            mixed.Single(state => state.ButtonIndex == 9).IsDown &&
            !mixed.Single(state => state.ButtonIndex == 7).IsDown &&
            !mixed.Single(state => state.ButtonIndex == 8).IsDown &&
            !mixed.Single(state => state.ButtonIndex == 10).IsDown,
            "MI_02 mixed bitmap maps bit3->6 and bit6->9 only");

        var runtime = new ButtonMappingRuntime(
            Enumerable.Range(6, 5).Select(index =>
                new ButtonMapping(index, $"Button {index}", 7, (uint)(0x1D + index), true)));
        foreach (int button in Enumerable.Range(6, 5))
        {
            check(!runtime.IsPassthrough(button),
                $"vendor button {button} default digit mapping is not passthrough");
        }
    }
}
