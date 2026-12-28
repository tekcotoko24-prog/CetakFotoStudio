using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CetakFotoStudio.Models;
using CetakFotoStudio.Services;

namespace CetakFotoStudio;

public class PhotoLibraryViewItem
{
    public required ImportedPhotoEntry Entry { get; set; }
    public BitmapSource? Thumbnail { get; set; }
    public string Subtitle => string.IsNullOrEmpty(Entry.AppliedBackgroundHex)
        ? Entry.ResolutionText
        : $"{Entry.ResolutionText} · Latar: {Entry.AppliedBackgroundHex}";
    public string CopiesText => Entry.CopiesForAutoLayout.ToString();
}

public partial class MainWindow : Window
{
    private readonly UserSettings _settings;
    private readonly List<PhotoSizePreset> _photoSizes = [];
    private readonly List<CanvasSizePreset> _canvasSizes = [];
    private List<PhotoTemplate> _templates = [];

    private readonly ObservableCollection<PhotoLibraryViewItem> _libraryItems = [];
    private readonly ObservableCollection<CanvasPage> _pages = [];
    private readonly UndoRedoService _history = new(maxSteps: 50);
    private readonly List<PhotoItem> _clipboardItems = [];
    private CanvasPage _activePage = new();
    private MeasureUnit _activeSizeUnit = MeasureUnit.Cm;

