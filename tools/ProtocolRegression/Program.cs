using WoWWirelessStudio.Services.Native;

static class Program
{
    private static int _failures;

    static void Main()
    {
        CheckFrame("status", SteelBusProtocol.BuildStatusQuery(5, 0x40),
            "0500000000000000012209000200004000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000");
        CheckFrame("setting-model", SteelBusProtocol.BuildSettingQuery(5, SteelBusProtocol.SettingSelectorModelNumber),
            "0500000000000000012209000200001100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000");
        CheckFrame("setting-resolution", SteelBusProtocol.BuildSettingQuery(5, SteelBusProtocol.SettingSelectorMouseResolution, 2),
            "0500000000000000012209000200001302000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000");
        CheckFrame("dpi", SteelBusProtocol.BuildDpiCommand(5, 5),
            "0500000000000000010009000301000500000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000001000000");
        CheckFrame("color", SteelBusProtocol.BuildBackColorCommand(5, 0, 178, 255),
            "05000000000000000100090003030100b2ff0000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000003000000");
        CheckFrame("press", SteelBusProtocol.BuildAction(1, 7, 4, false),
            "010000000704000000000000");
        CheckFrame("release", SteelBusProtocol.BuildAction(2, 7, 4, true),
            "020000000704000001000000");
        CheckFrame("direct", SteelBusProtocol.BuildDirectDeviceEntry(5, 1, 1, 5, true, 7, 0x1234, true),
            "05000000010000000100000005000000010000003412070000000080");
        CheckFrame("clear-default", SteelBusProtocol.BuildClearDeviceEntry(5, 1, 1, 5, true),
            "05000000010000000100000005000000010000000500010000000083");
        CheckFrame("clear-custom", SteelBusProtocol.BuildClearDeviceEntry(5, 2, 0x0C, 0x44, true),
            "05000000020000000c000000440000000100000044000c0000000083");
        CheckFrame("clear-release", SteelBusProtocol.BuildClearDeviceEntry(5, 1, 1, 5, false),
            "05000000010000000100000005000000000000000500010000000084");

        CheckDpi(1600, 5);
        CheckDpi(2000, 4);
        CheckDpi(2400, 3);
        CheckDpi(3200, 1);
        Check(SteelBusProtocol.TryEncodeDpi(6400, out _) == false, "unknown DPI values are rejected");
        Check(SteelBusProtocol.TryDecodeDpi(5, out uint cpi) && cpi == 1600, "DPI value round trip");

        CheckStatus("\0\0\0\0"u8.ToArray(), false, "short frame");
        byte[] frame = new byte[SteelBusProtocol.EventBufferLength];
        frame[0] = 0x08;
        frame[1] = 0x04;
        frame[12] = 2;
        frame[13] = 8;
        Check(SteelBusProtocol.TryParseStatusFrame(frame, out byte mode, out byte status),
            "valid status frame");
        Check(mode == 2 && status == 8, "status fields");

        CheckSetting(
            "0804000005000000000000003213000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000",
            5, 4914, "captured model number");
        CheckSetting(
            "0804000005000000000000001501000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000",
            5, 277, "captured firmware version");
        CheckSetting(
            "0804000005000000000000000100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000",
            5, 1, "captured USB polling rate");
        CheckSetting(
            "0804000005000000000000000200000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000",
            5, 2, "captured resolution level");
        CheckSetting(
            "0804000005000000000000001000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000",
            5, 16, "captured mouse resolution stage 1");
        CheckSetting(
            "0804000005000000000000002000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000",
            5, 32, "captured mouse resolution stage 2");
        CheckSetting(
            "0804000005000000000000000400000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000",
            5, 4, "captured LED brightness");
        Check(SteelBusProtocol.TryParseSettingValue(new byte[79], 5, out _) == false,
            "short setting frame is rejected");
        Check(SteelBusProtocol.TryParseSettingValue(frame, 6, out _) == false,
            "setting frame for another device is rejected");
        frame[4] = 5;
        frame[0] = 0x0A;
        Check(SteelBusProtocol.TryParseSettingValue(frame, 5, out _) == false,
            "non-setting event record is rejected");

        byte[] keyFrame = new byte[SteelBusProtocol.EventBufferLength];
        keyFrame[0] = 0x02;
        keyFrame[1] = 0x04;
        keyFrame[8] = 0x09;
        keyFrame[9] = 0x10;
        keyFrame[10] = 0x09;
        keyFrame[11] = 0x06;
        Check(SteelBusProtocol.TryParseKeyEvent(keyFrame, out SteelBusKeyEvent keyEvent),
            "valid key event frame");
        Check(keyEvent.UsagePage == 9 && keyEvent.UsageId == 9 && keyEvent.IsPress,
            "key event fields");
        keyFrame[9] = 0x00;
        Check(SteelBusProtocol.TryParseKeyEvent(keyFrame, out keyEvent) && !keyEvent.IsPress,
            "key release flag");
        byte[] keyAltFrame = new byte[SteelBusProtocol.EventBufferLength];
        keyAltFrame[0] = 0x03;
        keyAltFrame[1] = 0x04;
        keyAltFrame[4] = 0x08;
        keyAltFrame[5] = 0x10;
        keyAltFrame[6] = 0x09;
        keyAltFrame[7] = 0x03;
        keyAltFrame[8] = 0x4D;
        keyAltFrame[9] = 0x2B;
        Check(SteelBusProtocol.TryParseKeyEvent(keyAltFrame, out SteelBusKeyEvent keyAlt),
            "captured wired key event frame");
        Check(keyAlt.UsagePage == 9 && keyAlt.UsageId == 8 && keyAlt.IsPress,
            "captured wired key event fields");
        keyAltFrame[5] = 0x00;
        Check(SteelBusProtocol.TryParseKeyEvent(keyAltFrame, out keyAlt) && !keyAlt.IsPress,
            "captured wired key release flag");
        byte[] keyInfoFrame = new byte[SteelBusProtocol.EventBufferLength];
        keyInfoFrame[0] = 0x09;
        keyInfoFrame[1] = 0x04;
        keyInfoFrame[8] = 0x09;
        keyInfoFrame[10] = 0x0C;
        keyInfoFrame[12] = 1;
        Check(SteelBusProtocol.TryParseKeyEvent(keyInfoFrame, out SteelBusKeyEvent keyInfo) &&
            keyInfo.UsagePage == 9 && keyInfo.UsageId == 12 && keyInfo.IsPress,
            "key info record fields");
        Check(SteelBusProtocol.TryParseKeyEvent(new byte[79], out _) == false,
            "short key frame is rejected");
        Check(SteelBusProtocol.TryParseKeyEvent(frame, out _) == false,
            "non-key event record is rejected");
        Check(SteelBusProtocol.TryMapVendorUsage(9, out int vendor6) && vendor6 == 6,
            "vendor usage 9 maps to button 6");
        Check(SteelBusProtocol.TryMapVendorUsage(8, out int vendor7) && vendor7 == 7,
            "vendor usage 8 maps to button 7");
        Check(SteelBusProtocol.TryMapVendorUsage(10, out int vendor8) && vendor8 == 8,
            "vendor usage 10 maps to button 8");
        Check(SteelBusProtocol.TryMapVendorUsage(12, out int vendor9) && vendor9 == 9,
            "vendor usage 12 maps to button 9");
        Check(SteelBusProtocol.TryMapVendorUsage(13, out int vendor10) && vendor10 == 10,
            "vendor usage 13 maps to button 10");
        Check(SteelBusProtocol.TryMapVendorUsage(1, out _) == false,
            "standard mouse usage is not a vendor button");

        CheckWowWirelessControlProtocol();
        WowWirelessControlClientTests.Run();
        ButtonMappingRuntimeTests.Run(Check);

        Console.WriteLine(_failures == 0 ? "All protocol checks passed." : $"{_failures} protocol check(s) failed.");
        Environment.ExitCode = _failures == 0 ? 0 : 1;
    }

