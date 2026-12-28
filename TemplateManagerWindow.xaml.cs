using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CetakFotoStudio.Models;
using CetakFotoStudio.Services;

namespace CetakFotoStudio;

public partial class TemplateManagerWindow : Window
{
    private List<PhotoTemplate> _templates = [];
    private PhotoTemplate? _current;
    private readonly string? _sampleImagePath;
    private bool _loading;

    public PhotoTemplate? SelectedTemplate { get; private set; }
    public bool TemplatesChanged { get; private set; }

    public TemplateManagerWindow(string? sampleImagePath = null)
    {
        InitializeComponent();
        _sampleImagePath = sampleImagePath;
        Loaded += (_, _) => ReloadList();
    }

    private void ReloadList(string? selectId = null)
    {
        _templates = TemplateService.LoadAllTemplates();
        LstTemplates.ItemsSource = null;
        LstTemplates.ItemsSource = _templates;

        var target = !string.IsNullOrEmpty(selectId)
            ? _templates.FirstOrDefault(t => t.Id == selectId)
            : _templates.FirstOrDefault();

        if (target != null)
            LstTemplates.SelectedItem = target;
    }

    private void LstTemplates_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LstTemplates.SelectedItem is not PhotoTemplate tpl) return;
        _current = tpl.Clone();
        _loading = true;

        TxtName.Text = _current.Name;
        CmbCategory.Text = _current.Category;
        TxtWidth.Text = _current.DefaultWidthCm.ToString("0.##", CultureInfo.InvariantCulture);
        TxtHeight.Text = _current.DefaultHeightCm.ToString("0.##", CultureInfo.InvariantCulture);
        TxtFrameColor.Text = _current.FrameColorHex;
        TxtPLeft.Text = (_current.PhotoLeft * 100).ToString("0.#", CultureInfo.InvariantCulture);
        TxtPTop.Text = (_current.PhotoTop * 100).ToString("0.#", CultureInfo.InvariantCulture);
        TxtPWidth.Text = (_current.PhotoWidth * 100).ToString("0.#", CultureInfo.InvariantCulture);
        TxtPHeight.Text = (_current.PhotoHeight * 100).ToString("0.#", CultureInfo.InvariantCulture);
        ChkShowCaption.IsChecked = _current.ShowCaption;
        TxtCaption.Text = _current.DefaultCaption;
        ChkDoubleBorder.IsChecked = _current.ShowDoubleBorder;
        ChkShadow.IsChecked = _current.ShowShadow;
        BtnDelete.IsEnabled = !_current.IsBuiltIn;

        _loading = false;
        RenderPreview();
    }

    private void Editor_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _current == null) return;
        ApplyEditorToCurrent();
        RenderPreview();
    }

    private void ApplyEditorToCurrent()
    {
        if (_current == null) return;
        _current.Name = string.IsNullOrWhiteSpace(TxtName.Text) ? "Template Kustom" : TxtName.Text.Trim();
        _current.Category = string.IsNullOrWhiteSpace(CmbCategory.Text) ? "Kustom" : CmbCategory.Text.Trim();
        if (double.TryParse(TxtWidth.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var w)) _current.DefaultWidthCm = Math.Clamp(w, 2, 60);
        if (double.TryParse(TxtHeight.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var h)) _current.DefaultHeightCm = Math.Clamp(h, 2, 60);
        _current.FrameColorHex = TxtFrameColor.Text.Trim();
        if (double.TryParse(TxtPLeft.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var pl)) _current.PhotoLeft = Math.Clamp(pl / 100.0, 0, 0.9);
        if (double.TryParse(TxtPTop.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var pt)) _current.PhotoTop = Math.Clamp(pt / 100.0, 0, 0.9);
        if (double.TryParse(TxtPWidth.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var pw)) _current.PhotoWidth = Math.Clamp(pw / 100.0, 0.1, 1.0);
        if (double.TryParse(TxtPHeight.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var ph)) _current.PhotoHeight = Math.Clamp(ph / 100.0, 0.1, 1.0);
        _current.ShowCaption = ChkShowCaption.IsChecked == true;
        _current.DefaultCaption = TxtCaption.Text;
        _current.ShowDoubleBorder = ChkDoubleBorder.IsChecked == true;
        _current.ShowShadow = ChkShadow.IsChecked == true;
    }

    private void RenderPreview()
    {
        if (_current == null) return;
        double padCm = 0.6;
        var page = new CanvasPage
        {
            WidthCm = _current.DefaultWidthCm + padCm * 2,
            HeightCm = _current.DefaultHeightCm + padCm * 2,
            BackgroundColorHex = "#E2E8F0"
        };
        page.Items.Add(new PhotoItem
        {
            SourcePath = _sampleImagePath ?? string.Empty,
            XCm = padCm,
            YCm = padCm,
            WidthCm = _current.DefaultWidthCm,
            HeightCm = _current.DefaultHeightCm,
            TemplateSnapshot = _current.Clone(),
            CaptionText = !string.IsNullOrWhiteSpace(_current.DefaultCaption) ? _current.DefaultCaption : "Kenangan Indah"
        });

        var bmp = CanvasRenderer.RenderPageToBitmap(page, dpi: 110);
        ImgPreview.Source = bmp;
        TxtPreviewInfo.Text = $"{_current.Name} ({_current.DefaultWidthCm:0.#} × {_current.DefaultHeightCm:0.#} cm)\n" +
                              (_current.IsBuiltIn ? "Template bawaan (klik 'Simpan sebagai Ekstensi Kustom' untuk modifikasi)" : "Ekstensi kustom pengguna");
    }

    private void BtnPickFrameColor_Click(object sender, RoutedEventArgs e)
    {
        var cur = CanvasRenderer.ParseColor(TxtFrameColor.Text, Colors.White);
        using var dlg = new System.Windows.Forms.ColorDialog
        {
            FullOpen = true,
            Color = System.Drawing.Color.FromArgb(cur.R, cur.G, cur.B)
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            TxtFrameColor.Text = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
        }
    }

    private void BtnImport_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Impor Ekstensi Template",
            Filter = "Template Extension (*.template.json;*.json)|*.template.json;*.json"
        };
        if (ofd.ShowDialog() == true)
        {
            try
            {
                var tpl = TemplateService.ImportTemplateFile(ofd.FileName);
                TemplatesChanged = true;
                ReloadList(tpl.Id);
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Gagal mengimpor template:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void BtnExport_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        ApplyEditorToCurrent();
        var sfd = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Ekspor Ekstensi Template",
            Filter = "Template Extension (*.template.json)|*.template.json",
            FileName = $"{_current.Id}.template.json"
        };
        if (sfd.ShowDialog() == true)
        {
            TemplateService.ExportTemplate(_current, sfd.FileName);
            System.Windows.MessageBox.Show("Template berhasil diekspor!", "Ekspor Selesai", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void BtnNew_Click(object sender, RoutedEventArgs e)
    {
        var tpl = new PhotoTemplate
        {
            Id = "custom-" + Guid.NewGuid().ToString("N")[..6],
            Name = "Polaroid Kustom Baru",
            Category = "Polaroid",
            IsBuiltIn = false,
            DefaultWidthCm = 8.9,
            DefaultHeightCm = 10.7,
            FrameColorHex = "#FFF7ED",
            CaptionColorHex = "#7C2D12",
            ShowCaption = true,
            DefaultCaption = "Hello!",
            ShowShadow = true
        };
        TemplateService.SaveUserTemplate(tpl);
        TemplatesChanged = true;
        ReloadList(tpl.Id);
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        ApplyEditorToCurrent();
        if (_current.IsBuiltIn)
        {
            _current.Id = _current.Id + "-custom-" + Guid.NewGuid().ToString("N")[..4];
            _current.SourceFilePath = null;
            _current.IsBuiltIn = false;
        }
        TemplateService.SaveUserTemplate(_current);
        TemplatesChanged = true;
        ReloadList(_current.Id);
        System.Windows.MessageBox.Show("Template tersimpan ke folder ekstensi pengguna.", "Tersimpan", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null || _current.IsBuiltIn) return;
        if (System.Windows.MessageBox.Show($"Hapus ekstensi template '{_current.Name}'?", "Konfirmasi", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            TemplateService.DeleteUserTemplate(_current);
            TemplatesChanged = true;
            ReloadList();
        }
    }

    private void BtnOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(TemplateService.UserTemplatesDir);
        Process.Start(new ProcessStartInfo
        {
            FileName = TemplateService.UserTemplatesDir,
            UseShellExecute = true
        });
    }

    private void BtnUse_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        ApplyEditorToCurrent();
        SelectedTemplate = _current;
        DialogResult = true;
        Close();
    }
}
