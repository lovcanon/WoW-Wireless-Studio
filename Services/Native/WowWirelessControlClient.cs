using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace WoWWirelessStudio.Services.Native;

internal interface IWowWirelessControlTransport
{
    uint GetAbiVersion();

    void SendReadOnlyQuery(byte selector, byte subselector);

    void SendKkdSetting(byte setting, byte channel, byte value);

    byte[] GetLastUrbStatus();
}

/// <summary>
/// Serialized request/response client for the independent filter driver.
/// Writes do not themselves produce HID reports; only read-only queries do.
/// Before each query the reader is drained and the caller then accepts one
/// valid report within the response window. Callers must not issue another
/// query until the previous one has completed or timed out.
/// </summary>
public sealed class WowWirelessControlClient : IDisposable
{
    public static readonly TimeSpan DefaultResponseTimeout = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan DrainQuietWindow = TimeSpan.FromMilliseconds(200);

    private readonly IWowWirelessControlTransport _transport;
    private readonly IHidResponseSource _reader;
    private readonly TimeSpan _responseTimeout;
    private readonly TimeSpan _drainQuietWindow;
    private readonly object _gate = new();
    private bool _disposed;
    private bool _invalidated;

    internal WowWirelessControlClient(
        IWowWirelessControlTransport transport,
        IHidResponseSource reader,
        TimeSpan? responseTimeout = null,
        TimeSpan? drainQuietWindow = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _responseTimeout = responseTimeout ?? DefaultResponseTimeout;
        _drainQuietWindow = drainQuietWindow ?? DrainQuietWindow;
        if (_responseTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(responseTimeout));
        }
        if (_drainQuietWindow < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(drainQuietWindow));
        }
    }

    internal static WowWirelessControlClient CreateForTests(
        IWowWirelessControlTransport transport,
        IHidResponseSource reader,
        TimeSpan responseTimeout,
        TimeSpan drainQuietWindow)
    {
        return new WowWirelessControlClient(
            transport,
            reader,
            responseTimeout,
            drainQuietWindow);
    }

    public static bool IsTransportAvailable()
    {
        try
        {
            using WowWirelessControlSession session = WowWirelessControlSession.Open();
            return session.GetAbiVersion() == WowWirelessControlProtocol.SupportedAbiVersion;
        }
        catch
        {
            return false;
        }
    }

    public static WowWirelessControlClient Open(
        TimeSpan? responseTimeout = null,
        TimeSpan? drainQuietWindow = null)
    {
        WowWirelessControlSession? session = null;
        HidResponseReader? reader = null;
        try
        {
            session = WowWirelessControlSession.Open();
            reader = HidResponseReader.Open();
            var transport = new WowWirelessControlTransport(session);
            session = null;
            var client = new WowWirelessControlClient(
                transport,
                reader,
                responseTimeout,
                drainQuietWindow);
            reader = null;
            return client;
        }
        finally
        {
            reader?.Dispose();
            session?.Dispose();
        }
    }

    public uint AbiVersion
    {
        get
        {
            EnsureNotDisposed();
            lock (_gate)
            {
                try
                {
                    return _transport.GetAbiVersion();
                }
                catch
                {
                    _invalidated = true;
                    throw;
                }
            }
        }
    }

    public HidResponse Query(byte selector, byte subselector = 0)
    {
        EnsureNotDisposed();
        lock (_gate)
        {
            DrainUntilQuiet();
            try
            {
                return QueryCore(selector, subselector);
            }
            catch
            {
                _invalidated = true;
                throw;
            }
        }
    }

    public void ReadStatusPair(
        out byte chargeMode,
        out byte batteryStatus,
        out byte rfMode,
        out byte rfStatus,
        out bool rfOk)
    {
        EnsureNotDisposed();
        lock (_gate)
        {
            DrainUntilQuiet();
            chargeMode = 0;
            batteryStatus = 0;
            rfMode = 0;
            rfStatus = 0;
            rfOk = false;
            try
            {
                HidResponse charger = QueryCore(
                    WowWirelessControlProtocol.SelectorCharger);
                if (!WowWirelessControlProtocol.TryParseStatus(
                    WowWirelessControlProtocol.SelectorCharger,
                    charger,
                    out chargeMode,
                    out batteryStatus))
                {
                    throw new InvalidDataException(
                        "The charger response did not contain a mode/status pair.");
                }

                try
                {
                    HidResponse rf = QueryCore(WowWirelessControlProtocol.SelectorRf);
                    if (!WowWirelessControlProtocol.TryParseStatus(
                        WowWirelessControlProtocol.SelectorRf,
                        rf,
                        out rfMode,
                        out rfStatus))
                    {
                        throw new InvalidDataException(
                            "The RF response did not contain a mode/status pair.");
                    }

                    rfOk = true;
                }
                catch (TimeoutException)
                {
                    rfMode = 0;
                    rfStatus = 0;
                    _invalidated = true;
                }
            }
            catch
            {
                _invalidated = true;
                throw;
            }
        }
    }

    public void WriteSetting(byte setting, byte channel, byte value)
    {
        EnsureNotDisposed();
        lock (_gate)
        {
            try
            {
                _transport.SendKkdSetting(setting, channel, value);
                EnsureUrbSucceeded();
            }
            catch
            {
                _invalidated = true;
                throw;
            }
        }
    }

    public byte[] GetLastUrbStatus()
    {
        EnsureNotDisposed();
        lock (_gate)
        {
            return _transport.GetLastUrbStatus();
        }
    }

    public byte ReadSettingByte(byte selector, byte subselector = 0)
    {
        HidResponse response = Query(selector, subselector);
        if (!WowWirelessControlProtocol.TryParseSettingByte(
            selector, subselector, response, out byte value))
        {
            throw new InvalidDataException(
                $"The HID response for selector 0x{selector:X2} did not contain " +
                "a supported setting value.");
        }

        return value;
    }

    public void ReadStatus(
        byte selector,
        out byte mode,
        out byte status)
    {
        HidResponse response = Query(selector);
        if (!WowWirelessControlProtocol.TryParseStatus(
            selector, response, out mode, out status))
        {
            throw new InvalidDataException(
                $"The HID response for status selector 0x{selector:X2} did not " +
                "contain a mode/status pair.");
        }
    }

    public void SetDpi(uint channel, uint cpi)
    {
        byte[] frame = WowWirelessControlProtocol.BuildKkdSettingFromUi(
            WowWirelessControlProtocol.SettingDpi, channel, cpi);
        WriteSetting(
            WowWirelessControlProtocol.SettingDpi,
            frame[16],
            frame[17]);
    }

    public void SetPollingRate(uint hertz)
    {
        byte[] frame = WowWirelessControlProtocol.BuildKkdSettingFromUi(
            WowWirelessControlProtocol.SettingPollingRate, 0, hertz);
        WriteSetting(
            WowWirelessControlProtocol.SettingPollingRate,
            frame[16],
            frame[17]);
    }

    public void SetLiftDistance(uint level)
    {
        byte[] frame = WowWirelessControlProtocol.BuildKkdSettingFromUi(
            WowWirelessControlProtocol.SettingLiftDistance, 0, level);
        WriteSetting(
            WowWirelessControlProtocol.SettingLiftDistance,
            frame[16],
            frame[17]);
    }

    public void SetBrightness(uint channel, uint level)
    {
        byte[] frame = WowWirelessControlProtocol.BuildKkdSettingFromUi(
            WowWirelessControlProtocol.SettingBrightness, channel, level);
        WriteSetting(
            WowWirelessControlProtocol.SettingBrightness,
            frame[16],
            frame[17]);
    }

    public void SetPulsation(uint channel, uint level)
    {
        byte[] frame = WowWirelessControlProtocol.BuildKkdSettingFromUi(
            WowWirelessControlProtocol.SettingPulsation, channel, level);
        WriteSetting(
            WowWirelessControlProtocol.SettingPulsation,
            frame[16],
            frame[17]);
    }

    public uint ReadDpi(uint channel)
    {
        if (channel is < 1 or > 2)
        {
            throw new ArgumentOutOfRangeException(nameof(channel));
        }

        byte value = ReadSettingByte(
            WowWirelessControlProtocol.SelectorMouseResolution,
            (byte)channel);
        if (!WowWirelessControlProtocol.TryConvertDpiFromFirmware(value, out uint cpi))
        {
            throw new InvalidDataException(
                $"The receiver reported an unsupported DPI code 0x{value:X2}.");
        }

        return cpi;
    }

    public uint ReadPollingRate()
    {
        byte value = ReadSettingByte(
            WowWirelessControlProtocol.SelectorUsbPollingRate);
        if (!WowWirelessControlProtocol.TryConvertPollingFromFirmware(value, out uint hertz))
        {
            throw new InvalidDataException(
                $"The receiver reported an unsupported polling code 0x{value:X2}.");
        }

        return hertz;
    }

    private void DrainUntilQuiet()
    {
        _reader.Drain();
        var quiet = Stopwatch.StartNew();
        while (quiet.Elapsed < _drainQuietWindow)
        {
            TimeSpan remaining = _drainQuietWindow - quiet.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            if (_reader.TryReadNext(remaining, out _))
            {
                _reader.Drain();
                quiet.Restart();
            }
        }

        _reader.Drain();
    }

    private HidResponse QueryCore(byte selector, byte subselector = 0)
    {
        _transport.SendReadOnlyQuery(selector, subselector);
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < _responseTimeout)
        {
            TimeSpan remaining = _responseTimeout - stopwatch.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            if (!_reader.TryReadNext(remaining, out HidResponse response))
            {
                break;
            }

            if (!WowWirelessControlProtocol.TryParseReadOnlyResponse(
                selector, response, out _, out _))
            {
                continue;
            }

            return response;
        }

        throw new TimeoutException(
            $"The receiver returned no unambiguous HID response for selector " +
            $"0x{selector:X2} within {_responseTimeout.TotalMilliseconds:0} ms.");
    }

    private void EnsureUrbSucceeded()
    {
        byte[] raw = _transport.GetLastUrbStatus();
        if (raw.Length < WowWirelessControlProtocol.LastUrbStatusLength)
        {
            throw new InvalidDataException(
                "WowWirelessControl returned a short URB diagnostic record.");
        }

        uint finalStatus = BitConverter.ToUInt32(raw, 20);
        if (finalStatus != 0)
        {
            int win32 = (int)finalStatus;
            throw new Win32Exception(
                win32,
                $"WowWirelessControl rejected or failed the setting transfer " +
                $"(NTSTATUS 0x{finalStatus:X8}).");
        }
    }

    private void EnsureNotDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(WowWirelessControlClient));
        }
        if (_invalidated)
        {
            throw new InvalidOperationException(
                "The independent response channel is no longer synchronized. " +
                "Reopen the client before issuing another request.");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _reader.Dispose();
        (_transport as IDisposable)?.Dispose();
    }

    private sealed class WowWirelessControlTransport :
        IWowWirelessControlTransport, IDisposable
    {
        private readonly WowWirelessControlSession _session;

        public WowWirelessControlTransport(WowWirelessControlSession session)
        {
            _session = session;
        }

        public uint GetAbiVersion() => _session.GetAbiVersion();

        public void SendReadOnlyQuery(byte selector, byte subselector) =>
            _session.SendReadOnlyQuery(selector, subselector);

        public void SendKkdSetting(byte setting, byte channel, byte value) =>
            _session.SendKkdSetting(setting, channel, value);

        public byte[] GetLastUrbStatus() => _session.GetLastUrbStatus();

        public void Dispose() => _session.Dispose();
    }
}
