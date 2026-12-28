using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CetakFotoStudio.Models;
using Pen = System.Windows.Media.Pen;

namespace CetakFotoStudio.Services;

public static class CanvasRenderer
{
    public static System.Windows.Media.Color ParseColor(string? hex, System.Windows.Media.Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try
        {
            var obj = System.Windows.Media.ColorConverter.ConvertFromString(hex);
            if (obj is System.Windows.Media.Color c) return c;
        }
        catch { }
        return fallback;
    }

    public static SolidColorBrush BrushFromHex(string? hex, System.Windows.Media.Color fallback)
    {
        var b = new SolidColorBrush(ParseColor(hex, fallback));
        b.Freeze();
        return b;
    }

    /// <summary>
    /// Computes the local target slot rect inside a PhotoItem (full box for normal/frame items,
    /// inner photo window when a Polaroid/template extension is applied).
    /// </summary>
    public static Rect GetSlotLocalRect(PhotoItem item)
    {
        double w = Math.Max(1, UnitHelper.CmToDip(item.WidthCm));
        double h = Math.Max(1, UnitHelper.CmToDip(item.HeightCm));
        var tpl = item.TemplateSnapshot;
        if (tpl == null)
            return new Rect(0, 0, w, h);

        return new Rect(
            w * tpl.PhotoLeft,
            h * tpl.PhotoTop,
            Math.Max(1, w * tpl.PhotoWidth),
            Math.Max(1, h * tpl.PhotoHeight));
    }

    /// <summary>
    /// Computes the drawn image rectangle (in item-local DIP coordinates) respecting Cover/Contain or free PowerClip transform.
    /// </summary>
    public static Rect GetImageLocalRect(PhotoItem item, Rect slotRect, BitmapSource bmp)
    {
        double rotMod = Math.Abs(item.ContentRotationDeg % 180.0);
        bool isQuarterTurn = rotMod > 45.0 && rotMod < 135.0;
        double effSlotW = isQuarterTurn ? slotRect.Height : slotRect.Width;
        double effSlotH = isQuarterTurn ? slotRect.Width : slotRect.Height;

        double imgRatio = (double)bmp.PixelWidth / Math.Max(1, bmp.PixelHeight);
        double boxRatio = effSlotW / Math.Max(1, effSlotH);

        double baseW, baseH;
        if (item.CropMode == CropMode.Cover)
        {
            if (imgRatio > boxRatio)
            {
                baseH = effSlotH;
                baseW = baseH * imgRatio;
            }
            else
            {
                baseW = effSlotW;
                baseH = baseW / imgRatio;
            }
        }
        else
        {
            if (imgRatio > boxRatio)
            {
                baseW = effSlotW;
                baseH = baseW / imgRatio;
            }
            else
            {
                baseH = effSlotH;
                baseW = baseH * imgRatio;
            }
        }

        if (item.UseFreeClipTransform)
        {
            double scale = Math.Clamp(item.ContentScale, 0.15, 6.0);
            double drawW = baseW * scale;
            double drawH = baseH * scale;
            double drawX = slotRect.Left + (slotRect.Width - drawW) / 2.0 + UnitHelper.CmToDip(item.ContentOffsetXCm);
            double drawY = slotRect.Top + (slotRect.Height - drawH) / 2.0 + UnitHelper.CmToDip(item.ContentOffsetYCm);
            return new Rect(drawX, drawY, drawW, drawH);
        }
        else
        {
            double zoom = Math.Clamp(item.CropZoom, 1.0, 3.0);
            double drawW = baseW * zoom;
            double drawH = baseH * zoom;
            double maxShiftX = Math.Max(0, (drawW - slotRect.Width) / 2.0);
            double maxShiftY = Math.Max(0, (drawH - slotRect.Height) / 2.0);
            double drawX = slotRect.Left + (slotRect.Width - drawW) / 2.0 + Math.Clamp(item.CropOffsetX, -1, 1) * maxShiftX;
            double drawY = slotRect.Top + (slotRect.Height - drawH) / 2.0 + Math.Clamp(item.CropOffsetY, -1, 1) * maxShiftY;
            return new Rect(drawX, drawY, drawW, drawH);
        }
    }

