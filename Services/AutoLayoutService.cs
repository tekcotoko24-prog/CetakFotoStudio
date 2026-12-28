using CetakFotoStudio.Models;

namespace CetakFotoStudio.Services;

public class AutoLayoutOptions
{
    public double ItemWidthCm { get; set; } = 3.0;
    public double ItemHeightCm { get; set; } = 4.0;
    public string SizeLabel { get; set; } = "3x4";
    public double GapCm { get; set; } = 0.2;
    public bool AllowAutoRotate { get; set; } = true;
    public bool FillSinglePage { get; set; } = false;
    public int CopiesPerPhoto { get; set; } = 4;
    public bool ClearExistingPage { get; set; } = true;
    public bool CenterGridOnPage { get; set; } = true;

    public OutlineStyle OutlineStyle { get; set; } = OutlineStyle.Solid;
    public double OutlineThicknessMm { get; set; } = 0.25;
    public string OutlineColorHex { get; set; } = "#222222";

    public PhotoTemplate? Template { get; set; }
    public string CaptionText { get; set; } = string.Empty;
}

public static class AutoLayoutService
{
    public static (int cols, int rows, bool rotated, double wCm, double hCm) CalculateBestGrid(
        CanvasPage page, double itemWCm, double itemHCm, double gapCm, bool allowRotate)
    {
        double pw = page.PrintableWidthCm;
        double ph = page.PrintableHeightCm;

        int Fit(double area, double cell, double gap)
        {
            if (cell <= 0) return 0;
            if (cell > area + 1e-6) return 0;
            return Math.Max(1, (int)Math.Floor((area + gap + 1e-6) / (cell + gap)));
        }

        int c1 = Fit(pw, itemWCm, gapCm);
        int r1 = Fit(ph, itemHCm, gapCm);
        int n1 = c1 * r1;

        int c2 = 0, r2 = 0, n2 = 0;
        if (allowRotate && Math.Abs(itemWCm - itemHCm) > 0.01)
        {
            c2 = Fit(pw, itemHCm, gapCm);
            r2 = Fit(ph, itemWCm, gapCm);
            n2 = c2 * r2;
        }

        if (n2 > n1)
            return (c2, r2, true, itemHCm, itemWCm);

        return (c1, r1, false, itemWCm, itemHCm);
    }

