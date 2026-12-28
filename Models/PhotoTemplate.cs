using System.Text.Json.Serialization;

namespace CetakFotoStudio.Models;

/// <summary>
/// Standalone template extension schema loaded from Templates/*.template.json
/// Users can import, export, edit, or add new templates (Polaroid, Instax, Bingkai, Kartu, etc.).
/// </summary>
public class PhotoTemplate
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Template Baru";
    public string Category { get; set; } = "Polaroid";
    public string Author { get; set; } = "CetakFoto Studio";
    public string Version { get; set; } = "1.0";
    public string Description { get; set; } = string.Empty;

    /// <summary>Default physical card size when placed or applied (cm).</summary>
    public double DefaultWidthCm { get; set; } = 8.9;
    public double DefaultHeightCm { get; set; } = 10.7;

    /// <summary>Inner photo window relative to card size (0..1 fractions).</summary>
    public double PhotoLeft { get; set; } = 0.068;
    public double PhotoTop { get; set; } = 0.056;
    public double PhotoWidth { get; set; } = 0.864;
    public double PhotoHeight { get; set; } = 0.720;

    /// <summary>Card appearance.</summary>
    public string FrameColorHex { get; set; } = "#FFFFFF";
    public double CornerRadiusRatio { get; set; } = 0.01;
    public double PhotoCornerRadiusRatio { get; set; } = 0.0;
    public string InnerBorderColorHex { get; set; } = "#E5E7EB";
    public double InnerBorderThicknessPx { get; set; } = 1.0;

    /// <summary>Optional outer decorative border inside card.</summary>
    public bool ShowOuterFrameBorder { get; set; } = true;
    public string OuterFrameBorderColorHex { get; set; } = "#D1D5DB";
    public double OuterFrameBorderThicknessPx { get; set; } = 1.0;

    /// <summary>Optional double inset line (e.g. vintage card style).</summary>
    public bool ShowDoubleBorder { get; set; } = false;
    public double DoubleBorderInsetRatio { get; set; } = 0.03;

    /// <summary>Optional caption area (e.g. Polaroid bottom strip).</summary>
    public bool ShowCaption { get; set; } = true;
    public string DefaultCaption { get; set; } = string.Empty;
    public string CaptionColorHex { get; set; } = "#334155";
    public string CaptionFontFamily { get; set; } = "Segoe Script";
    public double CaptionFontSizeRatio { get; set; } = 0.052;
    public string CaptionPosition { get; set; } = "bottom"; // bottom | top

    /// <summary>Optional subtle drop shadow when rendered/printed.</summary>
    public bool ShowShadow { get; set; } = false;

    /// <summary>Optional overlay PNG path (relative to Templates folder or absolute).</summary>
    public string? OverlayImagePath { get; set; }

    [JsonIgnore]
    public string? SourceFilePath { get; set; }

    [JsonIgnore]
    public bool IsBuiltIn { get; set; }

    public PhotoTemplate Clone() => new()
    {
        Id = Id,
        Name = Name,
        Category = Category,
        Author = Author,
        Version = Version,
        Description = Description,
        DefaultWidthCm = DefaultWidthCm,
        DefaultHeightCm = DefaultHeightCm,
        PhotoLeft = PhotoLeft,
        PhotoTop = PhotoTop,
        PhotoWidth = PhotoWidth,
        PhotoHeight = PhotoHeight,
        FrameColorHex = FrameColorHex,
        CornerRadiusRatio = CornerRadiusRatio,
        PhotoCornerRadiusRatio = PhotoCornerRadiusRatio,
        InnerBorderColorHex = InnerBorderColorHex,
        InnerBorderThicknessPx = InnerBorderThicknessPx,
        ShowOuterFrameBorder = ShowOuterFrameBorder,
        OuterFrameBorderColorHex = OuterFrameBorderColorHex,
        OuterFrameBorderThicknessPx = OuterFrameBorderThicknessPx,
        ShowDoubleBorder = ShowDoubleBorder,
        DoubleBorderInsetRatio = DoubleBorderInsetRatio,
        ShowCaption = ShowCaption,
        DefaultCaption = DefaultCaption,
        CaptionColorHex = CaptionColorHex,
        CaptionFontFamily = CaptionFontFamily,
        CaptionFontSizeRatio = CaptionFontSizeRatio,
        CaptionPosition = CaptionPosition,
        ShowShadow = ShowShadow,
        OverlayImagePath = OverlayImagePath,
        SourceFilePath = SourceFilePath,
        IsBuiltIn = IsBuiltIn
    };

    public override string ToString() => $"{Name} ({DefaultWidthCm:0.#}×{DefaultHeightCm:0.#} cm)";
}
