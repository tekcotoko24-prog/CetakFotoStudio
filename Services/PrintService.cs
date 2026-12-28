using System.IO;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CetakFotoStudio.Models;
using Brushes = System.Windows.Media.Brushes;

namespace CetakFotoStudio.Services;

public static class PrintService
{
    public static bool PrintPages(Window owner, List<CanvasPage> pages, string jobTitle = "CetakFoto Studio")
    {
        if (pages.Count == 0) return false;

        var dialog = new System.Windows.Controls.PrintDialog
        {
            UserPageRangeEnabled = false
        };

        var first = pages[0];
        TryApplyPageTicket(dialog, first);

        if (dialog.ShowDialog() != true)
            return false;

        var doc = BuildFixedDocument(pages);
        dialog.PrintDocument(doc.DocumentPaginator, jobTitle);
        return true;
    }

    public static FixedDocument BuildFixedDocument(List<CanvasPage> pages)
    {
        var doc = new FixedDocument();
        var first = pages[0];
        doc.DocumentPaginator.PageSize = new System.Windows.Size(
            UnitHelper.CmToDip(first.WidthCm),
            UnitHelper.CmToDip(first.HeightCm));

        foreach (var page in pages)
        {
            double w = UnitHelper.CmToDip(page.WidthCm);
            double h = UnitHelper.CmToDip(page.HeightCm);

            var fixedPage = new FixedPage
            {
                Width = w,
                Height = h,
                Background = Brushes.White
            };

            var host = new PageVisualHost(page);
            FixedPage.SetLeft(host, 0);
            FixedPage.SetTop(host, 0);
            host.Width = w;
            host.Height = h;
            fixedPage.Children.Add(host);

            fixedPage.Measure(new System.Windows.Size(w, h));
            fixedPage.Arrange(new Rect(0, 0, w, h));
            fixedPage.UpdateLayout();

            var content = new PageContent();
            ((IAddChild)content).AddChild(fixedPage);
            doc.Pages.Add(content);
        }

        return doc;
    }

    private static void TryApplyPageTicket(System.Windows.Controls.PrintDialog dialog, CanvasPage page)
    {
        try
        {
            var ticket = dialog.PrintTicket;
            ticket.PageOrientation = page.IsLandscape ? PageOrientation.Landscape : PageOrientation.Portrait;

            double shortCm = Math.Min(page.WidthCm, page.HeightCm);
            double longCm = Math.Max(page.WidthCm, page.HeightCm);

            if (Math.Abs(shortCm - 21.0) < 0.3 && Math.Abs(longCm - 29.7) < 0.3)
                ticket.PageMediaSize = new PageMediaSize(PageMediaSizeName.ISOA4);
            else if (Math.Abs(shortCm - 14.8) < 0.3 && Math.Abs(longCm - 21.0) < 0.3)
                ticket.PageMediaSize = new PageMediaSize(PageMediaSizeName.ISOA5);
            else if (Math.Abs(shortCm - 29.7) < 0.3 && Math.Abs(longCm - 42.0) < 0.3)
                ticket.PageMediaSize = new PageMediaSize(PageMediaSizeName.ISOA3);
            else
                ticket.PageMediaSize = new PageMediaSize(UnitHelper.CmToDip(shortCm), UnitHelper.CmToDip(longCm));

            dialog.PrintTicket = ticket;
        }
        catch
        {
            // Printer driver may reject custom ticket; user can still adjust in PrintDialog
        }
    }

    public static void ExportPageAsImage(CanvasPage page, string outputPath, double dpi = 300.0)
    {
        var bmp = CanvasRenderer.RenderPageToBitmap(page, dpi);
        var ext = Path.GetExtension(outputPath).ToLowerInvariant();

        BitmapEncoder encoder = ext is ".jpg" or ".jpeg"
            ? new JpegBitmapEncoder { QualityLevel = 96 }
            : new PngBitmapEncoder();

        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write);
        encoder.Save(fs);
    }

    private sealed class PageVisualHost(CanvasPage page) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            var dpi = VisualTreeHelper.GetDpi(this);
            CanvasRenderer.RenderPage(dc, page, forPrint: true, showMarginGuide: false, showGridGuide: false,
                pixelsPerDip: dpi.PixelsPerDip, maxDecodeWidth: 0);
        }
    }
}
