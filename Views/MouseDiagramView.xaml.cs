using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using WoWWirelessStudio.Services;
using Localization = WoWWirelessStudio.Services.Localization;

namespace WoWWirelessStudio.Views;

public partial class MouseDiagramView : UserControl
{
    private readonly Dictionary<int, Ellipse> _highlightRings = new();
    private readonly Dictionary<int, Ellipse> _hitTargets = new();
    private readonly Dictionary<int, string> _buttonViews = new();
    private readonly Dictionary<string, Canvas> _viewCanvases;
    private readonly Dictionary<string, Viewbox> _viewboxes;
    private readonly HashSet<int> _pressedButtons = new();
    private readonly HashSet<int> _testedButtons = new();
    private readonly HashSet<int> _faultButtons = new();
    private readonly Dictionary<int, DispatcherTimer> _pulseTimers = new();
    private string _currentView = "Top";
    private int? _selectedButton;
    private bool _testMode;

    public event EventHandler<int>? ButtonSelected;

    public bool IsInGameMode
    {
        get => InGameModeBox.IsChecked == true;
        set => InGameModeBox.IsChecked = value;
    }

    public bool TestMode
    {
        get => _testMode;
        set
        {
            _testMode = value;
            InGameModeBox.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            foreach (var hit in _hitTargets.Values)
            {
                hit.IsHitTestVisible = !value;
                hit.Cursor = value ? Cursors.Arrow : Cursors.Hand;
            }
            if (value)
            {
                _selectedButton = null;
            }
            RefreshRings();
            ApplyLanguage();
        }
    }

    public MouseDiagramView()
    {
        InitializeComponent();
        LoadImages();

        _viewCanvases = new Dictionary<string, Canvas>
        {
            ["Top"] = TopCanvas,
            ["Left"] = LeftCanvas
        };

        _viewboxes = new Dictionary<string, Viewbox>
        {
            ["Top"] = TopView,
            ["Left"] = LeftView
        };

        InitializeButtons();
        UpdateView("Top");
        ApplyLanguage();
    }

    private void LoadImages()
    {
        var baseDirectory = AppContext.BaseDirectory;
        TopImage.Source = LoadImageWithFallback(baseDirectory, "mouse-top");
        LeftImage.Source = LoadImageWithFallback(baseDirectory, "mouse-left");
    }

    private static ImageSource LoadImageWithFallback(string baseDirectory, string name)
    {
        if (ImageCache.TryGetValue(name, out var cached))
        {
            return cached;
        }

        // Prefer the embedded artwork so a single-file build needs no assets
        // folder next to the exe. Loose files still win when present, which
        // keeps it possible to swap artwork without rebuilding.
        foreach (var suffix in new[] { "-modern@4x.png", "-modern.png", "@4x.png", ".png" })
        {
            var loose = System.IO.Path.Combine(baseDirectory, "assets", name + suffix);
            if (System.IO.File.Exists(loose))
            {
                var loaded = LoadImage(loose);
                ImageCache[name] = loaded;
                return loaded;
            }

            var embedded = LoadEmbeddedImage("assets/" + name + suffix);
            if (embedded != null)
            {
                ImageCache[name] = embedded;
                return embedded;
            }
        }

        throw new InvalidOperationException($"Mouse artwork not found for {name}.");
    }

    private static readonly Dictionary<string, ImageSource> ImageCache = new();

