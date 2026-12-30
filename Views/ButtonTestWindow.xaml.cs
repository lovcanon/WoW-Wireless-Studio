using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WoWWirelessStudio.Models;
using WoWWirelessStudio.Services;
using WoWWirelessStudio.Services.Native;
using Localization = WoWWirelessStudio.Services.Localization;

namespace WoWWirelessStudio.Views;

public partial class ButtonTestWindow : Window
{
    private const int LogCapacity = 200;
    private const ushort SteelSeriesVid = 0x1038;

    private readonly ButtonTestDetector _detector;
    private readonly SteelSeriesDeviceService? _deviceService;
    private readonly ObservableCollection<string> _log = new();
    private readonly Dictionary<ushort, int> _keyToButton = new();
    private readonly HashSet<ushort> _ambiguousKeys = new();
    private RawInputTestListener? _listener;
    private HidButtonTestSource? _hidSource;
    private readonly HashSet<int> _hidPressed = new();
    private readonly Dictionary<int, long> _hidReleaseDue = new();
    private int _cpiCount;
    private uint _lastCpiLevel = uint.MaxValue;
    private DateTime _lastCpiPoll = DateTime.MinValue;
    private bool _cpiPollBroken;
    private bool _windowClosed;
    private bool _mappingSuspended;
    private bool _nativeKeyMirror;

    public bool IsPrewarm { get; set; }
    public event EventHandler<uint>? CpiStageChanged;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const int WmWindowPosChanging = 0x0046;
    private const int SwpShowWindow = 0x0040;
    private const int SwpHideWindow = 0x0080;
    private const int SwShow = 5;
    private bool _allowShow = true;
    private System.Windows.Threading.DispatcherTimer? _showFallbackTimer;

    private void ShowAfterRender()
    {
        if (_windowClosed)
        {
            return;
        }

        _allowShow = true;
        _showFallbackTimer?.Stop();
        ShowWindow(new WindowInteropHelper(this).Handle, SwShow);
    }

    private bool _calibrating;
    private readonly Dictionary<int, int> _learnedBits = new();
    private int _lastVendorBitmap = -1;
    private readonly ObservableCollection<string> _rawLog = new();
    private int[]? _pendingBitMap;
    private int _wheelUpCount;
    private int _wheelDownCount;
    private int _wheelJumpCount;
    private int _lastWheelDirection;
    private long _lastWheelTimestamp;

    public ButtonTestWindow(
        IEnumerable<ButtonMapping> mappings,
        SteelSeriesDeviceService? deviceService = null)
    {
        InitializeComponent();

        _deviceService = deviceService;
        _detector = new ButtonTestDetector(
            mappings.Select(mapping => (mapping.Index, mapping.Name)));
        BuildKeyReverseMap(mappings);

        StatsGrid.ItemsSource = _detector.Stats;
        EventLog.ItemsSource = _log;
        RawLog.ItemsSource = _rawLog;
        TestDiagram.TestMode = true;
        LoadVendorCalibration();

        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;

            if (HwndSource.FromHwnd(handle)
                is { CompositionTarget: { } compositionTarget })
            {
                compositionTarget.BackgroundColor =
                    (Color)ColorConverter.ConvertFromString("#08090D");
            }

            if (!IsPrewarm)
            {
                _allowShow = false;
                if (HwndSource.FromHwnd(handle) is { } source)
                {
                    source.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
                    {
                        if (msg == WmWindowPosChanging && !_allowShow)
                        {
                            int flagsOffset = IntPtr.Size == 8 ? 32 : 24;
                            int flags = Marshal.ReadInt32(l, flagsOffset);
                            flags &= ~SwpShowWindow;
                            flags |= SwpHideWindow;
                            Marshal.WriteInt32(l, flagsOffset, flags);
                        }
                        return IntPtr.Zero;
                    });
                }

                _showFallbackTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(10)
                };
                _showFallbackTimer.Tick += (_, _) =>
                {
                    if (!_allowShow)
                    {
                        ShowAfterRender();
                    }
                };
                _showFallbackTimer.Start();

