using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using WoWWirelessStudio.Models;
using WoWWirelessStudio.Services.Native;

namespace WoWWirelessStudio.Services;

public sealed class SteelSeriesDeviceService : IDisposable
{
    private const string ComClassId = @"BSteelLink.BusDriver\CLSID";

    private static readonly string DriversPath = ResolveDriversPath();

    // The WoW mouse keeps one mapping table per profile layer. Layers beyond
    // the active one still fire after the user switches profiles, so resets
    // have to sweep all of them.
    private static readonly uint[] MappingLayers = { 0, 1, 2 };
    private const int FirstButtonIndex = 1;
    private const int LastButtonIndex = 14;

    private BSteelLinkLib.BusDriver? _driver;
    private SteelBusSession? _nativeSession;
    private WowWirelessControlClient? _independentClient;
    private ButtonMappingSession? _mappingSession;
    private IntPtr _nativeEvent;
    private uint _nativeKeyDeviceId;
    private bool _disposed;
    private uint? _comListenModeDeviceId;
    private string? _lastError;
    private DateTime _lastReconnectAttempt = DateTime.MinValue;
    private DateTime _nativeRetryAfter = DateTime.MinValue;
    private int? _stablePercent;
    private int? _pendingPercent;
    private int _pendingCount;
    private DeviceSnapshot? _lastSnapshot;
    private int _failedPollCount;
    public string? LastError => _lastError;
    public bool IsNativeTransport => _nativeSession != null;
    public bool IsIndependentTransport => _independentClient != null;
    public bool HasLiveMappingTransport => _independentClient != null || _nativeSession != null;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetDllDirectory(string? lpPathName);

    public SteelSeriesDeviceService()
    {
        if (!string.IsNullOrEmpty(DriversPath))
        {
            SetDllDirectory(DriversPath);
        }

        if (!TryConnectIndependent())
        {
            if (!TryConnectNative())
            {
                TryConnect();
            }
        }
    }

    private bool TryConnectIndependent()
    {
        if (_independentClient != null)
        {
            return true;
        }

        try
        {
            _independentClient = WowWirelessControlClient.Open(
                responseTimeout: TimeSpan.FromMilliseconds(250),
                drainQuietWindow: TimeSpan.FromMilliseconds(20));
            _stablePercent = null;
            _pendingPercent = null;
            _pendingCount = 0;
            _lastError = "Independent WowWirelessControl connected";
            return true;
        }
        catch (Exception ex)
        {
            _independentClient?.Dispose();
            _independentClient = null;
            _lastError =
                $"Independent WowWirelessControl connect failed: " +
                $"{ex.GetType().Name} - {ex.Message}";
            return false;
        }
    }

    private bool TryConnectNative()
    {
        if (_nativeSession != null)
        {
            return true;
        }

        if (DateTime.UtcNow < _nativeRetryAfter)
        {
            return false;
        }

        SteelBusSession? session = null;
        try
        {
            _nativeEvent = CreateEventW(IntPtr.Zero, true, false, null);
            if (_nativeEvent == IntPtr.Zero)
            {
                return false;
            }

            session = SteelBusSession.OpenFirst();
            session.RegisterEvent(_nativeEvent);
            session.SetWaitEvent(_nativeEvent);
            uint keyDeviceId = session.EnumerateDeviceId();
            if (keyDeviceId != 0)
            {
                session.SetMeasureMode(keyDeviceId, true);
                _nativeKeyDeviceId = keyDeviceId;
            }
            _nativeSession = session;
            session = null;
            ReleaseDriver();
            _failedPollCount = 0;
            _stablePercent = null;
            _pendingPercent = null;
            _pendingCount = 0;
            _nativeRetryAfter = DateTime.MinValue;
            _lastError = "Native SteelBus connected";
            return true;
        }
        catch (Exception ex)
        {
            session?.Dispose();
            ReleaseNative();
            _nativeRetryAfter = DateTime.UtcNow.AddSeconds(15);
            _lastError = $"Native SteelBus connect failed: {ex.GetType().Name} - {ex.Message}";
            return false;
        }
    }

    // The SteelSeries Engine installer registers the BSteelLink COM class with an
    // absolute InprocServer32 path, so the installation directory can be read
    // instead of hard-coding a drive letter. Falls back to the default install
    // locations of the 32/64-bit installers, and to the factory driver set
    // bundled with the portable package under drivers\SteelSeriesDrivers.
    private static string ResolveDriversPath()
    {
        foreach (var root in new[]
                 {
                     Registry.ClassesRoot,
                     Registry.LocalMachine,
                     Registry.CurrentUser
                 })
        {
            var path = ReadRegisteredDriversPath(root);
            if (path != null)
            {
                return path;
            }
        }

        var exeDirectory = Path.GetDirectoryName(Environment.ProcessPath);
        if (!string.IsNullOrEmpty(exeDirectory))
        {
            var bundled = Path.Combine(exeDirectory, "drivers", "SteelSeriesDrivers");
            if (File.Exists(Path.Combine(bundled, "BSteelLink.dll")))
            {
                return bundled;
            }
        }

        foreach (var basePath in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
                 })
        {
            if (string.IsNullOrEmpty(basePath))
            {
                continue;
            }

            var candidate = Path.Combine(basePath, "SteelSeries", "SteelSeries Engine", "SteelSeriesDrivers");
            if (File.Exists(Path.Combine(candidate, "BSteelLink.dll")))
            {
                return candidate;
            }
        }

