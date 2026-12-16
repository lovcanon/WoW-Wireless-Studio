using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WoWWirelessStudio.Services;
using Localization = WoWWirelessStudio.Services.Localization;

namespace WoWWirelessStudio.Views;

public partial class MouseDiagramView : UserControl
{
    private readonly Dictionary<int, Ellipse> _highlightRings = new();
    private readonly Dictionary<int, string> _buttonViews = new();
    private readonly Dictionary<string, Canvas> _viewCanvases;
    private readonly Dictionary<string, Viewbox> _viewboxes;
    private string _currentView = "Top";
    private int? _selectedButton;

    public event EventHandler<int>? ButtonSelected;

    public bool IsInGameMode
    {
        get => InGameModeBox.IsChecked == true;
        set => InGameModeBox.IsChecked = value;
    }

    public MouseDiagramView()
    {
        InitializeComponent();
        LoadImages();

        _viewCanvases = new Dictionary<string, Canvas>
        {
            ["Top"] = TopCanvas,
            ["Left"] = LeftCanvas,
            ["Right"] = RightCanvas
        };

        _viewboxes = new Dictionary<string, Viewbox>
        {
            ["Top"] = TopView,
            ["Left"] = LeftView,
            ["Right"] = RightView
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
        RightImage.Source = LoadImageWithFallback(baseDirectory, "mouse-right");
    }

    private static ImageSource LoadImageWithFallback(string baseDirectory, string name)
    {
        // Prefer the embedded artwork so a single-file build needs no assets
        // folder next to the exe. Loose files still win when present, which
        // keeps it possible to swap artwork without rebuilding.
        foreach (var suffix in new[] { "-modern@4x.png", "-modern.png", "@4x.png", ".png" })
        {
            var loose = System.IO.Path.Combine(baseDirectory, "assets", name + suffix);
            if (System.IO.File.Exists(loose))
            {
                return LoadImage(loose);
            }

            var embedded = LoadEmbeddedImage("assets/" + name + suffix);
            if (embedded != null)
            {
                return embedded;
            }
        }

        throw new InvalidOperationException($"Mouse artwork not found for {name}.");
    }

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
            new { Index = 8, X = 67.1, Y = 99.5, View = "Right" }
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
        _buttonViews[index] = view;
    }

    private void SelectButton(int index)
    {
        HighlightButton(index);
        ButtonSelected?.Invoke(this, index);
    }

    public void HighlightButton(int index)
    {
        if (_buttonViews.TryGetValue(index, out var view) && view != _currentView)
        {
            UpdateView(view);
        }

        _selectedButton = index;

        foreach (var kvp in _highlightRings)
        {
            kvp.Value.Visibility = kvp.Key == index ? Visibility.Visible : Visibility.Collapsed;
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
        RightViewBtn.Opacity = viewName == "Right" ? 1 : 0.5;

        foreach (var kvp in _highlightRings)
        {
            kvp.Value.Visibility = kvp.Key == _selectedButton && _buttonViews[kvp.Key] == viewName
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        ViewCaption.Text = viewName switch
        {
            "Left" => Localization.T("Diagram.Caption.Left"),
            "Right" => Localization.T("Diagram.Caption.Right"),
            _ => Localization.T("Diagram.Caption.Top")
        };
    }

    public void ApplyLanguage()
    {
        TitleText.Text = Localization.T("Diagram.Title");
        HintText.Text = Localization.T("Diagram.Hint");
        TopViewBtn.Content = Localization.T("Diagram.Top");
        LeftViewBtn.Content = Localization.T("Diagram.Left");
        RightViewBtn.Content = Localization.T("Diagram.Right");
        InGameModeBox.Content = Localization.T("Diagram.InGameMode");
        ViewCaption.Text = _currentView switch
        {
            "Left" => Localization.T("Diagram.Caption.Left"),
            "Right" => Localization.T("Diagram.Caption.Right"),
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
