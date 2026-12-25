using System.Diagnostics;
using WoWWirelessStudio.Models;

namespace WoWWirelessStudio.Services;

public enum ButtonTestEventKind
{
    Press,
    Release,
    DoubleClick,
    Fault
}

public sealed record ButtonTestEvent(
    int Index,
    ButtonTestEventKind Kind,
    double? IntervalMs,
    double? HoldMs);

public sealed class ButtonTestDetector
{
    private readonly Dictionary<int, ButtonTestStats> _stats;
    private readonly List<ButtonTestStats> _orderedStats;

    public ButtonTestDetector(IEnumerable<ButtonMapping> mappings)
        : this(mappings.Select(mapping => (mapping.Index, mapping.Name)))
    {
    }

    public ButtonTestDetector(IEnumerable<(int Index, string Name)> buttons)
    {
        _stats = new Dictionary<int, ButtonTestStats>();
        foreach ((int index, string name) in buttons)
        {
            _stats[index] = new ButtonTestStats(index, name);
        }

        _orderedStats = _stats.Values.OrderBy(stats => stats.Index).ToList();
    }

    public IReadOnlyList<ButtonTestStats> Stats => _orderedStats;

    public double FaultThresholdMs { get; set; } = 80;

    public double ChatterThresholdMs { get; set; } = 30;

    public double DeliberateMaxMs { get; set; } = 500;

    public ButtonTestEvent? OnButtonDown(int index, long timestamp)
    {
        if (!_stats.TryGetValue(index, out ButtonTestStats? stats) || stats.IsPressed)
        {
            return null;
        }

        double? intervalMs = stats.LastDownTimestamp == 0
            ? null
            : TicksToMs(timestamp - stats.LastDownTimestamp);
        double? releaseGapMs = stats.LastUpTimestamp == 0
            ? null
            : TicksToMs(timestamp - stats.LastUpTimestamp);

        stats.IsPressed = true;
        stats.LastDownTimestamp = timestamp;
        if (intervalMs.HasValue)
        {
            stats.LastIntervalMs = intervalMs;
            if (!stats.MinIntervalMs.HasValue || intervalMs < stats.MinIntervalMs)
            {
                stats.MinIntervalMs = intervalMs;
            }
        }

        bool isFault =
            (intervalMs.HasValue && intervalMs.Value < FaultThresholdMs) ||
            (releaseGapMs.HasValue && releaseGapMs.Value < ChatterThresholdMs);
        if (isFault)
        {
            stats.Faults++;
            stats.FaultStreak++;
            return new ButtonTestEvent(index, ButtonTestEventKind.Fault, releaseGapMs ?? intervalMs, null);
        }

        stats.FaultStreak = 0;
        if (intervalMs.HasValue &&
            intervalMs.Value >= FaultThresholdMs &&
            intervalMs.Value <= DeliberateMaxMs)
        {
            stats.DoubleClicks++;
            return new ButtonTestEvent(index, ButtonTestEventKind.DoubleClick, intervalMs, null);
        }

        return new ButtonTestEvent(index, ButtonTestEventKind.Press, intervalMs, null);
    }

    public ButtonTestEvent? OnButtonUp(int index, long timestamp)
    {
        if (!_stats.TryGetValue(index, out ButtonTestStats? stats) || !stats.IsPressed)
        {
            return null;
        }

        double? holdMs = stats.LastDownTimestamp == 0
            ? null
            : TicksToMs(timestamp - stats.LastDownTimestamp);
        stats.IsPressed = false;
        stats.LastUpTimestamp = timestamp;
        stats.Clicks++;
        stats.LastHoldMs = holdMs;
        return new ButtonTestEvent(index, ButtonTestEventKind.Release, null, holdMs);
    }

    public void Reset()
    {
        foreach (ButtonTestStats stats in _orderedStats)
        {
            stats.Reset();
        }
    }

    private static double TicksToMs(long ticks) =>
        ticks * 1000.0 / Stopwatch.Frequency;
}