    private static void CheckWowWirelessControlProtocol()
    {
        CheckFrame(
            "wwc-query-model",
            WowWirelessControlProtocol.BuildReadOnlyQuery(
                WowWirelessControlProtocol.SelectorModelNumber),
            "0000000000000000012209000200001100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000");
        CheckFrame(
            "wwc-query-rf",
            WowWirelessControlProtocol.BuildReadOnlyQuery(
                WowWirelessControlProtocol.SelectorRf),
            "0000000000000000012209000200004100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000");
        CheckFrame(
            "wwc-setting-dpi",
            WowWirelessControlProtocol.BuildKkdSetting(
                WowWirelessControlProtocol.SettingDpi, 1, 0x10),
            "0000000000000000012109000200000301100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000");
        CheckFrame(
            "wwc-setting-brightness",
            WowWirelessControlProtocol.BuildKkdSetting(
                WowWirelessControlProtocol.SettingBrightness, 1, 4),
            "0000000000000000012109000200000501040000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000");
        CheckFrame(
            "wwc-setting-polling",
            WowWirelessControlProtocol.BuildKkdSetting(
                WowWirelessControlProtocol.SettingPollingRate, 0, 1),
            "0000000000000000012109000200000400010000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000");
        CheckFrame(
            "wwc-setting-lift",
            WowWirelessControlProtocol.BuildKkdSetting(
                WowWirelessControlProtocol.SettingLiftDistance, 0, 3),
            "0000000000000000012109000200000b00030000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000");

        CheckWowDpi(1600, 0x10);
        CheckWowDpi(3200, 0x20);
        Check(WowWirelessControlProtocol.TryConvertDpiToFirmware(10500, out _) == false,
            "WWC unknown DPI is rejected");
        Check(WowWirelessControlProtocol.TryConvertDpiFromFirmware(0x10, out uint dpi) &&
            dpi == 1600, "WWC DPI round trip");
        Check(WowWirelessControlProtocol.TryConvertPollingToFirmware(1000, out byte polling) &&
            polling == 1, "WWC 1000 Hz writes firmware 1");
        Check(WowWirelessControlProtocol.TryConvertPollingFromFirmware(4, out uint hertz) &&
            hertz == 125, "WWC polling firmware 4 reads back as 125 Hz");
        Check(WowWirelessControlProtocol.TryConvertLiftToFirmware(3, out byte lift) &&
            lift == 3, "WWC lift value mapping");
        CheckFrame(
            "wwc-ui-dpi",
            WowWirelessControlProtocol.BuildKkdSettingFromUi(
                WowWirelessControlProtocol.SettingDpi, 2, 3200),
            "0000000000000000012109000200000302200000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000");
        CheckFrame(
            "wwc-ui-polling",
            WowWirelessControlProtocol.BuildKkdSettingFromUi(
                WowWirelessControlProtocol.SettingPollingRate, 0, 1000),
            "0000000000000000012109000200000400010000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000020000000");

        byte[] chargerReport = new byte[33];
        chargerReport[0] = 0;
        chargerReport[1] = 2;
        chargerReport[2] = 4;
        Check(
            WowWirelessControlProtocol.TryParseStatus(
                WowWirelessControlProtocol.SelectorCharger,
                new HidResponse(chargerReport),
                out byte chargeMode,
                out byte batteryStatus) &&
            chargeMode == 2 && batteryStatus == 4,
            "WWC charger report mode/status");

        byte[] rfReport = new byte[33];
        rfReport[0] = 0;
        rfReport[1] = 4;
        rfReport[2] = 1;
        Check(
            WowWirelessControlProtocol.TryParseStatus(
                WowWirelessControlProtocol.SelectorRf,
                new HidResponse(rfReport),
                out byte rfMode,
                out byte rfStatus) &&
            rfMode == 4 && rfStatus == 1,
            "WWC RF report mode/status");

        Check(
            !WowWirelessControlProtocol.TryParseStatus(
                WowWirelessControlProtocol.SelectorModelNumber,
                new HidResponse(rfReport),
                out _,
                out _),
            "WWC non-status selector is rejected by status parser");

        byte[] settingReport = new byte[33];
        settingReport[0] = 0;
        settingReport[1] = 0x10;
        Check(
            WowWirelessControlProtocol.TryParseSettingByte(
                WowWirelessControlProtocol.SelectorMouseResolution,
                1,
                new HidResponse(settingReport),
                out byte dpiByte) &&
            dpiByte == 0x10,
            "WWC resolution byte parser");

        Check(
            WowWirelessControlProtocol.TryConvertPollingToFirmware(500, out byte poll500) &&
            poll500 == 2 &&
            WowWirelessControlProtocol.TryConvertPollingFromFirmware(2, out uint pollReadback) &&
            pollReadback == 500,
            "WWC polling code round trip");

        Check(
            !WowWirelessControlProtocol.TryConvertDpiFromFirmware(0, out _),
            "WWC zero DPI code is rejected");
    }

