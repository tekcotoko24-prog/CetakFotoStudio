using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CetakFotoStudio.Services;

namespace CetakFotoStudio;

public partial class GalleryPowerClipWindow : Window
{
    private readonly string _imagePath;
    private readonly string _displayName;
    private BitmapSource? _fullBitmap;

    private double _ratioW = 3.0;
    private double _ratioH = 4.0;
    private double _zoom = 1.0;
    private double _offsetX = 0.0; // in preview DIP relative to frame center
    private double _offsetY = 0.0;
    private double _rotationDeg = 0.0;

    private bool _isDragging;
    private System.Windows.Point _dragStart;
    private double _dragStartOffX;
    private double _dragStartOffY;
    private bool _suppressSlider;

    public string? ResultProcessedPath { get; private set; }
    public int ResultPixelWidth { get; private set; }
    public int ResultPixelHeight { get; private set; }

    public GalleryPowerClipWindow(string imagePath, string displayName)
    {
        InitializeComponent();
        _imagePath = imagePath;
        _displayName = displayName;

        Loaded += (_, _) =>
        {
            _fullBitmap = ImageCacheService.LoadBitmap(_imagePath, maxPixelWidth: 0);
            var preview = ImageCacheService.LoadBitmap(_imagePath, maxPixelWidth: 1200) ?? _fullBitmap;
            ImgGhost.Source = preview;
            ImgClipped.Source = preview;
            UpdateLayoutPreview();
        };
        PreviewHost.SizeChanged += (_, _) => UpdateLayoutPreview();
    }

    private Rect GetFrameRectInHost()
    {
        double hostW = Math.Max(100, PreviewHost.ActualWidth);
        double hostH = Math.Max(100, PreviewHost.ActualHeight);
        double maxW = hostW * 0.72;
        double maxH = hostH * 0.72;

        double frameW, frameH;
        if (maxW / maxH > _ratioW / _ratioH)
        {
            frameH = maxH;
            frameW = frameH * (_ratioW / _ratioH);
        }
        else
        {
            frameW = maxW;
            frameH = frameW * (_ratioH / _ratioW);
        }

        return new Rect((hostW - frameW) / 2.0, (hostH - frameH) / 2.0, frameW, frameH);
    }

    private void UpdateLayoutPreview()
    {
        if (_fullBitmap == null || PreviewHost.ActualWidth <= 0 || PreviewHost.ActualHeight <= 0)
            return;

        var frame = GetFrameRectInHost();
        Canvas.SetLeft(ClipContainer, frame.Left);
        Canvas.SetTop(ClipContainer, frame.Top);
        ClipContainer.Width = frame.Width;
        ClipContainer.Height = frame.Height;

        Canvas.SetLeft(FrameGuide, frame.Left);
        Canvas.SetTop(FrameGuide, frame.Top);
        FrameGuide.Width = frame.Width;
        FrameGuide.Height = frame.Height;

        // Center horizontal & vertical crosshair lines
        CenterLineH.X1 = frame.Left;
        CenterLineH.X2 = frame.Right;
        CenterLineH.Y1 = frame.Top + frame.Height / 2.0;
        CenterLineH.Y2 = frame.Top + frame.Height / 2.0;

        CenterLineV.X1 = frame.Left + frame.Width / 2.0;
        CenterLineV.X2 = frame.Left + frame.Width / 2.0;
        CenterLineV.Y1 = frame.Top;
        CenterLineV.Y2 = frame.Bottom;

        // Compute base cover size of image inside frame
        bool isQuarterTurn = Math.Abs(_rotationDeg % 180.0) > 45.0;
        double imgRatio = (double)_fullBitmap.PixelWidth / Math.Max(1, _fullBitmap.PixelHeight);
        double boxRatio = isQuarterTurn ? (frame.Height / frame.Width) : (frame.Width / frame.Height);

        double baseW, baseH;
        if (imgRatio > boxRatio)
        {
            baseH = isQuarterTurn ? frame.Width : frame.Height;
            baseW = baseH * imgRatio;
        }
        else
        {
            baseW = isQuarterTurn ? frame.Height : frame.Width;
            baseH = baseW / imgRatio;
        }

        double drawW = baseW * _zoom;
        double drawH = baseH * _zoom;

        // Ghost image in host coordinates
        double hostCx = frame.Left + frame.Width / 2.0 + _offsetX;
        double hostCy = frame.Top + frame.Height / 2.0 + _offsetY;
        ImgGhost.Width = drawW;
        ImgGhost.Height = drawH;
        Canvas.SetLeft(ImgGhost, hostCx - drawW / 2.0);
        Canvas.SetTop(ImgGhost, hostCy - drawH / 2.0);
        ImgGhost.RenderTransform = new RotateTransform(_rotationDeg);

        // Clipped image in ClipContainer coordinates
        double clipCx = frame.Width / 2.0 + _offsetX;
        double clipCy = frame.Height / 2.0 + _offsetY;
        ImgClipped.Width = drawW;
        ImgClipped.Height = drawH;
        Canvas.SetLeft(ImgClipped, clipCx - drawW / 2.0);
        Canvas.SetTop(ImgClipped, clipCy - drawH / 2.0);
        ImgClipped.RenderTransform = new RotateTransform(_rotationDeg);
    }

