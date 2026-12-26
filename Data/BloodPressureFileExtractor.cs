using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using ExcelDataReader;
using SkiaSharp;
using UglyToad.PdfPig;

namespace MedicalManager.Data;

public sealed class ExtractedBloodPressureFile
{
    public string Text { get; init; } = "";
    public string? FileName { get; init; }
    public string? ContentType { get; init; }
    public bool IsImage { get; init; }
    public IReadOnlyList<VisionImage> Images { get; init; } = [];
    public string? Error { get; init; }

    public static ExtractedBloodPressureFile Fail(string error) => new() { Error = error };
}

public sealed record VisionImage(byte[] Bytes, string ContentType);

public static class BloodPressureFileExtractor
{
    public static ExtractedBloodPressureFile Extract(
        byte[] bytes,
        string? fileName,
        string? contentType,
        string? contentRoot,
        bool sugarReadings = false)
    {
        if (bytes.Length == 0)
            return ExtractedBloodPressureFile.Fail("That file is empty.");

        var kind = DetectKind(bytes, fileName, contentType);
        try
        {
            return kind switch
            {
                FileKind.Image => FromImage(bytes, fileName, contentType, contentRoot, sugarReadings),
                FileKind.Pdf => FromPdf(bytes, fileName, contentRoot, sugarReadings),
                FileKind.Excel => FromExcel(bytes, fileName),
                FileKind.Docx => FromDocx(bytes, fileName),
                FileKind.Html => FromPlain(StripHtml(Decode(bytes)), fileName, "text/html"),
                FileKind.Rtf => FromPlain(StripRtf(Decode(bytes)), fileName, "application/rtf"),
                FileKind.Text => FromPlain(Decode(bytes), fileName, contentType ?? "text/plain"),
                _ => FromUnknown(bytes, fileName, contentType, contentRoot, sugarReadings)
            };
        }
        catch (Exception)
        {
            return ExtractedBloodPressureFile.Fail("That file could not be opened. Try another export, a screenshot, or paste the readings.");
        }
    }

    public static string DetectContentType(byte[] bytes, string? fileName, string? contentType)
    {
        var kind = DetectKind(bytes, fileName, contentType);
        if (!string.IsNullOrWhiteSpace(contentType) && contentType != "application/octet-stream")
            return contentType;
        return kind switch
        {
            FileKind.Image => GuessImageType(bytes, fileName),
            FileKind.Pdf => "application/pdf",
            FileKind.Excel => "application/vnd.ms-excel",
            FileKind.Docx => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            _ => contentType ?? "application/octet-stream"
        };
    }

    private static ExtractedBloodPressureFile FromImage(
        byte[] bytes,
        string? fileName,
        string? contentType,
        string? contentRoot,
        bool sugarReadings)
    {
        var type = GuessImageType(bytes, fileName, contentType);
        string ocr;
        if (sugarReadings)
        {
            ocr = SugarOcr.Read(bytes, contentRoot);
        }
        else if (DialysisReportReader.LooksLikeReport(bytes, fileName, null))
        {
            ocr = DialysisReportReader.TryRead(bytes, contentRoot) ?? BloodPressureOcr.Read(bytes, contentRoot);
        }
        else
        {
            ocr = BloodPressureOcr.Read(bytes, contentRoot);
            if (DialysisReportReader.LooksLikeReport(bytes, fileName, ocr))
            {
                var dialysis = DialysisReportReader.TryRead(bytes, contentRoot);
                if (!string.IsNullOrWhiteSpace(dialysis))
                    ocr = dialysis;
            }
        }

        return new ExtractedBloodPressureFile
        {
            Text = ocr,
            FileName = fileName ?? "screenshot.png",
            ContentType = type,
            IsImage = true,
            Images = [new VisionImage(bytes, type)]
        };
    }

    private static ExtractedBloodPressureFile FromPdf(byte[] bytes, string? fileName, string? contentRoot, bool sugarReadings)
    {
        var text = ReadPdfText(bytes);
        var images = new List<VisionImage>();
        if (!PdfTextAlreadyParsed(text, fileName, sugarReadings))
        {
            images.AddRange(RenderPdfPages(bytes));
            if (string.IsNullOrWhiteSpace(text) && images.Count > 0)
            {
                var ocr = ReadPdfPages(images, fileName, contentRoot, sugarReadings);
                if (!string.IsNullOrWhiteSpace(ocr))
                    text = ocr;
            }
        }

        return new ExtractedBloodPressureFile
        {
            Text = text,
            FileName = fileName ?? "readings.pdf",
            ContentType = "application/pdf",
            IsImage = images.Count > 0 && string.IsNullOrWhiteSpace(text),
            Images = images
        };
    }

    private static ExtractedBloodPressureFile FromExcel(byte[] bytes, string? fileName)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = ExcelReaderFactory.CreateReader(stream);
        var data = reader.AsDataSet();
        var text = new StringBuilder();
        foreach (System.Data.DataTable table in data.Tables)
        {
            foreach (System.Data.DataRow row in table.Rows)
            {
                var cells = row.ItemArray.Select(value => value?.ToString()?.Trim() ?? "");
                text.AppendLine(string.Join('\t', cells));
            }
        }

