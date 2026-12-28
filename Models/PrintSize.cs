using System.Text.Json.Serialization;

namespace CetakFotoStudio.Models;

public enum MeasureUnit
{
    Cm,
    Mm,
    Inch
}

public static class UnitHelper
{
    public const double DipPerInch = 96.0;
    public const double CmPerInch = 2.54;
    public const double DipPerCm = DipPerInch / CmPerInch; // ~37.79527559
    public const double PtPerInch = 72.0;
    public const double PtPerCm = PtPerInch / CmPerInch;

    public static double CmToDip(double cm) => cm * DipPerCm;
    public static double DipToCm(double dip) => dip / DipPerCm;

    public static double ToCm(double value, MeasureUnit unit) => unit switch
    {
        MeasureUnit.Cm => value,
        MeasureUnit.Mm => value / 10.0,
        MeasureUnit.Inch => value * CmPerInch,
        _ => value
    };

    public static double FromCm(double cm, MeasureUnit unit) => unit switch
    {
        MeasureUnit.Cm => cm,
        MeasureUnit.Mm => cm * 10.0,
        MeasureUnit.Inch => cm / CmPerInch,
        _ => cm
    };

    public static string UnitSuffix(MeasureUnit unit) => unit switch
    {
        MeasureUnit.Cm => "cm",
        MeasureUnit.Mm => "mm",
        MeasureUnit.Inch => "in",
        _ => "cm"
    };
}

public class PhotoSizePreset
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "Standar R";
    public double WidthCm { get; set; }
    public double HeightCm { get; set; }
    public string InchLabel { get; set; } = string.Empty;
    public string SourceNote { get; set; } = string.Empty;
    public bool IsCustom { get; set; }

    [JsonIgnore]
    public string DisplayText => string.IsNullOrWhiteSpace(InchLabel)
        ? $"{Name}  ({WidthCm:0.#} × {HeightCm:0.#} cm)"
        : $"{Name}  ({InchLabel} | {WidthCm:0.#} × {HeightCm:0.#} cm)";

    [JsonIgnore]
    public string ShortSizeText => $"{WidthCm:0.#}×{HeightCm:0.#} cm";

    public override string ToString() => DisplayText;
}

public class CanvasSizePreset
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public double WidthCm { get; set; }
    public double HeightCm { get; set; }
    public bool IsCustom { get; set; }

    [JsonIgnore]
    public string DisplayText => $"{Name} ({WidthCm:0.#} × {HeightCm:0.#} cm)";

    public override string ToString() => DisplayText;
}

public static class DefaultPresets
{
    /// <summary>
    /// Photo print sizes. Overlapping R-sizes use the exact rounded metric values from:
    /// https://www.austingallery.org/blog/photo-print-sizes-chart
    /// (2.5x3.5"=6.4x8.9 cm, 3.5x5"=8.9x12.7 cm, 4x6"=10.2x15.2 cm, 5x7"=12.7x17.8 cm,
    ///  8x10"=20.3x25.4 cm, 8x12"=20.3x30.5 cm, 12x18"=30.5x45.7 cm).
    /// Sizes not listed on Austin Gallery (Pas Foto cm, 6R, 10R, 10RW, 12R 12x15") use standard photo-lab conversions.
    /// </summary>
    public static List<PhotoSizePreset> GetBuiltInPhotoSizes() =>
    [
        // Pas Foto Indonesia (cm)
        new() { Id = "2x3", Name = "2x3", Category = "Pas Foto", WidthCm = 2.0, HeightCm = 3.0, SourceNote = "Pas foto standar Indonesia (cm)" },
        new() { Id = "3x4", Name = "3x4", Category = "Pas Foto", WidthCm = 3.0, HeightCm = 4.0, SourceNote = "Pas foto standar Indonesia (cm)" },
        new() { Id = "4x6", Name = "4x6", Category = "Pas Foto", WidthCm = 4.0, HeightCm = 6.0, SourceNote = "Pas foto standar Indonesia (cm)" },

        // Ukuran R (disesuaikan dengan standar lokal Indonesia)
        new() { Id = "2R", Name = "2R", Category = "Ukuran R", WidthCm = 6.0, HeightCm = 9.0, SourceNote = "Ukuran standar 2R (6 × 9 cm)" },
        new() { Id = "3R", Name = "3R", Category = "Ukuran R", WidthCm = 9.0, HeightCm = 12.5, SourceNote = "Ukuran standar 3R (9 × 12,5 cm)" },
        new() { Id = "4R", Name = "4R", Category = "Ukuran R", WidthCm = 10.0, HeightCm = 15.0, SourceNote = "Ukuran standar 4R (10 × 15 cm)" },
        new() { Id = "5R", Name = "5R", Category = "Ukuran R", WidthCm = 13.0, HeightCm = 18.0, SourceNote = "Ukuran standar 5R (13 × 18 cm)" },
        new() { Id = "6R", Name = "6R", Category = "Ukuran R", WidthCm = 15.0, HeightCm = 20.0, SourceNote = "Ukuran standar 6R (15 × 20 cm)" },
        new() { Id = "8R", Name = "8R", Category = "Ukuran R", WidthCm = 20.0, HeightCm = 25.0, SourceNote = "Ukuran standar 8R (20 × 25 cm)" },
        new() { Id = "8RW", Name = "8RW / A4", Category = "Ukuran R", WidthCm = 21.0, HeightCm = 30.0, SourceNote = "Ukuran standar 8RW (21 × 30 cm)" },
        new() { Id = "10R", Name = "10R", Category = "Ukuran R", WidthCm = 25.0, HeightCm = 30.0, SourceNote = "Ukuran standar 10R (25 × 30 cm)" },
        new() { Id = "10RW", Name = "10RW", Category = "Ukuran R", WidthCm = 25.0, HeightCm = 35.0, SourceNote = "Ukuran standar 10RW (25 × 35 cm)" },
        new() { Id = "12R", Name = "12R", Category = "Ukuran R", WidthCm = 30.0, HeightCm = 42.0, SourceNote = "Ukuran standar 12R (30 × 42 cm)" },
        new() { Id = "12RW", Name = "12RW (12×18\")", Category = "Ukuran R", WidthCm = 30.5, HeightCm = 45.7, InchLabel = "12×18\"", SourceNote = "Austin Gallery chart (12×18\")" },

        // Bonus Ukuran Populer Austin Gallery
        new() { Id = "SQ5", Name = "Square 5×5\"", Category = "Square", WidthCm = 12.7, HeightCm = 12.7, InchLabel = "5×5\"", SourceNote = "Austin Gallery chart" },
        new() { Id = "11x14", Name = "11×14\"", Category = "Large", WidthCm = 27.9, HeightCm = 35.6, InchLabel = "11×14\"", SourceNote = "Austin Gallery chart" },
    ];

    public static List<CanvasSizePreset> GetBuiltInCanvasSizes() =>
    [
        new() { Id = "A4", Name = "A4", WidthCm = 21.0, HeightCm = 29.7 },
        new() { Id = "A5", Name = "A5", WidthCm = 14.8, HeightCm = 21.0 },
        new() { Id = "A3", Name = "A3", WidthCm = 29.7, HeightCm = 42.0 },
        new() { Id = "Folio", Name = "Folio (F4)", WidthCm = 21.5, HeightCm = 33.0 },
    ];
}
