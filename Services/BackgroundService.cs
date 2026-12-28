using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace CetakFotoStudio.Services;

public enum BackgroundEngine
{
    SmartBorder,
    AiOnnx
}

public class BackgroundReplaceOptions
{
    public BackgroundEngine Engine { get; set; } = BackgroundEngine.SmartBorder;
    /// <summary>Sensitivity / color distance tolerance (0..100). Higher removes more background.</summary>
    public double Tolerance { get; set; } = 32.0;
    /// <summary>Edge feather radius in pixels (0..10).</summary>
    public int FeatherRadius { get; set; } = 2;
    /// <summary>Expand (+) or contract (-) foreground mask edge in pixels (-4..4).</summary>
    public int EdgeShift { get; set; } = 0;
    /// <summary>Protect center portrait area from accidental flood-fill leakage.</summary>
    public bool ProtectCenter { get; set; } = true;
    /// <summary>Null = transparent PNG, otherwise solid color replacement.</summary>
    public System.Windows.Media.Color? ReplacementColor { get; set; } = System.Windows.Media.Color.FromRgb(217, 43, 43);
    /// <summary>Decontaminate background color halo along subject edge.</summary>
    public bool DecontaminateEdge { get; set; } = true;
}

public static class BackgroundService
{
    public static string ModelsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CetakFotoStudio", "models");

    public static string DefaultOnnxModelPath => Path.Combine(ModelsDir, "u2netp.onnx");

    public static string ProcessedDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CetakFotoStudio", "processed");

    public static bool IsAiModelAvailable => File.Exists(DefaultOnnxModelPath) && new FileInfo(DefaultOnnxModelPath).Length > 1_000_000;

    // Official lightweight U2-Netp ONNX model (~4.5 MB) for optional local AI cutout
    private const string U2NetpDownloadUrl = "https://github.com/danielgatis/rembg/releases/download/v0.0.0/u2netp.onnx";

    private static InferenceSession? _onnxSession;
    private static readonly object _onnxLock = new();

