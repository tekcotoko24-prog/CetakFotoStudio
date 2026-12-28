using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media.Imaging;

namespace CetakFotoStudio.Services;

public static class ImageCacheService
{
    private static readonly ConcurrentDictionary<string, BitmapSource> _fullCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, BitmapSource> _thumbCache = new(StringComparer.OrdinalIgnoreCase);

    public static (int width, int height) GetImageDimensions(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var frame = decoder.Frames[0];
            return (frame.PixelWidth, frame.PixelHeight);
        }
        catch
        {
            return (0, 0);
        }
    }

    public static BitmapSource? LoadBitmap(string path, int maxPixelWidth = 0)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;

        try
        {
            var lastWrite = File.GetLastWriteTimeUtc(path).Ticks;
            var cache = maxPixelWidth > 0 ? _thumbCache : _fullCache;
            var key = $"{path}|{lastWrite}|{maxPixelWidth}";

            if (cache.TryGetValue(key, out var cached))
                return cached;

            var bmp = new BitmapImage();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
                bmp.StreamSource = stream;
                if (maxPixelWidth > 0)
                    bmp.DecodePixelWidth = maxPixelWidth;
                bmp.EndInit();
            }
            bmp.Freeze();

            // Prevent unbounded memory growth
            if (cache.Count > 120)
                cache.Clear();

            cache[key] = bmp;
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public static void InvalidatePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        foreach (var key in _fullCache.Keys.Where(k => k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)).ToList())
            _fullCache.TryRemove(key, out _);
        foreach (var key in _thumbCache.Keys.Where(k => k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)).ToList())
            _thumbCache.TryRemove(key, out _);
    }

    public static void SavePng(BitmapSource source, string outputPath)
    {
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write);
        encoder.Save(fs);
    }

    public static string? CreateRotatedImage(string sourcePath, double angleDegrees)
    {
        var bmp = LoadBitmap(sourcePath, maxPixelWidth: 0);
        if (bmp == null) return null;

        var rotated = new TransformedBitmap(bmp, new System.Windows.Media.RotateTransform(angleDegrees));
        rotated.Freeze();

        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CetakFotoStudio", "processed");
        Directory.CreateDirectory(dir);

        var baseName = Path.GetFileNameWithoutExtension(sourcePath);
        if (baseName.Length > 32) baseName = baseName[..32];
        var outPath = Path.Combine(dir, $"{baseName}_rot_{Guid.NewGuid():N}.png");
        SavePng(rotated, outPath);
        return outPath;
    }
}
