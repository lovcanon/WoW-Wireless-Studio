using System;
using System.Collections.Generic;
using System.Threading;
using WoWWirelessStudio.Models;

namespace WoWWirelessStudio.Services.Native;

/// <summary>
/// Owns the live mapping loop on the independent driver: polls the HID
/// observation channel, feeds reports into ButtonMappingRuntime, and sends
/// mapped actions through SendInput. Buttons whose mapping is the factory
/// default pass through untouched; only remapped, sequenced, or disabled
/// buttons are intercepted. A watchdog releases every held output when the
/// observation stream stalls, so a driver reload or unplug never leaves a
/// stuck key.
/// </summary>
public sealed class ButtonMappingSession : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(8);
    private static readonly TimeSpan HeartbeatTimeout = TimeSpan.FromMilliseconds(750);
    private static readonly TimeSpan ErrorRetryDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PipeResetInterval = TimeSpan.FromSeconds(5);
    private const bool KernelVendorSuppressionEnabled = false;
    private static readonly TimeSpan SuppressionHeartbeatInterval =
        TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan FirmwareRetryInterval = TimeSpan.FromSeconds(5);

    private readonly object _gate = new();
    private readonly IOutputSink _sink;
    private readonly VendorButtonReportParser _vendorParser = new();
    private ButtonMappingRuntime _runtime;
    private HidObservationClient? _client;
    private VendorHidButtonReader? _vendorReader;
    private LowLevelMouseHook? _mouseHook;
    private Thread? _thread;
    private CancellationTokenSource? _cancellation;
    private DateTime _lastObservationUtc = DateTime.MinValue;
    private DateTime _lastSuppressionHeartbeatUtc = DateTime.MinValue;
    private DateTime _lastPipeResetUtc = DateTime.MinValue;
    private uint _appliedSuppressionMask;
    private bool _suppressionEnabled;
    private bool _firmwareSuppressionEnabled;
    private uint _appliedFirmwareMask;
    private bool _firmwareUnavailable;
    private DateTime _lastFirmwareHeartbeatUtc = DateTime.MinValue;
    private DateTime _lastFirmwareRetryUtc = DateTime.MinValue;
    private int _vendorDownBits;
    private bool _suspended;
    private bool _disposed;
    private volatile bool _vendorFailurePending;
    private volatile bool _hookFailurePending;
    private volatile int _interceptMask;
    private readonly HashSet<int> _hookHeld = new();
    private readonly System.Text.StringBuilder _actionTrace = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<ButtonState> _vendorMirror = new();
    private readonly Dictionary<int, bool> _lastVendorTraceStates = new();
    private string? _lastUnparsedRawHex;
    private long _nativePumpCalls;
    private long _nativeKeyStates;

    public ButtonMappingSession(IEnumerable<ButtonMapping> mappings, IOutputSink? sink = null)
    {
        _runtime = new ButtonMappingRuntime(mappings);
        _sink = sink ?? new SendInputOutputSink();
    }

    public string? LastError { get; private set; }

    public Func<IReadOnlyList<ButtonState>>? NativeKeyPump { get; set; }

    public bool NativeKeyTransport { get; set; }

    public string DebugState
    {
        get
        {
            lock (_gate)
            {
                return $"client={(_client != null)} vendor={(_vendorReader != null)} " +
                    $"hook={(_mouseHook != null)} mask=0x{_interceptMask:X} " +
                    $"sup={_suppressionEnabled}/0x{_appliedSuppressionMask:X2} " +
                    $"fw={_firmwareSuppressionEnabled}/0x{_appliedFirmwareMask:X2}" +
                    $"{(_firmwareUnavailable ? "(na)" : "")} " +
                    $"susp={_suspended} npump={_nativePumpCalls} nkeys={_nativeKeyStates} " +
                    $"pressed=[{string.Join(",", _runtime.PressedButtons)}] " +
                    $"err={LastError}";
            }
        }
    }

    public void AppendDiagnostic(string line)
    {
        lock (_gate)
        {
            _actionTrace.AppendLine($"{DateTime.Now:HH:mm:ss.fff} {line}");
        }
    }

    public string DrainActionTrace()
    {
        lock (_gate)
        {
            if (_actionTrace.Length == 0)
            {
                return string.Empty;
            }

            string trace = _actionTrace.ToString();
            _actionTrace.Clear();
            return trace;
        }
    }

    public IReadOnlyList<ButtonState> DrainVendorMirror()
    {
        var drained = new List<ButtonState>();
        while (_vendorMirror.TryDequeue(out ButtonState state))
        {
            drained.Add(state);
        }

        return drained;
    }

    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _thread is { IsAlive: true };
            }
        }
    }

    public bool IsSuspended
    {
        get
        {
            lock (_gate)
            {
                return _suspended;
            }
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_thread is { IsAlive: true })
            {
                return;
            }

            _cancellation = new CancellationTokenSource();
            _thread = new Thread(() => Run(_cancellation.Token))
            {
                IsBackground = true,
                Name = "WowButtonMapping",
                Priority = ThreadPriority.AboveNormal
            };
            _thread.Start();
        }
    }

    public void UpdateMapping(ButtonMapping mapping)
    {
        lock (_gate)
        {
            bool wasIntercepted = (_interceptMask & (1 << mapping.Index)) != 0;
            _runtime.UpdateMapping(mapping);
            bool nowIntercepted = _runtime.IsIntercepted(mapping.Index);
            if (!wasIntercepted && nowIntercepted &&
                mapping.Index is >= 1 and <= 5 &&
                _hookHeld.Contains(mapping.Index))
            {
                SafeSend(new MappedInputAction(1, (uint)mapping.Index, false, mapping.Index));
            }

            RefreshInterceptMask();
            FlushPending();
        }
    }

    public void Suspend()
    {
        lock (_gate)
        {
            if (_suspended)
            {
                return;
            }

            _suspended = true;
            _interceptMask = 0;
            foreach (MappedInputAction action in _runtime.InvalidateSession())
            {
                SafeSend(action);
            }

            while (_vendorMirror.TryDequeue(out _))
            {
            }

            _hookHeld.Clear();
            CloseClient();
        }
    }

    public void Resume()
    {
        lock (_gate)
        {
            _suspended = false;
            RefreshInterceptMask();
        }
    }

    public bool IsPassthrough(int buttonIndex, ButtonMapping mapping)
    {
        lock (_gate)
        {
            return _runtime.IsPassthrough(buttonIndex, mapping);
        }
    }

    public void ResetMapping(int buttonIndex)
    {
        lock (_gate)
        {
            _runtime.RemoveMapping(buttonIndex);
            RefreshInterceptMask();
            FlushPending();
        }
    }

    public void ResetAll()
    {
        lock (_gate)
        {
            foreach (MappedInputAction action in _runtime.InvalidateSession())
            {
                SafeSend(action);
            }

            _runtime = new ButtonMappingRuntime(Array.Empty<ButtonMapping>());
            RefreshInterceptMask();
        }
    }

    private void Run(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                lock (_gate)
                {
                    if (_suspended)
                    {
                        token.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(100));
                        continue;
                    }
                }

                try
                {
                    EnsureClient();
                }
                catch (Exception ex)
                {
                    LastError = "open: " + ex.Message;
                    token.WaitHandle.WaitOne(ErrorRetryDelay);
                    continue;
                }

                if (_vendorFailurePending && _client != null &&
                    DateTime.UtcNow - _lastPipeResetUtc > PipeResetInterval)
                {
                    _lastPipeResetUtc = DateTime.UtcNow;
                    try
                    {
                        _client!.ResetControlPipe();
                        LastError = "pipe reset issued";
                    }
                    catch (Exception ex)
                    {
                        LastError = "pipe reset: " + ex.Message;
                    }
                }

                lock (_gate)
                {
                    if (_suspended)
                    {
                        CloseClient();
                        continue;
                    }

                    if (_vendorFailurePending || _hookFailurePending)
                    {
                        _vendorFailurePending = false;
                        _hookFailurePending = false;
                        foreach (MappedInputAction action in _runtime.InvalidateSession())
                        {
                            SafeSend(action);
                        }

                        _hookHeld.Clear();
                        CloseClient();
                        token.WaitHandle.WaitOne(ErrorRetryDelay);
                        continue;
                    }

                    SyncSuppression();
                    SyncFirmwareSuppression();
                }

                if (_client != null)
                {
                    _ = _client.ReadObservations();
                }
                lock (_gate)
                {
                    if (_mouseHook != null)
                    {
                        foreach (ButtonState state in _mouseHook.DrainStates())
                        {
                            _lastObservationUtc = DateTime.UtcNow;
                            if (state.IsDown)
                            {
                                _hookHeld.Add(state.ButtonIndex);
                            }
                            else
                            {
                                _hookHeld.Remove(state.ButtonIndex);
                            }

                            if ((_interceptMask & (1 << state.ButtonIndex)) != 0)
                            {
                                _runtime.ApplyStates(new[] { state });
                            }
                        }
                    }

                    if (_vendorReader != null)
                    {
                        foreach (byte[] report in _vendorReader.DrainRawReports())
                        {
                            if (report.Length < 3 || report[0] != 0)
                            {
                                TraceUnparsedReport(report);
                                continue;
                            }

                            var payload = new byte[report.Length - 1];
                            Array.Copy(report, 1, payload, 0, payload.Length);
                            var raw = new HidObservation(HidObservationTarget.Mi02, 0, 0, 0, 0, payload);
                            if (_vendorParser.TryParse(raw, out IReadOnlyList<ButtonState> vendorStates))
                            {
                                ApplyVendorStates(vendorStates, "vendor");
                            }
                            else
                            {
                                TraceUnparsedReport(report);
                            }
                        }
                    }

                    if (NativeKeyPump is { } nativePump)
                    {
                        _nativePumpCalls++;
                        IReadOnlyList<ButtonState> nativeStates = nativePump();
                        if (NativeKeyTransport)
                        {
                            _lastObservationUtc = DateTime.UtcNow;
                        }
                        if (nativeStates.Count > 0)
                        {
                            _nativeKeyStates += nativeStates.Count;
                            ApplyVendorStates(nativeStates, "steelbus");
                        }
                    }

                    FlushPending();
                    FlushTraceToFile();
                    if (_hookHeld.Count > 0)
                    {
                        _lastObservationUtc = DateTime.UtcNow;
                    }

                    if (_runtime.IsHeartbeatExpired(
                            DateTime.UtcNow - _lastObservationUtc, HeartbeatTimeout))
                    {
                        foreach (MappedInputAction action in _runtime.InvalidateSession())
                        {
                            SafeSend(action);
                        }
                    }
                }

                token.WaitHandle.WaitOne(PollInterval);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                lock (_gate)
                {
                    foreach (MappedInputAction action in _runtime.InvalidateSession())
                    {
                        SafeSend(action);
                    }

                    _hookHeld.Clear();
                }

                CloseClient();
                token.WaitHandle.WaitOne(ErrorRetryDelay);
            }
        }

        lock (_gate)
        {
            foreach (MappedInputAction action in _runtime.InvalidateSession())
            {
                SafeSend(action);
            }
        }

        CloseClient();
    }

    private void EnsureClient()
    {
        if ((_client != null || NativeKeyTransport) &&
            (_vendorReader != null || NativeKeyTransport) &&
            _mouseHook != null)
        {
            return;
        }

        if (_client == null)
        {
            try
            {
                _client = HidObservationClient.Open();
            }
            catch when (NativeKeyTransport)
            {
            }
        }

        if (_vendorReader == null)
        {
            try
            {
                _vendorReader = VendorHidButtonReader.Open();
                _vendorReader.Failed += OnVendorReaderFailed;
                _actionTrace.AppendLine(
                    $"{DateTime.Now:HH:mm:ss.fff} vendor open {_vendorReader.DevicePath}");
            }
            catch when (NativeKeyTransport)
            {
            }
        }

        if (_mouseHook == null)
        {
            _mouseHook = new LowLevelMouseHook(
                buttonIndex => (_interceptMask & (1 << buttonIndex)) != 0);
            _mouseHook.Failed += OnMouseHookFailed;
        }

        RefreshInterceptMask();
        _lastObservationUtc = DateTime.UtcNow;
        _suppressionEnabled = false;
        _appliedSuppressionMask = 0;
        _firmwareSuppressionEnabled = false;
        _appliedFirmwareMask = 0;
        _firmwareUnavailable = false;
        _vendorDownBits = 0;
        LastError = null;
    }

    private void OnVendorReaderFailed(Exception exception)
    {
        LastError = exception.Message;
        _vendorFailurePending = true;
    }

    private void TraceUnparsedReport(byte[] report)
    {
        string rawHex = Convert.ToHexString(report);
        if (rawHex == _lastUnparsedRawHex)
        {
            return;
        }

        _lastUnparsedRawHex = rawHex;
        _actionTrace.AppendLine(
            $"{DateTime.Now:HH:mm:ss.fff} raw {rawHex}");
    }

    private void OnMouseHookFailed(Exception exception)
    {
        LastError = "hook: " + exception.Message;
        _hookFailurePending = true;
    }

    private void RefreshInterceptMask()
    {
        _interceptMask = _suspended ? 0 : _runtime.GetInterceptMask();
    }

    private void SyncSuppression()
    {
        if (_client == null)
        {
            return;
        }

        uint mask = _runtime.GetVendorSuppressionMask();
        bool enable = KernelVendorSuppressionEnabled && mask != 0 && _vendorReader != null;
        DateTime now = DateTime.UtcNow;
        if (enable != _suppressionEnabled || mask != _appliedSuppressionMask)
        {
            _client.SetVendorSuppression(enable, mask);
            _suppressionEnabled = enable;
            _appliedSuppressionMask = mask;
            _lastSuppressionHeartbeatUtc = now;
            return;
        }

        if (enable && now - _lastSuppressionHeartbeatUtc >= SuppressionHeartbeatInterval)
        {
            _client.SendSuppressionHeartbeat();
            _lastSuppressionHeartbeatUtc = now;
        }
    }

    private void UpdateVendorDownBit(ButtonState state)
    {
        IReadOnlyList<int> indices = VendorButtonReportParser.ObservedBitToButtonIndex;
        IReadOnlyList<int> positions = VendorButtonReportParser.ObservedBitPositions;
        for (int entry = 0; entry < indices.Count; entry++)
        {
            if (indices[entry] != state.ButtonIndex)
            {
                continue;
            }

            if (state.IsDown)
            {
                _vendorDownBits |= 1 << positions[entry];
            }
            else
            {
                _vendorDownBits &= ~(1 << positions[entry]);
            }

            return;
        }
    }

    private void ApplyVendorStates(IReadOnlyList<ButtonState> vendorStates, string source)
    {
        _lastObservationUtc = DateTime.UtcNow;
        foreach (ButtonState state in vendorStates)
        {
            UpdateVendorDownBit(state);
            if (_lastVendorTraceStates.TryGetValue(state.ButtonIndex, out bool previous) &&
                previous == state.IsDown)
            {
                continue;
            }

            _lastVendorTraceStates[state.ButtonIndex] = state.IsDown;
            _actionTrace.AppendLine(
                $"{DateTime.Now:HH:mm:ss.fff} {source} b={state.ButtonIndex} down={state.IsDown}");
            _vendorMirror.Enqueue(state);
        }

        while (_vendorMirror.Count > 512 && _vendorMirror.TryDequeue(out _))
        {
        }

        _runtime.ApplyStates(vendorStates);
    }

    private void SyncFirmwareSuppression()
    {
        if (_client == null)
        {
            return;
        }

        DateTime now = DateTime.UtcNow;
        if (_firmwareUnavailable && now - _lastFirmwareRetryUtc < FirmwareRetryInterval)
        {
            return;
        }

        uint mask = _runtime.GetVendorSuppressionMask();
        bool enable = mask != 0;
        if (enable != _firmwareSuppressionEnabled || mask != _appliedFirmwareMask)
        {
            try
            {
                _client.SetFirmwareKeySuppression(enable, mask);
                _firmwareSuppressionEnabled = enable;
                _appliedFirmwareMask = mask;
                _firmwareUnavailable = false;
                _lastFirmwareHeartbeatUtc = now;
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                _firmwareUnavailable = true;
                _lastFirmwareRetryUtc = now;
                LastError = "fw suppression: " + ex.Message;
            }

            return;
        }

        if (enable &&
            (_vendorDownBits & (int)mask) != 0 &&
            now - _lastFirmwareHeartbeatUtc >= SuppressionHeartbeatInterval)
        {
            try
            {
                _client.SendFirmwareSuppressionHeartbeat();
                _lastFirmwareHeartbeatUtc = now;
            }
            catch (Exception ex)
            {
                LastError = "fw heartbeat: " + ex.Message;
            }
        }
    }

    private void CloseClient()
    {
        if (_client != null && _suppressionEnabled)
        {
            try
            {
                _client.SetVendorSuppression(false, 0);
            }
            catch
            {
            }
        }

        if (_client != null && _firmwareSuppressionEnabled)
        {
            try
            {
                _client.SetFirmwareKeySuppression(false, 0);
            }
            catch
            {
            }
        }

        _suppressionEnabled = false;
        _appliedSuppressionMask = 0;
        _firmwareSuppressionEnabled = false;
        _appliedFirmwareMask = 0;
        _firmwareUnavailable = false;
        _vendorDownBits = 0;
        _interceptMask = 0;
        if (_vendorReader != null)
        {
            _vendorReader.Failed -= OnVendorReaderFailed;
            VendorHidButtonReader reader = _vendorReader;
            _vendorReader = null;
            ThreadPool.QueueUserWorkItem(_ => reader.Dispose());
        }

        if (_mouseHook != null)
        {
            _mouseHook.Failed -= OnMouseHookFailed;
            LowLevelMouseHook hook = _mouseHook;
            _mouseHook = null;
            ThreadPool.QueueUserWorkItem(_ => hook.Dispose());
        }

        _client?.Dispose();
        _client = null;
    }

    private void FlushPending()
    {
        foreach (MappedInputAction action in _runtime.DrainActions())
        {
            _actionTrace.AppendLine(
                $"{DateTime.Now:HH:mm:ss.fff} action b={action.ButtonIndex} " +
                $"p={action.UsagePage} u=0x{action.UsageId:X2} press={action.IsPress}");
            SafeSend(action);
        }

        FlushTraceToFile();
    }

    private void FlushTraceToFile()
    {
        if (_actionTrace.Length == 0)
        {
            return;
        }

        try
        {
            string path = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WoWWirelessStudio", "mapping-trace.txt");
            System.IO.File.AppendAllText(path, _actionTrace.ToString());
            _actionTrace.Clear();
        }
        catch (Exception ex)
        {
            LastError = "trace: " + ex.Message;
        }
    }

    private void SafeSend(MappedInputAction action)
    {
        try
        {
            _sink.Send(action);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            _actionTrace.AppendLine(
                $"{DateTime.Now:HH:mm:ss.fff} SEND_FAIL {ex.Message}");
        }
    }

    public void Dispose()
    {
        Thread? thread;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _cancellation?.Cancel();
            thread = _thread;
        }

        thread?.Join(TimeSpan.FromSeconds(3));
        lock (_gate)
        {
            foreach (MappedInputAction action in _runtime.InvalidateSession())
            {
                SafeSend(action);
            }

            CloseClient();
            _cancellation?.Dispose();
            _cancellation = null;
            _thread = null;
        }
    }
}