    private bool _suppressUiEvents;
    private bool _isInitialized;

    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".bmp", ".webp", ".tif", ".tiff"];

    public MainWindow()
    {
        InitializeComponent();
        _isInitialized = true;
        _settings = SettingsService.Load();
        _history.StateChanged += (_, _) => UpdateUndoRedoButtons();

        InitPresetsAndTemplates();
        InitPages();
        WireCanvasEvents();

        LstPhotos.ItemsSource = _libraryItems;
        LstPages.ItemsSource = _pages;
        LstPages.SelectedIndex = 0;

        PreviewKeyDown += MainWindow_PreviewKeyDown;
        Loaded += (_, _) =>
        {
            ApplyTheme(_settings.IsDarkMode);
            UpdateWindowChromeState();
            UpdateUndoRedoButtons();
            UpdateAutoFitEstimate();
            FitCanvasToView();
        };
    }

    // ==================== WINDOW CHROME (FULL SIZE, MINIMIZE, CLOSE) ====================
    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximizeRestore();
        }
        else if (e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    private void BtnWinMinimize_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void BtnWinMaximize_Click(object sender, RoutedEventArgs e)
        => ToggleMaximizeRestore();

    private void BtnWinClose_Click(object sender, RoutedEventArgs e)
        => Close();

    private void BtnThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        _settings.IsDarkMode = !_settings.IsDarkMode;
        SettingsService.Save(_settings);
        ApplyTheme(_settings.IsDarkMode);
    }

    private void ApplyTheme(bool isDark)
    {
        var uri = new Uri(isDark ? "Resources/ThemeDark.xaml" : "Resources/Theme.xaml", UriKind.Relative);
        var dict = new ResourceDictionary { Source = uri };
        var merged = System.Windows.Application.Current.Resources.MergedDictionaries;
        if (merged.Count > 0)
            merged[0] = dict;
        else
            merged.Add(dict);

        // Update key brush resources dynamically so controls refresh immediately
        if (BtnThemeToggle != null)
            BtnThemeToggle.Content = isDark ? "☀ Light" : "🌙 Dark";
        Background = (System.Windows.Media.Brush)dict["PanelBgBrush"];
        if (RootFrame != null) RootFrame.Background = (System.Windows.Media.Brush)dict["PanelBgBrush"];
        StudioCanvas?.Refresh();
    }

    private void ToggleMaximizeRestore()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if (!_isInitialized) return;
        UpdateWindowChromeState();
        Dispatcher.BeginInvoke(FitCanvasToView, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void UpdateWindowChromeState()
    {
        bool isMax = WindowState == WindowState.Maximized;
        if (RootFrame != null)
            RootFrame.Padding = isMax ? new Thickness(7) : new Thickness(0);
        if (BtnWinMaximize != null)
        {
            BtnWinMaximize.Content = isMax ? "❐" : "□";
            BtnWinMaximize.ToolTip = isMax ? "Restore (Ukuran Normal)" : "Full Size (Maximize)";
        }
    }

    // ==================== UNDO / REDO ====================
    private DocumentSnapshot CaptureCurrentSnapshot(string description, string? mergeKey = null)
        => UndoRedoService.Capture(_pages, Math.Max(0, _pages.IndexOf(_activePage)), StudioCanvas.SelectedItem?.Id, description, mergeKey);

    private void PushUndo(string description, string? mergeKey = null)
    {
        if (!_isInitialized) return;
        _history.Record(CaptureCurrentSnapshot(description, mergeKey));
    }

    private void RestoreSnapshot(DocumentSnapshot snap)
    {
        StudioCanvas.ExitFrameEditMode();
        _suppressUiEvents = true;
        _pages.Clear();
        foreach (var p in snap.Pages)
            _pages.Add(p.Clone());
        if (_pages.Count == 0)
            _pages.Add(new CanvasPage { Name = "Halaman 1" });

        int idx = Math.Clamp(snap.ActivePageIndex, 0, _pages.Count - 1);
        var targetPage = _pages[idx];
        LstPages.Items.Refresh();
        LstPages.SelectedIndex = idx;
        _suppressUiEvents = false;

        SetActivePage(targetPage);

        if (!string.IsNullOrEmpty(snap.SelectedItemId))
        {
            var sel = targetPage.Items.FirstOrDefault(i => i.Id == snap.SelectedItemId);
            StudioCanvas.SelectItem(sel);
        }
        StudioCanvas.Refresh();
        UpdateUndoRedoButtons();
    }

    private void PerformUndo()
    {
        if (!_history.CanUndo) return;
        var prev = _history.Undo(CaptureCurrentSnapshot("Saat ini"));
        if (prev == null) return;
        RestoreSnapshot(prev);
        TxtStatusBar.Text = $"Undo: {prev.Description}";
    }

    private void PerformRedo()
    {
        if (!_history.CanRedo) return;
        var next = _history.Redo(CaptureCurrentSnapshot("Saat ini"));
        if (next == null) return;
        RestoreSnapshot(next);
        TxtStatusBar.Text = $"Redo: {next.Description}";
    }

    private void UpdateUndoRedoButtons()
    {
        if (BtnUndo == null || BtnRedo == null) return;
        BtnUndo.IsEnabled = _history.CanUndo;
        BtnRedo.IsEnabled = _history.CanRedo;
        BtnUndo.ToolTip = _history.CanUndo ? $"Undo: {_history.NextUndoDescription} (Ctrl+Z)" : "Undo (Ctrl+Z)";
        BtnRedo.ToolTip = _history.CanRedo ? $"Redo: {_history.NextRedoDescription} (Ctrl+Y)" : "Redo (Ctrl+Y)";
    }

    private void BtnUndo_Click(object sender, RoutedEventArgs e) => PerformUndo();
    private void BtnRedo_Click(object sender, RoutedEventArgs e) => PerformRedo();

    private void InitPresetsAndTemplates()
    {
        _photoSizes.Clear();
        _photoSizes.AddRange(DefaultPresets.GetBuiltInPhotoSizes());
        _photoSizes.AddRange(_settings.CustomPhotoSizes);

        _canvasSizes.Clear();
        _canvasSizes.AddRange(DefaultPresets.GetBuiltInCanvasSizes());
        _canvasSizes.AddRange(_settings.CustomCanvasSizes);

        _templates = TemplateService.LoadAllTemplates();

        _suppressUiEvents = true;

        CmbPhotoSize.ItemsSource = null;
        CmbPhotoSize.ItemsSource = _photoSizes;
        var defaultSize = _photoSizes.FirstOrDefault(p => p.Id == "3x4") ?? _photoSizes.First();
        CmbPhotoSize.SelectedItem = defaultSize;
        TxtCustomW.Text = defaultSize.WidthCm.ToString("0.##", CultureInfo.InvariantCulture);
        TxtCustomH.Text = defaultSize.HeightCm.ToString("0.##", CultureInfo.InvariantCulture);
        TxtSizeSource.Text = defaultSize.SourceNote;

        CmbCanvasPreset.ItemsSource = null;
        CmbCanvasPreset.ItemsSource = _canvasSizes;
        CmbCanvasPreset.SelectedItem = _canvasSizes.FirstOrDefault(c => c.Id == "A4") ?? _canvasSizes.First();

        RefreshTemplateDropdowns();

        _suppressUiEvents = false;
    }

    private void RefreshTemplateDropdowns()
    {
        bool prev = _suppressUiEvents;
        _suppressUiEvents = true;

        var autoItems = new List<PhotoTemplate>(_templates);
        CmbAutoTemplate.ItemsSource = autoItems;
        if (autoItems.Count > 0 && CmbAutoTemplate.SelectedItem == null)
            CmbAutoTemplate.SelectedIndex = 0;

        var itemTplOptions = new List<object> { "(Tanpa Template)" };
        itemTplOptions.AddRange(_templates);
        CmbItemTemplate.ItemsSource = itemTplOptions;
        CmbItemTemplate.SelectedIndex = 0;

        _suppressUiEvents = prev;
    }

    private void InitPages()
    {
        var page = new CanvasPage
        {
            Name = "Halaman 1",
            CanvasPresetId = "A4",
            WidthCm = 21.0,
            HeightCm = 29.7,
            MarginTopCm = _settings.DefaultMarginCm,
            MarginBottomCm = _settings.DefaultMarginCm,
            MarginLeftCm = _settings.DefaultMarginCm,
            MarginRightCm = _settings.DefaultMarginCm
        };
        _pages.Add(page);
        SetActivePage(page);
    }

    private void SetActivePage(CanvasPage page)
    {
        _activePage = page;
        StudioCanvas.Page = page;
        StudioCanvas.SelectItem(null);

        _suppressUiEvents = true;
        TxtCanvasW.Text = page.WidthCm.ToString("0.##", CultureInfo.InvariantCulture);
        TxtCanvasH.Text = page.HeightCm.ToString("0.##", CultureInfo.InvariantCulture);
        RbPortrait.IsChecked = !page.IsLandscape;
        RbLandscape.IsChecked = page.IsLandscape;

        var preset = _canvasSizes.FirstOrDefault(c => c.Id == page.CanvasPresetId);
        if (preset != null) CmbCanvasPreset.SelectedItem = preset;

        TxtMarginTop.Text = page.MarginTopCm.ToString("0.##", CultureInfo.InvariantCulture);
        TxtMarginBottom.Text = page.MarginBottomCm.ToString("0.##", CultureInfo.InvariantCulture);
        TxtMarginLeft.Text = page.MarginLeftCm.ToString("0.##", CultureInfo.InvariantCulture);
        TxtMarginRight.Text = page.MarginRightCm.ToString("0.##", CultureInfo.InvariantCulture);
        ChkCropMarks.IsChecked = page.ShowCropMarks;
        _suppressUiEvents = false;

        UpdateCanvasSummaryText();
        UpdateAutoFitEstimate();
        StudioCanvas.Refresh();
    }

    private void WireCanvasEvents()
    {
        StudioCanvas.SelectionChanged += (_, item) => LoadItemInspector(item);
        StudioCanvas.BeforeCanvasModify += (_, label) => PushUndo(label, mergeKey: label.StartsWith("Zoom Isi") || label.StartsWith("Geser") ? label : null);
        StudioCanvas.CanvasModified += (_, _) => LoadItemInspector(StudioCanvas.SelectedItem);
        StudioCanvas.FrameEditModeChanged += (_, editing) =>
        {
            UpdateEditFrameButton(editing);
            TxtStatusBar.Text = editing
                ? "Mode Edit Isi Frame (PowerClip): Seret foto, tarik sudut/scroll untuk zoom, panah untuk geser, Enter/Esc selesai."
                : "Keluar dari mode Edit Isi Frame.";
        };
        StudioCanvas.ItemDoubleClicked += (_, item) =>
        {
            if (item.HasImage)
                OpenBackgroundDialogForItem(item);
            else
                PutSelectedGalleryPhotoIntoFrame(item);
        };
        StudioCanvas.ExternalFilesDropped += (_, files) => ImportFiles(files, placeOnCanvasIfSingle: true);
        StudioCanvas.ExternalFilesDroppedOnFrame += (_, args) => HandleFilesDroppedOnFrame(args.frame, args.files);
        StudioCanvas.RequestChangeBackground += (_, item) => OpenBackgroundDialogForItem(item);
        StudioCanvas.RequestDuplicate += (_, item) => DuplicateItem(item);
        StudioCanvas.RequestDelete += (_, item) => DeleteItem(item);
        StudioCanvas.RequestRotate90 += (_, item) => RotateItem90(item);
        StudioCanvas.RequestBringToFront += (_, item) => BringToFront(item);
        StudioCanvas.RequestSendToBack += (_, item) => SendToBack(item);
        StudioCanvas.RequestExtractFrameContent += (_, item) => ExtractFrameContent(item);
        StudioCanvas.RequestClearFrameContent += (_, item) => ClearFrameContent(item);
        StudioCanvas.RequestResetFrameContent += (_, item) => ResetFrameContent(item);
    }

    private void MainWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.P)
        {
            BtnPrint_Click(sender, e);
            e.Handled = true;
            return;
        }

        // Let TextBox handle its own text shortcuts while focused
        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox)
            return;

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.A)
        {
            StudioCanvas.SelectAllItems();
            if (StudioCanvas.SelectedItems.Count > 0)
                TxtStatusBar.Text = $"{StudioCanvas.SelectedItems.Count} foto di canvas dipilih.";
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.E)
        {
            CenterSelectedItems(horizontal: true, vertical: false);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.C)
        {
            CopySelectedItems();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.V)
        {
            PasteClipboardItems();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z)
        {
            PerformUndo();
            e.Handled = true;
        }
        else if ((Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Y) ||
                 (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.Z))
        {
            PerformRedo();
            e.Handled = true;
        }
    }

    // ==================== IMPORT & LIBRARY ====================
    private void BtnAddPhotos_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Pilih Foto",
            Multiselect = true,
            Filter = "File Gambar|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.tif;*.tiff|Semua File|*.*"
        };
        if (ofd.ShowDialog() == true)
            ImportFiles(ofd.FileNames, placeOnCanvasIfSingle: false);
    }

    private void Window_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
        {
            ImportFiles(files, placeOnCanvasIfSingle: false);
        }
    }

    private void ImportFiles(IEnumerable<string> paths, bool placeOnCanvasIfSingle)
    {
        int added = 0;
        ImportedPhotoEntry? lastEntry = null;
        foreach (var path in paths)
        {
            if (!File.Exists(path)) continue;
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (!ImageExtensions.Contains(ext)) continue;

            var (pw, ph) = ImageCacheService.GetImageDimensions(path);
            var entry = new ImportedPhotoEntry
            {
                OriginalPath = path,
                FileName = Path.GetFileName(path),
                PixelWidth = pw,
                PixelHeight = ph,
                CopiesForAutoLayout = 4
            };
            var thumb = ImageCacheService.LoadBitmap(path, maxPixelWidth: 160);
            _libraryItems.Add(new PhotoLibraryViewItem { Entry = entry, Thumbnail = thumb });
            lastEntry = entry;
            added++;
        }

        if (added > 0)
        {
            LstPhotos.SelectedIndex = _libraryItems.Count - 1;
            TxtStatusBar.Text = $"{added} foto ditambahkan ke galeri.";
            if (placeOnCanvasIfSingle && lastEntry != null)
                PlaceEntryOnCanvas(lastEntry);
        }
    }

    private void RefreshLibraryList()
    {
        var idx = LstPhotos.SelectedIndex;
        foreach (var li in _libraryItems)
            li.Thumbnail = ImageCacheService.LoadBitmap(li.Entry.ActivePath, maxPixelWidth: 160);
        LstPhotos.Items.Refresh();
        if (idx >= 0 && idx < _libraryItems.Count)
            LstPhotos.SelectedIndex = idx;
    }

    private void BtnClearLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (_libraryItems.Count == 0) return;
        _libraryItems.Clear();
        TxtStatusBar.Text = "Galeri foto dikosongkan.";
    }

    private void BtnAddEntryToCanvas_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: ImportedPhotoEntry entry })
            PlaceEntryOnCanvas(entry);
    }

    private void BtnPutEntryInFrame_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: ImportedPhotoEntry entry }) return;
        if (StudioCanvas.SelectedItem is PhotoItem target)
        {
            AssignEntryToFrame(target, entry);
        }
        else
        {
            // Fallback: pick the first empty Container/Frame on the active page
            var emptyFrame = _activePage.Items.FirstOrDefault(i => i.IsFrameContainer && !i.HasImage);
            if (emptyFrame != null)
                AssignEntryToFrame(emptyFrame, entry);
            else
                System.Windows.MessageBox.Show("Pilih sebuah Container / Frame di canvas terlebih dahulu (atau buat lewat tombol '+ Frame').", "Pasang ke Frame", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void BtnBgEntry_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: ImportedPhotoEntry entry })
            OpenBackgroundDialogForEntry(entry);
    }

    private void BtnCropEntry_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: ImportedPhotoEntry entry }) return;
        var dlg = new GalleryPowerClipWindow(entry.ActivePath, entry.FileName) { Owner = this };
        if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.ResultProcessedPath)) return;

        entry.ProcessedPath = dlg.ResultProcessedPath;
        entry.PixelWidth = dlg.ResultPixelWidth;
        entry.PixelHeight = dlg.ResultPixelHeight;
        RefreshLibraryList();
        TxtStatusBar.Text = $"Framing & zoom foto '{entry.FileName}' di galeri diperbarui.";
    }

    private void BtnRotateEntry_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: ImportedPhotoEntry entry }) return;
        RotateGalleryEntries([entry], 90.0, $"Putar Foto '{entry.FileName}'");
    }

    private void BtnRotateAllLeft_Click(object sender, RoutedEventArgs e)
    {
        if (_libraryItems.Count == 0) return;
        RotateGalleryEntries(_libraryItems.Select(x => x.Entry).ToList(), -90.0, "Putar Semua Foto Galeri (-90°)");
    }

    private void BtnRotateAllRight_Click(object sender, RoutedEventArgs e)
    {
        if (_libraryItems.Count == 0) return;
        RotateGalleryEntries(_libraryItems.Select(x => x.Entry).ToList(), 90.0, "Putar Semua Foto Galeri (+90°)");
    }

    private async void RotateGalleryEntries(List<ImportedPhotoEntry> entries, double angleDeg, string undoLabel)
    {
        if (entries.Count == 0) return;
        TxtStatusBar.Text = $"Memutar {entries.Count} foto...";

        var results = await Task.Run(() =>
        {
            var list = new List<(ImportedPhotoEntry entry, string newPath)>();
            foreach (var entry in entries)
            {
                var rotPath = ImageCacheService.CreateRotatedImage(entry.ActivePath, angleDeg);
                if (!string.IsNullOrEmpty(rotPath))
                    list.Add((entry, rotPath));
            }
            return list;
        });

        if (results.Count == 0)
        {
            TxtStatusBar.Text = "Gagal memutar foto.";
            return;
        }

        foreach (var (entry, newPath) in results)
        {
            entry.ProcessedPath = newPath;
            (entry.PixelWidth, entry.PixelHeight) = (entry.PixelHeight, entry.PixelWidth);
        }

        RefreshLibraryList();
        TxtStatusBar.Text = $"{results.Count} foto di galeri berhasil diputar {(angleDeg > 0 ? "90° ke kanan" : "90° ke kiri")}.";
    }

    private void BtnRemoveEntry_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: ImportedPhotoEntry entry }) return;
        var match = _libraryItems.FirstOrDefault(x => x.Entry.Id == entry.Id);
        if (match != null) _libraryItems.Remove(match);
    }

    private void BtnCopyMinus_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: ImportedPhotoEntry entry }) return;
        entry.CopiesForAutoLayout = Math.Max(1, entry.CopiesForAutoLayout - 1);
        LstPhotos.Items.Refresh();
    }

    private void BtnCopyPlus_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: ImportedPhotoEntry entry }) return;
        entry.CopiesForAutoLayout = Math.Min(100, entry.CopiesForAutoLayout + 1);
        LstPhotos.Items.Refresh();
    }

    // ==================== PLACE & AUTO LAYOUT ====================
    private (double wCm, double hCm, string label) GetCurrentSelectedSizeCm()
    {
        double w = ParseDouble(TxtCustomW.Text, 3.0);
        double h = ParseDouble(TxtCustomH.Text, 4.0);
        double wCm = Math.Clamp(UnitHelper.ToCm(w, _activeSizeUnit), 0.8, 120.0);
        double hCm = Math.Clamp(UnitHelper.ToCm(h, _activeSizeUnit), 0.8, 120.0);

        string label = CmbPhotoSize.SelectedItem is PhotoSizePreset p &&
                       Math.Abs(p.WidthCm - wCm) < 0.05 && Math.Abs(p.HeightCm - hCm) < 0.05
            ? p.Name
            : "Custom";
        return (wCm, hCm, label);
    }

    private void PlaceEntryOnCanvas(ImportedPhotoEntry entry, PhotoTemplate? forceTemplate = null)
    {
        var (wCm, hCm, label) = GetCurrentSelectedSizeCm();
        var tpl = forceTemplate;
        if (tpl != null)
        {
            wCm = tpl.DefaultWidthCm;
            hCm = tpl.DefaultHeightCm;
            label = tpl.Name;
        }

        var item = new PhotoItem
        {
            SourcePath = entry.OriginalPath,
            ProcessedImagePath = entry.ProcessedPath,
            AppliedBackgroundHex = entry.AppliedBackgroundHex,
            DisplayName = entry.FileName,
            XCm = Math.Max(_activePage.MarginLeftCm, (_activePage.WidthCm - wCm) / 2.0),
            YCm = _activePage.MarginTopCm,
            WidthCm = wCm,
            HeightCm = hCm,
            SizeLabel = label,
            OutlineStyle = GetAutoOutlineStyle(),
            OutlineThicknessMm = ParseDouble(TxtAutoOutlineMm.Text, 0.25),
            TemplateId = tpl?.Id,
            TemplateSnapshot = tpl?.Clone(),
            CaptionText = tpl?.DefaultCaption ?? string.Empty,
            ZIndex = _activePage.Items.Count > 0 ? _activePage.Items.Max(i => i.ZIndex) + 1 : 0
        };

        PushUndo("Tambah Foto ke Canvas");
        _activePage.Items.Add(item);
        StudioCanvas.SelectItem(item);
        LstPages.Items.Refresh();
        TxtStatusBar.Text = $"Ditambahkan {entry.FileName} ({wCm:0.#}×{hCm:0.#} cm).";
    }

    private OutlineStyle GetAutoOutlineStyle() => CmbAutoOutline.SelectedIndex switch
    {
        0 => OutlineStyle.None,
        1 => OutlineStyle.Solid,
        2 => OutlineStyle.Dashed,
        3 => OutlineStyle.Dotted,
        _ => OutlineStyle.Solid
    };

    private void BtnPlaceSingleSize_Click(object sender, RoutedEventArgs e)
    {
        var selected = (LstPhotos.SelectedItem as PhotoLibraryViewItem)?.Entry ?? _libraryItems.FirstOrDefault()?.Entry;
        if (selected == null)
        {
            System.Windows.MessageBox.Show("Silakan tambahkan foto terlebih dahulu.", "Galeri Kosong", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var tpl = ChkAutoApplyTemplate.IsChecked == true ? CmbAutoTemplate.SelectedItem as PhotoTemplate : null;
        PlaceEntryOnCanvas(selected, tpl);
    }

    private void BtnAutoLayoutQuick_Click(object sender, RoutedEventArgs e)
    {
        RightTabs.SelectedIndex = 0;
        if (_libraryItems.Count > 0)
            BtnRunAutoLayout_Click(sender, e);
    }

    private void BtnRunAutoLayout_Click(object sender, RoutedEventArgs e)
    {
        if (_libraryItems.Count == 0)
        {
            System.Windows.MessageBox.Show("Tambahkan minimal 1 foto ke galeri terlebih dahulu.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var (wCm, hCm, label) = GetCurrentSelectedSizeCm();
        var tpl = ChkAutoApplyTemplate.IsChecked == true ? CmbAutoTemplate.SelectedItem as PhotoTemplate : null;

        var opts = new AutoLayoutOptions
        {
            ItemWidthCm = wCm,
            ItemHeightCm = hCm,
            SizeLabel = label,
            GapCm = Math.Clamp(ParseDouble(TxtGapCm.Text, 0.2), 0, 5.0),
            AllowAutoRotate = ChkAutoRotate.IsChecked == true,
            FillSinglePage = RbLayoutFill.IsChecked == true,
            CenterGridOnPage = ChkCenterGrid.IsChecked == true,
            ClearExistingPage = true,
            OutlineStyle = GetAutoOutlineStyle(),
            OutlineThicknessMm = Math.Clamp(ParseDouble(TxtAutoOutlineMm.Text, 0.25), 0.05, 5.0),
            Template = tpl
        };

        var photos = _libraryItems.Select(x => x.Entry).ToList();
        var generated = AutoLayoutService.ArrangePhotos(_activePage, photos, opts);
        if (generated.Count == 0) return;

        PushUndo("Susun Otomatis");
        int activeIdx = _pages.IndexOf(_activePage);
        _pages[activeIdx] = generated[0];
        for (int i = 1; i < generated.Count; i++)
            _pages.Insert(activeIdx + i, generated[i]);

        LstPages.Items.Refresh();
        LstPages.SelectedIndex = activeIdx;
        SetActivePage(generated[0]);

        TxtStatusBar.Text = $"Susun otomatis selesai: {generated.Sum(p => p.Items.Count)} foto pada {generated.Count} halaman.";
    }

    private void BtnAppendAutoLayout_Click(object sender, RoutedEventArgs e)
    {
        if (_libraryItems.Count == 0)
        {
            System.Windows.MessageBox.Show("Tambahkan minimal 1 foto ke galeri terlebih dahulu.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var (wCm, hCm, label) = GetCurrentSelectedSizeCm();
        var tpl = ChkAutoApplyTemplate.IsChecked == true ? CmbAutoTemplate.SelectedItem as PhotoTemplate : null;

        var opts = new AutoLayoutOptions
        {
            ItemWidthCm = wCm,
            ItemHeightCm = hCm,
            SizeLabel = label,
            GapCm = Math.Clamp(ParseDouble(TxtGapCm.Text, 0.2), 0, 5.0),
            AllowAutoRotate = ChkAutoRotate.IsChecked == true,
            FillSinglePage = false,
            CenterGridOnPage = false,
            ClearExistingPage = false,
            OutlineStyle = GetAutoOutlineStyle(),
            OutlineThicknessMm = Math.Clamp(ParseDouble(TxtAutoOutlineMm.Text, 0.25), 0.05, 5.0),
            Template = tpl
        };

        // If user selected a specific photo in gallery, append only that one; otherwise append all gallery entries
        var photos = LstPhotos.SelectedItem is PhotoLibraryViewItem selected
            ? new List<ImportedPhotoEntry> { selected.Entry }
            : _libraryItems.Select(x => x.Entry).ToList();

        int beforeCount = _activePage.Items.Count;
        var generated = AutoLayoutService.AppendPhotosToPage(_activePage, photos, opts);
        if (generated.Count == 0) return;

        PushUndo($"Tambah Lanjutan ({label})");
        int activeIdx = _pages.IndexOf(_activePage);
        _pages[activeIdx] = generated[0];
        for (int i = 1; i < generated.Count; i++)
            _pages.Insert(activeIdx + i, generated[i]);

        LstPages.Items.Refresh();
        LstPages.SelectedIndex = activeIdx;
        SetActivePage(generated[0]);

        int addedCount = generated.Sum(p => p.Items.Count) - beforeCount;
        TxtStatusBar.Text = $"Ditambahkan {addedCount} foto ({label}) melanjutkan urutan yang ada.";
    }

    private void BtnRepackCanvas_Click(object sender, RoutedEventArgs e)
    {
        if (_activePage.Items.Count == 0) return;
        PushUndo("Rapikan Ulang Canvas");
        double gap = Math.Clamp(ParseDouble(TxtGapCm.Text, 0.2), 0, 5.0);
        AutoLayoutService.RePackExistingItems(_activePage, gap, ChkCenterGrid.IsChecked == true);
        StudioCanvas.Refresh();
        TxtStatusBar.Text = "Semua foto di canvas dirapikan ulang mengikuti margin.";
    }

    private void UpdateAutoFitEstimate()
    {
        if (TxtFitEstimate == null || TxtCustomW == null || TxtCustomH == null || CmbPhotoSize == null || _activePage == null) return;
        var (wCm, hCm, label) = GetCurrentSelectedSizeCm();
        var tpl = ChkAutoApplyTemplate?.IsChecked == true ? CmbAutoTemplate?.SelectedItem as PhotoTemplate : null;
        if (tpl != null) { wCm = tpl.DefaultWidthCm; hCm = tpl.DefaultHeightCm; label = tpl.Name; }

        double gap = Math.Clamp(ParseDouble(TxtGapCm?.Text ?? "0.2", 0.2), 0, 5.0);
        bool rot = ChkAutoRotate?.IsChecked == true;
        var (cols, rows, rotated, _, _) = AutoLayoutService.CalculateBestGrid(_activePage, wCm, hCm, gap, rot);

        int max = cols * rows;
        if (max == 0)
            TxtFitEstimate.Text = $"Ukuran {label} ({wCm:0.#}×{hCm:0.#} cm) melebihi area cetak {_activePage.CanvasPresetId} ({_activePage.PrintableWidthCm:0.#}×{_activePage.PrintableHeightCm:0.#} cm). Coba kurangi margin atau pilih kertas lebih besar (A3/Folio).";
        else
            TxtFitEstimate.Text = $"Muat maks. {max} foto ({cols}×{rows}) ukuran {label} ({wCm:0.#}×{hCm:0.#} cm) di {_activePage.CanvasPresetId}" + (rotated ? " (diputar otomatis)." : ".");
    }

    private void CmbPhotoSize_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || TxtCustomW == null || TxtCustomH == null || CmbPhotoSize.SelectedItem is not PhotoSizePreset preset) return;
        _suppressUiEvents = true;
        TxtCustomW.Text = UnitHelper.FromCm(preset.WidthCm, _activeSizeUnit).ToString("0.##", CultureInfo.InvariantCulture);
        TxtCustomH.Text = UnitHelper.FromCm(preset.HeightCm, _activeSizeUnit).ToString("0.##", CultureInfo.InvariantCulture);
        if (TxtSizeSource != null) TxtSizeSource.Text = preset.SourceNote;
        _suppressUiEvents = false;
        UpdateAutoFitEstimate();
    }

    private void CmbSizeUnit_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || TxtCustomW == null || TxtCustomH == null || CmbSizeUnit.SelectedItem is not ComboBoxItem item) return;
        double curWcm = UnitHelper.ToCm(ParseDouble(TxtCustomW.Text, 3), _activeSizeUnit);
        double curHcm = UnitHelper.ToCm(ParseDouble(TxtCustomH.Text, 4), _activeSizeUnit);

        _activeSizeUnit = (item.Content?.ToString()) switch
        {
            "mm" => MeasureUnit.Mm,
            "in" => MeasureUnit.Inch,
            _ => MeasureUnit.Cm
        };

        _suppressUiEvents = true;
        TxtCustomW.Text = UnitHelper.FromCm(curWcm, _activeSizeUnit).ToString("0.##", CultureInfo.InvariantCulture);
        TxtCustomH.Text = UnitHelper.FromCm(curHcm, _activeSizeUnit).ToString("0.##", CultureInfo.InvariantCulture);
        _suppressUiEvents = false;
        UpdateAutoFitEstimate();
    }

    private void AutoFitPreview_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized || _suppressUiEvents) return;
        UpdateAutoFitEstimate();
    }

    private void BtnSaveCustomSize_Click(object sender, RoutedEventArgs e)
    {
        var (wCm, hCm, _) = GetCurrentSelectedSizeCm();
        string name = string.IsNullOrWhiteSpace(TxtCustomPresetName.Text)
            ? $"Custom {wCm:0.#}×{hCm:0.#}"
            : TxtCustomPresetName.Text.Trim();

        var preset = new PhotoSizePreset
        {
            Id = "custom-" + Guid.NewGuid().ToString("N")[..5],
            Name = name,
            Category = "Custom",
            WidthCm = Math.Round(wCm, 2),
            HeightCm = Math.Round(hCm, 2),
            SourceNote = "Ukuran custom pengguna",
            IsCustom = true
        };

        _settings.CustomPhotoSizes.Add(preset);
        SettingsService.Save(_settings);

        _photoSizes.Add(preset);
        CmbPhotoSize.ItemsSource = null;
        CmbPhotoSize.ItemsSource = _photoSizes;
        CmbPhotoSize.SelectedItem = preset;
        TxtCustomPresetName.Clear();
        TxtStatusBar.Text = $"Preset ukuran '{preset.Name}' disimpan.";
    }

    // ==================== CANVAS & MARGIN ====================
    private void CmbCanvasPreset_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || CmbCanvasPreset.SelectedItem is not CanvasSizePreset preset) return;
        PushUndo($"Ubah Canvas {preset.Name}");
        _activePage.CanvasPresetId = preset.Id;
        double w = preset.WidthCm;
        double h = preset.HeightCm;
        if (_activePage.IsLandscape) (w, h) = (h, w);

        _activePage.WidthCm = w;
        _activePage.HeightCm = h;

        _suppressUiEvents = true;
        TxtCanvasW.Text = w.ToString("0.##", CultureInfo.InvariantCulture);
        TxtCanvasH.Text = h.ToString("0.##", CultureInfo.InvariantCulture);
        _suppressUiEvents = false;

        LstPages.Items.Refresh();
        UpdateCanvasSummaryText();
        UpdateAutoFitEstimate();
        StudioCanvas.InvalidateMeasure();
        StudioCanvas.Refresh();
        FitCanvasToView();
    }

    private void BtnApplyCanvasSize_Click(object sender, RoutedEventArgs e)
    {
        PushUndo("Ubah Ukuran Canvas Custom");
        double w = Math.Clamp(ParseDouble(TxtCanvasW.Text, 21.0), 5.0, 120.0);
        double h = Math.Clamp(ParseDouble(TxtCanvasH.Text, 29.7), 5.0, 120.0);
        _activePage.CanvasPresetId = "Custom";
        _activePage.WidthCm = w;
        _activePage.HeightCm = h;
        _activePage.IsLandscape = w > h;

        _suppressUiEvents = true;
        RbLandscape.IsChecked = _activePage.IsLandscape;
        RbPortrait.IsChecked = !_activePage.IsLandscape;
        _suppressUiEvents = false;

        LstPages.Items.Refresh();
        UpdateCanvasSummaryText();
        UpdateAutoFitEstimate();
        StudioCanvas.InvalidateMeasure();
        StudioCanvas.Refresh();
        FitCanvasToView();
    }

    private void Orientation_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized || _suppressUiEvents || _activePage == null || RbLandscape == null) return;
        bool wantLandscape = RbLandscape.IsChecked == true;
        if (_activePage.IsLandscape == wantLandscape) return;

        PushUndo("Ubah Orientasi Kertas");
        _activePage.SetOrientation(wantLandscape);
        _suppressUiEvents = true;
        TxtCanvasW.Text = _activePage.WidthCm.ToString("0.##", CultureInfo.InvariantCulture);
        TxtCanvasH.Text = _activePage.HeightCm.ToString("0.##", CultureInfo.InvariantCulture);
        _suppressUiEvents = false;

        UpdateCanvasSummaryText();
        UpdateAutoFitEstimate();
        StudioCanvas.InvalidateMeasure();
        StudioCanvas.Refresh();
        FitCanvasToView();
    }

    private void BtnSaveCustomCanvas_Click(object sender, RoutedEventArgs e)
    {
        double w = Math.Clamp(ParseDouble(TxtCanvasW.Text, 21.0), 5.0, 120.0);
        double h = Math.Clamp(ParseDouble(TxtCanvasH.Text, 29.7), 5.0, 120.0);
        string name = string.IsNullOrWhiteSpace(TxtCanvasPresetName.Text)
            ? $"Canvas {w:0.#}×{h:0.#}"
            : TxtCanvasPresetName.Text.Trim();

        var preset = new CanvasSizePreset
        {
            Id = "cc-" + Guid.NewGuid().ToString("N")[..5],
            Name = name,
            WidthCm = w,
            HeightCm = h,
            IsCustom = true
        };

        _settings.CustomCanvasSizes.Add(preset);
        SettingsService.Save(_settings);

        _canvasSizes.Add(preset);
        CmbCanvasPreset.ItemsSource = null;
        CmbCanvasPreset.ItemsSource = _canvasSizes;
        CmbCanvasPreset.SelectedItem = preset;
        TxtCanvasPresetName.Clear();
    }

    private void Margin_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized || _suppressUiEvents || _activePage == null) return;
        PushUndo("Ubah Margin Canvas", mergeKey: "margin");
        _activePage.MarginTopCm = Math.Clamp(ParseDouble(TxtMarginTop.Text, 0), 0, _activePage.HeightCm * 0.4);
        _activePage.MarginBottomCm = Math.Clamp(ParseDouble(TxtMarginBottom.Text, 0), 0, _activePage.HeightCm * 0.4);
        _activePage.MarginLeftCm = Math.Clamp(ParseDouble(TxtMarginLeft.Text, 0), 0, _activePage.WidthCm * 0.4);
        _activePage.MarginRightCm = Math.Clamp(ParseDouble(TxtMarginRight.Text, 0), 0, _activePage.WidthCm * 0.4);

        UpdateCanvasSummaryText();
        UpdateAutoFitEstimate();
        StudioCanvas.Refresh();
    }

    private void BtnMarginEqualize_Click(object sender, RoutedEventArgs e)
    {
        var v = TxtMarginTop.Text;
        TxtMarginBottom.Text = v;
        TxtMarginLeft.Text = v;
        TxtMarginRight.Text = v;
    }

    private void BtnMarginZero_Click(object sender, RoutedEventArgs e)
    {
        TxtMarginTop.Text = "0";
        TxtMarginBottom.Text = "0";
        TxtMarginLeft.Text = "0";
        TxtMarginRight.Text = "0";
    }

    private void CanvasBg_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: string hex })
        {
            PushUndo("Ubah Warna Kertas");
            _activePage.BackgroundColorHex = hex;
            StudioCanvas.Refresh();
        }
    }

    private void CanvasBgPick_Click(object sender, RoutedEventArgs e)
    {
        var cur = CanvasRenderer.ParseColor(_activePage.BackgroundColorHex, Colors.White);
        using var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(cur.R, cur.G, cur.B) };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            PushUndo("Ubah Warna Kertas");
            _activePage.BackgroundColorHex = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
            StudioCanvas.Refresh();
        }
    }

    private void UpdateCanvasSummaryText()
    {
        if (TxtCanvasSummary == null || _activePage == null) return;
        TxtCanvasSummary.Text = $"{_activePage.CanvasPresetId} · {_activePage.WidthCm:0.#} × {_activePage.HeightCm:0.#} cm · Margin {_activePage.MarginTopCm:0.#}/{_activePage.MarginRightCm:0.#}/{_activePage.MarginBottomCm:0.#}/{_activePage.MarginLeftCm:0.#} cm";
        if (TxtPrintableArea != null)
            TxtPrintableArea.Text = $"Area cetak bersih: {_activePage.PrintableWidthCm:0.#} × {_activePage.PrintableHeightCm:0.#} cm";
    }

    // ==================== PAGES ====================
    private void LstPages_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LstPages.SelectedItem is CanvasPage p && !ReferenceEquals(p, _activePage))
            SetActivePage(p);
    }

    private void BtnAddPage_Click(object sender, RoutedEventArgs e)
    {
        PushUndo("Tambah Halaman");
        var p = new CanvasPage
        {
            Name = $"Halaman {_pages.Count + 1}",
            CanvasPresetId = _activePage.CanvasPresetId,
            WidthCm = _activePage.WidthCm,
            HeightCm = _activePage.HeightCm,
            IsLandscape = _activePage.IsLandscape,
            MarginTopCm = _activePage.MarginTopCm,
            MarginBottomCm = _activePage.MarginBottomCm,
            MarginLeftCm = _activePage.MarginLeftCm,
            MarginRightCm = _activePage.MarginRightCm,
            BackgroundColorHex = _activePage.BackgroundColorHex,
            ShowCropMarks = _activePage.ShowCropMarks
        };
        _pages.Add(p);
        LstPages.SelectedItem = p;
    }

    private void BtnDuplicatePage_Click(object sender, RoutedEventArgs e)
    {
        PushUndo("Duplikat Halaman");
        var copy = _activePage.Clone();
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Name = $"{_activePage.Name} (Salinan)";
        _pages.Add(copy);
        LstPages.SelectedItem = copy;
    }

    private void BtnDeletePage_Click(object sender, RoutedEventArgs e)
    {
        if (_pages.Count <= 1)
        {
            if (_activePage.Items.Count == 0) return;
            PushUndo("Bersihkan Halaman");
            _activePage.Items.Clear();
            StudioCanvas.SelectItem(null);
            LstPages.Items.Refresh();
            return;
        }
        PushUndo("Hapus Halaman");
        int idx = _pages.IndexOf(_activePage);
        _pages.RemoveAt(idx);
        LstPages.SelectedIndex = Math.Max(0, idx - 1);
    }

    // ==================== SELECTED ITEM INSPECTOR ====================
    private void LoadItemInspector(PhotoItem? item)
    {
        if (item == null)
        {
            TxtNoSelection.Visibility = Visibility.Visible;
            PnlSelectionProps.Visibility = Visibility.Collapsed;
            return;
        }

        TxtNoSelection.Visibility = Visibility.Collapsed;
        PnlSelectionProps.Visibility = Visibility.Visible;
        RightTabs.SelectedIndex = 2;

        _suppressUiEvents = true;
        TxtItemW.Text = item.WidthCm.ToString("0.##", CultureInfo.InvariantCulture);
        TxtItemH.Text = item.HeightCm.ToString("0.##", CultureInfo.InvariantCulture);
        TxtItemX.Text = item.XCm.ToString("0.##", CultureInfo.InvariantCulture);
        TxtItemY.Text = item.YCm.ToString("0.##", CultureInfo.InvariantCulture);

        RbOutlineOff.IsChecked = item.OutlineStyle == OutlineStyle.None;
        RbOutlineOn.IsChecked = item.OutlineStyle != OutlineStyle.None;
        CmbOutlineStyle.SelectedIndex = item.OutlineStyle switch
        {
            OutlineStyle.Dashed => 1,
            OutlineStyle.Dotted => 2,
            _ => 0
        };
        TxtOutlineThickness.Text = item.OutlineThicknessMm.ToString("0.##", CultureInfo.InvariantCulture);

        if (item.TemplateSnapshot != null)
        {
            var found = _templates.FirstOrDefault(t => t.Id == item.TemplateSnapshot.Id);
            CmbItemTemplate.SelectedItem = found ?? (object)"(Tanpa Template)";
        }
        else
        {
            CmbItemTemplate.SelectedIndex = 0;
        }
        TxtItemCaption.Text = item.CaptionText;

        RbCropCover.IsChecked = item.CropMode == CropMode.Cover;
        RbCropContain.IsChecked = item.CropMode == CropMode.Contain;
        SldCropZoom.Value = item.CropZoom;
        SldCropX.Value = item.CropOffsetX;
        SldCropY.Value = item.CropOffsetY;

        if (CmbFrameShape != null) CmbFrameShape.SelectedIndex = (int)item.FrameShape;
        if (SldFrameRadius != null)
        {
            SldFrameRadius.Value = Math.Clamp(item.FrameCornerRadius * 100.0, 0, 50);
            SldFrameRadius.IsEnabled = item.FrameShape == FrameShape.RoundedRectangle;
        }
        if (TxtFrameRadius != null) TxtFrameRadius.Text = $"{item.FrameCornerRadius * 100.0:0}%";
        if (SldContentRotate != null) SldContentRotate.Value = Math.Clamp(item.ContentRotationDeg, -180, 180);
        if (TxtContentRotate != null) TxtContentRotate.Text = $"{item.ContentRotationDeg:0}°";
        UpdateEditFrameButton(StudioCanvas.IsEditingFrame);
        _suppressUiEvents = false;
    }

    private void UpdateEditFrameButton(bool isEditing)
    {
        if (BtnEditFrameContent == null) return;
        BtnEditFrameContent.Content = isEditing ? "✔  Selesai Edit Isi Frame" : "✂  Edit Isi Frame (PowerClip)";
    }

    // ==================== CONTAINER / FRAME (CLIPPING MASK / POWERCLIP) ====================
    private void BtnAddFrame_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn) return;
        var menu = new System.Windows.Controls.ContextMenu();
        foreach (FrameShape shape in Enum.GetValues<FrameShape>())
        {
            var s = shape;
            var mi = new System.Windows.Controls.MenuItem { Header = $"▭  Frame {FrameGeometryHelper.GetShapeDisplayName(s)}" };
            mi.Click += (_, _) => AddEmptyFrameToCanvas(s);
            menu.Items.Add(mi);
        }
        btn.ContextMenu = menu;
        menu.PlacementTarget = btn;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void AddEmptyFrameToCanvas(FrameShape shape)
    {
        var (wCm, hCm, label) = GetCurrentSelectedSizeCm();
        // Use a balanced default size for decorative shapes if the current size is tiny pas-foto
        if (shape is FrameShape.Ellipse or FrameShape.Heart or FrameShape.Star or FrameShape.Hexagon or FrameShape.Diamond && Math.Max(wCm, hCm) < 5.0)
        {
            wCm = 6.0;
            hCm = 6.0;
            label = "Frame";
        }

        double offset = (_activePage.Items.Count % 6) * 0.45;
        var frame = new PhotoItem
        {
            IsFrameContainer = true,
            FrameShape = shape,
            FrameCornerRadius = shape == FrameShape.RoundedRectangle ? 0.14 : 0.0,
            FrameFillColorHex = "#E2E8F0",
            XCm = Math.Max(_activePage.MarginLeftCm, (_activePage.WidthCm - wCm) / 2.0 + offset - 1.0),
            YCm = Math.Max(_activePage.MarginTopCm, (_activePage.HeightCm - hCm) / 2.0 + offset - 1.0),
            WidthCm = wCm,
            HeightCm = hCm,
            SizeLabel = $"Frame {FrameGeometryHelper.GetShapeDisplayName(shape)}",
            OutlineStyle = GetAutoOutlineStyle(),
            OutlineThicknessMm = ParseDouble(TxtAutoOutlineMm.Text, 0.25),
            ZIndex = _activePage.Items.Count > 0 ? _activePage.Items.Max(i => i.ZIndex) + 1 : 0
        };

        PushUndo($"Tambah Frame {FrameGeometryHelper.GetShapeDisplayName(shape)}");
        _activePage.Items.Add(frame);
        StudioCanvas.SelectItem(frame);
        LstPages.Items.Refresh();
        TxtStatusBar.Text = $"Container / Frame ({FrameGeometryHelper.GetShapeDisplayName(shape)}) ditambahkan. Tarik foto langsung ke Frame atau klik 'Pasang dari Galeri'.";
    }

    private void HandleFilesDroppedOnFrame(PhotoItem frame, string[] files)
    {
        var valid = files.Where(f => File.Exists(f) && ImageExtensions.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
        if (valid.Count == 0) return;

        var firstPath = valid[0];
        ImportFiles(valid, placeOnCanvasIfSingle: false);
        var entry = _libraryItems.LastOrDefault(x => string.Equals(x.Entry.OriginalPath, firstPath, StringComparison.OrdinalIgnoreCase))?.Entry;
        if (entry != null)
            AssignEntryToFrame(frame, entry);
    }

    private void AssignEntryToFrame(PhotoItem frame, ImportedPhotoEntry entry)
    {
        PushUndo("Pasang Foto ke Frame");
        frame.IsFrameContainer = true;
        frame.SourcePath = entry.OriginalPath;
        frame.ProcessedImagePath = entry.ProcessedPath;
        frame.AppliedBackgroundHex = entry.AppliedBackgroundHex;
        frame.DisplayName = entry.FileName;
        frame.ResetContentTransform();
        StudioCanvas.SelectItem(frame);
        StudioCanvas.Refresh();
        TxtStatusBar.Text = $"Foto '{entry.FileName}' dimasukkan ke dalam Frame ({FrameGeometryHelper.GetShapeDisplayName(frame.FrameShape)}). Ctrl+Klik untuk mengatur posisi isi.";
    }

    private void PutSelectedGalleryPhotoIntoFrame(PhotoItem frame)
    {
        var entry = (LstPhotos.SelectedItem as PhotoLibraryViewItem)?.Entry ?? _libraryItems.FirstOrDefault()?.Entry;
        if (entry == null)
        {
            var ofd = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Pilih Foto untuk Dimasukkan ke Frame",
                Filter = "File Gambar|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.tif;*.tiff|Semua File|*.*"
            };
            if (ofd.ShowDialog() == true)
                HandleFilesDroppedOnFrame(frame, [ofd.FileName]);
            return;
        }
        AssignEntryToFrame(frame, entry);
    }

    private void CmbFrameShape_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || _suppressUiEvents || StudioCanvas?.SelectedItem is not PhotoItem item) return;
        if (CmbFrameShape.SelectedIndex < 0) return;
        PushUndo("Ubah Bentuk Frame");
        item.FrameShape = (FrameShape)CmbFrameShape.SelectedIndex;
        if (SldFrameRadius != null) SldFrameRadius.IsEnabled = item.FrameShape == FrameShape.RoundedRectangle;
        StudioCanvas.Refresh();
    }

    private void SldFrameRadius_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isInitialized || _suppressUiEvents || StudioCanvas?.SelectedItem is not PhotoItem item) return;
        PushUndo("Ubah Radius Frame", mergeKey: "frame-radius");
        item.FrameCornerRadius = Math.Clamp(SldFrameRadius.Value / 100.0, 0.0, 0.5);
        if (TxtFrameRadius != null) TxtFrameRadius.Text = $"{SldFrameRadius.Value:0}%";
        StudioCanvas.Refresh();
    }

    private void SldContentRotate_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isInitialized || _suppressUiEvents || StudioCanvas?.SelectedItem is not PhotoItem item) return;
        PushUndo("Putar Isi Frame", mergeKey: "content-rotate");
        item.ContentRotationDeg = SldContentRotate.Value;
        if (TxtContentRotate != null) TxtContentRotate.Text = $"{SldContentRotate.Value:0}°";
        StudioCanvas.Refresh();
    }

    private void BtnEditFrameContent_Click(object sender, RoutedEventArgs e)
    {
        if (StudioCanvas.SelectedItem is not PhotoItem item) return;
        if (!item.HasImage)
        {
            System.Windows.MessageBox.Show("Frame masih kosong. Tarik atau pasang foto terlebih dahulu.", "Edit Isi Frame", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (StudioCanvas.IsEditingFrame)
            StudioCanvas.ExitFrameEditMode();
        else
            StudioCanvas.EnterFrameEditMode(item);
    }

    private void BtnExtractFrame_Click(object sender, RoutedEventArgs e)
    {
        if (StudioCanvas.SelectedItem is PhotoItem item) ExtractFrameContent(item);
    }

    private void ExtractFrameContent(PhotoItem frame)
    {
        if (!frame.HasImage) return;
        PushUndo("Keluarkan Foto dari Frame");
        StudioCanvas.ExitFrameEditMode();

        var extracted = new PhotoItem
        {
            SourcePath = frame.SourcePath,
            ProcessedImagePath = frame.ProcessedImagePath,
            AppliedBackgroundHex = frame.AppliedBackgroundHex,
            DisplayName = frame.DisplayName,
            XCm = frame.XCm + 0.8,
            YCm = frame.YCm + 0.8,
            WidthCm = frame.WidthCm,
            HeightCm = frame.HeightCm,
            RotationDeg = frame.ContentRotationDeg,
            FlipHorizontal = frame.FlipHorizontal,
            SizeLabel = "Extracted",
            FrameShape = FrameShape.Rectangle,
            ZIndex = _activePage.Items.Max(i => i.ZIndex) + 1
        };

        // Leave container/frame empty behind
        frame.IsFrameContainer = true;
        frame.SourcePath = string.Empty;
        frame.ProcessedImagePath = null;
        frame.AppliedBackgroundHex = null;
        frame.DisplayName = string.Empty;
        frame.ResetContentTransform();

        _activePage.Items.Add(extracted);
        StudioCanvas.SelectItem(extracted);
        LstPages.Items.Refresh();
        TxtStatusBar.Text = "Foto dikeluarkan dari Frame (Extract) sebagai objek terpisah.";
    }

    private void BtnClearFrame_Click(object sender, RoutedEventArgs e)
    {
        if (StudioCanvas.SelectedItem is PhotoItem item) ClearFrameContent(item);
    }

    private void ClearFrameContent(PhotoItem frame)
    {
        PushUndo("Kosongkan Isi Frame");
        StudioCanvas.ExitFrameEditMode();
        frame.IsFrameContainer = true;
        frame.SourcePath = string.Empty;
        frame.ProcessedImagePath = null;
        frame.AppliedBackgroundHex = null;
        frame.DisplayName = string.Empty;
        frame.ResetContentTransform();
        StudioCanvas.Refresh();
        TxtStatusBar.Text = "Isi Frame dikosongkan.";
    }

    private void ResetFrameContent(PhotoItem frame)
    {
        PushUndo("Reset Posisi Isi Frame");
        frame.ResetContentTransform();
        LoadItemInspector(frame);
        StudioCanvas.Refresh();
        TxtStatusBar.Text = "Posisi isi Frame di-reset.";
    }

    private void BtnFillFrameFromGallery_Click(object sender, RoutedEventArgs e)
    {
        if (StudioCanvas.SelectedItem is PhotoItem item)
            PutSelectedGalleryPhotoIntoFrame(item);
    }

    private void BtnFrameFillColor_Click(object sender, RoutedEventArgs e)
    {
        if (StudioCanvas.SelectedItem is not PhotoItem item) return;
        var cur = CanvasRenderer.ParseColor(item.FrameFillColorHex, System.Windows.Media.Color.FromRgb(226, 232, 240));
        using var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(cur.R, cur.G, cur.B) };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            PushUndo("Ubah Warna Frame");
            item.FrameFillColorHex = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
            StudioCanvas.Refresh();
        }
    }

    private void ItemGeom_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized || _suppressUiEvents || StudioCanvas.SelectedItem is not PhotoItem item) return;
        PushUndo("Ubah Ukuran/Posisi Foto", mergeKey: "item-geom");
        item.WidthCm = Math.Clamp(ParseDouble(TxtItemW.Text, item.WidthCm), 0.5, 120);
        item.HeightCm = Math.Clamp(ParseDouble(TxtItemH.Text, item.HeightCm), 0.5, 120);
        item.XCm = ParseDouble(TxtItemX.Text, item.XCm);
        item.YCm = ParseDouble(TxtItemY.Text, item.YCm);
        StudioCanvas.Refresh();
    }

    private void QuickItemSize_Click(object sender, RoutedEventArgs e)
    {
        if (StudioCanvas.SelectedItem is not PhotoItem item || sender is not System.Windows.Controls.Button { Tag: string tag }) return;
        var parts = tag.Split(',');
        if (parts.Length < 3) return;
        PushUndo($"Ubah Ukuran ke {parts[2]}");
        item.WidthCm = double.Parse(parts[0], CultureInfo.InvariantCulture);
        item.HeightCm = double.Parse(parts[1], CultureInfo.InvariantCulture);
        item.SizeLabel = parts[2];
        LoadItemInspector(item);
        StudioCanvas.Refresh();
    }

    private void Outline_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized || _suppressUiEvents || StudioCanvas == null) return;
        var targets = StudioCanvas.SelectedItems.Count > 0
            ? StudioCanvas.SelectedItems
            : (StudioCanvas.SelectedItem != null ? [StudioCanvas.SelectedItem] : []);
        if (targets.Count == 0) return;

        PushUndo(targets.Count > 1 ? $"Ubah Outline ({targets.Count} foto)" : "Ubah Outline", mergeKey: "outline");
        var style = RbOutlineOff.IsChecked == true
            ? OutlineStyle.None
            : CmbOutlineStyle.SelectedIndex switch
            {
                1 => OutlineStyle.Dashed,
                2 => OutlineStyle.Dotted,
                _ => OutlineStyle.Solid
            };
        double thickness = Math.Clamp(ParseDouble(TxtOutlineThickness.Text, 0.3), 0.05, 5.0);

        foreach (var item in targets)
        {
            item.OutlineStyle = style;
            item.OutlineThicknessMm = thickness;
        }
        StudioCanvas.Refresh();
    }

    private void OutlineColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string hex }) return;
        var targets = StudioCanvas.SelectedItems.Count > 0
            ? StudioCanvas.SelectedItems
            : (StudioCanvas.SelectedItem != null ? [StudioCanvas.SelectedItem] : []);
        if (targets.Count == 0) return;

        PushUndo("Ubah Warna Outline");
        foreach (var item in targets)
        {
            item.OutlineColorHex = hex;
            if (item.OutlineStyle == OutlineStyle.None)
                item.OutlineStyle = OutlineStyle.Solid;
        }
        LoadItemInspector(StudioCanvas.SelectedItem);
        StudioCanvas.Refresh();
    }

    private void OutlineColorPick_Click(object sender, RoutedEventArgs e)
    {
        if (StudioCanvas.SelectedItem is not PhotoItem primary) return;
        var targets = StudioCanvas.SelectedItems.Count > 0
            ? StudioCanvas.SelectedItems
            : [primary];

        var cur = CanvasRenderer.ParseColor(primary.OutlineColorHex, Colors.Black);
        using var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(cur.R, cur.G, cur.B) };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            PushUndo("Ubah Warna Outline");
            var hex = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
            foreach (var item in targets)
                item.OutlineColorHex = hex;
            StudioCanvas.Refresh();
        }
    }

    private void BtnApplyOutlineAll_Click(object sender, RoutedEventArgs e)
    {
        if (StudioCanvas.SelectedItem is not PhotoItem src) return;
        PushUndo("Terapkan Outline ke Semua");
        foreach (var it in _activePage.Items)
        {
            it.OutlineStyle = src.OutlineStyle;
            it.OutlineThicknessMm = src.OutlineThicknessMm;
            it.OutlineColorHex = src.OutlineColorHex;
        }
        StudioCanvas.Refresh();
        TxtStatusBar.Text = "Pengaturan outline diterapkan ke semua foto di halaman ini.";
    }

    private void CmbItemTemplate_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || StudioCanvas.SelectedItem is not PhotoItem item) return;
        PushUndo("Ubah Template Foto");
        if (CmbItemTemplate.SelectedItem is PhotoTemplate tpl)
        {
            item.TemplateId = tpl.Id;
            item.TemplateSnapshot = tpl.Clone();
            item.WidthCm = tpl.DefaultWidthCm;
            item.HeightCm = tpl.DefaultHeightCm;
            item.SizeLabel = tpl.Name;
            if (string.IsNullOrWhiteSpace(item.CaptionText))
                item.CaptionText = tpl.DefaultCaption;
        }
        else
        {
            item.TemplateId = null;
            item.TemplateSnapshot = null;
            item.TemplateFrameColorOverrideHex = null;
        }
        LoadItemInspector(item);
        StudioCanvas.Refresh();
    }

    private void ItemCaption_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized || _suppressUiEvents || StudioCanvas.SelectedItem is not PhotoItem item) return;
        PushUndo("Ubah Caption Polaroid", mergeKey: "caption");
        item.CaptionText = TxtItemCaption.Text;
        StudioCanvas.Refresh();
    }

    private void BtnTemplateFrameColor_Click(object sender, RoutedEventArgs e)
    {
        if (StudioCanvas.SelectedItem is not PhotoItem item || item.TemplateSnapshot == null) return;
        var curHex = item.TemplateFrameColorOverrideHex ?? item.TemplateSnapshot.FrameColorHex;
        var cur = CanvasRenderer.ParseColor(curHex, Colors.White);
        using var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(cur.R, cur.G, cur.B) };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            PushUndo("Ubah Warna Bingkai Template");
            item.TemplateFrameColorOverrideHex = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
            StudioCanvas.Refresh();
        }
    }

    private void Crop_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized || _suppressUiEvents || StudioCanvas?.SelectedItem is not PhotoItem item) return;
        PushUndo("Ubah Mode Framing");
        item.CropMode = RbCropContain.IsChecked == true ? CropMode.Contain : CropMode.Cover;
        item.UseFreeClipTransform = false;
        StudioCanvas.Refresh();
    }

    private void CropSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isInitialized || _suppressUiEvents || StudioCanvas?.SelectedItem is not PhotoItem item) return;
        PushUndo("Ubah Framing Foto", mergeKey: "crop-slider");
        item.UseFreeClipTransform = false;
        item.CropZoom = SldCropZoom.Value;
        item.CropOffsetX = SldCropX.Value;
        item.CropOffsetY = SldCropY.Value;
        StudioCanvas.Refresh();
    }

    private void BtnResetCrop_Click(object sender, RoutedEventArgs e)
    {
        if (StudioCanvas.SelectedItem is not PhotoItem item) return;
        PushUndo("Reset Framing Foto");
        item.ResetContentTransform();
        item.CropMode = CropMode.Cover;
        LoadItemInspector(item);
        StudioCanvas.Refresh();
    }

    // ==================== ITEM ACTIONS ====================
    private void BtnRotateItem_Click(object sender, RoutedEventArgs e)
    {
        if (StudioCanvas.SelectedItem != null) RotateItem90(StudioCanvas.SelectedItem);
    }

    private void RotateItem90(PhotoItem item)
    {
        PushUndo("Putar Foto 90°");
        double cx = item.XCm + item.WidthCm / 2.0;
        double cy = item.YCm + item.HeightCm / 2.0;
        (item.WidthCm, item.HeightCm) = (item.HeightCm, item.WidthCm);
        item.XCm = cx - item.WidthCm / 2.0;
        item.YCm = cy - item.HeightCm / 2.0;
        item.RotationDeg = 0.0;
        item.ContentRotationDeg = (item.ContentRotationDeg + 90.0) % 360.0;
        LoadItemInspector(item);
        StudioCanvas.Refresh();
    }

    private void BtnFlipItem_Click(object sender, RoutedEventArgs e)
    {
        if (StudioCanvas.SelectedItem is not PhotoItem item) return;
        PushUndo("Flip Foto");
        item.FlipHorizontal = !item.FlipHorizontal;
        StudioCanvas.Refresh();
    }

    private void BtnItemGreyscale_Click(object sender, RoutedEventArgs e)
    {
        var targets = StudioCanvas.SelectedItems.Count > 0
            ? StudioCanvas.SelectedItems
            : (StudioCanvas.SelectedItem != null ? [StudioCanvas.SelectedItem] : []);
        if (targets.Count == 0 || targets.All(t => t.IsGrayscale)) return;

        PushUndo(targets.Count > 1 ? $"Ubah {targets.Count} Foto ke Greyscale" : "Ubah Foto ke Greyscale");
        foreach (var item in targets)
            item.IsGrayscale = true;
        StudioCanvas.Refresh();
        TxtStatusBar.Text = targets.Count > 1
            ? $"{targets.Count} foto diubah menjadi Hitam Putih (Greyscale)."
            : "Foto diubah menjadi Hitam Putih (Greyscale).";
    }

    private void BtnItemColor_Click(object sender, RoutedEventArgs e)
    {
        var targets = StudioCanvas.SelectedItems.Count > 0
            ? StudioCanvas.SelectedItems
            : (StudioCanvas.SelectedItem != null ? [StudioCanvas.SelectedItem] : []);
        if (targets.Count == 0 || targets.All(t => !t.IsGrayscale)) return;

        PushUndo(targets.Count > 1 ? $"Kembalikan {targets.Count} Foto ke Warna Asli" : "Kembalikan Foto ke Warna Asli");
        foreach (var item in targets)
            item.IsGrayscale = false;
        StudioCanvas.Refresh();
        TxtStatusBar.Text = targets.Count > 1
            ? $"{targets.Count} foto dikembalikan ke warna asli."
            : "Foto dikembalikan ke warna asli.";
    }

    private void BtnDuplicateItem_Click(object sender, RoutedEventArgs e)
    {
        if (StudioCanvas.SelectedItem != null) DuplicateItem(StudioCanvas.SelectedItem);
    }

    private void DuplicateItem(PhotoItem item)
    {
        PushUndo("Duplikat Foto");
        var copy = item.Clone(newId: true);
        copy.XCm += 0.5;
        copy.YCm += 0.5;
        copy.ZIndex = _activePage.Items.Max(i => i.ZIndex) + 1;
        _activePage.Items.Add(copy);
        StudioCanvas.SelectItem(copy);
        LstPages.Items.Refresh();
    }

    private void CopySelectedItems()
    {
        var targets = StudioCanvas.SelectedItems.Count > 0
            ? StudioCanvas.SelectedItems
            : (StudioCanvas.SelectedItem != null ? [StudioCanvas.SelectedItem] : []);
        if (targets.Count == 0) return;

        _clipboardItems.Clear();
        foreach (var it in targets)
            _clipboardItems.Add(it.Clone(newId: true));

        TxtStatusBar.Text = _clipboardItems.Count > 1
            ? $"{_clipboardItems.Count} foto disalin (Ctrl+V untuk tempel)."
            : "Foto disalin (Ctrl+V untuk tempel).";
    }

    private void PasteClipboardItems()
    {
        if (_clipboardItems.Count == 0) return;
        PushUndo(_clipboardItems.Count > 1 ? $"Tempel {_clipboardItems.Count} Foto" : "Tempel Foto");

        int z = _activePage.Items.Count > 0 ? _activePage.Items.Max(i => i.ZIndex) + 1 : 0;
        var pasted = new List<PhotoItem>();
        foreach (var src in _clipboardItems)
        {
            var copy = src.Clone(newId: true);
            copy.XCm = Math.Min(_activePage.WidthCm - copy.WidthCm, copy.XCm + 0.5);
            copy.YCm = Math.Min(_activePage.HeightCm - copy.HeightCm, copy.YCm + 0.5);
            copy.ZIndex = z++;
            _activePage.Items.Add(copy);
            pasted.Add(copy);
        }

        // Update clipboard offset so repeated Ctrl+V cascades neatly
        _clipboardItems.Clear();
        foreach (var p in pasted)
            _clipboardItems.Add(p.Clone(newId: true));

        StudioCanvas.SelectedItems.Clear();
        StudioCanvas.SelectedItems.AddRange(pasted);
        StudioCanvas.SelectItem(pasted.LastOrDefault(), notify: false);
        StudioCanvas.SelectedItems.Clear();
        StudioCanvas.SelectedItems.AddRange(pasted);
        StudioCanvas.Refresh();
        LstPages.Items.Refresh();
        LoadItemInspector(StudioCanvas.SelectedItem);
        TxtStatusBar.Text = pasted.Count > 1
            ? $"{pasted.Count} foto ditempel ke canvas."
            : "Foto ditempel ke canvas.";
    }

    private void BtnDeleteItem_Click(object sender, RoutedEventArgs e)
    {
        var targets = StudioCanvas.SelectedItems.Count > 0
            ? StudioCanvas.SelectedItems.ToList()
            : (StudioCanvas.SelectedItem != null ? [StudioCanvas.SelectedItem] : []);
        if (targets.Count == 0) return;

        PushUndo(targets.Count > 1 ? $"Hapus {targets.Count} Foto" : "Hapus Foto");
        foreach (var item in targets)
            _activePage.Items.Remove(item);
        StudioCanvas.SelectItem(null);
        LstPages.Items.Refresh();
        TxtStatusBar.Text = targets.Count > 1
            ? $"{targets.Count} foto dihapus dari canvas."
            : "Foto dihapus dari canvas.";
    }

    private void DeleteItem(PhotoItem item)
    {
        PushUndo("Hapus Foto");
        _activePage.Items.Remove(item);
        StudioCanvas.SelectItem(null);
        LstPages.Items.Refresh();
    }

    private void BringToFront(PhotoItem item)
    {
        PushUndo("Bawa ke Depan");
        item.ZIndex = _activePage.Items.Max(i => i.ZIndex) + 1;
        StudioCanvas.Refresh();
    }

    private void SendToBack(PhotoItem item)
    {
        PushUndo("Kirim ke Belakang");
        item.ZIndex = _activePage.Items.Min(i => i.ZIndex) - 1;
        StudioCanvas.Refresh();
    }

    // ==================== BACKGROUND REPLACE ====================
    private void BtnChangeBgSelected_Click(object sender, RoutedEventArgs e)
    {
        if (StudioCanvas.SelectedItem != null)
            OpenBackgroundDialogForItem(StudioCanvas.SelectedItem);
        else if (LstPhotos.SelectedItem is PhotoLibraryViewItem li)
            OpenBackgroundDialogForEntry(li.Entry);
        else if (_libraryItems.Count > 0)
            OpenBackgroundDialogForEntry(_libraryItems[0].Entry);
        else
            System.Windows.MessageBox.Show("Pilih foto di canvas atau tambahkan foto ke galeri terlebih dahulu.", "Ganti Latar", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OpenBackgroundDialogForItem(PhotoItem item)
    {
        var dlg = new BackgroundReplaceWindow(item.SourcePath, item.DisplayName) { Owner = this };
        if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.ResultProcessedPath)) return;

        PushUndo("Ganti Latar Foto");
        if (dlg.ApplyToAllCopies)
        {
            foreach (var p in _pages)
            {
                foreach (var it in p.Items.Where(x => string.Equals(x.SourcePath, item.SourcePath, StringComparison.OrdinalIgnoreCase)))
                {
                    it.ProcessedImagePath = dlg.ResultProcessedPath;
                    it.AppliedBackgroundHex = dlg.ResultColorHex;
                }
            }
            foreach (var li in _libraryItems.Where(x => string.Equals(x.Entry.OriginalPath, item.SourcePath, StringComparison.OrdinalIgnoreCase)))
            {
                li.Entry.ProcessedPath = dlg.ResultProcessedPath;
                li.Entry.AppliedBackgroundHex = dlg.ResultColorHex;
            }
            RefreshLibraryList();
        }
        else
        {
            item.ProcessedImagePath = dlg.ResultProcessedPath;
            item.AppliedBackgroundHex = dlg.ResultColorHex;
        }

        StudioCanvas.Refresh();
        TxtStatusBar.Text = $"Latar foto diganti menjadi {dlg.ResultColorHex}.";
    }

    private void OpenBackgroundDialogForEntry(ImportedPhotoEntry entry)
    {
        var dlg = new BackgroundReplaceWindow(entry.OriginalPath, entry.FileName) { Owner = this };
        if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.ResultProcessedPath)) return;

        entry.ProcessedPath = dlg.ResultProcessedPath;
        entry.AppliedBackgroundHex = dlg.ResultColorHex;

        if (dlg.ApplyToAllCopies)
        {
            PushUndo("Ganti Latar Foto");
            foreach (var p in _pages)
            {
                foreach (var it in p.Items.Where(x => string.Equals(x.SourcePath, entry.OriginalPath, StringComparison.OrdinalIgnoreCase)))
                {
                    it.ProcessedImagePath = dlg.ResultProcessedPath;
                    it.AppliedBackgroundHex = dlg.ResultColorHex;
                }
            }
        }
        RefreshLibraryList();
        StudioCanvas.Refresh();
        TxtStatusBar.Text = $"Latar foto '{entry.FileName}' diganti menjadi {dlg.ResultColorHex}.";
    }

    // ==================== TEMPLATE MANAGER ====================
    private void BtnManageTemplates_Click(object sender, RoutedEventArgs e)
    {
        string? sample = StudioCanvas.SelectedItem?.ActiveImagePath ?? _libraryItems.FirstOrDefault()?.Entry.ActivePath;
        var dlg = new TemplateManagerWindow(sample) { Owner = this };
        bool? res = dlg.ShowDialog();

        if (dlg.TemplatesChanged)
        {
            _templates = TemplateService.LoadAllTemplates();
            RefreshTemplateDropdowns();
            UpdateAutoFitEstimate();
        }

        if (res == true && dlg.SelectedTemplate != null)
        {
            if (StudioCanvas.SelectedItem != null)
            {
                var item = StudioCanvas.SelectedItem;
                item.TemplateId = dlg.SelectedTemplate.Id;
                item.TemplateSnapshot = dlg.SelectedTemplate.Clone();
                item.WidthCm = dlg.SelectedTemplate.DefaultWidthCm;
                item.HeightCm = dlg.SelectedTemplate.DefaultHeightCm;
                item.SizeLabel = dlg.SelectedTemplate.Name;
                LoadItemInspector(item);
                StudioCanvas.Refresh();
            }
            else if (_libraryItems.Count > 0)
            {
                var entry = (LstPhotos.SelectedItem as PhotoLibraryViewItem)?.Entry ?? _libraryItems[0].Entry;
                PlaceEntryOnCanvas(entry, dlg.SelectedTemplate);
            }
        }
    }

    // ==================== ZOOM & VIEW OPTIONS ====================
    private void SetZoom(double zoom)
    {
        StudioCanvas.Zoom = Math.Clamp(zoom, 0.2, 2.5);
        TxtZoom.Text = $"{StudioCanvas.Zoom * 100:0}%";
    }

    private void BtnZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(StudioCanvas.Zoom + 0.15);
    private void BtnZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(StudioCanvas.Zoom - 0.15);

    private void BtnZoomFit_Click(object sender, RoutedEventArgs e) => FitCanvasToView();

    private void BtnCenterMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn) return;
        var menu = new System.Windows.Controls.ContextMenu();

        var miBoth = new System.Windows.Controls.MenuItem { Header = "⊞  Center di Tengah Canvas (H + V)" };
        miBoth.Click += (_, _) => CenterSelectedItems(horizontal: true, vertical: true);

        var miH = new System.Windows.Controls.MenuItem { Header = "↔  Center Horizontal (Kiri – Kanan)" };
        miH.Click += (_, _) => CenterSelectedItems(horizontal: true, vertical: false);

        var miV = new System.Windows.Controls.MenuItem { Header = "↕  Center Vertical (Atas – Bawah)" };
        miV.Click += (_, _) => CenterSelectedItems(horizontal: false, vertical: true);

        menu.Items.Add(miBoth);
        menu.Items.Add(new Separator());
        menu.Items.Add(miH);
        menu.Items.Add(miV);

        btn.ContextMenu = menu;
        menu.PlacementTarget = btn;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void CenterSelectedItems(bool horizontal, bool vertical)
    {
        var targets = StudioCanvas.SelectedItems.Count > 0
            ? StudioCanvas.SelectedItems.ToList()
            : (StudioCanvas.SelectedItem != null ? [StudioCanvas.SelectedItem] : _activePage.Items.ToList());

        if (targets.Count == 0)
        {
            TxtStatusBar.Text = "Tidak ada foto di canvas untuk di-center.";
            return;
        }

        double minX = targets.Min(i => i.XCm);
        double minY = targets.Min(i => i.YCm);
        double maxX = targets.Max(i => i.XCm + i.WidthCm);
        double maxY = targets.Max(i => i.YCm + i.HeightCm);

        double dx = horizontal ? (_activePage.WidthCm - (maxX - minX)) / 2.0 - minX : 0.0;
        double dy = vertical ? (_activePage.HeightCm - (maxY - minY)) / 2.0 - minY : 0.0;

        string mode = (horizontal && vertical) ? "Tengah Canvas" : (horizontal ? "Center Horizontal" : "Center Vertical");
        PushUndo(mode);

        foreach (var it in targets)
        {
            it.XCm += dx;
            it.YCm += dy;
        }

        LoadItemInspector(StudioCanvas.SelectedItem);
        StudioCanvas.Refresh();
        TxtStatusBar.Text = targets.Count > 1
            ? $"{targets.Count} foto diposisikan ke {mode}."
            : $"Foto diposisikan ke {mode}.";
    }

    private void FitCanvasToView()
    {
        if (CanvasScroll.ActualWidth <= 50 || CanvasScroll.ActualHeight <= 50) return;
        double pageW = UnitHelper.CmToDip(_activePage.WidthCm);
        double pageH = UnitHelper.CmToDip(_activePage.HeightCm);
        double zX = (CanvasScroll.ActualWidth - 90) / pageW;
        double zY = (CanvasScroll.ActualHeight - 90) / pageH;
        SetZoom(Math.Clamp(Math.Min(zX, zY), 0.25, 1.5));
    }

    private void CanvasScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            SetZoom(StudioCanvas.Zoom + (e.Delta > 0 ? 0.1 : -0.1));
            e.Handled = true;
        }
    }

    private void CanvasOption_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized || StudioCanvas == null || ChkShowMargin == null || ChkShowGrid == null || ChkSnap == null) return;
        StudioCanvas.ShowMarginGuide = ChkShowMargin.IsChecked == true;
        StudioCanvas.ShowGridGuide = ChkShowGrid.IsChecked == true;
        StudioCanvas.SnapEnabled = ChkSnap.IsChecked == true;
    }

    private void ChkCropMarks_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _activePage == null || StudioCanvas == null) return;
        PushUndo("Ubah Garis Potong");
        _activePage.ShowCropMarks = ChkCropMarks.IsChecked == true;
        StudioCanvas.Refresh();
    }

    // ==================== PRINT & EXPORT ====================
    private void BtnPrint_Click(object sender, RoutedEventArgs e)
    {
        var pagesToPrint = ChkPrintAllPages.IsChecked == true ? _pages.ToList() : [_activePage];
        if (pagesToPrint.All(p => p.Items.Count == 0))
        {
            System.Windows.MessageBox.Show("Belum ada foto di canvas untuk dicetak.", "Cetak", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            if (PrintService.PrintPages(this, pagesToPrint, $"CetakFoto Studio ({_activePage.CanvasPresetId})"))
                TxtStatusBar.Text = $"Perintah cetak ({pagesToPrint.Count} halaman) dikirim ke printer.";
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Gagal mencetak:\n{ex.Message}", "Error Cetak", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnExportImage_Click(object sender, RoutedEventArgs e)
    {
        var sfd = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Ekspor Halaman Aktif (300 DPI)",
            Filter = "JPEG Image (*.jpg)|*.jpg|PNG Image (*.png)|*.png",
            FileName = $"CetakFoto_{_activePage.CanvasPresetId}_{DateTime.Now:yyyyMMdd_HHmm}"
        };
        if (sfd.ShowDialog() != true) return;

        try
        {
            PrintService.ExportPageAsImage(_activePage, sfd.FileName, dpi: 300.0);
            TxtStatusBar.Text = $"Berhasil diekspor (300 DPI): {sfd.FileName}";
            System.Windows.MessageBox.Show($"Gambar siap cetak (300 DPI) berhasil disimpan:\n{sfd.FileName}", "Ekspor Selesai", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Gagal mengekspor gambar:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static double ParseDouble(string? text, double fallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        var norm = text.Trim().Replace(',', '.');
        return double.TryParse(norm, NumberStyles.Any, CultureInfo.InvariantCulture, out var val) ? val : fallback;
    }
}
