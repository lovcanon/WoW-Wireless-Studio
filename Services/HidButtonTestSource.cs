using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using WoWWirelessStudio.Services.Native;

namespace WoWWirelessStudio.Services;

/// <summary>
/// Test-page input source backed by the WowWirelessControl observation
/// channel. Pumps MI_01 (standard mouse, buttons 1..5) and MI_02 (vendor
/// buttons, inferred layout) reports, diffs full button bitmasks into
/// edge events, and surfaces raw report hex for on-device calibration.
/// All events fire on the thread that calls <see cref="Pump"/>.
/// </summary>
public sealed class HidButtonTestSource : IDisposable
{
    private readonly HidObservationClient? _client;
    private readonly VendorHidButtonReader? _vendorReader;
    private readonly StandardMouseReportParser _mouseParser = new();
    private readonly VendorButtonReportParser _vendorParser = new();
    private readonly Dictionary<int, bool> _buttonStates = new();
    private readonly ConcurrentQueue<(int Index, bool IsDown, long Timestamp)> _edges = new();
    private readonly ConcurrentQueue<(int Direction, long Timestamp)> _wheels = new();
    private readonly ConcurrentQueue<(int Direction, long Timestamp)> _tilts = new();
    private readonly ConcurrentQueue<byte[]> _vendorReports = new();
    private readonly ConcurrentQueue<byte[]> _controlReports = new();
    private Thread? _pumpThread;
    private volatile bool _pumpRunning;

    public event Action<int, bool, long>? Button;
    public event Action<int, long>? Wheel;
    public event Action<int, long>? TiltWheel;
    public event Action<string>? Activity;
    public event Action<byte[]>? VendorReport;
    public event Action<byte[]>? ControlReport;

    public bool VendorReaderAvailable => _vendorReader != null;

    public void StartBackgroundPump()
    {
        if (_pumpThread != null)
        {
            return;
        }

        _pumpRunning = true;
        _pumpThread = new Thread(() =>
        {
            while (_pumpRunning)
            {
                try
                {
                    Pump();
                }
                catch
                {
                    return;
                }

                Thread.Sleep(2);
            }
        })
        {
            IsBackground = true,
            Name = "WoWWireless button test HID pump"
        };
        _pumpThread.Start();
    }

    public void DrainEvents()
    {
        while (_edges.TryDequeue(out var edge))
        {
            Button?.Invoke(edge.Index, edge.IsDown, edge.Timestamp);
        }

        while (_wheels.TryDequeue(out var wheel))
        {
            Wheel?.Invoke(wheel.Direction, wheel.Timestamp);
        }

        while (_tilts.TryDequeue(out var tilt))
        {
            TiltWheel?.Invoke(tilt.Direction, tilt.Timestamp);
        }

        while (_vendorReports.TryDequeue(out byte[]? report))
        {
            if (report != null)
            {
                VendorReport?.Invoke(report);
            }
        }

        while (_controlReports.TryDequeue(out byte[]? report))
        {
            if (report != null)
            {
                ControlReport?.Invoke(report);
            }
        }
    }

    public void SetVendorBitMap(int[] bitToButtonIndex)
    {
        _vendorReader?.SetBitMap(bitToButtonIndex);
        ResetVendorStates();
    }

    public void SetVendorBitMap(int[] bitToButtonIndex, int[] bitPositions)
    {
        _vendorReader?.SetBitMap(bitToButtonIndex, bitPositions);
        ResetVendorStates();
    }

    private void ResetVendorStates()
    {
        _resetVendorRequested = true;
    }

    private volatile bool _resetVendorRequested;

    private HidButtonTestSource(HidObservationClient? client, VendorHidButtonReader? vendorReader)
    {
        _client = client;
        _vendorReader = vendorReader;
    }

    public static HidButtonTestSource? TryOpen()
    {
        HidObservationClient? client = null;
        try
        {
            client = HidObservationClient.Open();
        }
        catch
        {
        }

        VendorHidButtonReader? vendorReader = null;
        try
        {
            vendorReader = VendorHidButtonReader.Open();
        }
        catch
        {
        }

        if (client == null && vendorReader == null)
        {
            return null;
        }

        return new HidButtonTestSource(client, vendorReader);
    }