    public static void RenderPage(
        DrawingContext dc,
        CanvasPage page,
        bool forPrint,
        bool showMarginGuide = true,
        bool showGridGuide = false,
        double pixelsPerDip = 1.0,
        int maxDecodeWidth = 0,
        string? editingFrameItemId = null)
    {
        double pageW = UnitHelper.CmToDip(page.WidthCm);
        double pageH = UnitHelper.CmToDip(page.HeightCm);

        // Page background
        var bgBrush = BrushFromHex(page.BackgroundColorHex, Colors.White);
        dc.DrawRectangle(bgBrush, null, new Rect(0, 0, pageW, pageH));

        // Optional screen grid (1 cm squares)
        if (!forPrint && showGridGuide)
        {
            var gridPen = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromArgb(28, 100, 116, 139)), 0.7);
            gridPen.Freeze();
            double step = UnitHelper.CmToDip(1.0);
            for (double gx = step; gx < pageW; gx += step)
                dc.DrawLine(gridPen, new System.Windows.Point(gx, 0), new System.Windows.Point(gx, pageH));
            for (double gy = step; gy < pageH; gy += step)
                dc.DrawLine(gridPen, new System.Windows.Point(0, gy), new System.Windows.Point(pageW, gy));
        }

        // Draw photo items sorted by ZIndex
        var ordered = page.Items.OrderBy(i => i.ZIndex).ToList();
        foreach (var item in ordered)
        {
            if (!forPrint && editingFrameItemId != null && item.Id == editingFrameItemId)
                continue; // drawn last above a soft dim veil

            RenderPhotoItem(dc, item, forPrint, pixelsPerDip, maxDecodeWidth, showUnclippedGhost: false);

            if (page.ShowCropMarks)
                DrawCropMarks(dc, item);
        }

        // PowerClip / Edit Frame mode: dim background slightly, draw editing frame with ghosted full photo
        if (!forPrint && editingFrameItemId != null)
        {
            var editing = ordered.FirstOrDefault(i => i.Id == editingFrameItemId);
            if (editing != null)
            {
                var veil = new SolidColorBrush(System.Windows.Media.Color.FromArgb(90, 248, 250, 252));
                veil.Freeze();
                dc.DrawRectangle(veil, null, new Rect(0, 0, pageW, pageH));
                RenderPhotoItem(dc, editing, forPrint: false, pixelsPerDip, maxDecodeWidth, showUnclippedGhost: true);
            }
        }

        // Margin guide dashed rectangle (screen only)
        if (!forPrint && showMarginGuide)
        {
            double mx = UnitHelper.CmToDip(page.MarginLeftCm);
            double my = UnitHelper.CmToDip(page.MarginTopCm);
            double mw = Math.Max(0, UnitHelper.CmToDip(page.PrintableWidthCm));
            double mh = Math.Max(0, UnitHelper.CmToDip(page.PrintableHeightCm));

            var marginPen = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromArgb(140, 37, 99, 235)), 1.0)
            {
                DashStyle = new DashStyle([6, 4], 0)
            };
            marginPen.Freeze();
            dc.DrawRectangle(null, marginPen, new Rect(mx, my, mw, mh));
        }
    }

    public static void RenderPhotoItem(
        DrawingContext dc,
        PhotoItem item,
        bool forPrint = true,
        double pixelsPerDip = 1.0,
        int maxDecodeWidth = 0,
        bool showUnclippedGhost = false)
    {
        double x = UnitHelper.CmToDip(item.XCm);
        double y = UnitHelper.CmToDip(item.YCm);
        double w = Math.Max(1, UnitHelper.CmToDip(item.WidthCm));
        double h = Math.Max(1, UnitHelper.CmToDip(item.HeightCm));
        var rect = new Rect(0, 0, w, h);

        dc.PushTransform(new TranslateTransform(x, y));

        if (Math.Abs(item.RotationDeg) > 0.01)
            dc.PushTransform(new RotateTransform(item.RotationDeg, w / 2.0, h / 2.0));

        var tpl = item.TemplateSnapshot;
        if (tpl != null)
        {
            RenderTemplateCard(dc, item, tpl, rect, forPrint, pixelsPerDip, maxDecodeWidth, showUnclippedGhost);
        }
        else
        {
            DrawFrameAndBitmap(dc, item, rect, item.FrameShape, item.FrameCornerRadius, forPrint, pixelsPerDip, maxDecodeWidth, showUnclippedGhost);
        }

        // Outline (point #8: dengan outline / tanpa outline)
        if (tpl != null)
            DrawOutline(dc, item, rect, FrameShape.RoundedRectangle, tpl.CornerRadiusRatio);
        else
            DrawOutline(dc, item, rect, item.FrameShape, item.FrameCornerRadius);

        if (Math.Abs(item.RotationDeg) > 0.01)
            dc.Pop();
        dc.Pop();
    }

    private static void RenderTemplateCard(
        DrawingContext dc,
        PhotoItem item,
        PhotoTemplate tpl,
        Rect rect,
        bool forPrint,
        double pixelsPerDip,
        int maxDecodeWidth,
        bool showUnclippedGhost)
    {
        double w = rect.Width;
        double h = rect.Height;
        double radius = Math.Min(w, h) * tpl.CornerRadiusRatio;

        // Subtle card shadow if template requests it
        if (tpl.ShowShadow)
        {
            double off = Math.Max(1.5, Math.Min(w, h) * 0.012);
            var shadowBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(35, 15, 23, 42));
            shadowBrush.Freeze();
            dc.DrawRoundedRectangle(shadowBrush, null, new Rect(off * 0.6, off, w, h), radius, radius);
        }

        // Frame background
        var frameHex = !string.IsNullOrWhiteSpace(item.TemplateFrameColorOverrideHex)
            ? item.TemplateFrameColorOverrideHex
            : tpl.FrameColorHex;
        var frameBrush = BrushFromHex(frameHex, Colors.White);

        Pen? outerPen = null;
        if (tpl.ShowOuterFrameBorder && item.OutlineStyle == OutlineStyle.None)
        {
            outerPen = new Pen(BrushFromHex(tpl.OuterFrameBorderColorHex, System.Windows.Media.Color.FromRgb(203, 213, 225)),
                Math.Max(0.5, tpl.OuterFrameBorderThicknessPx));
            outerPen.Freeze();
        }
        dc.DrawRoundedRectangle(frameBrush, outerPen, rect, radius, radius);

        // Optional decorative double inset line
        if (tpl.ShowDoubleBorder)
        {
            double inset = Math.Min(w, h) * tpl.DoubleBorderInsetRatio;
            var innerFramePen = new Pen(BrushFromHex(tpl.OuterFrameBorderColorHex, System.Windows.Media.Color.FromRgb(176, 137, 104)),
                Math.Max(0.5, tpl.OuterFrameBorderThicknessPx * 0.75));
            innerFramePen.Freeze();
            dc.DrawRoundedRectangle(null, innerFramePen,
                new Rect(inset, inset, Math.Max(1, w - inset * 2), Math.Max(1, h - inset * 2)),
                Math.Max(0, radius * 0.5), Math.Max(0, radius * 0.5));
        }

        // Photo window inside template (supports FrameShape clipping mask too!)
        var photoRect = new Rect(
            w * tpl.PhotoLeft,
            h * tpl.PhotoTop,
            Math.Max(1, w * tpl.PhotoWidth),
            Math.Max(1, h * tpl.PhotoHeight));

        var effectiveShape = item.FrameShape;
        double effectiveRadius = item.FrameShape == FrameShape.Rectangle && tpl.PhotoCornerRadiusRatio > 0.001
            ? tpl.PhotoCornerRadiusRatio
            : item.FrameCornerRadius;
        if (item.FrameShape == FrameShape.Rectangle && tpl.PhotoCornerRadiusRatio > 0.001)
            effectiveShape = FrameShape.RoundedRectangle;

        DrawFrameAndBitmap(dc, item, photoRect, effectiveShape, effectiveRadius, forPrint, pixelsPerDip, maxDecodeWidth, showUnclippedGhost);

        if (tpl.InnerBorderThicknessPx > 0.05)
        {
            var innerPen = new Pen(BrushFromHex(tpl.InnerBorderColorHex, System.Windows.Media.Color.FromRgb(226, 232, 240)),
                tpl.InnerBorderThicknessPx);
            innerPen.Freeze();
            var innerGeo = FrameGeometryHelper.CreateGeometry(photoRect, effectiveShape, effectiveRadius);
            dc.DrawGeometry(null, innerPen, innerGeo);
        }

        // Optional PNG overlay image from template extension
        if (!string.IsNullOrWhiteSpace(tpl.OverlayImagePath))
        {
            string overlayPath = Path.IsPathRooted(tpl.OverlayImagePath)
                ? tpl.OverlayImagePath
                : Path.Combine(Path.GetDirectoryName(tpl.SourceFilePath) ?? TemplateService.BuiltInTemplatesDir, tpl.OverlayImagePath);
            var overlay = ImageCacheService.LoadBitmap(overlayPath, maxDecodeWidth);
            if (overlay != null)
                dc.DrawImage(overlay, rect);
        }

        // Optional caption (Polaroid bottom strip)
        string caption = !string.IsNullOrWhiteSpace(item.CaptionText) ? item.CaptionText : tpl.DefaultCaption;
        if (tpl.ShowCaption && !string.IsNullOrWhiteSpace(caption))
        {
            double fontSize = Math.Max(6.0, Math.Min(w, h) * tpl.CaptionFontSizeRatio);
            var typeface = new Typeface(new System.Windows.Media.FontFamily(tpl.CaptionFontFamily),
                FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var textBrush = BrushFromHex(tpl.CaptionColorHex, System.Windows.Media.Color.FromRgb(51, 65, 85));

            var ft = new FormattedText(
                caption,
                CultureInfo.CurrentCulture,
                System.Windows.FlowDirection.LeftToRight,
                typeface,
                fontSize,
                textBrush,
                pixelsPerDip)
            {
                MaxTextWidth = w * 0.90,
                TextAlignment = TextAlignment.Center,
                Trimming = TextTrimming.CharacterEllipsis
            };

            double capY;
            if (string.Equals(tpl.CaptionPosition, "top", StringComparison.OrdinalIgnoreCase))
            {
                double areaH = photoRect.Top;
                capY = Math.Max(2, (areaH - ft.Height) / 2.0);
            }
            else
            {
                double areaTop = photoRect.Bottom;
                double areaH = h - areaTop;
                capY = areaTop + Math.Max(1, (areaH - ft.Height) / 2.0);
            }

            dc.DrawText(ft, new System.Windows.Point(w * 0.05, capY));
        }
    }

    private static void DrawFrameAndBitmap(
        DrawingContext dc,
        PhotoItem item,
        Rect targetRect,
        FrameShape shape,
        double cornerRadiusRatio,
        bool forPrint,
        double pixelsPerDip,
        int maxDecodeWidth,
        bool showUnclippedGhost)
    {
        var clipGeo = FrameGeometryHelper.CreateGeometry(targetRect, shape, cornerRadiusRatio);
        var bmp = ImageCacheService.LoadBitmap(item.ActiveImagePath, maxDecodeWidth);

        if (bmp == null)
        {
            // Empty Container / Frame placeholder (CorelDRAW PowerClip-style)
            if (item.IsFrameContainer || !forPrint)
            {
                var fillBrush = BrushFromHex(item.FrameFillColorHex, System.Windows.Media.Color.FromRgb(226, 232, 240));
                if (!forPrint)
                {
                    var guidePen = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(100, 116, 139)), 1.0)
                    {
                        DashStyle = new DashStyle([5, 3], 0)
                    };
                    guidePen.Freeze();
                    dc.DrawGeometry(fillBrush, item.OutlineStyle == OutlineStyle.None ? guidePen : null, clipGeo);

                    // Diagonal PowerClip "X" cross clipped inside container shape
                    dc.PushClip(clipGeo);
                    var crossPen = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromArgb(110, 100, 116, 139)), 0.9);
                    crossPen.Freeze();
                    dc.DrawLine(crossPen, targetRect.TopLeft, targetRect.BottomRight);
                    dc.DrawLine(crossPen, targetRect.TopRight, targetRect.BottomLeft);
                    dc.Pop();

                    double fontSize = Math.Clamp(Math.Min(targetRect.Width, targetRect.Height) * 0.10, 8, 15);
                    var ft = new FormattedText(
                        "Frame Kosong\nTarik foto ke sini",
                        CultureInfo.CurrentCulture,
                        System.Windows.FlowDirection.LeftToRight,
                        new Typeface("Segoe UI Semibold"),
                        fontSize,
                        new SolidColorBrush(System.Windows.Media.Color.FromRgb(71, 85, 105)),
                        pixelsPerDip)
                    {
                        TextAlignment = TextAlignment.Center,
                        MaxTextWidth = Math.Max(20, targetRect.Width * 0.85)
                    };
                    dc.DrawText(ft, new System.Windows.Point(
                        targetRect.Left + (targetRect.Width - ft.MaxTextWidth) / 2.0,
                        targetRect.Top + (targetRect.Height - ft.Height) / 2.0));
                }
                else if (item.IsFrameContainer)
                {
                    // When printing an empty container frame, only print subtle background if user set non-default? Still keep clean shape fill
                    dc.DrawGeometry(fillBrush, null, clipGeo);
                }
            }
            return;
        }

        var imgRect = GetImageLocalRect(item, targetRect, bmp);
        double imgCx = imgRect.Left + imgRect.Width / 2.0;
        double imgCy = imgRect.Top + imgRect.Height / 2.0;

        // Ghost unclipped full photo when user is inside PowerClip / Edit Frame mode!
        if (showUnclippedGhost)
        {
            dc.PushOpacity(0.36);
            DrawTransformedImage(dc, bmp, imgRect, imgCx, imgCy, item.ContentRotationDeg, item.FlipHorizontal, item.IsGrayscale);
            dc.Pop();
        }

        // Fill subtle background inside shape so Contain / zoomed-out PowerClip looks clean
        if (!forPrint && (item.CropMode == CropMode.Contain || item.UseFreeClipTransform))
        {
            var bgFill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(40, 203, 213, 225));
            bgFill.Freeze();
            dc.DrawGeometry(bgFill, null, clipGeo);
        }

        // Clipped full-opacity image inside Container / Frame
        dc.PushClip(clipGeo);
        DrawTransformedImage(dc, bmp, imgRect, imgCx, imgCy, item.ContentRotationDeg, item.FlipHorizontal, item.IsGrayscale);
        dc.Pop();
    }

    private static void DrawTransformedImage(
        DrawingContext dc,
        BitmapSource bmp,
        Rect imgRect,
        double cx,
        double cy,
        double contentRotationDeg,
        bool flipHorizontal,
        bool isGrayscale = false)
    {
        BitmapSource drawBmp = bmp;
        if (isGrayscale)
        {
            var gray = new FormatConvertedBitmap(bmp, PixelFormats.Gray8, null, 0);
            gray.Freeze();
            drawBmp = gray;
        }

        int pops = 0;
        if (Math.Abs(contentRotationDeg) > 0.01)
        {
            dc.PushTransform(new RotateTransform(contentRotationDeg, cx, cy));
            pops++;
        }
        if (flipHorizontal)
        {
            dc.PushTransform(new ScaleTransform(-1, 1, cx, cy));
            pops++;
        }

        dc.DrawImage(drawBmp, imgRect);

        while (pops-- > 0) dc.Pop();
    }

    private static void DrawOutline(DrawingContext dc, PhotoItem item, Rect rect, FrameShape shape, double cornerRadiusRatio)
    {
        if (item.OutlineStyle == OutlineStyle.None || item.OutlineThicknessMm <= 0.01)
            return;

        double thicknessDip = UnitHelper.CmToDip(item.OutlineThicknessMm / 10.0);
        var pen = new Pen(BrushFromHex(item.OutlineColorHex, System.Windows.Media.Color.FromRgb(34, 34, 34)), thicknessDip);
        pen.DashStyle = item.OutlineStyle switch
        {
            OutlineStyle.Dashed => new DashStyle([4, 3], 0),
            OutlineStyle.Dotted => new DashStyle([1.2, 2.5], 0),
            _ => DashStyles.Solid
        };
        pen.Freeze();

        double half = thicknessDip / 2.0;
        var oRect = new Rect(rect.Left + half, rect.Top + half,
            Math.Max(0.5, rect.Width - thicknessDip), Math.Max(0.5, rect.Height - thicknessDip));

        var geo = FrameGeometryHelper.CreateGeometry(oRect, shape, cornerRadiusRatio);
        dc.DrawGeometry(null, pen, geo);
    }

    private static void DrawCropMarks(DrawingContext dc, PhotoItem item)
    {
        double x = UnitHelper.CmToDip(item.XCm);
        double y = UnitHelper.CmToDip(item.YCm);
        double w = UnitHelper.CmToDip(item.WidthCm);
        double h = UnitHelper.CmToDip(item.HeightCm);
        double len = UnitHelper.CmToDip(0.25);
        double gap = UnitHelper.CmToDip(0.08);

        var pen = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(100, 116, 139)), 0.5);
        pen.Freeze();

        // Top-Left
        dc.DrawLine(pen, new System.Windows.Point(x - gap - len, y), new System.Windows.Point(x - gap, y));
        dc.DrawLine(pen, new System.Windows.Point(x, y - gap - len), new System.Windows.Point(x, y - gap));
        // Top-Right
        dc.DrawLine(pen, new System.Windows.Point(x + w + gap, y), new System.Windows.Point(x + w + gap + len, y));
        dc.DrawLine(pen, new System.Windows.Point(x + w, y - gap - len), new System.Windows.Point(x + w, y - gap));
        // Bottom-Left
        dc.DrawLine(pen, new System.Windows.Point(x - gap - len, y + h), new System.Windows.Point(x - gap, y + h));
        dc.DrawLine(pen, new System.Windows.Point(x, y + h + gap), new System.Windows.Point(x, y + h + gap + len));
        // Bottom-Right
        dc.DrawLine(pen, new System.Windows.Point(x + w + gap, y + h), new System.Windows.Point(x + w + gap + len, y + h));
        dc.DrawLine(pen, new System.Windows.Point(x + w, y + h + gap), new System.Windows.Point(x + w, y + h + gap + len));
    }

    public static BitmapSource RenderPageToBitmap(CanvasPage page, double dpi = 300.0)
    {
        int pxW = Math.Max(1, (int)Math.Round(page.WidthCm / UnitHelper.CmPerInch * dpi));
        int pxH = Math.Max(1, (int)Math.Round(page.HeightCm / UnitHelper.CmPerInch * dpi));

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            RenderPage(dc, page, forPrint: true, showMarginGuide: false, showGridGuide: false, pixelsPerDip: dpi / 96.0);
        }

        var rtb = new RenderTargetBitmap(pxW, pxH, dpi, dpi, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }
}