    private static void CheckWowDpi(uint cpi, byte expected)
    {
        Check(WowWirelessControlProtocol.TryConvertDpiToFirmware(cpi, out byte actual) &&
            actual == expected, $"WWC DPI {cpi} -> 0x{expected:X2}");
    }

    private static void CheckDpi(uint cpi, byte expected)
    {
        bool ok = SteelBusProtocol.TryEncodeDpi(cpi, out byte encoded);
        Check(ok && encoded == expected, $"DPI {cpi} -> {expected}");
        bool roundTrip = SteelBusProtocol.TryDecodeDpi(expected, out uint decoded);
        Check(roundTrip && decoded == cpi, $"DPI {expected} -> {cpi}");
    }

    private static void CheckStatus(byte[] frame, bool expected, string name)
    {
        bool actual = SteelBusProtocol.TryParseStatusFrame(frame, out _, out _);
        Check(actual == expected, name);
    }

    private static void CheckSetting(string hex, uint deviceId, uint expected, string name)
    {
        byte[] frame = Convert.FromHexString(hex);
        bool parsed = SteelBusProtocol.TryParseSettingValue(frame, deviceId, out uint actual);
        Check(parsed && actual == expected, $"{name} ({actual})");
    }

    private static void CheckFrame(string name, byte[] actual, string expected)
    {
        string actualHex = Convert.ToHexString(actual);
        Check(string.Equals(actualHex, expected, StringComparison.OrdinalIgnoreCase),
            $"{name} frame ({actualHex})");
    }

    private static void Check(bool condition, string name)
    {
        if (condition)
        {
            Console.WriteLine($"PASS {name}");
            return;
        }

        _failures++;
        Console.WriteLine($"FAIL {name}");
    }
}
