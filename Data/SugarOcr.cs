using SkiaSharp;
using Tesseract;

namespace MedicalManager.Data;

public static class SugarOcr
{
    public static string Read(byte[] imageBytes, string? contentRoot)
    {
        if (imageBytes.Length == 0)
            return "";

        var tessdata = FindTessdata(contentRoot);
        if (tessdata is null)
            return "";

        try
        {
            using var engine = new TesseractEngine(tessdata, "eng", EngineMode.Default);
            var original = ReadPix(engine, imageBytes, PageSegMode.Auto);
            var preparedImage = PrepareImage(imageBytes);
            var prepared = preparedImage.Scaled
                ? ReadPix(engine, preparedImage.Bytes, PageSegMode.Auto)
                : "";
            var best = CountGlucose(prepared) > CountGlucose(original) ? prepared : original;
            if (CountGlucose(best) > 0)
                return best;

            var block = ReadPix(engine, imageBytes, PageSegMode.SingleBlock);
            return CountGlucose(block) > CountGlucose(best) ? block : best;
        }
        catch
        {
            return "";
        }
    }

    public static int CountGlucose(string? text) =>
        System.Text.RegularExpressions.Regex.Matches(text ?? "", @"\b\d{2,3}(?:\.\d)?\b").Count;

    private static string ReadPix(TesseractEngine engine, byte[] imageBytes, PageSegMode mode)
    {
        using var pix = Pix.LoadFromMemory(imageBytes);
        using var page = engine.Process(pix, mode);
        return page.GetText()?.Trim() ?? "";
    }

    private static PreparedImage PrepareImage(byte[] imageBytes)
    {
        try
        {
            using var bitmap = SKBitmap.Decode(imageBytes);
            if (bitmap is null)
                return new PreparedImage(imageBytes, false);

            SKBitmap? scaled = null;
            var source = bitmap;
            if (bitmap.Width < 900 || bitmap.Height < 220)
            {
                var scale = Math.Max(900f / Math.Max(bitmap.Width, 1), 220f / Math.Max(bitmap.Height, 1));
                scale = Math.Clamp(scale, 1.5f, 3f);
                scaled = bitmap.Resize(new SKImageInfo(
                    Math.Max(1, (int)Math.Round(bitmap.Width * scale)),
                    Math.Max(1, (int)Math.Round(bitmap.Height * scale))), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
                if (scaled is not null)
                    source = scaled;
            }

            if (scaled is null)
                return new PreparedImage(imageBytes, false);

            using (scaled)
            using (var image = SKImage.FromBitmap(source))
            using (var encoded = image.Encode(SKEncodedImageFormat.Png, 100))
                return new PreparedImage(encoded?.ToArray() ?? imageBytes, encoded is not null);
        }
        catch
        {
            return new PreparedImage(imageBytes, false);
        }
    }

    private readonly record struct PreparedImage(byte[] Bytes, bool Scaled);

    private static string? FindTessdata(string? contentRoot)
    {
        foreach (var root in new[] { contentRoot, AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrWhiteSpace(root))
                continue;
            var folder = Path.Combine(root, "tessdata");
            if (File.Exists(Path.Combine(folder, "eng.traineddata")))
                return folder;
        }

        return null;
    }
}
