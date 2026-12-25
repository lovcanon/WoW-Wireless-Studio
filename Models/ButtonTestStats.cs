using System.ComponentModel;
using System.Runtime.CompilerServices;
using WoWWirelessStudio.Services;

namespace WoWWirelessStudio.Models;

public sealed class ButtonTestStats : INotifyPropertyChanged
{
    private string _name;
    private int _clicks;
    private int _doubleClicks;
    private int _faults;
    private double? _lastIntervalMs;
    private double? _minIntervalMs;
    private double? _lastHoldMs;
    private bool _isPressed;

    public ButtonTestStats(int index, string name)
    {
        Index = index;
        _name = name;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Index { get; }

    public string Name
    {
        get => _name;
        set
        {
            if (SetField(ref _name, value))
            {
                OnPropertyChanged(nameof(DisplayName));
            }
        }
    }

    public string DisplayName => Localization.DescribeButtonName(Name);

    public int Clicks
    {
        get => _clicks;
        internal set
        {
            if (SetField(ref _clicks, value))
            {
                OnPropertyChanged(nameof(IsTested));
            }
        }
    }

    public int DoubleClicks
    {
        get => _doubleClicks;
        internal set => SetField(ref _doubleClicks, value);
    }

    public int Faults
    {
        get => _faults;
        internal set
        {
            if (SetField(ref _faults, value))
            {
                OnPropertyChanged(nameof(HasFaults));
            }
        }
    }

    public double? LastIntervalMs
    {
        get => _lastIntervalMs;
        internal set
        {
            if (SetField(ref _lastIntervalMs, value))
            {
                OnPropertyChanged(nameof(LastIntervalText));
            }
        }
    }

    public double? MinIntervalMs
    {
        get => _minIntervalMs;
        internal set
        {
            if (SetField(ref _minIntervalMs, value))
            {
                OnPropertyChanged(nameof(MinIntervalText));
            }
        }
    }

    public double? LastHoldMs
    {
        get => _lastHoldMs;
        internal set
        {
            if (SetField(ref _lastHoldMs, value))
            {
                OnPropertyChanged(nameof(LastHoldText));
            }
        }
    }

    public bool IsPressed
    {
        get => _isPressed;
        internal set => SetField(ref _isPressed, value);
    }

    public bool IsTested => Clicks > 0;

    public bool HasFaults => Faults > 0;

    public string LastIntervalText => FormatMs(LastIntervalMs);

    public string MinIntervalText => FormatMs(MinIntervalMs);

    public string LastHoldText => FormatMs(LastHoldMs);

    private static string FormatMs(double? value) => value.HasValue
        ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F0} ms", value.Value)
        : "—";

    internal long LastDownTimestamp { get; set; }

    internal long LastUpTimestamp { get; set; }

    internal int FaultStreak { get; set; }

    public void Reset()
    {
        Clicks = 0;
        DoubleClicks = 0;
        Faults = 0;
        LastIntervalMs = null;
        MinIntervalMs = null;
        LastHoldMs = null;
        IsPressed = false;
        LastDownTimestamp = 0;
        LastUpTimestamp = 0;
        FaultStreak = 0;
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged(string? propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
