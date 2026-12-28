namespace CetakFotoStudio.Models;

public class CanvasPage
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Halaman 1";

    /// <summary>Canvas preset id: A4, A5, A3, Folio, Custom.</summary>
    public string CanvasPresetId { get; set; } = "A4";
    public double WidthCm { get; set; } = 21.0;
    public double HeightCm { get; set; } = 29.7;
    public bool IsLandscape { get; set; } = false;

    /// <summary>Per-canvas margins in cm (point #5).</summary>
    public double MarginTopCm { get; set; } = 0.5;
    public double MarginBottomCm { get; set; } = 0.5;
    public double MarginLeftCm { get; set; } = 0.5;
    public double MarginRightCm { get; set; } = 0.5;

    public string BackgroundColorHex { get; set; } = "#FFFFFF";
    public bool ShowCropMarks { get; set; } = false;

    public List<PhotoItem> Items { get; set; } = [];

    public double PrintableWidthCm => Math.Max(0.1, WidthCm - MarginLeftCm - MarginRightCm);
    public double PrintableHeightCm => Math.Max(0.1, HeightCm - MarginTopCm - MarginBottomCm);

    public CanvasPage Clone() => new()
    {
        Id = Id,
        Name = Name,
        CanvasPresetId = CanvasPresetId,
        WidthCm = WidthCm,
        HeightCm = HeightCm,
        IsLandscape = IsLandscape,
        MarginTopCm = MarginTopCm,
        MarginBottomCm = MarginBottomCm,
        MarginLeftCm = MarginLeftCm,
        MarginRightCm = MarginRightCm,
        BackgroundColorHex = BackgroundColorHex,
        ShowCropMarks = ShowCropMarks,
        Items = Items.Select(i => i.Clone(newId: false)).ToList()
    };

    public void SetOrientation(bool landscape)
    {
        if (IsLandscape == landscape) return;
        (WidthCm, HeightCm) = (HeightCm, WidthCm);
        IsLandscape = landscape;
    }
}

public class ImportedPhotoEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string OriginalPath { get; set; } = string.Empty;
    public string? ProcessedPath { get; set; }
    public string FileName { get; set; } = string.Empty;
    public int PixelWidth { get; set; }
    public int PixelHeight { get; set; }
    public int CopiesForAutoLayout { get; set; } = 4;
    public string? AppliedBackgroundHex { get; set; }

    public string ActivePath =>
        !string.IsNullOrEmpty(ProcessedPath) && System.IO.File.Exists(ProcessedPath)
            ? ProcessedPath
            : OriginalPath;

    public string ResolutionText => $"{PixelWidth}×{PixelHeight} px";
}