    public static async Task DownloadAiModelAsync(IProgress<double>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(ModelsDir);
        var tempPath = DefaultOnnxModelPath + ".download";

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        using var resp = await http.GetAsync(U2NetpDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        var total = resp.Content.Headers.ContentLength ?? -1L;
        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

        var buffer = new byte[81920];
        long readTotal = 0;
        int read;
        while ((read = await src.ReadAsync(buffer, ct)) > 0)
        {
            await dst.WriteAsync(buffer.AsMemory(0, read), ct);
            readTotal += read;
            if (total > 0)
                progress?.Report((double)readTotal / total * 100.0);
        }
        await dst.FlushAsync(ct);
        dst.Close();

        if (File.Exists(DefaultOnnxModelPath))
            File.Delete(DefaultOnnxModelPath);
        File.Move(tempPath, DefaultOnnxModelPath);

        lock (_onnxLock)
        {
            _onnxSession?.Dispose();
            _onnxSession = null;
        }
    }

    public static void ImportOnnxModel(string sourceFile)
    {
        Directory.CreateDirectory(ModelsDir);
        File.Copy(sourceFile, DefaultOnnxModelPath, overwrite: true);
        lock (_onnxLock)
        {
            _onnxSession?.Dispose();
            _onnxSession = null;
        }
    }

    public static BitmapSource? ComputeAlphaMask(BitmapSource source, BackgroundReplaceOptions options)
    {
        var bgra = EnsureBgra32(source);
        int w = bgra.PixelWidth;
        int h = bgra.PixelHeight;
        int stride = w * 4;
        var pixels = new byte[h * stride];
        bgra.CopyPixels(pixels, stride, 0);

        float[] alpha;
        if (options.Engine == BackgroundEngine.AiOnnx && IsAiModelAvailable)
        {
            alpha = RunOnnxU2NetMask(bgra, w, h);
            // Apply sensitivity threshold mapping around 0.5
            double bias = (options.Tolerance - 32.0) / 100.0;
            for (int i = 0; i < alpha.Length; i++)
            {
                float v = alpha[i] - (float)bias * 0.45f;
                // Sharpen softly
                v = (v - 0.35f) / 0.30f;
                alpha[i] = Math.Clamp(v, 0f, 1f);
            }
        }
        else
        {
            alpha = ComputeSmartBorderMask(pixels, w, h, options);
        }

        if (options.EdgeShift != 0)
            alpha = ShiftMask(alpha, w, h, options.EdgeShift);

        if (options.FeatherRadius > 0)
            alpha = BoxBlur(alpha, w, h, options.FeatherRadius);

        return CompositeResult(pixels, alpha, w, h, options);
    }

    public static BitmapSource ApplyMaskAndComposite(BitmapSource source, float[] alphaMask, BackgroundReplaceOptions options)
    {
        var bgra = EnsureBgra32(source);
        int w = bgra.PixelWidth;
        int h = bgra.PixelHeight;
        int stride = w * 4;
        var pixels = new byte[h * stride];
        bgra.CopyPixels(pixels, stride, 0);

        var working = (float[])alphaMask.Clone();
        if (options.EdgeShift != 0)
            working = ShiftMask(working, w, h, options.EdgeShift);
        if (options.FeatherRadius > 0)
            working = BoxBlur(working, w, h, options.FeatherRadius);

        return CompositeResult(pixels, working, w, h, options);
    }

    public static float[] BuildRawMask(BitmapSource source, BackgroundReplaceOptions options)
    {
        var bgra = EnsureBgra32(source);
        int w = bgra.PixelWidth;
        int h = bgra.PixelHeight;
        int stride = w * 4;
        var pixels = new byte[h * stride];
        bgra.CopyPixels(pixels, stride, 0);

        if (options.Engine == BackgroundEngine.AiOnnx && IsAiModelAvailable)
        {
            try
            {
                var alpha = RunOnnxU2NetMask(bgra, w, h);
                double bias = (options.Tolerance - 32.0) / 100.0;
                for (int i = 0; i < alpha.Length; i++)
                {
                    float v = alpha[i] - (float)bias * 0.45f;
                    v = (v - 0.35f) / 0.30f;
                    alpha[i] = Math.Clamp(v, 0f, 1f);
                }
                return alpha;
            }
            catch
            {
                // Fallback gracefully to SmartBorder if native ONNX runtime fails to initialize
                return ComputeSmartBorderMask(pixels, w, h, options);
            }
        }

        return ComputeSmartBorderMask(pixels, w, h, options);
    }

    public static string SaveProcessedImage(BitmapSource image, string baseName)
    {
        Directory.CreateDirectory(ProcessedDir);
        var safeName = string.Join("_", baseName.Split(Path.GetInvalidFileNameChars()));
        if (safeName.Length > 40) safeName = safeName[..40];
        var outPath = Path.Combine(ProcessedDir, $"{safeName}_{Guid.NewGuid():N}.png");
        ImageCacheService.SavePng(image, outPath);
        return outPath;
    }

    public static async Task<BitmapSource> RemoveBackgroundViaPhotoRoomApiAsync(
        string imagePath,
        string apiKey,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("API Key PhotoRoom belum diisi.");

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        http.DefaultRequestHeaders.Add("x-api-key", apiKey.Trim());

        using var form = new MultipartFormDataContent();
        var bytes = await File.ReadAllBytesAsync(imagePath, ct);
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        form.Add(fileContent, "image_file", Path.GetFileName(imagePath));

        using var resp = await http.PostAsync("https://sdk.photoroom.com/v1/segment", form, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var errBody = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"PhotoRoom API error ({(int)resp.StatusCode}): {errBody}");
        }

        await using var ms = new MemoryStream(await resp.Content.ReadAsByteArrayAsync(ct));
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    public static BitmapSource CompositeTransparentCutout(BitmapSource cutout, System.Windows.Media.Color? replacementColor)
    {
        var bgra = EnsureBgra32(cutout);
        int w = bgra.PixelWidth;
        int h = bgra.PixelHeight;
        int stride = w * 4;
        var pixels = new byte[h * stride];
        bgra.CopyPixels(pixels, stride, 0);

        if (!replacementColor.HasValue)
            return bgra;

        double bgR = replacementColor.Value.R;
        double bgG = replacementColor.Value.G;
        double bgB = replacementColor.Value.B;
        var outPixels = new byte[pixels.Length];

        for (int i = 0; i < w * h; i++)
        {
            int p = i * 4;
            double a = pixels[p + 3] / 255.0;
            outPixels[p] = (byte)Math.Clamp(pixels[p] * a + bgB * (1.0 - a), 0, 255);
            outPixels[p + 1] = (byte)Math.Clamp(pixels[p + 1] * a + bgG * (1.0 - a), 0, 255);
            outPixels[p + 2] = (byte)Math.Clamp(pixels[p + 2] * a + bgR * (1.0 - a), 0, 255);
            outPixels[p + 3] = 255;
        }

        var wb = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, outPixels, stride);
        wb.Freeze();
        return wb;
    }

