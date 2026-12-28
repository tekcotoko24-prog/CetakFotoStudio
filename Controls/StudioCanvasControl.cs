using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CetakFotoStudio.Models;
using CetakFotoStudio.Services;
using Brushes = System.Windows.Media.Brushes;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;
using Pen = System.Windows.Media.Pen;

namespace CetakFotoStudio.Controls;

public class StudioCanvasControl : FrameworkElement
{
    public static readonly DependencyProperty PageProperty =
        DependencyProperty.Register(nameof(Page), typeof(CanvasPage), typeof(StudioCanvasControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty ZoomProperty =
        DependencyProperty.Register(nameof(Zoom), typeof(double), typeof(StudioCanvasControl),
            new FrameworkPropertyMetadata(0.75, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty ShowMarginGuideProperty =
        DependencyProperty.Register(nameof(ShowMarginGuide), typeof(bool), typeof(StudioCanvasControl),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowGridGuideProperty =
        DependencyProperty.Register(nameof(ShowGridGuide), typeof(bool), typeof(StudioCanvasControl),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SnapEnabledProperty =
        DependencyProperty.Register(nameof(SnapEnabled), typeof(bool), typeof(StudioCanvasControl),
            new FrameworkPropertyMetadata(true));

    public CanvasPage? Page
    {
        get => (CanvasPage?)GetValue(PageProperty);
        set => SetValue(PageProperty, value);
    }

    public double Zoom
    {
        get => (double)GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, Math.Clamp(value, 0.2, 3.0));
    }

    public bool ShowMarginGuide
    {
        get => (bool)GetValue(ShowMarginGuideProperty);
        set => SetValue(ShowMarginGuideProperty, value);
    }

    public bool ShowGridGuide
    {
        get => (bool)GetValue(ShowGridGuideProperty);
        set => SetValue(ShowGridGuideProperty, value);
    }

    public bool SnapEnabled
    {
        get => (bool)GetValue(SnapEnabledProperty);
        set => SetValue(SnapEnabledProperty, value);
    }

    public PhotoItem? SelectedItem { get; private set; }
    public List<PhotoItem> SelectedItems { get; } = [];
    public bool IsEditingFrame => _editingFrameItemId != null && SelectedItem?.Id == _editingFrameItemId;

    public event EventHandler<PhotoItem?>? SelectionChanged;
    public event EventHandler<string>? BeforeCanvasModify;
    public event EventHandler? CanvasModified;
    public event EventHandler<bool>? FrameEditModeChanged;
    public event EventHandler<PhotoItem>? ItemDoubleClicked;
    public event EventHandler<string[]>? ExternalFilesDropped;
    public event EventHandler<(PhotoItem frame, string[] files)>? ExternalFilesDroppedOnFrame;

    public event EventHandler<PhotoItem>? RequestChangeBackground;
    public event EventHandler<PhotoItem>? RequestDuplicate;
    public event EventHandler<PhotoItem>? RequestDelete;
    public event EventHandler<PhotoItem>? RequestRotate90;
    public event EventHandler<PhotoItem>? RequestBringToFront;
    public event EventHandler<PhotoItem>? RequestSendToBack;
    public event EventHandler<PhotoItem>? RequestExtractFrameContent;
    public event EventHandler<PhotoItem>? RequestClearFrameContent;
    public event EventHandler<PhotoItem>? RequestResetFrameContent;

    private enum DragMode { None, Move, MultiMove, MarqueeSelect, ResizeTL, ResizeTR, ResizeBL, ResizeBR, ContentMove, ContentScale }
    private DragMode _dragMode = DragMode.None;
    private System.Windows.Point _dragStartCanvas;
    private Rect _dragStartItemCm;
    private Rect _marqueeRectDip;
    private readonly Dictionary<string, System.Windows.Point> _multiDragStartCm = [];
    private double _dragStartContentOffXCm;
    private double _dragStartContentOffYCm;
    private double _dragStartContentScale = 1.0;
    private double _dragStartContentDist = 1.0;
    private System.Windows.Point _dragContentCenterDip;
    private bool _hasMovedDuringDrag;
    private string? _editingFrameItemId;

    private readonly List<double> _snapLinesXCm = [];
    private readonly List<double> _snapLinesYCm = [];

    private MenuItem? _miEditFrame;
    private MenuItem? _miExtractContent;
    private MenuItem? _miClearFrame;
    private MenuItem? _miResetContent;

    private const double HandleRadiusScreen = 5.5;
    private const double SnapToleranceCm = 0.20;

    public StudioCanvasControl()
    {
        Focusable = true;
        AllowDrop = true;
        Cursor = System.Windows.Input.Cursors.Arrow;

        BuildContextMenu();
    }

    public void SelectItem(PhotoItem? item, bool notify = true)
    {
        if (_editingFrameItemId != null && item?.Id != _editingFrameItemId)
        {
            _editingFrameItemId = null;
            FrameEditModeChanged?.Invoke(this, false);
        }

        SelectedItems.Clear();
        SelectedItem = item;
        if (item != null) SelectedItems.Add(item);
        InvalidateVisual();
        if (notify) SelectionChanged?.Invoke(this, SelectedItem);
    }

    public void SelectAllItems()
    {
        if (Page == null || IsEditingFrame || Page.Items.Count == 0) return;
        SelectedItems.Clear();
        SelectedItems.AddRange(Page.Items);
        SelectedItem = SelectedItems.LastOrDefault();
        Focus();
        InvalidateVisual();
        SelectionChanged?.Invoke(this, SelectedItem);
    }

    public void EnterFrameEditMode(PhotoItem item)
    {
        if (Page == null || !Page.Items.Contains(item) || !item.HasImage) return;
        EnsureFreeClipInitialized(item);
        SelectedItem = item;
        _editingFrameItemId = item.Id;
        Focus();
        InvalidateVisual();
        FrameEditModeChanged?.Invoke(this, true);
        SelectionChanged?.Invoke(this, SelectedItem);
    }

    public void ExitFrameEditMode()
    {
        if (_editingFrameItemId == null) return;
        _editingFrameItemId = null;
        _dragMode = DragMode.None;
        InvalidateVisual();
        FrameEditModeChanged?.Invoke(this, false);
        SelectionChanged?.Invoke(this, SelectedItem);
    }

    public void Refresh() => InvalidateVisual();

    private void EnsureFreeClipInitialized(PhotoItem item)
    {
        if (item.UseFreeClipTransform) return;
        var bmp = ImageCacheService.LoadBitmap(item.ActiveImagePath, 1600);
        if (bmp != null)
        {
            var slot = CanvasRenderer.GetSlotLocalRect(item);
            var cur = CanvasRenderer.GetImageLocalRect(item, slot, bmp);

            double imgRatio = (double)bmp.PixelWidth / Math.Max(1, bmp.PixelHeight);
            double boxRatio = slot.Width / Math.Max(1, slot.Height);
            double baseW = item.CropMode == CropMode.Cover
                ? (imgRatio > boxRatio ? slot.Height * imgRatio : slot.Width)
                : (imgRatio > boxRatio ? slot.Width : slot.Height * imgRatio);

            item.ContentScale = Math.Clamp(cur.Width / Math.Max(1, baseW), 0.15, 6.0);
            double curCx = cur.Left + cur.Width / 2.0;
            double curCy = cur.Top + cur.Height / 2.0;
            item.ContentOffsetXCm = UnitHelper.DipToCm(curCx - (slot.Left + slot.Width / 2.0));
            item.ContentOffsetYCm = UnitHelper.DipToCm(curCy - (slot.Top + slot.Height / 2.0));
        }
        item.UseFreeClipTransform = true;
    }

    private void BuildContextMenu()
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) =>
        {
            bool hasSel = SelectedItem != null;
            bool hasImg = SelectedItem?.HasImage == true;
            if (_miEditFrame != null)
            {
                _miEditFrame.IsEnabled = hasImg;
                _miEditFrame.Header = IsEditingFrame ? "✔  Selesai Edit Isi Frame" : "✂  Edit Isi Frame (PowerClip)";
            }
            if (_miExtractContent != null) _miExtractContent.IsEnabled = hasImg;
            if (_miClearFrame != null) _miClearFrame.IsEnabled = hasImg;
            if (_miResetContent != null) _miResetContent.IsEnabled = hasImg;
            foreach (var obj in menu.Items)
            {
                if (obj is MenuItem mi && mi != _miEditFrame && mi != _miExtractContent && mi != _miClearFrame && mi != _miResetContent)
                    mi.IsEnabled = hasSel;
            }
        };

        MenuItem Add(string header, Action<PhotoItem> action)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => { if (SelectedItem != null) action(SelectedItem); };
            menu.Items.Add(mi);
            return mi;
        }

        _miEditFrame = Add("✂  Edit Isi Frame (PowerClip)", item =>
        {
            if (IsEditingFrame) ExitFrameEditMode();
            else EnterFrameEditMode(item);
        });
        _miExtractContent = Add("↗  Keluarkan Foto dari Frame (Extract)", item => RequestExtractFrameContent?.Invoke(this, item));
        _miResetContent = Add("▣  Reset Posisi Isi Frame", item => RequestResetFrameContent?.Invoke(this, item));
        _miClearFrame = Add("▭  Kosongkan Isi Frame", item => RequestClearFrameContent?.Invoke(this, item));

        menu.Items.Add(new Separator());
        Add("🎨  Ganti Latar Foto...", item => RequestChangeBackground?.Invoke(this, item));
        menu.Items.Add(new Separator());
        Add("⧉  Duplikat (Ctrl+D)", item => RequestDuplicate?.Invoke(this, item));
        Add("↻  Putar 90°", item => RequestRotate90?.Invoke(this, item));
        Add("⬆  Bawa ke Depan", item => RequestBringToFront?.Invoke(this, item));
        Add("⬇  Kirim ke Belakang", item => RequestSendToBack?.Invoke(this, item));
        menu.Items.Add(new Separator());
        Add("🗑  Hapus (Delete)", item => RequestDelete?.Invoke(this, item));

        ContextMenu = menu;
    }

    protected override System.Windows.Size MeasureOverride(System.Windows.Size availableSize)
    {
        if (Page == null) return new System.Windows.Size(400, 500);
        return new System.Windows.Size(
            UnitHelper.CmToDip(Page.WidthCm) * Zoom,
            UnitHelper.CmToDip(Page.HeightCm) * Zoom);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (Page == null) return;

        double pageW = UnitHelper.CmToDip(Page.WidthCm);
        double pageH = UnitHelper.CmToDip(Page.HeightCm);
        var dpi = VisualTreeHelper.GetDpi(this);

        // Paper drop shadow on desk
        dc.DrawRectangle(
            new SolidColorBrush(System.Windows.Media.Color.FromArgb(40, 15, 23, 42)),
            null,
            new Rect(6, 8, pageW * Zoom, pageH * Zoom));

        dc.PushTransform(new ScaleTransform(Zoom, Zoom));

        // Render page at preview decode quality for buttery dragging
        CanvasRenderer.RenderPage(dc, Page, forPrint: false, ShowMarginGuide, ShowGridGuide,
            pixelsPerDip: dpi.PixelsPerDip, maxDecodeWidth: 1600, editingFrameItemId: _editingFrameItemId);

        // Snap guide lines
        if (_snapLinesXCm.Count > 0 || _snapLinesYCm.Count > 0)
        {
            var snapPen = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(236, 72, 153)), 1.0 / Zoom)
            {
                DashStyle = new DashStyle([4, 3], 0)
            };
            snapPen.Freeze();
            foreach (var sx in _snapLinesXCm)
            {
                double dx = UnitHelper.CmToDip(sx);
                dc.DrawLine(snapPen, new System.Windows.Point(dx, 0), new System.Windows.Point(dx, pageH));
            }
            foreach (var sy in _snapLinesYCm)
            {
                double dy = UnitHelper.CmToDip(sy);
                dc.DrawLine(snapPen, new System.Windows.Point(0, dy), new System.Windows.Point(pageW, dy));
            }
        }

        // Selection box / Multi-selection / PowerClip Edit Frame overlay
        if (SelectedItems.Count > 1)
        {
            DrawMultiSelectionOverlay(dc, dpi.PixelsPerDip);
        }
        else if (SelectedItem != null && Page.Items.Contains(SelectedItem))
        {
            if (IsEditingFrame)
                DrawFrameEditOverlay(dc, SelectedItem, dpi.PixelsPerDip);
            else
                DrawStandardSelectionOverlay(dc, SelectedItem, dpi.PixelsPerDip);
        }

        // Rubber-band marquee selection rectangle
        if (_dragMode == DragMode.MarqueeSelect && _marqueeRectDip.Width > 1 && _marqueeRectDip.Height > 1)
        {
            var mFill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(40, 37, 99, 235));
            mFill.Freeze();
            var mPen = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(37, 99, 235)), 1.2 / Zoom)
            {
                DashStyle = new DashStyle([4, 2], 0)
            };
            mPen.Freeze();
            dc.DrawRectangle(mFill, mPen, _marqueeRectDip);
        }

        // Paper border crisp hairline
        var borderPen = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(203, 213, 225)), 1.0 / Zoom);
        borderPen.Freeze();
        dc.DrawRectangle(null, borderPen, new Rect(0, 0, pageW, pageH));

        dc.Pop();
    }

    private void DrawStandardSelectionOverlay(DrawingContext dc, PhotoItem item, double pixelsPerDip)
    {
        double x = UnitHelper.CmToDip(item.XCm);
        double y = UnitHelper.CmToDip(item.YCm);
        double w = UnitHelper.CmToDip(item.WidthCm);
        double h = UnitHelper.CmToDip(item.HeightCm);

        var selPen = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(37, 99, 235)), 1.8 / Zoom);
        selPen.Freeze();
        dc.DrawRectangle(null, selPen, new Rect(x, y, w, h));

        double hr = HandleRadiusScreen / Zoom;
        var handleFill = Brushes.White;
        var handlePen = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(37, 99, 235)), 1.5 / Zoom);
        handlePen.Freeze();

        System.Windows.Point[] corners =
        [
            new(x, y), new(x + w, y), new(x, y + h), new(x + w, y + h)
        ];
        foreach (var c in corners)
            dc.DrawRectangle(handleFill, handlePen, new Rect(c.X - hr, c.Y - hr, hr * 2, hr * 2));

        // Dimension & frame badge
        var labelText = $"{item.WidthCm:0.##} × {item.HeightCm:0.##} cm";
        if (!string.IsNullOrEmpty(item.SizeLabel))
            labelText = $"{item.SizeLabel} · {labelText}";
        if (item.FrameShape != FrameShape.Rectangle)
            labelText += $" · {FrameGeometryHelper.GetShapeDisplayName(item.FrameShape)}";

        DrawBadge(dc, labelText, x, y + h + 4 / Zoom, System.Windows.Media.Color.FromRgb(37, 99, 235), pixelsPerDip);
    }

    private void DrawMultiSelectionOverlay(DrawingContext dc, double pixelsPerDip)
    {
        if (Page == null) return;
        var selPen = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(37, 99, 235)), 1.8 / Zoom);
        selPen.Freeze();

        double minX = double.MaxValue, maxY = double.MinValue;
        foreach (var item in SelectedItems)
        {
            if (!Page.Items.Contains(item)) continue;
            double x = UnitHelper.CmToDip(item.XCm);
            double y = UnitHelper.CmToDip(item.YCm);
            double w = UnitHelper.CmToDip(item.WidthCm);
            double h = UnitHelper.CmToDip(item.HeightCm);
            dc.DrawRectangle(null, selPen, new Rect(x, y, w, h));
            if (x < minX) minX = x;
            if (y + h > maxY) maxY = y + h;
        }

        if (minX < double.MaxValue)
            DrawBadge(dc, $"{SelectedItems.Count} foto dipilih · Seret untuk geser · Delete hapus", minX, maxY + 4 / Zoom,
                System.Windows.Media.Color.FromRgb(37, 99, 235), pixelsPerDip);
    }

    private void DrawFrameEditOverlay(DrawingContext dc, PhotoItem item, double pixelsPerDip)
    {
        double x = UnitHelper.CmToDip(item.XCm);
        double y = UnitHelper.CmToDip(item.YCm);
        var slotLocal = CanvasRenderer.GetSlotLocalRect(item);
        var slotGlobal = new Rect(x + slotLocal.Left, y + slotLocal.Top, slotLocal.Width, slotLocal.Height);

        var effShape = item.FrameShape;
        double effRadius = item.FrameCornerRadius;
        if (item.TemplateSnapshot != null && item.FrameShape == FrameShape.Rectangle && item.TemplateSnapshot.PhotoCornerRadiusRatio > 0.001)
        {
            effShape = FrameShape.RoundedRectangle;
            effRadius = item.TemplateSnapshot.PhotoCornerRadiusRatio;
        }

        // Cyan highlight around the Frame container boundary
        var frameGeo = FrameGeometryHelper.CreateGeometry(slotGlobal, effShape, effRadius);
        var framePen = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(2, 132, 199)), 2.2 / Zoom);
        framePen.Freeze();
        dc.DrawGeometry(null, framePen, frameGeo);

        // Dashed box + circular handles around the FULL clipped photo content inside the Frame
        var contentGlobal = GetContentGlobalRect(item);
        if (contentGlobal.HasValue)
        {
            var cr = contentGlobal.Value;
            var contentPen = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(234, 88, 12)), 1.4 / Zoom)
            {
                DashStyle = new DashStyle([5, 3], 0)
            };
            contentPen.Freeze();
            dc.DrawRectangle(null, contentPen, cr);

            double hr = (HandleRadiusScreen + 0.5) / Zoom;
            var fill = Brushes.White;
            var hp = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(234, 88, 12)), 1.6 / Zoom);
            hp.Freeze();
            foreach (var c in new[] { cr.TopLeft, cr.TopRight, cr.BottomLeft, cr.BottomRight })
                dc.DrawEllipse(fill, hp, c, hr, hr);
        }

        DrawBadge(dc,
            "✂ Mode Edit Isi Frame · Seret foto · Tarik sudut/Scroll zoom · Enter/Esc selesai",
            slotGlobal.Left,
            Math.Max(2 / Zoom, slotGlobal.Top - 22 / Zoom),
            System.Windows.Media.Color.FromRgb(2, 132, 199),
            pixelsPerDip);
    }

    private void DrawBadge(DrawingContext dc, string text, double left, double top, System.Windows.Media.Color bg, double pixelsPerDip)
    {
        var ft = new FormattedText(
            text,
            System.Globalization.CultureInfo.CurrentCulture,
            System.Windows.FlowDirection.LeftToRight,
            new Typeface("Segoe UI Semibold"),
            10.8 / Zoom,
            Brushes.White,
            pixelsPerDip);
        double padX = 6 / Zoom;
        double padY = 2.5 / Zoom;
        var badgeRect = new Rect(left, top, ft.Width + padX * 2, ft.Height + padY * 2);
        dc.DrawRoundedRectangle(new SolidColorBrush(bg), null, badgeRect, 3 / Zoom, 3 / Zoom);
        dc.DrawText(ft, new System.Windows.Point(badgeRect.Left + padX, badgeRect.Top + padY));
    }

    private Rect? GetContentGlobalRect(PhotoItem item)
    {
        var bmp = ImageCacheService.LoadBitmap(item.ActiveImagePath, 1600);
        if (bmp == null) return null;
        var slot = CanvasRenderer.GetSlotLocalRect(item);
        var imgLocal = CanvasRenderer.GetImageLocalRect(item, slot, bmp);
        if (Math.Abs(item.ContentRotationDeg) > 0.01)
        {
            double cx = imgLocal.Left + imgLocal.Width / 2.0;
            double cy = imgLocal.Top + imgLocal.Height / 2.0;
            imgLocal = new RotateTransform(item.ContentRotationDeg, cx, cy).TransformBounds(imgLocal);
        }
        return new Rect(
            UnitHelper.CmToDip(item.XCm) + imgLocal.Left,
            UnitHelper.CmToDip(item.YCm) + imgLocal.Top,
            imgLocal.Width,
            imgLocal.Height);
    }

    private System.Windows.Point ToCanvasDip(System.Windows.Point screenPos)
        => new(screenPos.X / Zoom, screenPos.Y / Zoom);

    private DragMode HitTestHandle(PhotoItem item, System.Windows.Point canvasDip)
    {
        double x = UnitHelper.CmToDip(item.XCm);
        double y = UnitHelper.CmToDip(item.YCm);
        double w = UnitHelper.CmToDip(item.WidthCm);
        double h = UnitHelper.CmToDip(item.HeightCm);
        double tol = (HandleRadiusScreen + 4) / Zoom;

        if ((canvasDip - new System.Windows.Point(x, y)).Length <= tol) return DragMode.ResizeTL;
        if ((canvasDip - new System.Windows.Point(x + w, y)).Length <= tol) return DragMode.ResizeTR;
        if ((canvasDip - new System.Windows.Point(x, y + h)).Length <= tol) return DragMode.ResizeBL;
        if ((canvasDip - new System.Windows.Point(x + w, y + h)).Length <= tol) return DragMode.ResizeBR;
        return DragMode.None;
    }

    private bool HitTestContentScaleHandle(PhotoItem item, System.Windows.Point canvasDip)
    {
        var cr = GetContentGlobalRect(item);
        if (!cr.HasValue) return false;
        double tol = (HandleRadiusScreen + 5) / Zoom;
        foreach (var c in new[] { cr.Value.TopLeft, cr.Value.TopRight, cr.Value.BottomLeft, cr.Value.BottomRight })
            if ((canvasDip - c).Length <= tol) return true;
        return false;
    }

    private PhotoItem? HitTestItem(System.Windows.Point canvasDip)
    {
        if (Page == null) return null;
        double cx = UnitHelper.DipToCm(canvasDip.X);
        double cy = UnitHelper.DipToCm(canvasDip.Y);

        foreach (var item in Page.Items.OrderByDescending(i => i.ZIndex))
        {
            if (cx >= item.XCm && cx <= item.XCm + item.WidthCm &&
                cy >= item.YCm && cy <= item.YCm + item.HeightCm)
                return item;
        }
        return null;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (Page == null) return;

        var pos = ToCanvasDip(e.GetPosition(this));

        // PowerClip / Edit Frame mode interactions
        if (IsEditingFrame && SelectedItem != null)
        {
            var cr = GetContentGlobalRect(SelectedItem);
            if (HitTestContentScaleHandle(SelectedItem, pos) && cr.HasValue)
            {
                _dragMode = DragMode.ContentScale;
                _dragStartContentScale = SelectedItem.ContentScale;
                _dragContentCenterDip = new System.Windows.Point(cr.Value.Left + cr.Value.Width / 2.0, cr.Value.Top + cr.Value.Height / 2.0);
                _dragStartContentDist = Math.Max(10.0, (pos - _dragContentCenterDip).Length);
                _hasMovedDuringDrag = false;
                CaptureMouse();
                e.Handled = true;
                return;
            }

            bool inContent = cr.HasValue && cr.Value.Contains(pos);
            bool inFrame = pos.X >= UnitHelper.CmToDip(SelectedItem.XCm) &&
                           pos.X <= UnitHelper.CmToDip(SelectedItem.XCm + SelectedItem.WidthCm) &&
                           pos.Y >= UnitHelper.CmToDip(SelectedItem.YCm) &&
                           pos.Y <= UnitHelper.CmToDip(SelectedItem.YCm + SelectedItem.HeightCm);

            if (inContent || inFrame)
            {
                _dragMode = DragMode.ContentMove;
                _dragStartCanvas = pos;
                _dragStartContentOffXCm = SelectedItem.ContentOffsetXCm;
                _dragStartContentOffYCm = SelectedItem.ContentOffsetYCm;
                _hasMovedDuringDrag = false;
                CaptureMouse();
                e.Handled = true;
                return;
            }

            // Clicking outside exits PowerClip Edit Mode
            ExitFrameEditMode();
        }

        // Ctrl+Click enters PowerClip Edit Frame mode (just like CorelDRAW!)
        if ((Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl)) && e.ClickCount == 1)
        {
            var ctrlHit = HitTestItem(pos);
            if (ctrlHit != null && ctrlHit.HasImage)
            {
                EnterFrameEditMode(ctrlHit);
                e.Handled = true;
                return;
            }
        }

        if (e.ClickCount == 2)
        {
            var dbl = HitTestItem(pos);
            if (dbl != null)
            {
                SelectItem(dbl);
                ItemDoubleClicked?.Invoke(this, dbl);
                e.Handled = true;
                return;
            }
        }

        // Check handles of selected item first
        if (SelectedItem != null && Page.Items.Contains(SelectedItem))
        {
            var hMode = HitTestHandle(SelectedItem, pos);
            if (hMode != DragMode.None)
            {
                _dragMode = hMode;
                _dragStartCanvas = pos;
                _dragStartItemCm = new Rect(SelectedItem.XCm, SelectedItem.YCm, SelectedItem.WidthCm, SelectedItem.HeightCm);
                _hasMovedDuringDrag = false;
                CaptureMouse();
                e.Handled = true;
                return;
            }
        }

        var hit = HitTestItem(pos);
        if (hit != null && SelectedItems.Count > 1 && SelectedItems.Contains(hit))
        {
            // Begin dragging all selected items together
            _dragMode = DragMode.MultiMove;
            _dragStartCanvas = pos;
            _multiDragStartCm.Clear();
            foreach (var it in SelectedItems)
                _multiDragStartCm[it.Id] = new System.Windows.Point(it.XCm, it.YCm);
            _hasMovedDuringDrag = false;
            CaptureMouse();
            e.Handled = true;
            return;
        }

        SelectItem(hit);

        if (hit != null)
        {
            _dragMode = DragMode.Move;
            _dragStartCanvas = pos;
            _dragStartItemCm = new Rect(hit.XCm, hit.YCm, hit.WidthCm, hit.HeightCm);
            _hasMovedDuringDrag = false;
            CaptureMouse();
            e.Handled = true;
        }
        else
        {
            // Empty canvas click-drag starts rubber-band marquee selection
            _dragMode = DragMode.MarqueeSelect;
            _dragStartCanvas = pos;
            _marqueeRectDip = new Rect(pos, pos);
            _hasMovedDuringDrag = false;
            CaptureMouse();
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Page == null) return;

        var pos = ToCanvasDip(e.GetPosition(this));

        if (_dragMode == DragMode.None)
        {
            if (IsEditingFrame && SelectedItem != null)
            {
                Cursor = HitTestContentScaleHandle(SelectedItem, pos)
                    ? System.Windows.Input.Cursors.SizeNWSE
                    : System.Windows.Input.Cursors.SizeAll;
                return;
            }

            if (SelectedItem != null && Page.Items.Contains(SelectedItem))
            {
                var h = HitTestHandle(SelectedItem, pos);
                Cursor = h switch
                {
                    DragMode.ResizeTL or DragMode.ResizeBR => System.Windows.Input.Cursors.SizeNWSE,
                    DragMode.ResizeTR or DragMode.ResizeBL => System.Windows.Input.Cursors.SizeNESW,
                    _ => HitTestItem(pos) != null ? System.Windows.Input.Cursors.SizeAll : System.Windows.Input.Cursors.Arrow
                };
            }
            else
            {
                Cursor = HitTestItem(pos) != null ? System.Windows.Input.Cursors.SizeAll : System.Windows.Input.Cursors.Arrow;
            }
            return;
        }

        if (_dragMode == DragMode.MarqueeSelect)
        {
            _marqueeRectDip = new Rect(_dragStartCanvas, pos);
            double leftCm = UnitHelper.DipToCm(_marqueeRectDip.Left);
            double topCm = UnitHelper.DipToCm(_marqueeRectDip.Top);
            double rightCm = UnitHelper.DipToCm(_marqueeRectDip.Right);
            double bottomCm = UnitHelper.DipToCm(_marqueeRectDip.Bottom);
            var boxCm = new Rect(leftCm, topCm, Math.Max(0, rightCm - leftCm), Math.Max(0, bottomCm - topCm));

            SelectedItems.Clear();
            foreach (var it in Page.Items)
            {
                var itemBox = new Rect(it.XCm, it.YCm, it.WidthCm, it.HeightCm);
                if (boxCm.IntersectsWith(itemBox))
                    SelectedItems.Add(it);
            }
            SelectedItem = SelectedItems.LastOrDefault();
            InvalidateVisual();
            return;
        }

        if (_dragMode == DragMode.MultiMove)
        {
            if (!_hasMovedDuringDrag && (pos - _dragStartCanvas).Length * Zoom < 4.0)
                return;
            double mdx = UnitHelper.DipToCm(pos.X - _dragStartCanvas.X);
            double mdy = UnitHelper.DipToCm(pos.Y - _dragStartCanvas.Y);
            if (!_hasMovedDuringDrag)
                BeforeCanvasModify?.Invoke(this, $"Geser {SelectedItems.Count} Foto");
            _hasMovedDuringDrag = true;
            foreach (var it in SelectedItems)
            {
                if (_multiDragStartCm.TryGetValue(it.Id, out var start))
                {
                    it.XCm = start.X + mdx;
                    it.YCm = start.Y + mdy;
                }
            }
            InvalidateVisual();
            return;
        }

        if (SelectedItem == null) return;

        // Content manipulation inside Frame (PowerClip)
        if (_dragMode == DragMode.ContentMove)
        {
            if (!_hasMovedDuringDrag && (pos - _dragStartCanvas).Length * Zoom < 4.0)
                return;
            double dx = UnitHelper.DipToCm(pos.X - _dragStartCanvas.X);
            double dy = UnitHelper.DipToCm(pos.Y - _dragStartCanvas.Y);
            if (!_hasMovedDuringDrag)
                BeforeCanvasModify?.Invoke(this, "Geser Isi Frame");
            _hasMovedDuringDrag = true;
            SelectedItem.ContentOffsetXCm = _dragStartContentOffXCm + dx;
            SelectedItem.ContentOffsetYCm = _dragStartContentOffYCm + dy;
            InvalidateVisual();
            return;
        }
        if (_dragMode == DragMode.ContentScale)
        {
            if (!_hasMovedDuringDrag)
                BeforeCanvasModify?.Invoke(this, "Zoom Isi Frame");
            double dist = Math.Max(10.0, (pos - _dragContentCenterDip).Length);
            double ratio = dist / _dragStartContentDist;
            SelectedItem.ContentScale = Math.Clamp(_dragStartContentScale * ratio, 0.15, 6.0);
            _hasMovedDuringDrag = true;
            InvalidateVisual();
            return;
        }

        if (_dragMode == DragMode.Move && !_hasMovedDuringDrag && (pos - _dragStartCanvas).Length * Zoom < 4.0)
            return;

        double dxCm = UnitHelper.DipToCm(pos.X - _dragStartCanvas.X);
        double dyCm = UnitHelper.DipToCm(pos.Y - _dragStartCanvas.Y);
        if (Math.Abs(dxCm) > 0.01 || Math.Abs(dyCm) > 0.01)
        {
            if (!_hasMovedDuringDrag)
                BeforeCanvasModify?.Invoke(this, _dragMode == DragMode.Move ? "Geser Foto" : "Ubah Ukuran Foto");
            _hasMovedDuringDrag = true;
        }

        _snapLinesXCm.Clear();
        _snapLinesYCm.Clear();

        if (_dragMode == DragMode.Move)
        {
            double nx = _dragStartItemCm.X + dxCm;
            double ny = _dragStartItemCm.Y + dyCm;

            if (SnapEnabled)
                ApplyMoveSnap(SelectedItem, ref nx, ref ny);

            SelectedItem.XCm = Math.Clamp(nx, -SelectedItem.WidthCm * 0.5, Page.WidthCm - SelectedItem.WidthCm * 0.5);
            SelectedItem.YCm = Math.Clamp(ny, -SelectedItem.HeightCm * 0.5, Page.HeightCm - SelectedItem.HeightCm * 0.5);
        }
        else
        {
            bool keepAspect = Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift);
            double aspect = _dragStartItemCm.Width / Math.Max(0.1, _dragStartItemCm.Height);
            double left = _dragStartItemCm.Left;
            double top = _dragStartItemCm.Top;
            double right = _dragStartItemCm.Right;
            double bottom = _dragStartItemCm.Bottom;

            if (_dragMode is DragMode.ResizeTL or DragMode.ResizeBL)
                left = Math.Min(right - 0.8, _dragStartItemCm.Left + dxCm);
            else
                right = Math.Max(left + 0.8, _dragStartItemCm.Right + dxCm);

            if (_dragMode is DragMode.ResizeTL or DragMode.ResizeTR)
                top = Math.Min(bottom - 0.8, _dragStartItemCm.Top + dyCm);
            else
                bottom = Math.Max(top + 0.8, _dragStartItemCm.Bottom + dyCm);

            double nw = right - left;
            double nh = bottom - top;

            if (keepAspect)
            {
                if (Math.Abs(dxCm) >= Math.Abs(dyCm))
                    nh = nw / aspect;
                else
                    nw = nh * aspect;

                if (_dragMode is DragMode.ResizeTL or DragMode.ResizeBL) left = right - nw;
                if (_dragMode is DragMode.ResizeTL or DragMode.ResizeTR) top = bottom - nh;
            }

            SelectedItem.XCm = left;
            SelectedItem.YCm = top;
            SelectedItem.WidthCm = Math.Max(0.8, nw);
            SelectedItem.HeightCm = Math.Max(0.8, nh);
            SelectedItem.SizeLabel = "Custom";
        }

        InvalidateVisual();
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (IsEditingFrame && SelectedItem != null)
        {
            BeforeCanvasModify?.Invoke(this, "Zoom Isi Frame");
            double delta = e.Delta > 0 ? 0.08 : -0.08;
            SelectedItem.ContentScale = Math.Clamp(SelectedItem.ContentScale + delta, 0.15, 6.0);
            InvalidateVisual();
            CanvasModified?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }
        base.OnPreviewMouseWheel(e);
    }

    private void ApplyMoveSnap(PhotoItem moving, ref double nx, ref double ny)
    {
        if (Page == null) return;
        double w = moving.WidthCm;
        double h = moving.HeightCm;

        var xTargets = new List<double>
        {
            Page.MarginLeftCm,
            Page.WidthCm - Page.MarginRightCm,
            Page.WidthCm / 2.0
        };
        var yTargets = new List<double>
        {
            Page.MarginTopCm,
            Page.HeightCm - Page.MarginBottomCm,
            Page.HeightCm / 2.0
        };

        foreach (var other in Page.Items)
        {
            if (other.Id == moving.Id) continue;
            xTargets.Add(other.XCm);
            xTargets.Add(other.XCm + other.WidthCm);
            xTargets.Add(other.XCm + other.WidthCm / 2.0);
            yTargets.Add(other.YCm);
            yTargets.Add(other.YCm + other.HeightCm);
            yTargets.Add(other.YCm + other.HeightCm / 2.0);
        }

        double bestDx = SnapToleranceCm;
        double? snapX = null;
        double bestNewX = nx;
        foreach (var t in xTargets)
        {
            if (Math.Abs(nx - t) < bestDx) { bestDx = Math.Abs(nx - t); bestNewX = t; snapX = t; }
            if (Math.Abs(nx + w - t) < bestDx) { bestDx = Math.Abs(nx + w - t); bestNewX = t - w; snapX = t; }
            if (Math.Abs(nx + w / 2 - t) < bestDx) { bestDx = Math.Abs(nx + w / 2 - t); bestNewX = t - w / 2; snapX = t; }
        }
        if (snapX.HasValue) { nx = bestNewX; _snapLinesXCm.Add(snapX.Value); }

        double bestDy = SnapToleranceCm;
        double? snapY = null;
        double bestNewY = ny;
        foreach (var t in yTargets)
        {
            if (Math.Abs(ny - t) < bestDy) { bestDy = Math.Abs(ny - t); bestNewY = t; snapY = t; }
            if (Math.Abs(ny + h - t) < bestDy) { bestDy = Math.Abs(ny + h - t); bestNewY = t - h; snapY = t; }
            if (Math.Abs(ny + h / 2 - t) < bestDy) { bestDy = Math.Abs(ny + h / 2 - t); bestNewY = t - h / 2; snapY = t; }
        }
        if (snapY.HasValue) { ny = bestNewY; _snapLinesYCm.Add(snapY.Value); }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragMode != DragMode.None)
        {
            var finishedMode = _dragMode;
            ReleaseMouseCapture();
            _dragMode = DragMode.None;
            _marqueeRectDip = Rect.Empty;
            _snapLinesXCm.Clear();
            _snapLinesYCm.Clear();
            bool didMove = _hasMovedDuringDrag;
            _hasMovedDuringDrag = false;
            InvalidateVisual();
            if (finishedMode == DragMode.MarqueeSelect)
                SelectionChanged?.Invoke(this, SelectedItem);
            else if (didMove)
                CanvasModified?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (SelectedItem == null || Page == null) return;

        bool shift = Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift);
        bool ctrl = Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl);

        if (ctrl && e.Key == Key.A && Page != null && !IsEditingFrame)
        {
            SelectedItems.Clear();
            SelectedItems.AddRange(Page.Items);
            SelectedItem = SelectedItems.LastOrDefault();
            InvalidateVisual();
            SelectionChanged?.Invoke(this, SelectedItem);
            e.Handled = true;
            return;
        }

        if (IsEditingFrame)
        {
            double cStep = shift ? 0.25 : 0.05;
            switch (e.Key)
            {
                case Key.Escape:
                case Key.Enter:
                    ExitFrameEditMode(); e.Handled = true; return;
                case Key.Left:
                    BeforeCanvasModify?.Invoke(this, "Geser Isi Frame");
                    SelectedItem.ContentOffsetXCm -= cStep; InvalidateVisual(); CanvasModified?.Invoke(this, EventArgs.Empty); e.Handled = true; return;
                case Key.Right:
                    BeforeCanvasModify?.Invoke(this, "Geser Isi Frame");
                    SelectedItem.ContentOffsetXCm += cStep; InvalidateVisual(); CanvasModified?.Invoke(this, EventArgs.Empty); e.Handled = true; return;
                case Key.Up:
                    BeforeCanvasModify?.Invoke(this, "Geser Isi Frame");
                    SelectedItem.ContentOffsetYCm -= cStep; InvalidateVisual(); CanvasModified?.Invoke(this, EventArgs.Empty); e.Handled = true; return;
                case Key.Down:
                    BeforeCanvasModify?.Invoke(this, "Geser Isi Frame");
                    SelectedItem.ContentOffsetYCm += cStep; InvalidateVisual(); CanvasModified?.Invoke(this, EventArgs.Empty); e.Handled = true; return;
            }
            return;
        }

        double step = shift ? 0.5 : 0.1; // cm

        switch (e.Key)
        {
            case Key.Left:
                BeforeCanvasModify?.Invoke(this, "Geser Foto");
                foreach (var it in SelectedItems) it.XCm -= step;
                InvalidateVisual(); CanvasModified?.Invoke(this, EventArgs.Empty); e.Handled = true;
                break;
            case Key.Right:
                BeforeCanvasModify?.Invoke(this, "Geser Foto");
                foreach (var it in SelectedItems) it.XCm += step;
                InvalidateVisual(); CanvasModified?.Invoke(this, EventArgs.Empty); e.Handled = true;
                break;
            case Key.Up:
                BeforeCanvasModify?.Invoke(this, "Geser Foto");
                foreach (var it in SelectedItems) it.YCm -= step;
                InvalidateVisual(); CanvasModified?.Invoke(this, EventArgs.Empty); e.Handled = true;
                break;
            case Key.Down:
                BeforeCanvasModify?.Invoke(this, "Geser Foto");
                foreach (var it in SelectedItems) it.YCm += step;
                InvalidateVisual(); CanvasModified?.Invoke(this, EventArgs.Empty); e.Handled = true;
                break;
            case Key.Delete:
                if (SelectedItems.Count > 1 && Page != null)
                {
                    BeforeCanvasModify?.Invoke(this, $"Hapus {SelectedItems.Count} Foto");
                    foreach (var it in SelectedItems.ToList()) Page.Items.Remove(it);
                    SelectItem(null);
                }
                else
                {
                    RequestDelete?.Invoke(this, SelectedItem);
                }
                e.Handled = true;
                break;
            case Key.D when ctrl:
                RequestDuplicate?.Invoke(this, SelectedItem); e.Handled = true;
                break;
        }
    }

    protected override void OnDrop(System.Windows.DragEventArgs e)
    {
        base.OnDrop(e);
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                var pos = ToCanvasDip(e.GetPosition(this));
                var targetFrame = HitTestItem(pos);
                if (targetFrame != null && ExternalFilesDroppedOnFrame != null)
                    ExternalFilesDroppedOnFrame.Invoke(this, (targetFrame, files));
                else
                    ExternalFilesDropped?.Invoke(this, files);
                e.Handled = true;
            }
        }
    }
}