                AttachListener();
            }
        };
        ContentRendered += (_, _) =>
        {
            if (!IsPrewarm)
            {
                var showTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(150)
                };
                showTimer.Tick += (_, _) =>
                {
                    showTimer.Stop();
                    ShowAfterRender();
                };
                showTimer.Start();
            }
        };
        Closed += (_, _) =>
        {
            _windowClosed = true;
            _showFallbackTimer?.Stop();
            CompositionTarget.Rendering -= OnRendering;
            _watchdogTimer?.Stop();
            _listener?.Dispose();
            _listener = null;
            _hidSource?.Dispose();
            _hidSource = null;
            if (_mappingSuspended)
            {
                _mappingSuspended = false;
                _deviceService?.ResumeIndependentMappingSession();
            }
        };

        PreviewMouseRightButtonUp += (_, args) => args.Handled = true;
        PreviewMouseDown += (_, args) =>
        {
            if (args.ChangedButton == MouseButton.Middle)
            {
                args.Handled = true;
            }
        };
        CommandBindings.Add(new CommandBinding(
            NavigationCommands.BrowseBack,
            (_, args) => args.Handled = true,
            (_, args) => args.CanExecute = true));
        CommandBindings.Add(new CommandBinding(
            NavigationCommands.BrowseForward,
            (_, args) => args.Handled = true,
            (_, args) => args.CanExecute = true));

        ApplyLanguage();
        UpdateWheelCounts();
        UpdateCoverage();
    }

    private void BuildKeyReverseMap(IEnumerable<ButtonMapping> mappings)
    {
        _keyToButton.Clear();
        _ambiguousKeys.Clear();

        foreach (var mapping in mappings)
        {
            if (mapping.IsDisabled || mapping.TargetUsagePage != 7)
            {
                continue;
            }

            if (!SendInputOutputSink.TryGetVirtualKey(mapping.TargetUsageId, out ushort virtualKey))
            {
                continue;
            }

            if (_keyToButton.TryGetValue(virtualKey, out int existing) && existing != mapping.Index)
            {
                _ambiguousKeys.Add(virtualKey);
            }
            else
            {
                _keyToButton[virtualKey] = mapping.Index;
            }
        }

        foreach (var virtualKey in _ambiguousKeys)
        {
            _keyToButton.Remove(virtualKey);
        }
    }

    private void AttachListener()
    {
        var handle = new WindowInteropHelper(this).Handle;
        try
        {
            _listener = new RawInputTestListener();
            _listener.DeviceFilter = IsTrackedDevice;
            _listener.MouseButton += OnMouseButton;
            _listener.KeyboardKey += OnKeyboardKey;
            _listener.Wheel += OnWheel;
            _listener.Attach(handle);
        }
        catch (Exception error)
        {
            _listener?.Dispose();
            _listener = null;
            FooterHint.Text = Localization.Format("ButtonTest.CaptureFailed", error.Message);
        }

        UpdateCaptureModeText();
        System.Threading.Tasks.Task.Run(() =>
        {
            if (_deviceService != null)
            {
                _deviceService.SuspendIndependentMappingSession();
                _mappingSuspended = true;
            }

            HidButtonTestSource? source = HidButtonTestSource.TryOpen();

            Dispatcher.BeginInvoke(() => AttachHidSource(source));
        });
    }

    private void AttachHidSource(HidButtonTestSource? source)
    {
        if (!IsLoaded)
        {
            source?.Dispose();
            return;
        }

        _hidSource = source;
        if (_hidSource == null)
        {
            return;
        }

        _nativeKeyMirror = _deviceService?.IsNativeTransport == true;
        if (_nativeKeyMirror && _deviceService != null)
        {
            _hidSource.VendorMirrorProvider = () => _deviceService.DrainNativeKeyStates();
        }
        else if (_deviceService != null)
        {
            _rawLog.Insert(0, DateTime.Now.ToString("HH:mm:ss.fff") +
                "  side buttons: SteelBus mirror unavailable, falling back to keyboard synthesis");
        }

        _hidSource.Button += OnHidButton;
        _hidSource.Wheel += OnHidWheel;
        _hidSource.TiltWheel += OnHidTilt;
        _hidSource.VendorReport += OnVendorReport;
        _hidSource.ControlReport += OnControlReport;

        if (_hidSource.VendorLayoutInferred)
        {
            _log.Insert(0, Localization.T("ButtonTest.VendorInferred"));
            TrimLog();
        }

        if (_pendingBitMap != null)
        {
            if (_pendingBitPositions != null)
            {
                _hidSource.SetVendorBitMap(_pendingBitMap, _pendingBitPositions);
            }
            else
            {
                _hidSource.SetVendorBitMap(_pendingBitMap);
            }
            _pendingBitMap = null;
            _pendingBitPositions = null;
        }

        _hidSource.StartBackgroundPump();
        CompositionTarget.Rendering += OnRendering;
        UpdateCaptureModeText();
        StartInputWatchdog();
    }

    private System.Windows.Threading.DispatcherTimer? _watchdogTimer;

    private void StartInputWatchdog()
    {
        _watchdogTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(8)
        };
        _watchdogTimer.Tick += (_, _) =>
        {
            _hidSource?.DrainEvents();
            PollCpi();
        };
        _watchdogTimer.Start();
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (_hidSource == null)
        {
            return;
        }

        _hidSource.DrainEvents();
        PollCpi();
    }

    private void OnHidButton(int index, bool isDown, long timestamp)
    {
        if (isDown)
        {
            if (!_hidPressed.Add(index))
            {
                return;
            }

            _hidReleaseDue.Remove(index);
            ProcessButton(index, true, timestamp);
        }
        else if (_hidPressed.Remove(index))
        {
            ProcessButton(index, false, timestamp);
        }
    }

    private void OnHidWheel(int direction, long timestamp)
    {
        OnWheel(direction, timestamp);
    }

    private void OnHidTilt(int direction, long timestamp)
    {
        TestDiagram.PulseButton(direction > 0 ? 10 : 9);
    }

    private byte _lastCpiStageValue = byte.MaxValue;
    private long _lastCpiFeedback;

    private void OnControlReport(byte[] report)
    {
        byte stage = report[1];
        if (stage != 0 &&
            _lastCpiStageValue != byte.MaxValue &&
            stage != _lastCpiStageValue)
        {
            RegisterCpiPress(stage);
        }
        _lastCpiStageValue = stage;

        _rawLog.Insert(0, DateTime.Now.ToString("HH:mm:ss.fff") + "  MI00 " + Convert.ToHexString(report));
        while (_rawLog.Count > 100)
        {
            _rawLog.RemoveAt(_rawLog.Count - 1);
        }
    }

    private void RegisterCpiPress(uint stage)
    {
        long now = Stopwatch.GetTimestamp();
        if (now - _lastCpiFeedback < (long)(0.12 * Stopwatch.Frequency))
        {
            return;
        }
        _lastCpiFeedback = now;

        _cpiCount++;
        CpiCount.Text = _cpiCount.ToString();
        TestDiagram.PulseDpi();
        _log.Insert(0, Localization.Format(
            "ButtonTest.Log.Cpi", DateTime.Now.ToString("HH:mm:ss.fff")));
        TrimLog();
        CpiStageChanged?.Invoke(this, stage);
    }

    private void PollCpi()
    {
        if (_windowClosed || _deviceService == null)
        {
            return;
        }

        if (_cpiPollInFlight ||
            DateTime.UtcNow - _lastCpiPoll < TimeSpan.FromMilliseconds(50))
        {
            return;
        }

        _lastCpiPoll = DateTime.UtcNow;
        var service = _deviceService;
        _cpiPollInFlight = true;
        System.Threading.Tasks.Task.Run(() =>
        {
            var result = service.ReadCpiLevel();
            Dispatcher.BeginInvoke(() =>
            {
                _cpiPollInFlight = false;
                if (_windowClosed)
                {
                    return;
                }

                if (!result.Ok)
                {
                    if (result.Error != null && !_cpiPollBroken)
                    {
                        _cpiPollBroken = true;
                        _log.Insert(0, Localization.Format("ButtonTest.CpiPollFailed", result.Error));
                        TrimLog();
                    }
                    return;
                }

                if (_cpiPollBroken)
                {
                    _cpiPollBroken = false;
                    _log.Insert(0, Localization.T("ButtonTest.CpiPollRestored"));
                    TrimLog();
                }

                uint level = result.Level;
                uint previous = _lastCpiLevel;
                if (level != 0 && previous != uint.MaxValue && level != previous)
                {
                    RegisterCpiPress(level);
                }

                if (level != previous)
                {
                    _rawLog.Insert(0, DateTime.Now.ToString("HH:mm:ss.fff") +
                        $"  CPI level {previous} -> {level}");
                    while (_rawLog.Count > 100)
                    {
                        _rawLog.RemoveAt(_rawLog.Count - 1);
                    }
                }
                _lastCpiLevel = level;
            });
        });
    }

    private bool _cpiPollInFlight;

    private void OnVendorReport(byte[] report)
    {
        if (report.Length < 2)
        {
            return;
        }

        int bitmap = report[1] | (report.Length > 2 ? report[2] << 8 : 0);
        int previous = _lastVendorBitmap < 0 ? 0 : _lastVendorBitmap;
        int newlyPressed = bitmap & ~previous;
        if (bitmap == _lastVendorBitmap)
        {
            return;
        }
        _lastVendorBitmap = bitmap;

        _rawLog.Insert(0, DateTime.Now.ToString("HH:mm:ss.fff") + "  MI02 " + Convert.ToHexString(report));
        while (_rawLog.Count > 100)
        {
            _rawLog.RemoveAt(_rawLog.Count - 1);
        }

        if (!_calibrating)
        {
            return;
        }

        for (int bit = 0; bit < 16; bit++)
        {
            if ((newlyPressed & (1 << bit)) != 0 && !_learnedBits.ContainsKey(bit))
            {
                _learnedBits[bit] = _calibrateStep;
                _log.Insert(0, Localization.Format(
                    "ButtonTest.CalibrateLearned", bit, _calibrateStep));
                _calibrateStep++;
                if (_calibrateStep > 14)
                {
                    FinishCalibration();
                    return;
                }
                if (_hidSource != null)
                {
                    (int[] buttons, int[] positions) = BuildLearnedPairs();
                    _hidSource.SetVendorBitMap(buttons, positions);
                }
                _log.Insert(0, Localization.Format("ButtonTest.CalibratePrompt", _calibrateStep));
            }
        }
        TrimLog();
    }

    private void Calibrate_Click(object sender, RoutedEventArgs e)
    {
        if (_hidSource == null || !_hidSource.VendorReaderAvailable)
        {
            return;
        }

        if (!_calibrating)
        {
            _calibrating = true;
            _learnedBits.Clear();
            _calibrateStep = 6;
            CalibrateButton.Content = Localization.T("ButtonTest.CalibrateFinish");
            _log.Insert(0, Localization.Format("ButtonTest.CalibratePrompt", _calibrateStep));
            TrimLog();
            return;
        }

        FinishCalibration();
    }

    private int _calibrateStep;

    private (int[] Buttons, int[] Positions) BuildLearnedPairs()
    {
        var ordered = _learnedBits.OrderBy(pair => pair.Key).ToList();
        return (
            ordered.Select(pair => pair.Value).ToArray(),
            ordered.Select(pair => pair.Key).ToArray());
    }

    private void FinishCalibration()
    {
        _calibrating = false;
        CalibrateButton.Content = Localization.T("ButtonTest.Calibrate");
        if (_learnedBits.Count == 0 || _hidSource == null)
        {
            _log.Insert(0, Localization.T("ButtonTest.CalibrateNone"));
            TrimLog();
            return;
        }

        (int[] buttons, int[] positions) = BuildLearnedPairs();
        _hidSource.SetVendorBitMap(buttons, positions);
        SaveVendorCalibration(buttons, positions);
        _log.Insert(0, Localization.Format("ButtonTest.CalibrateDone", _learnedBits.Count));
        TrimLog();
    }

    private static string CalibrationPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WoWWirelessStudio", "vendor_bit_map.json");

    private void LoadVendorCalibration()
    {
        try
        {
            if (System.IO.File.Exists(CalibrationPath))
            {
                var saved = System.Text.Json.JsonSerializer.Deserialize<VendorCalibration>(
                    System.IO.File.ReadAllText(CalibrationPath));
                if (saved is { Buttons.Length: > 0 } &&
                    saved.Positions != null &&
                    saved.Positions.Length == saved.Buttons.Length)
                {
                    _pendingBitMap = saved.Buttons;
                    _pendingBitPositions = saved.Positions;
                }
            }
        }
        catch
        {
        }
    }

    private int[]? _pendingBitPositions;

    private sealed record VendorCalibration(int[] Buttons, int[] Positions);

    private void SaveVendorCalibration(int[] buttons, int[] positions)
    {
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(CalibrationPath)!);
            System.IO.File.WriteAllText(
                CalibrationPath,
                System.Text.Json.JsonSerializer.Serialize(new VendorCalibration(buttons, positions)));
        }
        catch
        {
        }
    }

    private void UpdateCaptureModeText()
    {
        CaptureModeText.Text = Localization.T(
            _hidSource != null ? "ButtonTest.CaptureDriver" : "ButtonTest.CaptureRaw");
        CaptureModeText.Foreground = (Brush)FindResource(
            _hidSource != null ? "SuccessBrush" : "MutedBrush");
    }

    private bool IsTrackedDevice(IntPtr device)
    {
        if (DeviceFilterBox?.IsChecked != true)
        {
            return true;
        }

        return RawInputTestListener.TryGetDeviceVidPid(device, out ushort vid, out _) &&
               vid == SteelSeriesVid;
    }

    private void OnMouseButton(int index, bool isDown, long timestamp)
    {
        ProcessButton(index, isDown, timestamp);
    }

    private void OnKeyboardKey(ushort virtualKey, bool isDown, bool isExtended, long timestamp)
    {
        if (_keyToButton.TryGetValue(virtualKey, out int index))
        {
            if (!isDown && (_hidSource is { VendorReaderAvailable: true } || _nativeKeyMirror) && index >= 6 &&
                !_hidPressed.Contains(index) && !_hidReleaseDue.ContainsKey(index))
            {
                ProcessButton(index, true, timestamp - (long)(0.040 * Stopwatch.Frequency), "kb-synth");
            }

            ProcessButton(index, isDown, timestamp, "kb");
        }
    }

    private void ProcessButton(int index, bool isDown, long timestamp, string source = "hid")
    {
        bool vendorDirect = (_hidSource is { VendorReaderAvailable: true } || _nativeKeyMirror) && index >= 6;
        if (!vendorDirect && _hidSource != null && isDown && _hidPressed.Contains(index))
        {
            return;
        }

        if (vendorDirect && !isDown &&
            (_hidPressed.Contains(index) || _hidReleaseDue.ContainsKey(index)))
        {
            return;
        }

        var testEvent = isDown
            ? _detector.OnButtonDown(index, timestamp)
            : _detector.OnButtonUp(index, timestamp);

        TestDiagram.SetPressed(index, isDown);

        if (index >= 6)
        {
            double arrivalMs = (Stopwatch.GetTimestamp() - timestamp) * 1000.0 / Stopwatch.Frequency;
            _rawLog.Insert(0, DateTime.Now.ToString("HH:mm:ss.fff") +
                $"  btn{index} {(isDown ? "down" : "up")} src={source} vendorDirect={vendorDirect} " +
                $"arrival={arrivalMs:F1}ms mapping={(_mappingSuspended ? "suspended" : "active")}");
            while (_rawLog.Count > 100)
            {
                _rawLog.RemoveAt(_rawLog.Count - 1);
            }
        }

        if (testEvent == null)
        {
            return;
        }

        if (testEvent.Kind == ButtonTestEventKind.Fault)
        {
            TestDiagram.FlashFault(index);
        }

        double latencyMs = (Stopwatch.GetTimestamp() - timestamp) * 1000.0 / Stopwatch.Frequency;
        if (latencyMs > 5)
        {
            _rawLog.Insert(0, DateTime.Now.ToString("HH:mm:ss.fff") +
                $"  btn{index} {(isDown ? "down" : "up")} lag={latencyMs:F1}ms");
            while (_rawLog.Count > 100)
            {
                _rawLog.RemoveAt(_rawLog.Count - 1);
            }
        }

        AppendLog(testEvent);
        UpdateCoverage();
    }

    private void OnWheel(int direction, long timestamp)
    {
        TestDiagram.PulseButton(3);
        if (direction > 0)
        {
            _wheelUpCount++;
        }
        else
        {
            _wheelDownCount++;
        }

        double elapsedMs = _lastWheelTimestamp == 0
            ? double.MaxValue
            : (timestamp - _lastWheelTimestamp) * 1000.0 / Stopwatch.Frequency;
        if (_lastWheelDirection != 0 && direction != _lastWheelDirection && elapsedMs < 120)
        {
            _wheelJumpCount++;
            _log.Insert(0, Localization.Format("ButtonTest.Log.WheelJump", DateTime.Now.ToString("HH:mm:ss.fff")));
            TrimLog();
        }

        _lastWheelDirection = direction;
        _lastWheelTimestamp = timestamp;
        UpdateWheelCounts();
        _log.Insert(0, Localization.Format(
            "ButtonTest.Log.Wheel",
            DateTime.Now.ToString("HH:mm:ss.fff"),
            Localization.T(direction > 0 ? "ButtonTest.WheelDirUp" : "ButtonTest.WheelDirDown")));
        TrimLog();
    }

    private void AppendLog(ButtonTestEvent testEvent)
    {
        var name = _detector.Stats.FirstOrDefault(stat => stat.Index == testEvent.Index)?.DisplayName
                   ?? testEvent.Index.ToString();
        var time = DateTime.Now.ToString("HH:mm:ss.fff");

        string entry = testEvent.Kind switch
        {
            ButtonTestEventKind.Fault => Localization.Format(
                "ButtonTest.Log.Fault", time, name, testEvent.IntervalMs ?? 0),
            ButtonTestEventKind.DoubleClick => Localization.Format(
                "ButtonTest.Log.Double", time, name, testEvent.IntervalMs ?? 0),
            ButtonTestEventKind.Release => Localization.Format(
                "ButtonTest.Log.Release", time, name, testEvent.HoldMs ?? 0),
            _ => Localization.Format("ButtonTest.Log.Press", time, name)
        };

        _log.Insert(0, entry);
        TrimLog();
    }

    private void TrimLog()
    {
        while (_log.Count > LogCapacity)
        {
            _log.RemoveAt(_log.Count - 1);
        }
    }

    private void UpdateWheelCounts()
    {
        WheelUpCount.Text = _wheelUpCount.ToString();
        WheelDownCount.Text = _wheelDownCount.ToString();
        WheelJumpCount.Text = _wheelJumpCount.ToString();
    }

    private void UpdateCoverage()
    {
        int tested = _detector.Stats.Count(stat => stat.Index <= 10 && stat.IsTested);
        CoverageText.Text = Localization.Format("ButtonTest.Coverage", tested, 10);
    }

    private void ResetTest_Click(object sender, RoutedEventArgs e)
    {
        _detector.Reset();
        TestDiagram.ClearTestStates();
        _log.Clear();
        _wheelUpCount = 0;
        _wheelDownCount = 0;
        _wheelJumpCount = 0;
        _cpiCount = 0;
        CpiCount.Text = "0";
        _hidPressed.Clear();
        _hidReleaseDue.Clear();
        _lastWheelDirection = 0;
        _lastWheelTimestamp = 0;
        UpdateWheelCounts();
        UpdateCoverage();
    }

    private void Threshold_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_detector != null)
        {
            _detector.FaultThresholdMs = e.NewValue;
        }

        if (ThresholdValue != null)
        {
            ThresholdValue.Text = Localization.Format("ButtonTest.ThresholdValue", (int)e.NewValue);
        }
    }

    private void DeviceFilter_Changed(object sender, RoutedEventArgs e)
    {
        UpdateDeviceFilter();
    }

    private void UpdateDeviceFilter()
    {
        if (_listener == null)
        {
            return;
        }

        _listener.DeviceFilter = IsTrackedDevice;
        _listener.ClearDeviceFilterCache();
    }

    public void ApplyLanguage()
    {
        Title = Localization.T("ButtonTest.Title");
        HeaderText.Text = Localization.T("ButtonTest.Title");
        InstructionText.Text = Localization.T("ButtonTest.Instructions");
        DeviceFilterLabel.Text = Localization.T("ButtonTest.DeviceFilter");
        CalibrateButton.Content = Localization.T(
            _calibrating ? "ButtonTest.CalibrateFinish" : "ButtonTest.Calibrate");
        EventLogTab.Content = Localization.T("ButtonTest.LogTitle");
        RawLogTab.Content = Localization.T("ButtonTest.RawLog");
        UpdateLogTabStyles();
        ResetTestButton.Content = Localization.T("ButtonTest.Reset");
        WheelUpLabel.Text = Localization.T("ButtonTest.WheelUp");
        WheelDownLabel.Text = Localization.T("ButtonTest.WheelDown");
        WheelJumpLabel.Text = Localization.T("ButtonTest.WheelJumps");
        CpiLabel.Text = Localization.T("ButtonTest.CpiButton");
        StatsTitle.Text = Localization.T("ButtonTest.StatsTitle");
        ColumnButton.Header = Localization.T("ButtonTest.Col.Button");
        ColumnClicks.Header = Localization.T("ButtonTest.Col.Clicks");
        ColumnDouble.Header = Localization.T("ButtonTest.Col.Double");
        ColumnFaults.Header = Localization.T("ButtonTest.Col.Faults");
        ColumnLastInterval.Header = Localization.T("ButtonTest.Col.LastGap");
        ColumnMinInterval.Header = Localization.T("ButtonTest.Col.MinGap");
        ColumnHold.Header = Localization.T("ButtonTest.Col.Hold");
        ThresholdLabel.Text = Localization.T("ButtonTest.Threshold");
        ThresholdValue.Text = Localization.Format("ButtonTest.ThresholdValue", (int)ThresholdSlider.Value);
        FooterHint.Text = Localization.T("ButtonTest.FooterHint");
        TestDiagram.ApplyLanguage();
        UpdateCaptureModeText();
        StatsGrid.Items.Refresh();
        UpdateCoverage();
    }

    private bool _rawTabActive;

    private void EventLogTab_Click(object sender, RoutedEventArgs e)
    {
        _rawTabActive = false;
        EventLog.Visibility = Visibility.Visible;
        RawLog.Visibility = Visibility.Collapsed;
        UpdateLogTabStyles();
    }

    private void RawLogTab_Click(object sender, RoutedEventArgs e)
    {
        _rawTabActive = true;
        EventLog.Visibility = Visibility.Collapsed;
        RawLog.Visibility = Visibility.Visible;
        UpdateLogTabStyles();
    }

    private void UpdateLogTabStyles()
    {
        var selectedBackground = (Brush)FindResource("AccentSoftBrush");
        var selectedForeground = (Brush)FindResource("AccentBrush");
        var normalBackground = (Brush)FindResource("SurfaceBrush");
        var normalForeground = (Brush)FindResource("MutedBrush");

        EventLogTab.Background = _rawTabActive ? normalBackground : selectedBackground;
        EventLogTab.Foreground = _rawTabActive ? normalForeground : selectedForeground;
        RawLogTab.Background = _rawTabActive ? selectedBackground : normalBackground;
        RawLogTab.Foreground = _rawTabActive ? selectedForeground : normalForeground;
    }
}