    private static ImageSource? LoadEmbeddedImage(string relativePath)
    {
        try
        {
            var resource = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/" + relativePath, UriKind.Absolute));
            if (resource == null)
            {
                return null;
            }

            using var stream = resource.Stream;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource LoadImage(string path)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(path, UriKind.Absolute);
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void InitializeButtons()
    {
        // Coordinates are in the source artwork's logical pixel space, so the
        // badges, overlay and hit targets stay aligned at every window size.
        var buttonLayouts = new[]
        {
            new { Index = 1, X = 45.8, Y = 36.8, View = "Top" },
            new { Index = 2, X = 124.5, Y = 37.6, View = "Top" },
            new { Index = 3, X = 85.1, Y = 47.5, View = "Top" },
            new { Index = 9, X = 61.8, Y = 65.3, View = "Top" },
            new { Index = 10, X = 108.6, Y = 65.0, View = "Top" },
            new { Index = 4, X = 83.2, Y = 139.7, View = "Left" },
            new { Index = 5, X = 73.6, Y = 84.9, View = "Left" },
            new { Index = 6, X = 72.7, Y = 115.0, View = "Left" },
            new { Index = 7, X = 50.8, Y = 120.3, View = "Left" },
            new { Index = 8, X = 151.5, Y = 93.0, View = "Top" }
        };

        foreach (var layout in buttonLayouts)
        {
            var canvas = _viewCanvases[layout.View];
            CreateButtonMarker(layout.Index, layout.X, layout.Y, canvas, layout.View);
        }
    }

    private void CreateButtonMarker(int index, double x, double y, Canvas canvas, string view)
    {
        const double hitRadius = 13;
        const double ringRadius = 11;

        var ring = new Ellipse
        {
            Width = ringRadius * 2,
            Height = ringRadius * 2,
            Fill = Brushes.Transparent,
            Stroke = TryFindResource("AccentBrush") as Brush ?? Brushes.Cyan,
            StrokeThickness = 2,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };

        Canvas.SetLeft(ring, x - ringRadius);
        Canvas.SetTop(ring, y - ringRadius);

        var hit = new Ellipse
        {
            Width = hitRadius * 2,
            Height = hitRadius * 2,
            Fill = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Tag = index
        };

        Canvas.SetLeft(hit, x - hitRadius);
        Canvas.SetTop(hit, y - hitRadius);

        hit.MouseLeftButtonUp += (_, _) => SelectButton(index);

        canvas.Children.Add(ring);
        canvas.Children.Add(hit);

        _highlightRings[index] = ring;
        _hitTargets[index] = hit;
        _buttonViews[index] = view;
    }

    private void SelectButton(int index)
    {
        HighlightButton(index);
        ButtonSelected?.Invoke(this, index);
    }

    public void HighlightButton(int index)
    {
        if (_testMode)
        {
            return;
        }

        if (_buttonViews.TryGetValue(index, out var view) && view != _currentView)
        {
            UpdateView(view);
        }

        _selectedButton = index;

        RefreshRings();
    }

    public void SetPressed(int index, bool pressed)
    {
        if (!_highlightRings.ContainsKey(index))
        {
            return;
        }

        if (pressed)
        {
            _pressedButtons.Add(index);
            _testedButtons.Add(index);
            if (_buttonViews.TryGetValue(index, out var view) && view != _currentView)
            {
                UpdateView(view);
            }
        }
        else
        {
            _pressedButtons.Remove(index);
        }

        RefreshRings();
    }

    public void FlashFault(int index)
    {
        if (!_highlightRings.ContainsKey(index))
        {
            return;
        }

        _faultButtons.Add(index);
        RefreshRings();

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _faultButtons.Remove(index);
            RefreshRings();
        };
        timer.Start();
    }

    public void PulseButton(int index)
    {
        if (!_highlightRings.ContainsKey(index))
        {
            return;
        }

        _testedButtons.Add(index);
        _pressedButtons.Add(index);
        if (_buttonViews.TryGetValue(index, out var view) && view != _currentView)
        {
            UpdateView(view);
        }
        RefreshRings();

        if (_pulseTimers.TryGetValue(index, out var existing))
        {
            existing.Stop();
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _pulseTimers.Remove(index);
            _pressedButtons.Remove(index);
            RefreshRings();
        };
        _pulseTimers[index] = timer;
        timer.Start();
    }

    private Ellipse? _dpiDot;
    private DispatcherTimer? _dpiTimer;

    public void PulseDpi()
    {
        if (_dpiDot == null)
        {
            _dpiDot = new Ellipse
            {
                Width = 16,
                Height = 16,
                StrokeThickness = 2.5,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            Canvas.SetLeft(_dpiDot, 85.1 - 8);
            Canvas.SetTop(_dpiDot, 88.0 - 8);
            TopCanvas.Children.Add(_dpiDot);
        }

        if (_currentView != "Top")
        {
            UpdateView("Top");
        }

        var accent = TryFindResource("AccentBrush") as Brush ?? Brushes.Cyan;
        _dpiDot.Stroke = accent;
        var fill = new SolidColorBrush(
            accent is SolidColorBrush solid ? solid.Color : Colors.Cyan) { Opacity = 0.4 };
        fill.Freeze();
        _dpiDot.Fill = fill;
        _dpiDot.Visibility = Visibility.Visible;

        _dpiTimer?.Stop();
        _dpiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _dpiTimer.Tick += (_, _) =>
        {
            _dpiTimer.Stop();
            if (_dpiDot != null)
            {
                _dpiDot.Visibility = Visibility.Collapsed;
            }
        };
        _dpiTimer.Start();
    }

    public void ClearTestStates()
    {
        foreach (var timer in _pulseTimers.Values)
        {
            timer.Stop();
        }
        _pulseTimers.Clear();
        _pressedButtons.Clear();
        _testedButtons.Clear();
        _faultButtons.Clear();
        RefreshRings();
    }

    private void RefreshRings()
    {
        var accent = TryFindResource("AccentBrush") as Brush ?? Brushes.Cyan;
        var success = TryFindResource("SuccessBrush") as Brush ?? Brushes.LimeGreen;
        var danger = TryFindResource("DangerBrush") as Brush ?? Brushes.OrangeRed;

        foreach (var kvp in _highlightRings)
        {
            var index = kvp.Key;
            var ring = kvp.Value;
            var visibleInView = _buttonViews[index] == _currentView;

            if (_testMode)
            {
                var pressed = _pressedButtons.Contains(index);
                var fault = _faultButtons.Contains(index);
                var tested = _testedButtons.Contains(index);
                ring.Visibility = visibleInView && (pressed || fault || tested)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                ring.Stroke = fault ? danger : pressed ? accent : success;
                if (pressed)
                {
                    var fill = new SolidColorBrush(
                        accent is SolidColorBrush solid ? solid.Color : Colors.Cyan)
                    { Opacity = 0.35 };
                    fill.Freeze();
                    ring.Fill = fill;
                }
                else
                {
                    ring.Fill = Brushes.Transparent;
                }
                ring.StrokeThickness = pressed || fault ? 3 : 2;
            }
            else
            {
                ring.Visibility = visibleInView && _selectedButton == index
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                ring.Stroke = accent;
                ring.Fill = Brushes.Transparent;
                ring.StrokeThickness = 2;
            }
        }
    }

    public void UpdateView(string viewName)
    {
        if (!_viewboxes.ContainsKey(viewName))
        {
            return;
        }

        _currentView = viewName;

        foreach (var kvp in _viewboxes)
        {
            kvp.Value.Visibility = kvp.Key == viewName ? Visibility.Visible : Visibility.Collapsed;
        }

        TopViewBtn.Opacity = viewName == "Top" ? 1 : 0.5;
        LeftViewBtn.Opacity = viewName == "Left" ? 1 : 0.5;

        RefreshRings();

        ViewCaption.Text = viewName switch
        {
            "Left" => Localization.T("Diagram.Caption.Left"),
            _ => Localization.T("Diagram.Caption.Top")
        };
    }

    public void ApplyLanguage()
    {
        TitleText.Text = Localization.T(_testMode ? "ButtonTest.DiagramTitle" : "Diagram.Title");
        HintText.Text = Localization.T(_testMode ? "ButtonTest.DiagramHint" : "Diagram.Hint");
        TopViewBtn.Content = Localization.T("Diagram.Top");
        LeftViewBtn.Content = Localization.T("Diagram.Left");
        InGameModeBox.Content = Localization.T("Diagram.InGameMode");
        InGameModeBox.ToolTip = Localization.T("Diagram.InGameMode.Tooltip");
        ViewCaption.Text = _currentView switch
        {
            "Left" => Localization.T("Diagram.Caption.Left"),
            _ => Localization.T("Diagram.Caption.Top")
        };
    }

    private void ViewButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string viewName)
        {
            UpdateView(viewName);
        }
    }
}