    public static List<CanvasPage> ArrangePhotos(
        CanvasPage templatePage,
        List<ImportedPhotoEntry> photos,
        AutoLayoutOptions options)
    {
        var resultPages = new List<CanvasPage>();
        if (photos.Count == 0)
            return resultPages;

        double targetW = options.Template != null ? options.Template.DefaultWidthCm : options.ItemWidthCm;
        double targetH = options.Template != null ? options.Template.DefaultHeightCm : options.ItemHeightCm;

        // 8RW & 12R: Full canvas ignoring margins (1 photo per page)
        bool isFullCanvasIgnoreMargin = options.Template == null &&
            (options.SizeLabel.Contains("8RW", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(options.SizeLabel, "12R", StringComparison.OrdinalIgnoreCase) ||
             (Math.Abs(Math.Min(targetW, targetH) - 21.0) < 0.1 && Math.Abs(Math.Max(targetW, targetH) - 30.0) < 0.1) ||
             (Math.Abs(Math.Min(targetW, targetH) - 30.0) < 0.1 && Math.Abs(Math.Max(targetW, targetH) - 42.0) < 0.1));

        if (isFullCanvasIgnoreMargin)
        {
            var fullQueue = new List<ImportedPhotoEntry>();
            if (options.FillSinglePage)
                fullQueue.Add(photos[0]);
            else
            {
                foreach (var p in photos)
                {
                    int cnt = Math.Max(1, p.CopiesForAutoLayout > 0 ? p.CopiesForAutoLayout : options.CopiesPerPhoto);
                    for (int c = 0; c < cnt; c++) fullQueue.Add(p);
                }
            }

            for (int i = 0; i < fullQueue.Count; i++)
            {
                var page = templatePage.Clone();
                page.Id = i == 0 ? templatePage.Id : Guid.NewGuid().ToString("N");
                page.Name = i == 0 ? templatePage.Name : $"Halaman {i + 1}";
                page.Items.Clear();

                var entry = fullQueue[i];
                page.Items.Add(new PhotoItem
                {
                    SourcePath = entry.OriginalPath,
                    ProcessedImagePath = entry.ProcessedPath,
                    AppliedBackgroundHex = entry.AppliedBackgroundHex,
                    DisplayName = entry.FileName,
                    XCm = 0,
                    YCm = 0,
                    WidthCm = page.WidthCm,
                    HeightCm = page.HeightCm,
                    SizeLabel = options.SizeLabel,
                    OutlineStyle = options.OutlineStyle,
                    OutlineThicknessMm = options.OutlineThicknessMm,
                    OutlineColorHex = options.OutlineColorHex,
                    ZIndex = 0
                });
                resultPages.Add(page);
            }
            return resultPages;
        }

        // Force landscape (baring) for 2x3, 4x6, and 6R
        bool forceLandscape = options.Template == null &&
            (string.Equals(options.SizeLabel, "2x3", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(options.SizeLabel, "4x6", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(options.SizeLabel, "6R", StringComparison.OrdinalIgnoreCase) ||
             (Math.Abs(Math.Min(targetW, targetH) - 2.0) < 0.05 && Math.Abs(Math.Max(targetW, targetH) - 3.0) < 0.05) ||
             (Math.Abs(Math.Min(targetW, targetH) - 4.0) < 0.05 && Math.Abs(Math.Max(targetW, targetH) - 6.0) < 0.05) ||
             (Math.Abs(Math.Min(targetW, targetH) - 15.0) < 0.05 && Math.Abs(Math.Max(targetW, targetH) - 20.0) < 0.05));

        double baseRot = 0.0;
        if (forceLandscape)
        {
            if (targetW < targetH)
                (targetW, targetH) = (targetH, targetW);
            baseRot = 90.0;
        }

        var (cols, rows, rotated, wCm, hCm) = CalculateBestGrid(
            templatePage, targetW, targetH, options.GapCm, options.AllowAutoRotate && !forceLandscape);

        double contentRot = (baseRot + (rotated ? 90.0 : 0.0)) % 360.0;

        // If the photo is larger than the printable area, still place 1 clamped/centered so the user can see it
        bool oversized = cols == 0 || rows == 0;
        if (oversized)
        {
            cols = 1;
            rows = 1;
        }

        int perPage = cols * rows;

        // Build placement queue
        var queue = new List<ImportedPhotoEntry>();
        if (options.FillSinglePage)
        {
            int idx = 0;
            while (queue.Count < perPage)
            {
                queue.Add(photos[idx % photos.Count]);
                idx++;
            }
        }
        else
        {
            foreach (var p in photos)
            {
                int count = Math.Max(1, p.CopiesForAutoLayout > 0 ? p.CopiesForAutoLayout : options.CopiesPerPhoto);
                for (int c = 0; c < count; c++)
                    queue.Add(p);
            }
        }

        double totalGridW = cols * wCm + Math.Max(0, cols - 1) * options.GapCm;
        double totalGridH = rows * hCm + Math.Max(0, rows - 1) * options.GapCm;

        double startX = options.CenterGridOnPage && !oversized
            ? templatePage.MarginLeftCm + Math.Max(0, (templatePage.PrintableWidthCm - totalGridW) / 2.0)
            : templatePage.MarginLeftCm;

        double startY = options.CenterGridOnPage && !oversized
            ? templatePage.MarginTopCm + Math.Max(0, (templatePage.PrintableHeightCm - totalGridH) / 2.0)
            : templatePage.MarginTopCm;

        int pageIndex = 0;
        int z = 0;
        for (int i = 0; i < queue.Count; i += perPage)
        {
            var page = templatePage.Clone();
            page.Id = pageIndex == 0 ? templatePage.Id : Guid.NewGuid().ToString("N");
            page.Name = pageIndex == 0 ? templatePage.Name : $"Halaman {pageIndex + 1}";
            if (options.ClearExistingPage || pageIndex > 0)
                page.Items.Clear();

            var slice = queue.Skip(i).Take(perPage).ToList();
            for (int s = 0; s < slice.Count; s++)
            {
                int col = s % cols;
                int row = s / cols;
                var entry = slice[s];

                var item = new PhotoItem
                {
                    SourcePath = entry.OriginalPath,
                    ProcessedImagePath = entry.ProcessedPath,
                    AppliedBackgroundHex = entry.AppliedBackgroundHex,
                    DisplayName = entry.FileName,
                    XCm = startX + col * (wCm + options.GapCm),
                    YCm = startY + row * (hCm + options.GapCm),
                    WidthCm = wCm,
                    HeightCm = hCm,
                    ContentRotationDeg = contentRot,
                    SizeLabel = options.Template != null ? options.Template.Name : options.SizeLabel,
                    OutlineStyle = options.OutlineStyle,
                    OutlineThicknessMm = options.OutlineThicknessMm,
                    OutlineColorHex = options.OutlineColorHex,
                    TemplateId = options.Template?.Id,
                    TemplateSnapshot = options.Template?.Clone(),
                    CaptionText = !string.IsNullOrWhiteSpace(options.CaptionText)
                        ? options.CaptionText
                        : (options.Template?.DefaultCaption ?? string.Empty),
                    ZIndex = z++
                };
                page.Items.Add(item);
            }

            resultPages.Add(page);
            pageIndex++;
        }

        return resultPages;
    }

    public static void RePackExistingItems(CanvasPage page, double gapCm, bool centerGrid = true)
    {
        if (page.Items.Count == 0) return;

        // Shelf-packing algorithm so mixed sizes (e.g. 2x3 + 3x4 + 4x6) fit neatly inside margins!
        double x = page.MarginLeftCm;
        double y = page.MarginTopCm;
        double maxX = page.WidthCm - page.MarginRightCm;
        double shelfHeight = 0;

        var rows = new List<List<PhotoItem>>();
        var currentRow = new List<PhotoItem>();

        foreach (var item in page.Items.OrderBy(i => i.ZIndex))
        {
            if (currentRow.Count > 0 && x + item.WidthCm > maxX + 1e-4)
            {
                rows.Add(currentRow);
                currentRow = [];
                x = page.MarginLeftCm;
                y += shelfHeight + gapCm;
                shelfHeight = 0;
            }

            item.XCm = x;
            item.YCm = y;
            currentRow.Add(item);
            x += item.WidthCm + gapCm;
            shelfHeight = Math.Max(shelfHeight, item.HeightCm);
        }
        if (currentRow.Count > 0) rows.Add(currentRow);

        if (centerGrid)
        {
            double maxUsedW = rows.Max(r => r.Max(it => it.XCm + it.WidthCm) - page.MarginLeftCm);
            double totalUsedH = (rows.Last().Max(it => it.YCm + it.HeightCm)) - page.MarginTopCm;
            double dx = Math.Max(0, (page.PrintableWidthCm - maxUsedW) / 2.0);
            double dy = Math.Max(0, (page.PrintableHeightCm - totalUsedH) / 2.0);
            foreach (var item in page.Items)
            {
                item.XCm += dx;
                item.YCm += dy;
            }
        }
    }

    /// <summary>
    /// Appends new photos in sequence right after existing items on the active page
    /// (e.g., canvas already has 4x6, then user adds 3x4 continuing on the same row/next row).
    /// Spills over to new pages if the current page runs out of vertical space.
    /// </summary>
    public static List<CanvasPage> AppendPhotosToPage(
        CanvasPage activePage,
        List<ImportedPhotoEntry> photos,
        AutoLayoutOptions options)
    {
        var resultPages = new List<CanvasPage>();
        if (photos.Count == 0) return resultPages;

        double targetW = options.Template != null ? options.Template.DefaultWidthCm : options.ItemWidthCm;
        double targetH = options.Template != null ? options.Template.DefaultHeightCm : options.ItemHeightCm;
        double gap = Math.Max(0, options.GapCm);

        // Determine orientation of the new items
        double wCm = targetW;
        double hCm = targetH;
        double contentRot = 0.0;

        bool isLandscapePasFoto = options.Template == null &&
            ((string.Equals(options.SizeLabel, "2x3", StringComparison.OrdinalIgnoreCase) ||
              string.Equals(options.SizeLabel, "4x6", StringComparison.OrdinalIgnoreCase)) ||
             (Math.Abs(Math.Min(wCm, hCm) - 2.0) < 0.05 && Math.Abs(Math.Max(wCm, hCm) - 3.0) < 0.05) ||
             (Math.Abs(Math.Min(wCm, hCm) - 4.0) < 0.05 && Math.Abs(Math.Max(wCm, hCm) - 6.0) < 0.05));

        if (isLandscapePasFoto && wCm < hCm)
        {
            (wCm, hCm) = (hCm, wCm);
            contentRot = 90.0;
        }
        else if (options.AllowAutoRotate && wCm > activePage.PrintableWidthCm && hCm <= activePage.PrintableWidthCm)
        {
            (wCm, hCm) = (hCm, wCm);
            contentRot = 90.0;
        }

        // Build placement queue
        var queue = new List<ImportedPhotoEntry>();
        foreach (var p in photos)
        {
            int count = Math.Max(1, p.CopiesForAutoLayout > 0 ? p.CopiesForAutoLayout : options.CopiesPerPhoto);
            for (int c = 0; c < count; c++)
                queue.Add(p);
        }

        var currentPage = activePage.Clone();
        resultPages.Add(currentPage);

        double maxX = currentPage.WidthCm - currentPage.MarginRightCm;
        double maxY = currentPage.HeightCm - currentPage.MarginBottomCm;

        // Find cursor right after existing items on currentPage
        double curX = currentPage.MarginLeftCm;
        double curY = currentPage.MarginTopCm;
        double rowHeight = 0;

        if (currentPage.Items.Count > 0)
        {
            // Always start a fresh row/paragraph below all existing items so different sizes never overlap
            curX = currentPage.MarginLeftCm;
            curY = currentPage.Items.Max(i => i.YCm + i.HeightCm) + gap;
            rowHeight = 0;
        }

        // Detect if existing layout is centered horizontally (so appended rows stay centered too!)
        bool alignCenter = options.CenterGridOnPage;
        if (currentPage.Items.Count > 0)
        {
            double exMinX = currentPage.Items.Min(i => i.XCm);
            double exMaxX = currentPage.Items.Max(i => i.XCm + i.WidthCm);
            double exCenterX = (exMinX + exMaxX) / 2.0;
            if (Math.Abs(exCenterX - currentPage.WidthCm / 2.0) < 0.8 && exMinX > currentPage.MarginLeftCm + 0.15)
                alignCenter = true;
        }

        // Track newly added items grouped by row so we can center each row if needed
        var newRowItems = new List<PhotoItem>();
        void CenterCurrentNewRow()
        {
            if (!alignCenter || newRowItems.Count == 0) { newRowItems.Clear(); return; }
            double rMinX = newRowItems.Min(i => i.XCm);
            double rMaxX = newRowItems.Max(i => i.XCm + i.WidthCm);
            double dx = (currentPage.WidthCm - (rMaxX - rMinX)) / 2.0 - rMinX;
            foreach (var it in newRowItems) it.XCm += dx;
            newRowItems.Clear();
        }

        int z = currentPage.Items.Count > 0 ? currentPage.Items.Max(i => i.ZIndex) + 1 : 0;
        int extraPageIdx = 1;

        foreach (var entry in queue)
        {
            // Wrap to next row if needed
            if (curX + wCm > maxX + 1e-4 && curX > currentPage.MarginLeftCm + 1e-4)
            {
                CenterCurrentNewRow();
                curX = currentPage.MarginLeftCm;
                curY += rowHeight + gap;
                rowHeight = 0;
            }

            // Spill to a new page if vertical space is exhausted
            if (curY + hCm > maxY + 1e-4 && currentPage.Items.Count > 0)
            {
                CenterCurrentNewRow();
                currentPage = activePage.Clone();
                currentPage.Id = Guid.NewGuid().ToString("N");
                currentPage.Name = $"Halaman Lanjutan {extraPageIdx++}";
                currentPage.Items.Clear();
                resultPages.Add(currentPage);

                curX = currentPage.MarginLeftCm;
                curY = currentPage.MarginTopCm;
                rowHeight = 0;
                z = 0;
            }

            var item = new PhotoItem
            {
                SourcePath = entry.OriginalPath,
                ProcessedImagePath = entry.ProcessedPath,
                AppliedBackgroundHex = entry.AppliedBackgroundHex,
                DisplayName = entry.FileName,
                XCm = curX,
                YCm = curY,
                WidthCm = wCm,
                HeightCm = hCm,
                ContentRotationDeg = contentRot,
                SizeLabel = options.Template != null ? options.Template.Name : options.SizeLabel,
                OutlineStyle = options.OutlineStyle,
                OutlineThicknessMm = options.OutlineThicknessMm,
                OutlineColorHex = options.OutlineColorHex,
                TemplateId = options.Template?.Id,
                TemplateSnapshot = options.Template?.Clone(),
                CaptionText = !string.IsNullOrWhiteSpace(options.CaptionText)
                    ? options.CaptionText
                    : (options.Template?.DefaultCaption ?? string.Empty),
                ZIndex = z++
            };

            currentPage.Items.Add(item);
            newRowItems.Add(item);
            curX += wCm + gap;
            rowHeight = Math.Max(rowHeight, hCm);
        }

        CenterCurrentNewRow();
        return resultPages;
    }
}