        return FromPlain(text.ToString(), fileName ?? "readings.xlsx", "application/vnd.ms-excel");
    }

    private static ExtractedBloodPressureFile FromDocx(byte[] bytes, string? fileName)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var entry = zip.GetEntry("word/document.xml");
        if (entry is null)
            return ExtractedBloodPressureFile.Fail("That Word file could not be read.");

        using var reader = new StreamReader(entry.Open());
        var xml = reader.ReadToEnd();
        var text = Regex.Replace(xml, "</w:p>", "\n");
        text = Regex.Replace(text, "<[^>]+>", " ");
        text = System.Net.WebUtility.HtmlDecode(text);
        return FromPlain(text, fileName ?? "readings.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document");
    }

    private static ExtractedBloodPressureFile FromUnknown(
        byte[] bytes,
        string? fileName,
        string? contentType,
        string? contentRoot,
        bool sugarReadings)
    {
        if (LooksLikePlainBytes(bytes))
            return FromPlain(Decode(bytes), fileName, contentType ?? "text/plain");

        if (LooksLikeImage(bytes))
            return FromImage(bytes, fileName, contentType, contentRoot, sugarReadings);

        return ExtractedBloodPressureFile.Fail(
            "The assistant can read PNG, JPG, PDF, Excel, Word, CSV, and other common files. Try one of those, or paste a screenshot.");
    }

    private static ExtractedBloodPressureFile FromPlain(string text, string? fileName, string contentType) =>
        new()
        {
            Text = text,
            FileName = fileName,
            ContentType = contentType
        };

    private static bool PdfTextAlreadyParsed(string text, string? fileName, bool sugarReadings) =>
        sugarReadings
            ? SugarFileParser.Analyze(text, fileName: fileName).Readings.Count > 0
            : BloodPressureFileParser.Analyze(text).Readings.Count > 0;

    private static string ReadPdfPages(IReadOnlyList<VisionImage> images, string? fileName, string? contentRoot, bool sugarReadings)
    {
        var pages = new string[images.Count];
        if (images.Count == 1)
        {
            pages[0] = ReadPdfPage(images[0], fileName, contentRoot, sugarReadings);
        }
        else
        {
            Parallel.For(0, images.Count, index =>
                pages[index] = ReadPdfPage(images[index], fileName, contentRoot, sugarReadings));
        }

        return string.Join('\n', pages);
    }

    private static string ReadPdfPage(VisionImage image, string? fileName, string? contentRoot, bool sugarReadings)
    {
        if (sugarReadings)
            return SugarOcr.Read(image.Bytes, contentRoot);

        if (DialysisReportReader.LooksLikeReport(image.Bytes, fileName, null))
            return DialysisReportReader.TryRead(image.Bytes, contentRoot) ?? BloodPressureOcr.Read(image.Bytes, contentRoot);

        var page = BloodPressureOcr.Read(image.Bytes, contentRoot);
        if (!DialysisReportReader.LooksLikeReport(image.Bytes, fileName, page))
            return page;
        return DialysisReportReader.TryRead(image.Bytes, contentRoot) ?? page;
    }

    private static string ReadPdfText(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var document = PdfDocument.Open(stream);
        var text = new StringBuilder();
        foreach (var page in document.GetPages())
            text.AppendLine(ReadPdfPageText(page));
        return text.ToString();
    }

    // page.Text drops line breaks, so table rows collapse and the readings parsers miss values that are on the page.
    // Rebuild lines from word positions and separate columns with tabs so the existing table parsers can read them.
    private static string ReadPdfPageText(UglyToad.PdfPig.Content.Page page)
    {
        List<UglyToad.PdfPig.Content.Word> words;
        try
        {
            words = page.GetWords().ToList();
        }
        catch
        {
            return page.Text;
        }

        if (words.Count == 0)
            return page.Text;

        var ordered = words
            .Select(word => (word.Text, X: word.BoundingBox.Left, Y: word.BoundingBox.Bottom, H: word.BoundingBox.Height))
            .OrderByDescending(word => word.Y)
            .ThenBy(word => word.X)
            .ToList();

        var lines = new List<List<(string Text, double X, double Y, double H)>>();
        foreach (var word in ordered)
        {
            var line = lines.Count == 0 ? null : lines[^1];
            if (line is null || Math.Abs(line[0].Y - word.Y) > Math.Max(2, line[0].H * 0.6))
                lines.Add([word]);
            else
                line.Add(word);
        }

        var text = new StringBuilder();
        foreach (var line in lines)
            text.AppendLine(string.Join('\t', line.OrderBy(word => word.X).Select(word => word.Text)));
        return text.ToString();
    }

    private static List<VisionImage> RenderPdfPages(byte[] bytes)
    {
        var images = new List<VisionImage>();
        try
        {
            var page = 0;
            foreach (var bitmap in PDFtoImage.Conversion.ToImages(bytes))
            {
                using (bitmap)
                {
                    using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 90);
                    images.Add(new VisionImage(encoded.ToArray(), "image/png"));
                }

                page++;
                if (page >= 12)
                    break;
            }
        }
        catch
        {
            // Rendering is only needed for scanned PDFs. Text extraction still runs.
        }

        return images;
    }

    private static FileKind DetectKind(byte[] bytes, string? fileName, string? contentType)
    {
        var name = fileName ?? "";
        var type = contentType ?? "";

        if (LooksLikeImage(bytes) || type.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ||
            HasExtension(name, ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".tif", ".tiff"))
            return FileKind.Image;
        if (StartsWith(bytes, "%PDF"u8) || type.Contains("pdf", StringComparison.OrdinalIgnoreCase) || HasExtension(name, ".pdf"))
            return FileKind.Pdf;
        if (HasExtension(name, ".xlsx", ".xlsm", ".xls") ||
            type.Contains("spreadsheet", StringComparison.OrdinalIgnoreCase) ||
            type.Contains("excel", StringComparison.OrdinalIgnoreCase) ||
            IsOle(bytes) && HasExtension(name, ".xls"))
            return FileKind.Excel;
        if (IsZip(bytes) && (HasExtension(name, ".xlsx", ".xlsm") || ZipContains(bytes, "xl/workbook.xml")))
            return FileKind.Excel;
        if (HasExtension(name, ".docx") || ZipContains(bytes, "word/document.xml"))
            return FileKind.Docx;
        if (HasExtension(name, ".html", ".htm") || type.Contains("html", StringComparison.OrdinalIgnoreCase))
            return FileKind.Html;
        if (HasExtension(name, ".rtf") || StartsWith(bytes, "{\\rtf"u8))
            return FileKind.Rtf;
        if (LooksLikePlainBytes(bytes) || type.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
            HasExtension(name, ".csv", ".tsv", ".txt", ".json", ".xml", ".log", ".md"))
            return FileKind.Text;
        return FileKind.Unknown;
    }

    private static bool ZipContains(byte[] bytes, string entryName)
    {
        if (!IsZip(bytes))
            return false;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            return zip.GetEntry(entryName) is not null;
        }
        catch
        {
            return false;
        }
    }

    private static string GuessImageType(byte[] bytes, string? fileName, string? contentType = null)
    {
        if (!string.IsNullOrWhiteSpace(contentType) && contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            return contentType;
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50) return "image/png";
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8) return "image/jpeg";
        if (bytes.Length >= 6 && bytes[0] == (byte)'G' && bytes[1] == (byte)'I') return "image/gif";
        if (HasExtension(fileName, ".webp")) return "image/webp";
        if (HasExtension(fileName, ".bmp")) return "image/bmp";
        return "image/png";
    }

    private static bool LooksLikeImage(byte[] bytes) =>
        bytes.Length >= 8 && (
            bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 ||
            bytes[0] == 0xFF && bytes[1] == 0xD8 ||
            bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' ||
            bytes[0] == (byte)'B' && bytes[1] == (byte)'M' ||
            bytes.Length >= 12 && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F' &&
            bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P');

    private static string StripHtml(string html)
    {
        var text = Regex.Replace(html, "<script[\\s\\S]*?</script>", " ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, "<style[\\s\\S]*?</style>", " ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, "<[^>]+>", " ");
        return System.Net.WebUtility.HtmlDecode(text);
    }

    private static string StripRtf(string rtf)
    {
        var text = Regex.Replace(rtf, @"\\'[0-9a-fA-F]{2}", " ");
        text = Regex.Replace(text, @"\\[a-zA-Z]+-?\d* ?", " ");
        return text.Replace("{", " ").Replace("}", " ");
    }

    private static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes);
        return Encoding.UTF8.GetString(bytes);
    }

    private static bool LooksLikePlainBytes(byte[] bytes)
    {
        var sample = bytes.Take(200).ToArray();
        return sample.Length > 0 && sample.Count(b => b is 9 or 10 or 13 || b >= 32) > sample.Length * 0.85;
    }

    private static bool IsZip(byte[] bytes) =>
        bytes.Length >= 4 && bytes[0] == (byte)'P' && bytes[1] == (byte)'K';

    private static bool IsOle(byte[] bytes) =>
        bytes.Length >= 8 && bytes[0] == 0xD0 && bytes[1] == 0xCF && bytes[2] == 0x11 && bytes[3] == 0xE0;

    private static bool StartsWith(byte[] bytes, ReadOnlySpan<byte> prefix) =>
        bytes.Length >= prefix.Length && bytes.AsSpan(0, prefix.Length).SequenceEqual(prefix);

    private static bool HasExtension(string? fileName, params string[] extensions) =>
        !string.IsNullOrWhiteSpace(fileName) &&
        extensions.Any(ext => fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

    private enum FileKind { Unknown, Text, Image, Pdf, Excel, Docx, Html, Rtf }
}
