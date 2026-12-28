namespace CetakFotoStudio.Models;

public enum OutlineStyle
{
    None,
    Solid,
    Dashed,
    Dotted
}

public enum CropMode
{
    Cover,
    Contain
}

public enum FrameShape
{
    Rectangle,
    RoundedRectangle,
    Ellipse,
    Heart,
    Star,
    Hexagon,
    Diamond,
    Arch
}

public class PhotoItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SourcePath { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Processed PNG bytes path (when background replaced/removed). Null means use SourcePath directly.</summary>
    public string? ProcessedImagePath { get; set; }

    /// <summary>Cached original background color replacement metadata for re-editing.</summary>
    public string? AppliedBackgroundHex { get; set; }

    /// <summary>Position and physical size on canvas in centimeters.</summary>
    public double XCm { get; set; } = 1.0;
    public double YCm { get; set; } = 1.0;
    public double WidthCm { get; set; } = 3.0;
    public double HeightCm { get; set; } = 4.0;

    /// <summary>Rotation in degrees (0, 90, 180, 270 or arbitrary).</summary>
    public double RotationDeg { get; set; } = 0.0;
    public bool FlipHorizontal { get; set; } = false;
    public bool IsGrayscale { get; set; } = false;

    /// <summary>Image framing inside slot (standard Cover/Contain mode).</summary>
    public CropMode CropMode { get; set; } = CropMode.Cover;
    /// <summary>Pan offset in normalized coordinates (-1..1) when using Cover mode.</summary>
    public double CropOffsetX { get; set; } = 0.0;
    public double CropOffsetY { get; set; } = 0.0;
    public double CropZoom { get; set; } = 1.0;

    /// <summary>Clipping Mask / PowerClip Container &amp; Frame properties.</summary>
    public bool IsFrameContainer { get; set; } = false;
    public FrameShape FrameShape { get; set; } = FrameShape.Rectangle;
    /// <summary>Corner radius ratio (0..0.5 of shorter side) for RoundedRectangle.</summary>
    public double FrameCornerRadius { get; set; } = 0.12;
    /// <summary>Fill color shown when container has no photo inside yet.</summary>
    public string FrameFillColorHex { get; set; } = "#E2E8F0";

    /// <summary>Free PowerClip transform for the clipped photo content inside the Frame.</summary>
    public bool UseFreeClipTransform { get; set; } = false;
    public double ContentOffsetXCm { get; set; } = 0.0;
    public double ContentOffsetYCm { get; set; } = 0.0;
    public double ContentScale { get; set; } = 1.0;
    public double ContentRotationDeg { get; set; } = 0.0;

    /// <summary>Outline settings (point #8: dengan outline / tanpa outline).</summary>
    public OutlineStyle OutlineStyle { get; set; } = OutlineStyle.None;
    public double OutlineThicknessMm { get; set; } = 0.35;
    public string OutlineColorHex { get; set; } = "#222222";

    /// <summary>Optional standalone template extension applied to this photo (point #6: polaroid, dll).</summary>
    public string? TemplateId { get; set; }
    public PhotoTemplate? TemplateSnapshot { get; set; }
    public string CaptionText { get; set; } = string.Empty;
    public string? TemplateFrameColorOverrideHex { get; set; }

    /// <summary>Size label (e.g. "3x4", "4R", "Custom").</summary>
    public string SizeLabel { get; set; } = "3x4";

    /// <summary>Z-order index on the canvas.</summary>
    public int ZIndex { get; set; } = 0;

    public string ActiveImagePath =>
        !string.IsNullOrEmpty(ProcessedImagePath) && System.IO.File.Exists(ProcessedImagePath)
            ? ProcessedImagePath
            : SourcePath;

    public bool HasImage =>
        !string.IsNullOrWhiteSpace(ActiveImagePath) && System.IO.File.Exists(ActiveImagePath);

    public void ResetContentTransform()
    {
        UseFreeClipTransform = false;
        ContentOffsetXCm = 0.0;
        ContentOffsetYCm = 0.0;
        ContentScale = 1.0;
        ContentRotationDeg = 0.0;
        CropOffsetX = 0.0;
        CropOffsetY = 0.0;
        CropZoom = 1.0;
    }

    public PhotoItem Clone(bool newId = true) => new()
    {
        Id = newId ? Guid.NewGuid().ToString("N") : Id,
        SourcePath = SourcePath,
        DisplayName = DisplayName,
        ProcessedImagePath = ProcessedImagePath,
        AppliedBackgroundHex = AppliedBackgroundHex,
        XCm = XCm,
        YCm = YCm,
        WidthCm = WidthCm,
        HeightCm = HeightCm,
        RotationDeg = RotationDeg,
        FlipHorizontal = FlipHorizontal,
        IsGrayscale = IsGrayscale,
        CropMode = CropMode,
        CropOffsetX = CropOffsetX,
        CropOffsetY = CropOffsetY,
        CropZoom = CropZoom,
        IsFrameContainer = IsFrameContainer,
        FrameShape = FrameShape,
        FrameCornerRadius = FrameCornerRadius,
        FrameFillColorHex = FrameFillColorHex,
        UseFreeClipTransform = UseFreeClipTransform,
        ContentOffsetXCm = ContentOffsetXCm,
        ContentOffsetYCm = ContentOffsetYCm,
        ContentScale = ContentScale,
        ContentRotationDeg = ContentRotationDeg,
        OutlineStyle = OutlineStyle,
        OutlineThicknessMm = OutlineThicknessMm,
        OutlineColorHex = OutlineColorHex,
        TemplateId = TemplateId,
        TemplateSnapshot = TemplateSnapshot?.Clone(),
        CaptionText = CaptionText,
        TemplateFrameColorOverrideHex = TemplateFrameColorOverrideHex,
        SizeLabel = SizeLabel,
        ZIndex = ZIndex
    };
}