        return string.Empty;
    }

    private static string? ReadRegisteredDriversPath(RegistryKey root)
    {
        try
        {
            using var classKey = root.OpenSubKey(ComClassId);
            if (classKey?.GetValue(null) is not string clsid || string.IsNullOrWhiteSpace(clsid))
            {
                return null;
            }

            using var inprocKey = root.OpenSubKey($@"CLSID\{clsid}\InprocServer32");
            if (inprocKey?.GetValue(null) is not string server || string.IsNullOrWhiteSpace(server))
            {
                return null;
            }

            var directory = Path.GetDirectoryName(Environment.ExpandEnvironmentVariables(server.Trim('"')));
            return directory != null && File.Exists(Path.Combine(directory, "BSteelLink.dll"))
                ? directory
                : null;
        }
        catch
        {
            return null;
        }
    }

    private bool TryConnect()
    {
        ReleaseDriver();
        ReleaseNative();

        try
        {
            var driver = new BSteelLinkLib.BusDriver();
            driver.Open();
            _driver = driver;
            _failedPollCount = 0;
            _stablePercent = null;
            _pendingPercent = null;
            _pendingCount = 0;
            _lastError = "COM connected";
            return true;
        }
        catch (Exception ex)
        {
            _driver = null;
            _lastError = $"COM connect failed: {ex.GetType().Name} - {ex.Message}";
            return false;
        }
    }

    public bool Reconnect()
    {
        ReleaseIndependent();
        ReleaseNative();
        ReleaseDriver();
        _lastReconnectAttempt = DateTime.UtcNow;
        _nativeRetryAfter = DateTime.MinValue;
        return TryConnectIndependent() || TryConnectNative() || TryConnect();
    }

    public DeviceSnapshot GetSnapshot()
    {
        if (_independentClient != null)
        {
            return ReadIndependentSnapshot();
        }

        if (_nativeSession != null)
        {
            return ReadNativeSnapshot();
        }

        if (_driver == null)
        {
            if (TryConnectIndependent())
            {
                return ReadIndependentSnapshot();
            }

            if (TryConnectNative())
            {
                return ReadNativeSnapshot();
            }

            if (DateTime.UtcNow - _lastReconnectAttempt < TimeSpan.FromSeconds(3) || !TryConnect())
            {
                _failedPollCount++;
                return KeepOrDisconnected("SteelSeries driver is not connected.");
            }
        }

        var driver = _driver;
        if (driver == null)
        {
            return TryConnectNative()
                ? ReadNativeSnapshot()
                : KeepOrDisconnected("SteelSeries driver is not connected.");
        }

        try
        {
            return ReadSnapshot(driver);
        }
        catch (COMException ex)
        {
            _lastError = $"COM read failed: 0x{ex.HResult:X8} {ex.Message}";
            _failedPollCount++;

            // BSteelLink is an in-process COM bridge over a single HID link. A
            // probe overlapping an active poll can briefly return E_FAIL. Re-open
            // the bridge once and retry before surfacing a disconnected state.
            if (DateTime.UtcNow - _lastReconnectAttempt >= TimeSpan.FromSeconds(2) &&
                TryReconnect())
            {
                try
                {
                    if (_driver != null)
                    {
                        return ReadSnapshot(_driver);
                    }
                }
                catch (COMException retryEx)
                {
                    _lastError = $"COM retry failed: 0x{retryEx.HResult:X8} {retryEx.Message}";
                }
            }

            return KeepOrDisconnected(_lastError);
        }
    }

    private DeviceSnapshot ReadIndependentSnapshot()
    {
        WowWirelessControlClient client = _independentClient!;
        try
        {
            client.ReadStatusPair(
                out byte chargeMode,
                out byte batteryStatus,
                out byte rfMode,
                out byte rfStatus,
                out bool rfOk);
            _failedPollCount = 0;
            var usbMode = DetectUsbMode();
            var snapshot = CreateSnapshot(
                0,
                chargeMode,
                batteryStatus,
                rfMode,
                rfStatus,
                usbMode,
                statusAvailable: true,
                diagnostic: rfOk
                    ? "Independent WowWirelessControl"
                    : "Independent WowWirelessControl RF frame unavailable.");
            _lastSnapshot = snapshot;
            _lastError = "Independent WowWirelessControl";
            if (!rfOk)
            {
                RecycleIndependentClient(client);
                TryConnectIndependent();
            }
            return snapshot;
        }
        catch (Exception ex)
        {
            _lastError =
                $"Independent WowWirelessControl read failed: " +
                $"{ex.GetType().Name} - {ex.Message}";
            _failedPollCount++;
            RecycleIndependentClient(client);
            return KeepOrDisconnected(_lastError);
        }
    }

    private void RecycleIndependentClient(WowWirelessControlClient? client)
    {
        if (client == null)
        {
            return;
        }

        try
        {
            client.Dispose();
        }
        catch
        {
        }

        if (ReferenceEquals(_independentClient, client))
        {
            _independentClient = null;
        }
    }

    private DeviceSnapshot ReadNativeSnapshot()
    {
        SteelBusSession session = _nativeSession!;
        try
        {
            uint deviceId = session.EnumerateDeviceId();
            if (deviceId == 0)
            {
                return KeepOrDisconnected("No devices found. Check the USB cable or the wireless receiver.", resetCache: true);
            }

            if (deviceId != _nativeKeyDeviceId)
            {
                session.SetMeasureMode(deviceId, true);
                _nativeKeyDeviceId = deviceId;
            }

            bool chargerOk = session.TryWaitForStatus(
                deviceId,
                SteelBusProtocol.StatusSelectorCharger,
                TimeSpan.FromMilliseconds(1200),
                out byte chargeMode,
                out byte batteryStatus);
            bool rfOk = session.TryWaitForStatus(
                deviceId,
                SteelBusProtocol.StatusSelectorRf,
                TimeSpan.FromMilliseconds(1200),
                out byte rfMode,
                out byte rfStatus);

            if (!chargerOk && !rfOk)
            {
                _failedPollCount++;
                if (_failedPollCount > 8)
                {
                    _nativeRetryAfter = DateTime.UtcNow.AddSeconds(15);
                    ReleaseNative();

                    return KeepOrDisconnected("Native SteelBus status query returned no frame.");
                }

                return KeepOrDisconnected("Native SteelBus status query returned no frame.");
            }

            _failedPollCount = 0;
            var usbMode = DetectUsbMode();
            if (!chargerOk && _lastSnapshot is { IsDevicePresent: true, StatusAvailable: true } previous)
            {
                return previous with
                {
                    DeviceId = deviceId,
                    RawRfMode = rfMode,
                    RawRfStatus = rfStatus,
                    RfStatus = DescribeRf(rfMode, rfStatus),
                    Connection = DescribeConnection(previous.RawChargeMode, rfMode, usbMode),
                    Diagnostic = "Native RF frame received; charger frame unavailable.",
                    UsbMode = usbMode
                };
            }

            var snapshot = CreateSnapshot(
                deviceId, chargeMode, batteryStatus, rfMode, rfStatus, usbMode,
                statusAvailable: chargerOk,
                diagnostic: chargerOk ? "Native SteelBus" : "Native SteelBus charger frame unavailable.");
            if (chargerOk)
            {
                _lastSnapshot = snapshot;
            }
            return snapshot;
        }
        catch (Exception ex)
        {
            _lastError = $"Native SteelBus read failed: {ex.GetType().Name} - {ex.Message}";
            _failedPollCount++;
            if (_failedPollCount > 2)
            {
                _nativeRetryAfter = DateTime.UtcNow.AddSeconds(15);
                ReleaseNative();
            }

            return KeepOrDisconnected(_lastError);
        }
    }

    private DeviceSnapshot ReadSnapshot(BSteelLinkLib.BusDriver driver)
    {
        uint deviceCount;
        deviceCount = driver.EnumerateDevices();
        _lastError = $"EnumerateDevices: {deviceCount}";

        if (deviceCount == 0)
        {
            if (DateTime.UtcNow - _lastReconnectAttempt >= TimeSpan.FromSeconds(3) &&
                TryReconnect() && _driver != null)
            {
                return ReadSnapshot(_driver);
            }

            return KeepOrDisconnected("No devices found. Check the USB cable or the wireless receiver.", resetCache: true);
        }

        uint deviceId;
        deviceId = driver.GetDeviceID(0);
        _lastError = $"Device ID: {deviceId}";

        uint chargeMode = 0, batteryStatus = 0, rfMode = 0, rfStatus = 0;
        string? queryError = null;

        var chargerOk = TryReadChargerStatus(driver, deviceId, out chargeMode, out batteryStatus, ref queryError);
        var rfOk = TryReadRfStatus(driver, deviceId, out rfMode, out rfStatus, ref queryError);

        if (!chargerOk && !rfOk)
        {
            _failedPollCount++;
            return KeepOrDisconnected(queryError ?? "COM status query failed.");
        }

        _failedPollCount = 0;
        var usbMode = DetectUsbMode();

        if (!chargerOk)
        {
            // Keep the last known battery frame instead of flashing Unknown
            // whenever the RF status call alone succeeds.
            if (_lastSnapshot is { IsDevicePresent: true, StatusAvailable: true } previous)
            {
                return previous with
                {
                    DeviceId = deviceId,
                    RawRfMode = rfMode,
                    RawRfStatus = rfStatus,
                    RfStatus = DescribeRf(rfMode, rfStatus),
                    Connection = DescribeConnection(previous.RawChargeMode, rfMode, usbMode),
                    Diagnostic = queryError,
                    UsbMode = usbMode
                };
            }

            var unknown = CreateSnapshot(
                deviceId, chargeMode, batteryStatus, rfMode, rfStatus, usbMode,
                statusAvailable: false, diagnostic: queryError);
            _lastSnapshot = unknown;
            return unknown;
        }

        var snapshot = CreateSnapshot(
            deviceId, chargeMode, batteryStatus, rfMode, rfStatus, usbMode,
            statusAvailable: true, diagnostic: queryError);
        _lastSnapshot = snapshot;
        return snapshot;
    }

    private bool TryReadChargerStatus(
        BSteelLinkLib.BusDriver driver,
        uint deviceId,
        out uint chargeMode,
        out uint batteryStatus,
        ref string? queryError)
    {
        chargeMode = 0;
        batteryStatus = 0;

        try
        {
            driver.KKDGetChargerStatus(deviceId, out chargeMode, out batteryStatus);
            _lastError = $"ChargerStatus: mode={chargeMode} batt={batteryStatus}";
            return true;
        }
        catch (COMException ex)
        {
            queryError = AppendError(queryError, $"ChargerStatus: 0x{ex.HResult:X8}");
            return false;
        }
    }

    private bool TryReadRfStatus(
        BSteelLinkLib.BusDriver driver,
        uint deviceId,
        out uint rfMode,
        out uint rfStatus,
        ref string? queryError)
    {
        rfMode = 0;
        rfStatus = 0;

        try
        {
            driver.KKDPoolRFStatus(deviceId, out rfMode, out rfStatus);
            _lastError = $"RFStatus: mode={rfMode} status={rfStatus}";
            return true;
        }
        catch (COMException ex)
        {
            queryError = AppendError(queryError, $"RFStatus: 0x{ex.HResult:X8}");
            return false;
        }
    }

    private static string AppendError(string? current, string next)
        => string.IsNullOrEmpty(current) ? next : current + " | " + next;

    private DeviceSnapshot CreateSnapshot(
        uint deviceId,
        uint chargeMode,
        uint batteryStatus,
        uint rfMode,
        uint rfStatus,
        string usbMode,
        bool statusAvailable,
        string? diagnostic)
    {
        if (!statusAvailable)
        {
            return new DeviceSnapshot(
                IsDevicePresent: true,
                DeviceId: deviceId,
                Connection: DescribeConnection(chargeMode, rfMode, usbMode),
                Battery: Localization.T("Common.NoData"),
                Charging: Localization.T("Battery.WaitingTelemetry"),
                RfStatus: DescribeRf(rfMode, rfStatus),
                RawChargeMode: chargeMode,
                RawBatteryStatus: batteryStatus,
                RawRfMode: rfMode,
                RawRfStatus: rfStatus,
                BatteryPercent: null,
                Diagnostic: diagnostic ?? "Charger telemetry was not returned.",
                IsCharging: false,
                StatusAvailable: false,
                UsbMode: usbMode);
        }

        var batteryPercent = DecodeBatteryPercent(chargeMode, batteryStatus);
        var stablePercent = batteryPercent.HasValue ? StabilizePercent(batteryPercent) : null;
        var charging = chargeMode == 2;

        return new DeviceSnapshot(
            IsDevicePresent: true,
            DeviceId: deviceId,
            Connection: DescribeConnection(chargeMode, rfMode, usbMode),
            Battery: DescribeBattery(batteryStatus, stablePercent),
            Charging: DescribeCharging(chargeMode),
            RfStatus: DescribeRf(rfMode, rfStatus),
            RawChargeMode: chargeMode,
            RawBatteryStatus: batteryStatus,
            RawRfMode: rfMode,
            RawRfStatus: rfStatus,
            BatteryPercent: stablePercent,
            Diagnostic: diagnostic,
            IsCharging: charging,
            StatusAvailable: true,
            UsbMode: usbMode);
    }

    private DeviceSnapshot KeepOrDisconnected(string? diagnostic, bool resetCache = false)
    {
        if (resetCache)
        {
            _lastSnapshot = null;
            _stablePercent = null;
            _pendingPercent = null;
            _pendingCount = 0;
        }

        // One bad COM frame is normal when another SteelSeries process is active.
        // Keep the last good sample for a short grace window so the UI does not
        // flicker between a valid percentage and "Unknown".
        if (!resetCache && _failedPollCount <= 2 &&
            _lastSnapshot is { IsDevicePresent: true } previous)
        {
            return previous with { Diagnostic = diagnostic };
        }

        return Disconnected(diagnostic);
    }

    private bool TryReconnect()
    {
        _lastReconnectAttempt = DateTime.UtcNow;
        return TryConnect();
    }

    // Official Engine 2 BateryStatusEnum values are discrete power levels, not
    // percentages: Power0=0, Power25=1, Power50=2, Power75=4, Power100=8.
    internal static int? DecodeBatteryPercent(uint chargeMode, uint batteryStatus)
    {
        if (chargeMode == 8)
        {
            return null;
        }

        return batteryStatus switch
        {
            0 => 0,
            1 => 25,
            2 => 50,
            4 => 75,
            8 => 100,
            _ => null
        };
    }

    public void ApplySettings(MouseSettings settings)
    {
        if (_independentClient != null)
        {
            ApplyIndependentSettings(settings);
            return;
        }

        EnsureComForWrite();
        if (_driver == null)
            throw new InvalidOperationException(Localization.T("Error.DriverNotInitialized"));

        uint deviceCount = _driver.EnumerateDevices();
        if (deviceCount == 0)
            throw new InvalidOperationException(Localization.T("Error.NoMouse"));

        if (!WowWirelessControlProtocol.TryConvertDpiToFirmware(settings.Cpi1, out byte cpi1) ||
            !WowWirelessControlProtocol.TryConvertDpiToFirmware(settings.Cpi2, out byte cpi2) ||
            !WowWirelessControlProtocol.TryConvertPollingToFirmware(settings.PollingRate, out byte polling))
        {
            throw new ArgumentOutOfRangeException(nameof(settings));
        }

        uint deviceId = _driver.GetDeviceID(0);
        _driver.SetListenMode(deviceId, settings.InGameMode);
        _comListenModeDeviceId = settings.InGameMode ? deviceId : null;
        if (settings.InGameMode)
        {
            _driver.SetNullMapping(deviceId);
        }

        Thread.Sleep(50);
        _driver.KKDMouseResolution[deviceId, 1] = cpi1;
        Thread.Sleep(50);
        _driver.KKDMouseResolution[deviceId, 2] = cpi2;
        Thread.Sleep(50);
        _driver.KKDLedBrightness[deviceId, 1] = settings.LightIntensity;
        Thread.Sleep(50);
        _driver.DiabloLedPulsationSpeed[deviceId, 1] = settings.LightPulsation;
        Thread.Sleep(50);
        _driver.KKDLedBrightness[deviceId, 2] = settings.LightIntensity;
        Thread.Sleep(50);
        _driver.DiabloLedPulsationSpeed[deviceId, 2] = settings.LightPulsation;
        Thread.Sleep(50);
        _driver.DiabloMouseLiftoffDistance[deviceId] = settings.LiftOffDistance;
        Thread.Sleep(50);
        _driver.KKDUsbPoolingRate[deviceId] = polling;
        Thread.Sleep(50);
        _driver.KKDSaveProfileSetting(deviceId);
    }

    private void ApplyIndependentSettings(MouseSettings settings)
    {
        WowWirelessControlClient client = _independentClient!;
        client.SetDpi(1, settings.Cpi1);
        client.SetDpi(2, settings.Cpi2);
        client.SetPollingRate(settings.PollingRate);
        client.SetLiftDistance(settings.LiftOffDistance);
        client.SetBrightness(1, settings.LightIntensity);
        client.SetPulsation(1, settings.LightPulsation);
        if (settings.InGameMode)
        {
            _mappingSession?.ResetAll();
        }
    }

    public void ApplyMapping(ButtonMapping mapping)
    {
        if (_independentClient != null)
        {
            EnsureMappingSession().UpdateMapping(mapping);
            return;
        }

        EnsureComForWrite();
        if (_driver == null)
            throw new InvalidOperationException(Localization.T("Error.DriverNotInitialized"));

        uint deviceCount = _driver.EnumerateDevices();
        if (deviceCount == 0)
            throw new InvalidOperationException(Localization.T("Error.NoMouse"));

        uint deviceId = _driver.GetDeviceID(0);
        foreach (uint layer in MappingLayers)
        {
            // Official Engine 2 clears both edges on every layer before writing
            // the replacement, so stale sequence overrides never survive a
            // button being reassigned.
            _driver.ClearDeviceEntry(
                deviceId, Layer: layer, UsagePage: 1, UsageID: (uint)mapping.Index, IsPress: true);
            _driver.ClearDeviceEntry(
                deviceId, Layer: layer, UsagePage: 1, UsageID: (uint)mapping.Index, IsPress: false);

            if (mapping.IsDisabled)
            {
                // Verified against the official SS.db "Disabled key" action:
                // an empty press sequence and an empty release sequence bound
                // with SetDeviceEntry. A bound empty sequence sends no input.
                _driver.ActionListCreate();
                uint pressSequence = _driver.ActionListClose();
                _driver.ActionListCreate();
                uint releaseSequence = _driver.ActionListClose();

                _driver.SetDeviceEntry(
                    deviceId, Layer: layer, UsagePage: 1, UsageID: (uint)mapping.Index,
                    IsPress: true, Handle: pressSequence);
                _driver.SetDeviceEntry(
                    deviceId, Layer: layer, UsagePage: 1, UsageID: (uint)mapping.Index,
                    IsPress: false, Handle: releaseSequence);
            }
            else if (mapping.IsKeySequence)
            {
                // Verified against official Engine 2 action sequences (for
                // example Ctrl+C): press modifiers first and then the primary
                // key, release in reverse order, with ExecuteWithNext=false.
                // The firmware stores press and release as separate action lists.
                var sequence = mapping.KeySequence!;

                _driver.ActionListCreate();
                foreach (uint usage in sequence)
                {
                    _driver.ActionListAddPress(UsagePage: 7, UsageID: usage, LinkWithNext: false);
                }

                uint pressSequence = _driver.ActionListClose();

                _driver.ActionListCreate();
                for (int i = sequence.Length - 1; i >= 0; i--)
                {
                    _driver.ActionListAddRelease(UsagePage: 7, UsageID: sequence[i], LinkWithNext: false);
                }

                uint releaseSequence = _driver.ActionListClose();

                _driver.SetDeviceEntry(
                    deviceId, Layer: layer, UsagePage: 1, UsageID: (uint)mapping.Index,
                    IsPress: true, Handle: pressSequence);
                _driver.SetDeviceEntry(
                    deviceId, Layer: layer, UsagePage: 1, UsageID: (uint)mapping.Index,
                    IsPress: false, Handle: releaseSequence);
            }
            else
            {
                // Both edges must be written. Binding only the press edge leaves the
                // target logically held down, which surfaces as a stuck modifier
                // (for example Ctrl) that keeps firing until the next reboot.
                _driver.SetDeviceEntryDirect(
                    deviceId, Layer: layer, UsagePage: 1, UsageID: (uint)mapping.Index,
                    IsPress: true, TargetUsagePage: mapping.TargetUsagePage,
                    TargetUsageID: mapping.TargetUsageId, TargetIsPress: true);
                _driver.SetDeviceEntryDirect(
                    deviceId, Layer: layer, UsagePage: 1, UsageID: (uint)mapping.Index,
                    IsPress: false, TargetUsagePage: mapping.TargetUsagePage,
                    TargetUsageID: mapping.TargetUsageId, TargetIsPress: false);
            }
        }
    }

    public void ResetMapping(int buttonIndex)
    {
        if (_independentClient != null)
        {
            _mappingSession?.ResetMapping(buttonIndex);
            return;
        }

        EnsureComForWrite();
        if (_driver == null)
            throw new InvalidOperationException(Localization.T("Error.DriverNotInitialized"));

        uint deviceCount = _driver.EnumerateDevices();
        if (deviceCount == 0)
            throw new InvalidOperationException(Localization.T("Error.NoMouse"));

        uint deviceId = _driver.GetDeviceID(0);

        // ClearDeviceEntry drops the override so the firmware's factory
        // behaviour for this button takes over again. A button can be
        // remapped on any layer, so every profile layer is cleared - clearing
        // only the active one leaves stale overrides that come back as soon
        // as the mouse switches layers.
        foreach (uint layer in MappingLayers)
        {
            _driver.ClearDeviceEntry(
                deviceId, Layer: layer, UsagePage: 1, UsageID: (uint)buttonIndex, IsPress: true);
            _driver.ClearDeviceEntry(
                deviceId, Layer: layer, UsagePage: 1, UsageID: (uint)buttonIndex, IsPress: false);
        }
    }

    public (int Cleared, int Failed) ResetAllMappings()
    {
        if (_independentClient != null)
        {
            _mappingSession?.ResetAll();
            return (10, 0);
        }

        EnsureComForWrite();
        if (_driver == null)
            throw new InvalidOperationException(Localization.T("Error.DriverNotInitialized"));

        uint deviceCount = _driver.EnumerateDevices();
        if (deviceCount == 0)
            throw new InvalidOperationException(Localization.T("Error.NoMouse"));

        uint deviceId = _driver.GetDeviceID(0);
        int cleared = 0;
        int failed = 0;

        // Walk every layer/button pair so a firmware override stored anywhere
        // is removed, not just the one on the layer that happens to be active.
        foreach (uint layer in MappingLayers)
        {
            for (int buttonIndex = FirstButtonIndex; buttonIndex <= LastButtonIndex; buttonIndex++)
            {
                try
                {
                    _driver.ClearDeviceEntry(
                        deviceId, Layer: layer, UsagePage: 1, UsageID: (uint)buttonIndex, IsPress: true);
                    _driver.ClearDeviceEntry(
                        deviceId, Layer: layer, UsagePage: 1, UsageID: (uint)buttonIndex, IsPress: false);
                    cleared++;
                }
                catch
                {
                    failed++;
                }
            }
        }

        if (cleared == 0)
            throw new InvalidOperationException(Localization.T("Error.NoMappingCleared"));

        return (cleared, failed);
    }

    public void ApplyDpi(uint cpi)
    {
        if (_independentClient != null)
        {
            _independentClient.SetDpi(1, cpi);
            return;
        }

        EnsureComForWrite();
        if (_driver == null)
            throw new InvalidOperationException(Localization.T("Error.DriverNotInitialized"));

        uint deviceCount = _driver.EnumerateDevices();
        if (deviceCount == 0)
            throw new InvalidOperationException(Localization.T("Error.NoMouse"));

        if (!WowWirelessControlProtocol.TryConvertDpiToFirmware(cpi, out byte encoded))
        {
            throw new ArgumentOutOfRangeException(nameof(cpi));
        }

        uint deviceId = _driver.GetDeviceID(0);
        _driver.KKDMouseResolution[deviceId, 1] = encoded;
    }

    private static DeviceSnapshot Disconnected(string? diagnostic = null) => new(
        IsDevicePresent: false, DeviceId: 0, Connection: Localization.T("Connection.Disconnected"),
        Battery: Localization.T("Common.NoData"), Charging: Localization.T("Battery.WaitingTelemetry"), RfStatus: Localization.T("Common.NoData"),
        RawChargeMode: 0, RawBatteryStatus: 0, RawRfMode: 0, RawRfStatus: 0,
        BatteryPercent: null, Diagnostic: diagnostic,
        IsCharging: false, StatusAvailable: false, UsbMode: DetectUsbMode());

    private int? StabilizePercent(int? raw)
    {
        if (raw == null)
        {
            _pendingPercent = null;
            _pendingCount = 0;
            return null;
        }

        if (_stablePercent == null)
        {
            _stablePercent = raw;
            return raw;
        }

        if (raw.Value == _stablePercent.Value)
        {
            _pendingPercent = null;
            _pendingCount = 0;
            return raw;
        }

        // Accepted enum transitions (0/25/50/75/100) are exact 25-point steps.
        // Keep the pending logic only for unexpected out-of-band jumps, but
        // never for a drop to 0%: that tier fires the low-battery toast, and
        // a single stale frame must not be enough to trigger it.
        var isKnownTier = raw.Value is 0 or 25 or 50 or 75 or 100 &&
                          _stablePercent.Value is 0 or 25 or 50 or 75 or 100 &&
                          raw.Value != 0;
        if (isKnownTier)
        {
            _stablePercent = raw;
            _pendingPercent = null;
            _pendingCount = 0;
            return raw;
        }

        if (_pendingPercent == raw)
        {
            _pendingCount++;
        }
        else
        {
            _pendingPercent = raw;
            _pendingCount = 1;
        }

        if (_pendingCount >= 2)
        {
            _stablePercent = raw;
            _pendingPercent = null;
            _pendingCount = 0;
            return raw;
        }

        return _stablePercent;
    }

    private static string DescribeBattery(uint rawStatus, int? percent) =>
        percent.HasValue ? $"{percent.Value}%" : Localization.Format("Battery.Code", rawStatus);

    private static string DescribeCharging(uint v) => Localization.DescribeCharging(v);

    private static string DescribeRf(uint mode, uint status) => Localization.DescribeRf(mode, status);

    private static string DescribeConnection(uint chargeMode, uint rfMode)
        => DescribeConnection(chargeMode, rfMode, null);

    private static string DescribeConnection(uint chargeMode, uint rfMode, string? usbMode) =>
        Localization.DescribeConnection(chargeMode, rfMode, usbMode);

    private static string DetectUsbMode()
    {
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                "SELECT PNPDeviceID FROM Win32_PnPEntity WHERE PNPDeviceID LIKE '%VID_1038%'");
            var modes = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Management.ManagementObject device in searcher.Get())
            {
                var pnpId = device["PNPDeviceID"]?.ToString() ?? string.Empty;
                if (pnpId.Contains("PID_1332", StringComparison.OrdinalIgnoreCase))
                    modes.Add("wireless");
                else if (pnpId.Contains("PID_1330", StringComparison.OrdinalIgnoreCase))
                    modes.Add("wired");
            }

            if (modes.Contains("wired"))
                return "wired";
            if (modes.Contains("wireless"))
                return "wireless";
        }
        catch
        {
        }

        return "unknown";
    }

    public void Dispose()
    {
        if (_disposed) return;
        ReleaseIndependent();
        ReleaseNative();
        ReleaseDriver();
        SetDllDirectory(null);
        _disposed = true;
    }

    private void ReleaseDriver()
    {
        if (_driver == null)
            return;

        if (_comListenModeDeviceId is uint listenDeviceId)
        {
            try
            {
                _driver.SetListenMode(listenDeviceId, false);
            }
            catch
            {
            }

            _comListenModeDeviceId = null;
        }

        try
        {
            Marshal.ReleaseComObject(_driver);
        }
        catch
        {
        }

        _driver = null;
    }

    private void ReleaseNative()
    {
        if (_nativeSession != null)
        {
            if (_nativeKeyDeviceId != 0)
            {
                try
                {
                    _nativeSession.EnableKeyEvents(_nativeKeyDeviceId, false);
                }
                catch
                {
                }
            }

            try
            {
                _nativeSession.UnregisterEvent();
            }
            catch
            {
            }

            _nativeSession.Dispose();
            _nativeSession = null;
        }

        _nativeKeyDeviceId = 0;

        if (_nativeEvent != IntPtr.Zero)
        {
            CloseHandle(_nativeEvent);
            _nativeEvent = IntPtr.Zero;
        }
    }

    private void ReleaseIndependent()
    {
        ReleaseMappingSession();
        if (_independentClient == null)
        {
            return;
        }

        _independentClient.Dispose();
        _independentClient = null;
    }

    private void ReleaseMappingSession()
    {
        if (_mappingSession == null)
        {
            return;
        }

        _mappingSession.Dispose();
        _mappingSession = null;
    }

    private ButtonMappingSession EnsureMappingSession()
    {
        if (_mappingSession == null)
        {
            _mappingSession = new ButtonMappingSession(Array.Empty<ButtonMapping>());
            _mappingSession.NativeKeyPump = PumpNativeKeyEvents;
            _mappingSession.Start();
            if (_mappingSuspendRequested)
            {
                _mappingSession.Suspend();
            }
        }

        _mappingSession.NativeKeyTransport = _independentClient == null;
        return _mappingSession;
    }

    private IReadOnlyList<ButtonState> PumpNativeKeyEvents()
    {
        SteelBusSession? session = _nativeSession;
        if (session == null)
        {
            return Array.Empty<ButtonState>();
        }

        if (_independentClient != null)
        {
            session.DrainKeyEvents();
            return Array.Empty<ButtonState>();
        }

        return PumpNativeKeyStates(session);
    }

    public IReadOnlyList<ButtonState> DrainNativeKeyStates()
    {
        SteelBusSession? session = _nativeSession;
        if (session == null || _independentClient != null)
        {
            return Array.Empty<ButtonState>();
        }

        if (_mappingSession is { IsRunning: true, IsSuspended: false })
        {
            return DrainVendorButtonMirror();
        }

        try
        {
            return PumpNativeKeyStates(session);
        }
        catch
        {
            return Array.Empty<ButtonState>();
        }
    }

    private IReadOnlyList<ButtonState> PumpNativeKeyStates(SteelBusSession session)
    {
        session.PumpEvents();
        foreach (string line in session.DrainFrameTrace())
        {
            _mappingSession?.AppendDiagnostic(line);
        }

        IReadOnlyList<SteelBusKeyEvent> events = session.DrainKeyEvents();
        if (events.Count == 0)
        {
            return Array.Empty<ButtonState>();
        }

        var states = new List<ButtonState>(events.Count);
        foreach (SteelBusKeyEvent keyEvent in events)
        {
            if (keyEvent.UsagePage == 9 && keyEvent.UsageId == 1 && keyEvent.IsPress)
            {
                NativeCpiButtonPressed?.Invoke();
                continue;
            }

            if (keyEvent.UsagePage == 9 &&
                SteelBusProtocol.TryMapVendorUsage(keyEvent.UsageId, out int buttonIndex))
            {
                states.Add(new ButtonState(buttonIndex, keyEvent.IsPress));
            }
        }

        return states;
    }

    public event Action? NativeCpiButtonPressed;

    public void StartIndependentMappingSession()
    {
        if (HasLiveMappingTransport)
        {
            EnsureMappingSession();
        }
    }

    public void SuspendIndependentMappingSession()
    {
        _mappingSuspendRequested = true;
        _mappingSession?.Suspend();
    }

    public void ResumeIndependentMappingSession()
    {
        _mappingSuspendRequested = false;
        _mappingSession?.Resume();
    }

    private volatile bool _mappingSuspendRequested;

    public readonly record struct CpiReadResult(bool Ok, uint Level, string? Error);

    private DateTime _lastCpiReconnect = DateTime.MinValue;

    public CpiReadResult ReadCpiLevel()
    {
        var client = _independentClient;
        if (client == null)
        {
            if (_nativeSession is { } nativeSession && _nativeKeyDeviceId != 0)
            {
                return ReadNativeCpiLevel(nativeSession, _nativeKeyDeviceId);
            }

            if (DateTime.UtcNow - _lastCpiReconnect < TimeSpan.FromMilliseconds(500))
            {
                return new CpiReadResult(false, 0, null);
            }

            _lastCpiReconnect = DateTime.UtcNow;
            if (!TryConnectIndependent())
            {
                return new CpiReadResult(false, 0, _lastError);
            }

            client = _independentClient!;
        }

        try
        {
            var response = client.Query(
                WowWirelessControlProtocol.SelectorResolutionLevel);
            if (response.IsValid && response.StatusValue == 0)
            {
                return new CpiReadResult(true, response.Value, null);
            }

            return new CpiReadResult(false, 0, null);
        }
        catch (Exception ex)
        {
            try
            {
                client.Dispose();
            }
            catch
            {
            }

            if (ReferenceEquals(_independentClient, client))
            {
                _independentClient = null;
            }

            return new CpiReadResult(false, 0, ex.Message);
        }
    }

    private CpiReadResult ReadNativeCpiLevel(SteelBusSession session, uint deviceId)
    {
        try
        {
            if (_cpiQueryBusy)
            {
                return new CpiReadResult(false, 0, null);
            }

            _cpiQueryBusy = true;
            bool ok = session.TryWaitForSettingValue(
                deviceId,
                SteelBusProtocol.SettingSelectorResolutionLevel,
                0,
                TimeSpan.FromMilliseconds(250),
                out uint level);
            return ok
                ? new CpiReadResult(true, level, null)
                : new CpiReadResult(false, 0, "Native SteelBus resolution level unavailable.");
        }
        catch (Exception ex)
        {
            return new CpiReadResult(false, 0, ex.Message);
        }
        finally
        {
            _cpiQueryBusy = false;
        }
    }

    private volatile bool _cpiQueryBusy;

    public bool IsMappingSessionSuspended => _mappingSession?.IsSuspended ?? false;

    public string? MappingSessionDebugState => _mappingSession?.DebugState;

    public string MappingSessionActionTrace =>
        _mappingSession?.DrainActionTrace() ?? string.Empty;

    public IReadOnlyList<ButtonState> DrainVendorButtonMirror() =>
        _mappingSession?.DrainVendorMirror() ?? Array.Empty<ButtonState>();

    public bool HasLiveMappingSession =>
        _mappingSession is { IsRunning: true, IsSuspended: false };

    public void RestoreIndependentMappings(IEnumerable<ButtonMapping> mappings)
    {
        if (!HasLiveMappingTransport)
        {
            return;
        }

        ButtonMappingSession session = EnsureMappingSession();
        foreach (ButtonMapping mapping in mappings)
        {
            if (!session.IsPassthrough(mapping.Index, mapping))
            {
                session.UpdateMapping(mapping);
            }
        }
    }

    private void EnsureIndependentUnsupported(string capability)
    {
        if (_independentClient != null)
        {
            throw new NotSupportedException(
                $"The independent driver does not yet implement {capability}. " +
                "No vendor COM fallback was used.");
        }
    }

    private void EnsureComForWrite()
    {
        if (_driver != null)
        {
            return;
        }

        ReleaseNative();
        ReleaseDriver();
        if (!TryConnect())
        {
            throw new InvalidOperationException(Localization.T("Error.DriverNotInitialized"));
        }
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateEventW(
        IntPtr eventAttributes,
        bool manualReset,
        bool initialState,
        string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