    public static HidButtonTestSource? TryOpenShared()
    {
        HidObservationClient? client = null;
        try
        {
            client = HidObservationClient.Open();
        }
        catch
        {
        }

        if (client == null)
        {
            return null;
        }

        return new HidButtonTestSource(client, null);
    }

    public Func<IReadOnlyList<ButtonState>>? VendorMirrorProvider { get; set; }

    public bool VendorLayoutInferred => _vendorParser.IsInferredLayout;

    public IReadOnlyDictionary<int, bool> CurrentStates =>
        new Dictionary<int, bool>(_buttonStates);

    public void Pump()
    {
        if (_resetVendorRequested)
        {
            _resetVendorRequested = false;
            foreach (int key in _buttonStates.Keys.Where(key => key >= 6).ToList())
            {
                _buttonStates[key] = false;
            }
        }

        if (_client != null)
        {
            foreach (HidObservation observation in _client.ReadObservations())
            {
                if (observation.Target == HidObservationTarget.Mi00 &&
                    observation.Status == 0 &&
                    observation.Data.Length >= 3)
                {
                    _controlReports.Enqueue(observation.Data);
                }

                if (observation.Target != HidObservationTarget.Mi01 ||
                    observation.SourceStage != 2 ||
                    observation.Data.Length == 0)
                {
                    continue;
                }

                Activity?.Invoke(
                    $"MI01 seq={observation.Sequence} data={Convert.ToHexString(observation.Data)}");

                if (_mouseParser.TryParse(observation, out IReadOnlyList<ButtonState> mouseStates))
                {
                    ApplyStates(mouseStates);
                    EmitWheel(observation);
                }
            }
        }

        if (_vendorReader != null)
        {
            IReadOnlyList<ButtonState> vendorStates = _vendorReader.DrainStates();
            if (vendorStates.Count > 0)
            {
                ApplyStates(vendorStates);
            }

            foreach (byte[] report in _vendorReader.DrainRawReports())
            {
                _vendorReports.Enqueue(report);
            }
        }
        else if (VendorMirrorProvider is { } provider)
        {
            IReadOnlyList<ButtonState> mirrored = provider();
            if (mirrored.Count > 0)
            {
                ApplyStates(mirrored);
            }
        }
    }

    public string ReadStatsSummary()
    {
        if (_client == null)
        {
            return "observation channel unavailable";
        }

        HidObservationStats stats = _client.ReadStats();
        return $"bound MI01={stats.BoundMi01} MI02={stats.BoundMi02} " +
            $"captured MI01={stats.Mi01Captured} MI02={stats.Mi02Captured}";
    }

    public void Dispose()
    {
        _pumpRunning = false;
        _pumpThread?.Join(TimeSpan.FromMilliseconds(200));
        _vendorReader?.Dispose();
        _client?.Dispose();
    }

    private void ApplyStates(IReadOnlyList<ButtonState> states)
    {
        foreach (ButtonState state in states)
        {
            bool wasDown = _buttonStates.TryGetValue(state.ButtonIndex, out bool previous) &&
                previous;
            if (wasDown == state.IsDown)
            {
                continue;
            }

            _buttonStates[state.ButtonIndex] = state.IsDown;
            _edges.Enqueue((state.ButtonIndex, state.IsDown, Stopwatch.GetTimestamp()));
        }
    }

    private void EmitWheel(HidObservation observation)
    {
        if (observation.Data.Length >= 4)
        {
            int wheel = (sbyte)observation.Data[3];
            if (wheel != 0)
            {
                _wheels.Enqueue((Math.Sign(wheel), Stopwatch.GetTimestamp()));
            }
        }

        if (observation.Data.Length >= 5)
        {
            int tilt = (sbyte)observation.Data[4];
            if (tilt != 0)
            {
                _tilts.Enqueue((Math.Sign(tilt), Stopwatch.GetTimestamp()));
            }
        }
    }
}