    private static FormatConvertedBitmap EnsureBgra32(BitmapSource src)
    {
        if (src.Format == PixelFormats.Bgra32)
        {
            var copy = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            copy.Freeze();
            return copy;
        }
        var conv = new FormatConvertedBitmap();
        conv.BeginInit();
        conv.Source = src;
        conv.DestinationFormat = PixelFormats.Bgra32;
        conv.EndInit();
        conv.Freeze();
        return conv;
    }

    private static float[] ComputeSmartBorderMask(byte[] pixels, int w, int h, BackgroundReplaceOptions options)
    {
        int n = w * h;
        var bgSamples = new List<(double r, double g, double b)>();

        // Sample top, left, right border bands (skip bottom edge slightly where shoulders usually are)
        int bandX = Math.Max(2, w / 40);
        int bandY = Math.Max(2, h / 40);

        void Sample(int x, int y)
        {
            int idx = (y * w + x) * 4;
            bgSamples.Add((pixels[idx + 2], pixels[idx + 1], pixels[idx]));
        }

        for (int x = 0; x < w; x += Math.Max(1, w / 60))
        {
            for (int y = 0; y < bandY; y++)
                Sample(x, y);
        }
        int sideMaxY = (int)(h * 0.65);
        for (int y = 0; y < sideMaxY; y += Math.Max(1, h / 50))
        {
            for (int x = 0; x < bandX; x++)
            {
                Sample(x, y);
                Sample(w - 1 - x, y);
            }
        }

        // K-means (k=2) style cluster OR median color so gradient/two-tone studio backdrops work cleanly
        var (meanR, meanG, meanB, stdDist) = EstimateBackgroundStats(bgSamples);
        // Secondary corner cluster (in case lighting differs left vs right)
        var leftSamples = bgSamples.Take(Math.Max(1, bgSamples.Count / 2)).ToList();
        var (lr, lg, lb, _) = EstimateBackgroundStats(leftSamples);
        var rightSamples = bgSamples.Skip(bgSamples.Count / 2).ToList();
        var (rr, rg, rb, _) = EstimateBackgroundStats(rightSamples);

        double tol = Math.Max(6.0, options.Tolerance * 2.35 + stdDist * 0.85);
        double softBand = Math.Max(10.0, tol * 0.42);
        double maxDist = tol + softBand;

        var alpha = new float[n];
        for (int i = 0; i < n; i++) alpha[i] = 1f;

        var visited = new bool[n];
        var queue = new Queue<int>(w * 2);

        double ColorDist(int idx4)
        {
            double r = pixels[idx4 + 2];
            double g = pixels[idx4 + 1];
            double b = pixels[idx4];
            double d1 = WeightedColorDist(r, g, b, meanR, meanG, meanB);
            double d2 = WeightedColorDist(r, g, b, lr, lg, lb);
            double d3 = WeightedColorDist(r, g, b, rr, rg, rb);
            return Math.Min(d1, Math.Min(d2, d3));
        }

        bool IsProtected(int x, int y)
        {
            if (!options.ProtectCenter) return false;
            // Subtle elliptical core protection around head/face center
            double nx = (x - w * 0.5) / (w * 0.24);
            double ny = (y - h * 0.44) / (h * 0.28);
            return (nx * nx + ny * ny) < 1.0;
        }

        void EnqueueSeed(int x, int y)
        {
            int i = y * w + x;
            if (visited[i]) return;
            visited[i] = true;
            double d = ColorDist(i * 4);
            if (d <= maxDist)
                queue.Enqueue(i);
        }

        // Seed from top, left, right edges
        for (int x = 0; x < w; x++) EnqueueSeed(x, 0);
        for (int y = 0; y < h; y++)
        {
            EnqueueSeed(0, y);
            EnqueueSeed(w - 1, y);
        }

        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            int x = i % w;
            int y = i / w;
            double d = ColorDist(i * 4);

            if (IsProtected(x, y) && d > tol * 0.55)
                continue;

            if (d <= tol)
            {
                alpha[i] = 0f;
            }
            else if (d <= maxDist)
            {
                float a = (float)((d - tol) / softBand);
                alpha[i] = Math.Min(alpha[i], a);
                // Don't flood aggressively past uncertain edge pixels
                if (a > 0.65f) continue;
            }
            else
            {
                continue;
            }

            // 4-neighbors
            if (x > 0 && !visited[i - 1]) { visited[i - 1] = true; queue.Enqueue(i - 1); }
            if (x < w - 1 && !visited[i + 1]) { visited[i + 1] = true; queue.Enqueue(i + 1); }
            if (y > 0 && !visited[i - w]) { visited[i - w] = true; queue.Enqueue(i - w); }
            if (y < h - 1 && !visited[i + w]) { visited[i + w] = true; queue.Enqueue(i + w); }
        }

