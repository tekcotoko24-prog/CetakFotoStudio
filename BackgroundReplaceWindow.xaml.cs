using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CetakFotoStudio.Services;

namespace CetakFotoStudio;

public partial class BackgroundReplaceWindow : Window
{
    private readonly string _originalPath;
    private readonly string _displayName;
    private BitmapSource? _fullSource;
    private BitmapSource? _previewSource;
    private BitmapSource? _externalCutout;
    private float[]? _rawPreviewMask;
    private System.Windows.Media.Color? _selectedColor = System.Windows.Media.Color.FromRgb(217, 43, 43);
    private readonly DispatcherTimer _debounceTimer;
    private bool _isReady;

    public string? ResultProcessedPath { get; private set; }
    public string? ResultColorHex { get; private set; }
    public bool ApplyToAllCopies { get; private set; }

    public BackgroundReplaceWindow(string originalPath, string displayName)
    {
        InitializeComponent();
        _originalPath = originalPath;
        _displayName = displayName;

        _debounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _debounceTimer.Tick += (_, _) =>
        {
            _debounceTimer.Stop();
            RecomputeMaskAndPreview();
        };

        Loaded += (_, _) =>
        {
            var settings = SettingsService.Load();
            TxtPhotoRoomKey.Text = settings.PhotoRoomApiKey;
            UpdateAiStatus();
            LoadSource();
            _isReady = true;
            RecomputeMaskAndPreview();
        };
    }

    private void LoadSource()
    {
        _fullSource = ImageCacheService.LoadBitmap(_originalPath, maxPixelWidth: 0);
        _previewSource = ImageCacheService.LoadBitmap(_originalPath, maxPixelWidth: 640);
        ImgOriginal.Source = _previewSource ?? _fullSource;
    }

    private void UpdateAiStatus()
    {
        if (BackgroundService.IsAiModelAvailable)
        {
            TxtAiStatus.Text = "Model AI siap digunakan secara offline.";
            TxtAiStatus.Foreground = (System.Windows.Media.Brush)FindResource("SuccessBrush");
            BtnDownloadAi.Content = "Perbarui Model";
        }
        else
        {
            TxtAiStatus.Text = "Model AI belum terpasang (~4.5 MB). Bisa unduh sekali atau pakai mode Cepat Studio.";
            TxtAiStatus.Foreground = (System.Windows.Media.Brush)FindResource("TextMutedBrush");
        }
    }

    private BackgroundReplaceOptions BuildOptions() => new()
    {
        Engine = RbAi.IsChecked == true ? BackgroundEngine.AiOnnx : BackgroundEngine.SmartBorder,
        Tolerance = SldTolerance.Value,
        FeatherRadius = (int)SldFeather.Value,
        EdgeShift = (int)SldEdgeShift.Value,
        ProtectCenter = ChkProtectCenter.IsChecked == true,
        DecontaminateEdge = ChkDecontaminate.IsChecked == true,
        ReplacementColor = _selectedColor
    };

    private async void RecomputeMaskAndPreview()
    {
        if (!_isReady || _previewSource == null) return;
        var opts = BuildOptions();

        if (opts.Engine == BackgroundEngine.AiOnnx && !BackgroundService.IsAiModelAvailable)
        {
            TxtStatus.Text = "Model AI belum diunduh — beralih ke mode Cepat.";
            RbSmart.IsChecked = true;
            return;
        }

        ProgBar.Visibility = Visibility.Visible;
        TxtStatus.Text = opts.Engine == BackgroundEngine.AiOnnx ? "Memproses AI Portrait..." : "Memproses latar...";
        var src = _previewSource;

        try
        {
            var (mask, result) = await Task.Run(() =>
            {
                var m = BackgroundService.BuildRawMask(src, opts);
                var img = BackgroundService.ApplyMaskAndComposite(src, m, opts);
                return (m, img);
            });

            _rawPreviewMask = mask;
            ImgResult.Source = result;
            TxtStatus.Text = "Pratinjau diperbarui";
        }
        catch (Exception ex)
        {
            TxtStatus.Text = $"Gagal: {ex.Message}";
        }
        finally
        {
            ProgBar.Visibility = Visibility.Collapsed;
        }
    }

