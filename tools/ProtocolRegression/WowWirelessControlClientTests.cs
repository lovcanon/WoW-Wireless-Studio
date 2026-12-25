using System;
using System.Collections.Generic;
using System.IO;
using WoWWirelessStudio.Services.Native;

internal static class WowWirelessControlClientTests
{
    public static void Run()
    {
        QueryDrainsStaleAndReturnsNextResponse();
        QueryRetriesUntilMatchingResponse();
        QueryTimesOutWithoutResponse();
        StatusPairReturnsBothFrames();
        StatusPairKeepsChargerWhenRfTimesOut();
        StatusPairChargerTimeoutThrows();
        WriteSendsExactFrameAndChecksUrbStatus();
        WritePropagatesFailedUrbStatus();
        CallsAreSerialized();
    }

    private static void QueryDrainsStaleAndReturnsNextResponse()
    {
        var transport = new FakeTransport();
        var reader = new FakeReader();
        reader.Enqueue(Payload(0x99, 0));
        using var client = WowWirelessControlClient.CreateForTests(
            transport,
            reader,
            TimeSpan.FromMilliseconds(80),
            TimeSpan.FromMilliseconds(0));
        transport.OnQuery = (selector, subselector) =>
            reader.Enqueue(Payload(0x2A, 0));

        HidResponse response = client.Query(0x14);

        Check(transport.QueryCount == 1, "client query sends one IOCTL");
        Check(response.Value == 0x2A, "client query returns fresh response");
        Check(transport.Selector == 0x14, "client query preserves selector");
    }

    private static void QueryRetriesUntilMatchingResponse()
    {
        var transport = new FakeTransport();
        var reader = new FakeReader();
        using var client = WowWirelessControlClient.CreateForTests(
            transport,
            reader,
            TimeSpan.FromMilliseconds(80),
            TimeSpan.FromMilliseconds(0));
        transport.OnQuery = (selector, subselector) =>
        {
            reader.Enqueue(new byte[] { 1, 2, 3 });
            reader.Enqueue(Payload(0x21, 0));
            reader.Enqueue(Payload(0x22, 0));
        };

        HidResponse response = client.Query(0x10);

        Check(response.Value == 0x21, "client skips malformed HID reports");
    }

    private static void QueryTimesOutWithoutResponse()
    {
        var transport = new FakeTransport();
        var reader = new FakeReader();
        using var client = WowWirelessControlClient.CreateForTests(
            transport,
            reader,
            TimeSpan.FromMilliseconds(20),
            TimeSpan.FromMilliseconds(0));

        bool timedOut = false;
        bool invalidated = false;
        try
        {
            client.Query(0x11);
        }
        catch (TimeoutException)
        {
            timedOut = true;
        }

        Check(timedOut, "client times out when no HID report arrives");
        Check(transport.QueryCount == 1, "client does not retry a timed-out query");
        try
        {
            client.Query(0x11);
        }
        catch (InvalidOperationException)
        {
            invalidated = true;
        }

        Check(invalidated, "client requires reopen after a timed-out query");
    }

    private static void StatusPairReturnsBothFrames()
    {
        var transport = new FakeTransport();
        var reader = new FakeReader();
        using var client = WowWirelessControlClient.CreateForTests(
            transport,
            reader,
            TimeSpan.FromMilliseconds(50),
            TimeSpan.FromMilliseconds(0));
        transport.OnQuery = (selector, subselector) =>
            reader.Enqueue(selector == WowWirelessControlProtocol.SelectorCharger
                ? Payload(2, 4)
                : Payload(4, 1));

        client.ReadStatusPair(
            out byte chargeMode,
            out byte batteryStatus,
            out byte rfMode,
            out byte rfStatus,
            out bool rfOk);

        Check(chargeMode == 2 && batteryStatus == 4, "status pair charger mode/status");
        Check(rfOk && rfMode == 4 && rfStatus == 1, "status pair RF mode/status");

        client.ReadStatusPair(out _, out _, out _, out _, out bool secondRfOk);
        Check(secondRfOk && transport.QueryCount == 4,
            "status pair keeps the channel usable when both frames arrive");
    }

    private static void StatusPairKeepsChargerWhenRfTimesOut()
    {
        var transport = new FakeTransport();
        var reader = new FakeReader();
        using var client = WowWirelessControlClient.CreateForTests(
            transport,
            reader,
            TimeSpan.FromMilliseconds(20),
            TimeSpan.FromMilliseconds(0));
        transport.OnQuery = (selector, subselector) =>
        {
            if (selector == WowWirelessControlProtocol.SelectorCharger)
            {
                reader.Enqueue(Payload(2, 4));
            }
        };

        client.ReadStatusPair(
            out byte chargeMode,
            out byte batteryStatus,
            out byte rfMode,
            out byte rfStatus,
            out bool rfOk);

        Check(chargeMode == 2 && batteryStatus == 4,
            "status pair keeps charger data when RF times out");
        Check(!rfOk && rfMode == 0 && rfStatus == 0,
            "status pair reports the missing RF frame");
        Check(transport.QueryCount == 2, "status pair queries charger then RF");

        bool invalidated = false;
        try
        {
            client.ReadStatusPair(out _, out _, out _, out _, out _);
        }
        catch (InvalidOperationException)
        {
            invalidated = true;
        }

        Check(invalidated, "status pair requires reopen after an RF timeout");
    }