    private void PreviewHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isDragging = true;
        _dragStart = e.GetPosition(PreviewHost);
        _dragStartOffX = _offsetX;
        _dragStartOffY = _offsetY;
        PreviewHost.CaptureMouse();
    }

    private void PreviewHost_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDragging) return;
        var pos = e.GetPosition(PreviewHost);
        _offsetX = _dragStartOffX + (pos.X - _dragStart.X);
        _offsetY = _dragStartOffY + (pos.Y - _dragStart.Y);
        UpdateLayoutPreview();
    }

    private void PreviewHost_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDragging)
        {
            _isDragging = false;
            PreviewHost.ReleaseMouseCapture();
        }
    }

    private void PreviewHost_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        SetZoom(_zoom + (e.Delta > 0 ? 0.1 : -0.1));
        e.Handled = true;
    }

    private void SetZoom(double z)
    {
        double oldZoom = _zoom;
        _zoom = Math.Clamp(z, 0.5, 4.0);
        if (oldZoom > 0.01)
        {
            double ratio = _zoom / oldZoom;
            _offsetX *= ratio;
            _offsetY *= ratio;
        }
        _suppressSlider = true;
        SldZoom.Value = _zoom;
        _suppressSlider = false;
        TxtZoomPct.Text = $"{_zoom * 100:0}%";
        UpdateLayoutPreview();
    }

    private void SldZoom_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressSlider || TxtZoomPct == null) return;
        double oldZoom = _zoom;
        _zoom = SldZoom.Value;
        if (oldZoom > 0.01)
        {
            double ratio = _zoom / oldZoom;
            _offsetX *= ratio;
            _offsetY *= ratio;
        }
        TxtZoomPct.Text = $"{_zoom * 100:0}%";
        UpdateLayoutPreview();
    }

    private void BtnZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom + 0.15);
    private void BtnZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom - 0.15);

    private void BtnRotate90_Click(object sender, RoutedEventArgs e)
    {
        _rotationDeg = (_rotationDeg + 90.0) % 360.0;
        UpdateLayoutPreview();
    }

    private void BtnReset_Click(object sender, RoutedEventArgs e)
    {
        _offsetX = 0.0;
        _offsetY = 0.0;
        _rotationDeg = 0.0;
        SetZoom(1.0);
    }

    private void CmbRatio_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CmbRatio.SelectedItem is not ComboBoxItem item || item.Tag is not string tag) return;
        var parts = tag.Split(',');
        if (parts.Length == 2 &&
            double.TryParse(parts[0], NumberStyles.Any, CultureInfo.InvariantCulture, out var w) &&
            double.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out var h))
        {
            _ratioW = w;
            _ratioH = h;
            UpdateLayoutPreview();
        }
    }

    private void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        if (_fullBitmap == null) return;

        var frame = GetFrameRectInHost();
        if (frame.Width <= 1 || frame.Height <= 1) return;

        // Render at high print resolution (longest side ~1800 px)
        int outW, outH;
        if (_ratioW >= _ratioH)
        {
            outW = 1800;
            outH = Math.Max(1, (int)Math.Round(1800.0 * (_ratioH / _ratioW)));
        }
        else
        {
            outH = 1800;
            outW = Math.Max(1, (int)Math.Round(1800.0 * (_ratioW / _ratioH)));
        }

        double scaleToOut = outW / frame.Width;
        bool isQuarterTurn = Math.Abs(_rotationDeg % 180.0) > 45.0;
        double imgRatio = (double)_fullBitmap.PixelWidth / Math.Max(1, _fullBitmap.PixelHeight);
        double boxRatio = isQuarterTurn ? (frame.Height / frame.Width) : (frame.Width / frame.Height);

        double baseW, baseH;
        if (imgRatio > boxRatio)
        {
            baseH = isQuarterTurn ? frame.Width : frame.Height;
            baseW = baseH * imgRatio;
        }
        else
        {
            baseW = isQuarterTurn ? frame.Height : frame.Width;
            baseH = baseW / imgRatio;
        }

        double drawW = baseW * _zoom * scaleToOut;
        double drawH = baseH * _zoom * scaleToOut;
        double cx = outW / 2.0 + _offsetX * scaleToOut;
        double cy = outH / 2.0 + _offsetY * scaleToOut;

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new Rect(0, 0, outW, outH));
            if (Math.Abs(_rotationDeg) > 0.01)
                dc.PushTransform(new RotateTransform(_rotationDeg, cx, cy));
            dc.DrawImage(_fullBitmap, new Rect(cx - drawW / 2.0, cy - drawH / 2.0, drawW, drawH));
            if (Math.Abs(_rotationDeg) > 0.01)
                dc.Pop();
        }

        var rtb = new RenderTargetBitmap(outW, outH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();

        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CetakFotoStudio", "processed");
        Directory.CreateDirectory(dir);
        var baseName = Path.GetFileNameWithoutExtension(_displayName);
        if (baseName.Length > 32) baseName = baseName[..32];
        var outPath = Path.Combine(dir, $"{baseName}_clip_{Guid.NewGuid():N}.png");
        ImageCacheService.SavePng(rtb, outPath);

        ResultProcessedPath = outPath;
        ResultPixelWidth = outW;
        ResultPixelHeight = outH;
        DialogResult = true;
        Close();
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e) => Close();
}