    private void RecompositeOnly()
    {
        if (!_isReady) return;
        try
        {
            if (_externalCutout != null)
            {
                ImgResult.Source = BackgroundService.CompositeTransparentCutout(_externalCutout, _selectedColor);
                return;
            }
            if (_previewSource == null || _rawPreviewMask == null) return;
            var opts = BuildOptions();
            ImgResult.Source = BackgroundService.ApplyMaskAndComposite(_previewSource, _rawPreviewMask, opts);
        }
        catch { }
    }

    private void ScheduleRecompute()
    {
        if (!_isReady) return;
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    private void Engine_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isReady) return;
        ScheduleRecompute();
    }

    private void Option_Changed(object sender, RoutedEventArgs e) => ScheduleRecompute();

    private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isReady) return;
        TxtTolerance.Text = $"{SldTolerance.Value:0}";
        TxtFeather.Text = $"{SldFeather.Value:0} px";
        TxtEdgeShift.Text = $"{SldEdgeShift.Value:0} px";

        if (ReferenceEquals(sender, SldTolerance))
            ScheduleRecompute();
        else
            RecompositeOnly();
    }

    private void ColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string tag) return;
        if (tag == "TRANSPARENT")
        {
            _selectedColor = null;
            TxtColorHex.Text = "TRANSPARAN";
            SelectedColorPreview.Background = System.Windows.Media.Brushes.Transparent;
        }
        else
        {
            var c = CanvasRenderer.ParseColor(tag, Colors.Red);
            _selectedColor = c;
            TxtColorHex.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            SelectedColorPreview.Background = new SolidColorBrush(c);
        }
        RecompositeOnly();
    }

    private void TxtColorHex_LostFocus(object sender, RoutedEventArgs e) => ApplyHexFromText();

    private void TxtColorHex_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ApplyHexFromText();
    }

    private void ApplyHexFromText()
    {
        var txt = TxtColorHex.Text.Trim();
        if (txt.Equals("TRANSPARAN", StringComparison.OrdinalIgnoreCase) || txt.Equals("TRANSPARENT", StringComparison.OrdinalIgnoreCase))
        {
            _selectedColor = null;
            SelectedColorPreview.Background = System.Windows.Media.Brushes.Transparent;
            RecompositeOnly();
            return;
        }
        try
        {
            if (!txt.StartsWith('#')) txt = "#" + txt;
            var c = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(txt);
            _selectedColor = c;
            SelectedColorPreview.Background = new SolidColorBrush(c);
            RecompositeOnly();
        }
        catch { }
    }

    private void BtnPickColor_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.ColorDialog
        {
            FullOpen = true,
            Color = _selectedColor.HasValue
                ? System.Drawing.Color.FromArgb(_selectedColor.Value.R, _selectedColor.Value.G, _selectedColor.Value.B)
                : System.Drawing.Color.FromArgb(217, 43, 43)
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            var c = System.Windows.Media.Color.FromRgb(dlg.Color.R, dlg.Color.G, dlg.Color.B);
            _selectedColor = c;
            TxtColorHex.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            SelectedColorPreview.Background = new SolidColorBrush(c);
            RecompositeOnly();
        }
    }

    private void BtnReprocess_Click(object sender, RoutedEventArgs e)
    {
        _externalCutout = null;
        RecomputeMaskAndPreview();
    }

    private void BtnOpenPhotoRoomWeb_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "https://www.photoroom.com/tools/background-remover",
            UseShellExecute = true
        });
        TxtStatus.Text = "PhotoRoom Web dibuka di browser. Unduh PNG lalu klik 'Muat PNG Hasil'.";
    }

    private void BtnImportCutoutPng_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Pilih File PNG Hasil PhotoRoom",
            Filter = "PNG Transparan (*.png)|*.png|Semua Gambar|*.png;*.webp"
        };
        if (ofd.ShowDialog() != true) return;

        var bmp = ImageCacheService.LoadBitmap(ofd.FileName, maxPixelWidth: 0);
        if (bmp == null) return;
        _externalCutout = bmp;
        RecompositeOnly();
        TxtStatus.Text = "PNG hasil PhotoRoom dimuat. Pilih warna latar lalu klik Terapkan.";
    }

    private async void BtnRunPhotoRoomApi_Click(object sender, RoutedEventArgs e)
    {
        var apiKey = TxtPhotoRoomKey.Text.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            System.Windows.MessageBox.Show(
                "Masukkan PhotoRoom API Key terlebih dahulu, atau gunakan tombol 'Buka PhotoRoom Web' secara gratis di browser.",
                "PhotoRoom API", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var settings = SettingsService.Load();
        settings.PhotoRoomApiKey = apiKey;
        SettingsService.Save(settings);

        BtnRunPhotoRoomApi.IsEnabled = false;
        ProgBar.Visibility = Visibility.Visible;
        TxtStatus.Text = "Memproses via PhotoRoom API...";

        try
        {
            var cutout = await BackgroundService.RemoveBackgroundViaPhotoRoomApiAsync(_originalPath, apiKey);
            _externalCutout = cutout;
            RecompositeOnly();
            TxtStatus.Text = "Berhasil dipotong via PhotoRoom API!";
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Gagal memproses via PhotoRoom API:\n{ex.Message}", "PhotoRoom API", MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtStatus.Text = "Gagal memproses via PhotoRoom API.";
        }
        finally
        {
            ProgBar.Visibility = Visibility.Collapsed;
            BtnRunPhotoRoomApi.IsEnabled = true;
        }
    }

    private async void BtnDownloadAi_Click(object sender, RoutedEventArgs e)
    {
        BtnDownloadAi.IsEnabled = false;
        ProgBar.Visibility = Visibility.Visible;
        ProgBar.IsIndeterminate = false;
        ProgBar.Value = 0;
        TxtStatus.Text = "Mengunduh model AI...";

        var prog = new Progress<double>(pct =>
        {
            ProgBar.Value = pct;
            TxtStatus.Text = $"Mengunduh model AI... {pct:0}%";
        });

        try
        {
            await BackgroundService.DownloadAiModelAsync(prog);
            UpdateAiStatus();
            RbAi.IsChecked = true;
            TxtStatus.Text = "Model AI berhasil dipasang!";
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"Gagal mengunduh model AI:\n{ex.Message}\n\nAnda tetap dapat menggunakan mode Cepat Studio (offline) atau impor file u2netp.onnx secara manual.",
                "Unduh Model AI", MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtStatus.Text = "Gagal mengunduh model AI.";
        }
        finally
        {
            ProgBar.IsIndeterminate = true;
            ProgBar.Visibility = Visibility.Collapsed;
            BtnDownloadAi.IsEnabled = true;
        }
    }

    private void BtnImportAi_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Impor Model ONNX (u2netp.onnx)",
            Filter = "ONNX Model (*.onnx)|*.onnx"
        };
        if (ofd.ShowDialog() == true)
        {
            BackgroundService.ImportOnnxModel(ofd.FileName);
            UpdateAiStatus();
            RbAi.IsChecked = true;
        }
    }

    private async void CommitAndClose(bool applyAll)
    {
        if (_fullSource == null) return;
        BtnApply.IsEnabled = false;
        BtnApplyAll.IsEnabled = false;
        ProgBar.Visibility = Visibility.Visible;
        TxtStatus.Text = "Merender resolusi penuh...";

        var opts = BuildOptions();
        var src = _fullSource;

        try
        {
            var savedPath = await Task.Run(() =>
            {
                if (_externalCutout != null)
                {
                    var composited = BackgroundService.CompositeTransparentCutout(_externalCutout, _selectedColor);
                    return BackgroundService.SaveProcessedImage(composited, Path.GetFileNameWithoutExtension(_displayName));
                }
                var fullMask = BackgroundService.BuildRawMask(src, opts);
                var finalImg = BackgroundService.ApplyMaskAndComposite(src, fullMask, opts);
                return BackgroundService.SaveProcessedImage(finalImg, Path.GetFileNameWithoutExtension(_displayName));
            });

            ResultProcessedPath = savedPath;
            ResultColorHex = _selectedColor.HasValue
                ? $"#{_selectedColor.Value.R:X2}{_selectedColor.Value.G:X2}{_selectedColor.Value.B:X2}"
                : "TRANSPARENT";
            ApplyToAllCopies = applyAll;
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Gagal menyimpan hasil: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            BtnApply.IsEnabled = true;
            BtnApplyAll.IsEnabled = true;
            ProgBar.Visibility = Visibility.Collapsed;
        }
    }

    private void BtnApply_Click(object sender, RoutedEventArgs e) => CommitAndClose(false);
    private void BtnApplyAll_Click(object sender, RoutedEventArgs e) => CommitAndClose(true);
    private void BtnCancel_Click(object sender, RoutedEventArgs e) => Close();
}