        return alpha;
    }

    private static (double r, double g, double b, double std) EstimateBackgroundStats(List<(double r, double g, double b)> samples)
    {
        if (samples.Count == 0) return (255, 255, 255, 10);
        var rs = samples.Select(s => s.r).OrderBy(v => v).ToArray();
        var gs = samples.Select(s => s.g).OrderBy(v => v).ToArray();
        var bs = samples.Select(s => s.b).OrderBy(v => v).ToArray();
        int mid = rs.Length / 2;
        double mr = rs[mid], mg = gs[mid], mb = bs[mid];
        double variance = samples.Average(s =>
        {
            double d = WeightedColorDist(s.r, s.g, s.b, mr, mg, mb);
            return d * d;
        });
        return (mr, mg, mb, Math.Sqrt(variance));
    }

    private static double WeightedColorDist(double r1, double g1, double b1, double r2, double g2, double b2)
    {
        double dr = r1 - r2;
        double dg = g1 - g2;
        double db = b1 - b2;
        double rMean = 0.5 * (r1 + r2);
        return Math.Sqrt((2.0 + rMean / 256.0) * dr * dr + 4.0 * dg * dg + (2.0 + (255.0 - rMean) / 256.0) * db * db);
    }

    private static float[] ShiftMask(float[] src, int w, int h, int shift)
    {
        int r = Math.Abs(shift);
        bool dilate = shift > 0;
        var dst = new float[src.Length];

        // Separable max/min filter for speed
        var tmp = new float[src.Length];
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                float best = src[row + x];
                int x0 = Math.Max(0, x - r);
                int x1 = Math.Min(w - 1, x + r);
                for (int k = x0; k <= x1; k++)
                    best = dilate ? Math.Max(best, src[row + k]) : Math.Min(best, src[row + k]);
                tmp[row + x] = best;
            }
        }
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            int y0 = Math.Max(0, y - r);
            int y1 = Math.Min(h - 1, y + r);
            for (int x = 0; x < w; x++)
            {
                float best = tmp[row + x];
                for (int k = y0; k <= y1; k++)
                    best = dilate ? Math.Max(best, tmp[k * w + x]) : Math.Min(best, tmp[k * w + x]);
                dst[row + x] = best;
            }
        }
        return dst;
    }

    private static float[] BoxBlur(float[] src, int w, int h, int radius)
    {
        var tmp = new float[src.Length];
        var dst = new float[src.Length];
        int diam = radius * 2 + 1;

        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            float sum = 0;
            for (int x = -radius; x <= radius; x++)
                sum += src[row + Math.Clamp(x, 0, w - 1)];

            for (int x = 0; x < w; x++)
            {
                tmp[row + x] = sum / diam;
                int xOut = Math.Clamp(x - radius, 0, w - 1);
                int xIn = Math.Clamp(x + radius + 1, 0, w - 1);
                sum += src[row + xIn] - src[row + xOut];
            }
        }

        for (int x = 0; x < w; x++)
        {
            float sum = 0;
            for (int y = -radius; y <= radius; y++)
                sum += tmp[Math.Clamp(y, 0, h - 1) * w + x];

            for (int y = 0; y < h; y++)
            {
                dst[y * w + x] = sum / diam;
                int yOut = Math.Clamp(y - radius, 0, h - 1);
                int yIn = Math.Clamp(y + radius + 1, 0, h - 1);
                sum += tmp[yIn * w + x] - tmp[yOut * w + x];
            }
        }
        return dst;
    }

    private static BitmapSource CompositeResult(byte[] srcPixels, float[] alpha, int w, int h, BackgroundReplaceOptions options)
    {
        var outPixels = new byte[srcPixels.Length];
        bool hasBg = options.ReplacementColor.HasValue;
        double bgR = hasBg ? options.ReplacementColor!.Value.R : 0;
        double bgG = hasBg ? options.ReplacementColor!.Value.G : 0;
        double bgB = hasBg ? options.ReplacementColor!.Value.B : 0;

        for (int i = 0; i < w * h; i++)
        {
            int p = i * 4;
            float a = Math.Clamp(alpha[i], 0f, 1f);
            double fgB = srcPixels[p];
            double fgG = srcPixels[p + 1];
            double fgR = srcPixels[p + 2];

            if (hasBg)
            {
                // Slight edge contrast boost if decontamination enabled
                if (options.DecontaminateEdge && a > 0.05f && a < 0.9f)
                    a = Math.Clamp((a - 0.1f) * 1.12f, 0f, 1f);

                outPixels[p] = (byte)Math.Clamp(fgB * a + bgB * (1.0 - a), 0, 255);
                outPixels[p + 1] = (byte)Math.Clamp(fgG * a + bgG * (1.0 - a), 0, 255);
                outPixels[p + 2] = (byte)Math.Clamp(fgR * a + bgR * (1.0 - a), 0, 255);
                outPixels[p + 3] = 255;
            }
            else
            {
                outPixels[p] = (byte)Math.Clamp(fgB, 0, 255);
                outPixels[p + 1] = (byte)Math.Clamp(fgG, 0, 255);
                outPixels[p + 2] = (byte)Math.Clamp(fgR, 0, 255);
                outPixels[p + 3] = (byte)Math.Clamp(a * 255f, 0, 255);
            }
        }

        var wb = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, outPixels, w * 4);
        wb.Freeze();
        return wb;
    }

    private static float[] RunOnnxU2NetMask(BitmapSource bgra, int origW, int origH)
    {
        const int size = 320;
        var scaled = new TransformedBitmap(bgra, new ScaleTransform((double)size / origW, (double)size / origH));
        var conv = EnsureBgra32(scaled);
        var buf = new byte[size * size * 4];
        conv.CopyPixels(buf, size * 4, 0);

        // Normalize per ImageNet stats (U2-Net standard)
        var tensor = new DenseTensor<float>([1, 3, size, size]);
        float[] mean = [0.485f, 0.456f, 0.406f];
        float[] std = [0.229f, 0.224f, 0.225f];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int i = (y * size + x) * 4;
                float r = buf[i + 2] / 255f;
                float g = buf[i + 1] / 255f;
                float b = buf[i] / 255f;
                tensor[0, 0, y, x] = (r - mean[0]) / std[0];
                tensor[0, 1, y, x] = (g - mean[1]) / std[1];
                tensor[0, 2, y, x] = (b - mean[2]) / std[2];
            }
        }

        lock (_onnxLock)
        {
            _onnxSession ??= new InferenceSession(DefaultOnnxModelPath);
            var inputName = _onnxSession.InputMetadata.Keys.First();
            using var results = _onnxSession.Run([NamedOnnxValue.CreateFromTensor(inputName, tensor)]);
            var output = results[0].AsTensor<float>();

            var small = new float[size * size];
            float min = float.MaxValue, max = float.MinValue;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float v = output[0, 0, y, x];
                    small[y * size + x] = v;
                    if (v < min) min = v;
                    if (v > max) max = v;
                }
            }
            float range = Math.Max(1e-6f, max - min);
            for (int i = 0; i < small.Length; i++)
                small[i] = (small[i] - min) / range;

            // Bilinear upscale to origW x origH
            var full = new float[origW * origH];
            for (int y = 0; y < origH; y++)
            {
                float sy = (float)y / Math.Max(1, origH - 1) * (size - 1);
                int y0 = (int)sy;
                int y1 = Math.Min(size - 1, y0 + 1);
                float fy = sy - y0;

                for (int x = 0; x < origW; x++)
                {
                    float sx = (float)x / Math.Max(1, origW - 1) * (size - 1);
                    int x0 = (int)sx;
                    int x1 = Math.Min(size - 1, x0 + 1);
                    float fx = sx - x0;

                    float v00 = small[y0 * size + x0];
                    float v10 = small[y0 * size + x1];
                    float v01 = small[y1 * size + x0];
                    float v11 = small[y1 * size + x1];
                    float top = v00 + (v10 - v00) * fx;
                    float bot = v01 + (v11 - v01) * fx;
                    full[y * origW + x] = top + (bot - top) * fy;
                }
            }
            return full;
        }
    }
}