    private static void StatusPairChargerTimeoutThrows()
    {
        var transport = new FakeTransport();
        var reader = new FakeReader();
        using var client = WowWirelessControlClient.CreateForTests(
            transport,
            reader,
            TimeSpan.FromMilliseconds(20),
            TimeSpan.FromMilliseconds(0));

        bool timedOut = false;
        try
        {
            client.ReadStatusPair(out _, out _, out _, out _, out _);
        }
        catch (TimeoutException)
        {
            timedOut = true;
        }

        Check(timedOut, "status pair times out when no charger frame arrives");
        Check(transport.QueryCount == 1,
            "status pair does not query RF after a charger timeout");
    }

    private static void WriteSendsExactFrameAndChecksUrbStatus()
    {
        var transport = new FakeTransport();
        var reader = new FakeReader();
        using var client = WowWirelessControlClient.CreateForTests(
            transport,
            reader,
            TimeSpan.FromMilliseconds(50),
            TimeSpan.FromMilliseconds(0));

        client.SetDpi(2, 3200);

        Check(transport.Setting == 0x03, "client DPI setting selector");
        Check(transport.Channel == 2, "client DPI setting channel");
        Check(transport.Value == 0x20, "client DPI setting firmware value");
        Check(transport.UrbReads == 1, "client reads URB status after write");
    }

    private static void WritePropagatesFailedUrbStatus()
    {
        var transport = new FakeTransport
        {
            FinalStatus = 0xC0000001
        };
        var reader = new FakeReader();
        using var client = WowWirelessControlClient.CreateForTests(
            transport,
            reader,
            TimeSpan.FromMilliseconds(50),
            TimeSpan.FromMilliseconds(0));

        bool failed = false;
        try
        {
            client.SetBrightness(1, 4);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            failed = true;
        }

        Check(failed, "client surfaces failed URB status");
    }

    private static void CallsAreSerialized()
    {
        int active = 0;
        int overlap = 0;
        var transport = new FakeTransport();
        var reader = new FakeReader();
        using var client = WowWirelessControlClient.CreateForTests(
            transport,
            reader,
            TimeSpan.FromMilliseconds(50),
            TimeSpan.FromMilliseconds(0));
        transport.OnSetting = () =>
        {
            if (Interlocked.Increment(ref active) > 1)
            {
                Interlocked.Increment(ref overlap);
            }

            Thread.Sleep(5);
            Interlocked.Decrement(ref active);
        };

        var tasks = new List<System.Threading.Tasks.Task>();
        for (int index = 0; index < 8; index++)
        {
            tasks.Add(System.Threading.Tasks.Task.Run(() => client.SetDpi(1, 1600)));
        }

        System.Threading.Tasks.Task.WaitAll(tasks.ToArray());
        Check(overlap == 0, "client serializes concurrent write calls");
    }

    private static byte[] Payload(byte first, byte second)
    {
        byte[] report = new byte[33];
        report[0] = 0;
        report[1] = first;
        report[2] = second;
        return report;
    }

    private static void Check(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidOperationException("FAIL " + name);
        }
    }

    private sealed class FakeReader : IHidResponseSource
    {
        private readonly Queue<HidResponse> _responses = new();

        public void Enqueue(byte[] report) => _responses.Enqueue(new HidResponse(report));

        public void Drain() => _responses.Clear();

        public bool TryReadNext(TimeSpan timeout, out HidResponse response)
        {
            if (_responses.Count > 0)
            {
                response = _responses.Dequeue();
                return true;
            }

            response = default;
            return false;
        }

        public void Dispose()
        {
        }
    }

    private sealed class FakeTransport : IWowWirelessControlTransport
    {
        public byte Selector { get; private set; }
        public byte Setting { get; private set; }
        public byte Channel { get; private set; }
        public byte Value { get; private set; }
        public int QueryCount { get; private set; }
        public int UrbReads { get; private set; }
        public uint FinalStatus { get; set; }
        public Action<byte, byte>? OnQuery { get; set; }
        public Action? OnSetting { get; set; }

        public uint GetAbiVersion() => 8;

        public void SendReadOnlyQuery(byte selector, byte subselector)
        {
            QueryCount++;
            Selector = selector;
            OnQuery?.Invoke(selector, subselector);
        }

        public void SendKkdSetting(byte setting, byte channel, byte value)
        {
            Setting = setting;
            Channel = channel;
            Value = value;
            OnSetting?.Invoke();
        }

        public byte[] GetLastUrbStatus()
        {
            UrbReads++;
            byte[] record = new byte[24];
            BitConverter.GetBytes(FinalStatus).CopyTo(record, 20);
            return record;
        }
    }
}
