using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SkiaSharp;
using Tesseract;

namespace MedicalManager.Data;

public static class DialysisReportReader
{
    private static readonly Regex PairRegex = new(
        @"(?<sys>\d{2,3})\s*/\s*(?<dia>\d{2,3})(?:\s*/\s*(?<pulse>\d{2,3}))?",
        RegexOptions.Compiled);

    private static readonly Regex TreatmentRegex = new(
        @"Treatment\s*Date\s*[:\-]?\s*(?<date>\d{1,2}/\d{1,2}/\d{2,4})(?:\s+(?<start>\d{1,2}:\d{2})\s*[-–]\s*(?<end>\d{1,2}:\d{2}))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool LooksLikeReport(byte[] imageBytes, string? fileName, string? ocrText)
    {
        if (!string.IsNullOrWhiteSpace(fileName) &&
            fileName.Contains("dialysis", StringComparison.OrdinalIgnoreCase))
            return true;

        return !string.IsNullOrWhiteSpace(ocrText) &&
            (ocrText.Contains("Treatment Date", StringComparison.OrdinalIgnoreCase) ||
             ocrText.Contains("Intradialytic", StringComparison.OrdinalIgnoreCase) ||
             ocrText.Contains("DaVita", StringComparison.OrdinalIgnoreCase));
    }

    public static string? TryRead(byte[] imageBytes, string? contentRoot)
    {
        if (imageBytes.Length == 0)
            return null;

        var tessdata = BloodPressureOcr.FindTessdata(contentRoot);
        if (tessdata is null)
            return null;

        try
        {
            using var original = SKBitmap.Decode(imageBytes);
            if (original is null)
                return null;

            using var engine = new TesseractEngine(tessdata, "eng", EngineMode.Default);
            engine.SetVariable("user_defined_dpi", "300");

            using var primary = original.Height < 2000 ? ScaleBy(original, 3f) : original.Copy();
            var primaryText = Ocr(engine, primary, PageSegMode.Auto, null);
            if (!IsVitalsReport(primaryText))
                return null;

            using var mid = original.Height < 2000 ? ScaleBy(original, 2.5f) : ScaleBy(original, 2920f / original.Height);
            using var low = original.Height < 2000 ? ScaleBy(original, 2f) : ScaleBy(original, 2336f / original.Height);
            using var gray = ToGray(primary);
            var texts = new[]
            {
                primaryText,
                Ocr(engine, mid, PageSegMode.Auto, null),
                Ocr(engine, low, PageSegMode.Auto, null),
                Ocr(engine, gray, PageSegMode.Auto, null)
            };

            var session = ReadSession(texts);
            if (session.Date is null)
                return null;

            var words = ReadWords(engine, primary);
            var rows = FindRows(words, primary.Width);
            if (rows.Count == 0)
                return null;

            var submitted = words.Where(word => word.Text.StartsWith("Sub", StringComparison.OrdinalIgnoreCase)).ToList();
            var timeLeft = submitted.Count > 0 ? Math.Max(0, submitted.Min(word => word.X) - 120) : (int)(primary.Width * 0.02);
            var timeRight = submitted.Count > 0 ? submitted.Min(word => word.X) - 8 : (int)(primary.Width * 0.08);
            if (timeRight - timeLeft < 20)
                return null;

            var resolved = new List<ResolvedRow>();
            foreach (var row in rows)
            {
                var y = Math.Max(0, row.Y - 8);
                var height = Math.Min(primary.Height - y, row.H + 18);
                using var crop = Crop(primary, timeLeft, y, timeRight - timeLeft, height);
                using var enlarged = crop.Resize(
                    new SKImageInfo(Math.Max(1, crop.Width * 3), Math.Max(1, crop.Height * 3)),
                    new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None)) ?? crop.Copy();
                var cropText = Ocr(engine, enlarged, PageSegMode.SingleLine, "0123456789:");
                var candidates = new List<string>();
                foreach (var text in texts)
                {
                    var time = TimeNear(text, row.Systolic, row.Diastolic, session);
                    if (time is not null)
                        candidates.Add(time);
                }

                var cropTime = NormalizeTime(cropText, session);
                if (cropTime is not null)
                    candidates.Add(cropTime);

                resolved.Add(new ResolvedRow(
                    row.Systolic,
                    row.Diastolic,
                    ChoosePulse(engine, texts, row, session, original, primary, words),
                    candidates,
                    Segment(enlarged),
                    CommentNear(primaryText, row.Systolic, row.Diastolic)));
            }

            var accepted = new string?[resolved.Count];
            var majority = new string?[resolved.Count];
            for (var i = 0; i < resolved.Count; i++)
            {
                var winner = resolved[i].Candidates
                    .GroupBy(value => value)
                    .OrderByDescending(group => group.Count())
                    .FirstOrDefault();
                if (winner is not null && winner.Count() >= 2)
                    majority[i] = winner.Key;
            }

            var changed = true;
            while (changed)
            {
                changed = false;
                for (var i = 0; i < resolved.Count; i++)
                {
                    if (majority[i] is string time && !FitsMajority(time, majority, i, session))
                    {
                        majority[i] = null;
                        changed = true;
                    }
                }
            }

            for (var i = 0; i < resolved.Count; i++)
                accepted[i] = majority[i];

            FillFromGlyphs(resolved, accepted, session);
            FillFromGlyphs(resolved, accepted, session);

            if (accepted.Any(value => value is null))
                return null;

            var output = new StringBuilder();
            output.Append("Treatment Date: ");
            output.Append(session.Date.Value.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture));
            if (session.Start is TimeSpan start && session.End is TimeSpan end)
            {
                output.Append(' ');
                output.Append(start.ToString(@"hh\:mm", CultureInfo.InvariantCulture));
                output.Append('-');
                output.Append(end.ToString(@"hh\:mm", CultureInfo.InvariantCulture));
            }

            output.AppendLine();
            for (var i = 0; i < resolved.Count; i++)
            {
                output.Append(accepted[i]);
                output.Append(" Submitted ");
                output.Append(resolved[i].Systolic);
                output.Append('/');
                output.Append(resolved[i].Diastolic);
                if (resolved[i].Pulse is int pulse)
                {
                    output.Append(' ');
                    output.Append(pulse);
                }

                output.AppendLine();
                if (!string.IsNullOrWhiteSpace(resolved[i].Comment))
                {
                    output.Append("Comments (Manual Entry): ");
                    output.AppendLine(resolved[i].Comment);
                }
            }

            return output.ToString();
        }
        catch
        {
            return null;
        }
    }

    private static bool IsVitalsReport(string text) =>
        TreatmentRegex.IsMatch(text) &&
        PairRegex.Matches(text).Count >= 2 &&
        text.Contains("Submitted", StringComparison.OrdinalIgnoreCase);

    private static Session ReadSession(IEnumerable<string> texts)
    {
        foreach (var text in texts)
        {
            var match = TreatmentRegex.Match(text);
            if (!match.Success || !DateTime.TryParse(match.Groups["date"].Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                continue;

            TimeSpan? start = TimeSpan.TryParse(match.Groups["start"].Value, CultureInfo.InvariantCulture, out var startTime) ? startTime : null;
            TimeSpan? end = TimeSpan.TryParse(match.Groups["end"].Value, CultureInfo.InvariantCulture, out var endTime) ? endTime : null;
            return new Session(date.Date, start, end);
        }

        return new Session(null, null, null);
    }

    private static int? ChoosePulse(
        TesseractEngine engine,
        IReadOnlyList<string> texts,
        VitalsRow row,
        Session session,
        SKBitmap original,
        SKBitmap primary,
        List<WordBox> words)
    {
        var cropped = ReadPulseCrop(engine, primary, words, row);
        if (cropped is not null)
            return cropped;

        var votes = texts.Select(text => PulseNear(text, row.Systolic, row.Diastolic)).Where(pulse => pulse is not null).Select(pulse => pulse!.Value).ToList();
        var ranked = votes.GroupBy(value => value).OrderByDescending(group => group.Count()).ToList();
        if (ranked.Count == 1 || (ranked.Count > 1 && ranked[0].Count() > ranked[1].Count()))
            return ranked[0].Key;

        if (ranked.Count > 1 && ranked[0].Count() == ranked[1].Count())
        {
            using var tieImage = original.Height < 2000 ? ScaleBy(original, 2.5f) : ScaleBy(original, 2920f / original.Height);
            using var gray = ToGray(tieImage);
            var tieText = Ocr(engine, gray, PageSegMode.Auto, null);
            var tiePulse = PulseNear(tieText, row.Systolic, row.Diastolic);
            if (tiePulse is int chosen && ranked.Any(group => group.Key == chosen))
                return chosen;
        }

        return null;
    }

    private static int? ReadPulseCrop(TesseractEngine engine, SKBitmap primary, List<WordBox> words, VitalsRow row)
    {
        var header = words.FirstOrDefault(word =>
            word.Text.Equals("HR", StringComparison.OrdinalIgnoreCase) ||
            word.Text.StartsWith("HR", StringComparison.OrdinalIgnoreCase));
        var left = header is not null ? Math.Max(0, header.X - 8) : Math.Max(0, row.X + row.W + 2);
        var width = header is not null ? Math.Max(header.W + 20, 36) : Math.Max(row.W / 2, 28);
        if (left + width > primary.Width)
            width = primary.Width - left;
        if (width < 12)
            return null;

        var y = Math.Max(0, row.Y - 4);
        var height = Math.Min(primary.Height - y, row.H + 12);
        using var crop = Crop(primary, left, y, width, height);
        using var enlarged = crop.Resize(
            new SKImageInfo(Math.Max(1, crop.Width * 3), Math.Max(1, crop.Height * 3)),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None)) ?? crop.Copy();
        var text = Ocr(engine, enlarged, PageSegMode.SingleLine, "0123456789");
        var match = Regex.Match(text, @"\d{2,3}");
        if (!match.Success || !int.TryParse(match.Value, out var pulse))
            return null;
        return pulse is >= 30 and <= 220 ? pulse : null;
    }

    private static int? PulseNear(string text, int systolic, int diastolic)
    {
        var match = Regex.Match(text, $@"{systolic}\s*/\s*{diastolic}\D{{0,6}}(?<pulse>\d{{2,3}})");
        if (!match.Success || !int.TryParse(match.Groups["pulse"].Value, out var pulse))
            return null;
        return pulse is >= 30 and <= 220 ? pulse : null;
    }

    private static string? CommentNear(string text, int systolic, int diastolic)
    {
        var match = Regex.Match(text, $@"{systolic}\s*/\s*{diastolic}");
        if (!match.Success)
            return null;

        var slice = text[match.Index..];
        var next = PairRegex.Match(slice, Math.Min(12, slice.Length));
        if (next.Success)
            slice = slice[..next.Index];
        var nextTime = Regex.Match(slice, @"\b(?:\d{1,2}:\d{2}|\d{3,4})\s+Submitted\b", RegexOptions.IgnoreCase);
        if (nextTime.Success)
            slice = slice[..nextTime.Index];
        var footer = Regex.Match(slice, @"treatment\s+start|dynamic\s+venous|disclaimer|eclaim|printing information|generated", RegexOptions.IgnoreCase);
        if (footer.Success)
            slice = slice[..footer.Index];
        if (slice.Length > 500)
            slice = slice[..500];

        var comment = Regex.Match(slice, @"Manual Entry\)?\s*:\s*(?<note>[\s\S]+)", RegexOptions.IgnoreCase);
        if (!comment.Success)
            return null;

        var note = Regex.Replace(comment.Groups["note"].Value, @"\s+", " ").Trim();
        note = Regex.Replace(note, @"[|]+", " ");
        note = Regex.Replace(note, @"\s+", " ").Trim();
        note = Regex.Replace(note, @"\b(?:Submitted|Treatment Date|Generated|Disclaimer)\b.*$", "", RegexOptions.IgnoreCase).Trim(' ', '.', ';', '|');
        if (note.Length < 24 || !Regex.IsMatch(note, @"awake|alert|tolerat|complaint|visible|started|treatment", RegexOptions.IgnoreCase))
            return null;
        if (Regex.IsMatch(note, @"disclaimer|printing|cwow|davita potc|\b\d{3,4}\b", RegexOptions.IgnoreCase))
            return null;
        return note.Length <= 240 ? note : note[..240];
    }

    private static List<VitalsRow> FindRows(List<WordBox> words, int width)
    {
        var rows = new List<VitalsRow>();
        foreach (var word in words)
        {
            var match = PairRegex.Match(word.Text);
            if (!match.Success)
                continue;
            var systolic = int.Parse(match.Groups["sys"].Value, CultureInfo.InvariantCulture);
            var diastolic = int.Parse(match.Groups["dia"].Value, CultureInfo.InvariantCulture);
            if (systolic is < 50 or > 300 || diastolic is < 30 or > 200 || systolic <= diastolic || word.X < width * 0.15)
                continue;
            rows.Add(new VitalsRow(systolic, diastolic, word.X, word.Y, word.W, word.H));
        }

        return rows
            .GroupBy(row => row.Y / 14)
            .Select(group => group.First())
            .OrderBy(row => row.Y)
            .ToList();
    }

    private static string? TimeNear(string text, int systolic, int diastolic, Session session)
    {
        foreach (var line in text.Replace("\r", "").Split('\n'))
        {
            var pair = Regex.Match(line, $@"{systolic}\s*/\s*{diastolic}");
            if (!pair.Success)
                continue;
            return NormalizeTime(line[..pair.Index], session) ?? NormalizeTime(line, session);
        }

        return null;
    }

    private static string? NormalizeTime(string text, Session session)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var colon = Regex.Match(text, @"(?<!\d)(?<h>[01]?\d|2[0-9])[:.](?<m>[0-5]\d)(?!\d)");
        if (colon.Success)
        {
            var hour = int.Parse(colon.Groups["h"].Value, CultureInfo.InvariantCulture);
            var minute = int.Parse(colon.Groups["m"].Value, CultureInfo.InvariantCulture);
            if (hour >= 24)
                hour -= 10;
            if (hour is >= 0 and <= 23 && Inside(new TimeSpan(hour, minute, 0), session))
                return $"{hour:00}:{minute:00}";
        }

        foreach (Match compact in Regex.Matches(text, @"(?<!\d)(?<h>[01]\d|2[0-3])(?<m>[0-5]\d)(?!\d)"))
        {
            var hour = int.Parse(compact.Groups["h"].Value, CultureInfo.InvariantCulture);
            var minute = int.Parse(compact.Groups["m"].Value, CultureInfo.InvariantCulture);
            if (Inside(new TimeSpan(hour, minute, 0), session))
                return $"{hour:00}:{minute:00}";
        }

        return null;
    }

    private static void FillFromGlyphs(List<ResolvedRow> rows, string?[] accepted, Session session)
    {
        var templates = BuildTemplates(rows, accepted);
        for (var i = 0; i < rows.Count; i++)
        {
            if (accepted[i] is not null)
                continue;
            var glyph = Classify(rows[i].Glyphs, templates);
            if (glyph is null || !Fits(glyph, accepted, i, session))
                continue;
            var agrees = rows[i].Candidates.Contains(glyph);
            var bracketed = accepted.Take(i).Any(value => value is not null)
                && accepted.Skip(i + 1).Any(value => value is not null);
            if (agrees || bracketed || rows[i].Candidates.Count == 0)
                accepted[i] = glyph;
        }
    }

    private static bool FitsMajority(string time, string?[] majority, int index, Session session)
    {
        if (!TryClock(time, out var clock) || !Inside(clock, session))
            return false;

        for (var i = 0; i < index; i++)
        {
            if (majority[i] is string previous && TryClock(previous, out var earlier) && clock >= earlier)
                return false;
        }

        for (var i = index + 1; i < majority.Length; i++)
        {
            if (majority[i] is string next && TryClock(next, out var later) && clock < later)
                return false;
        }

        return true;
    }

    private static bool Fits(string time, string?[] accepted, int index, Session session)
    {
        if (!TryClock(time, out var clock) || !Inside(clock, session))
            return false;
        if (accepted.Any(value => value == time))
            return false;

        for (var i = index - 1; i >= 0; i--)
        {
            if (accepted[i] is string previous && TryClock(previous, out var earlier) && clock >= earlier)
                return false;
            if (accepted[i] is not null)
                break;
        }

        for (var i = index + 1; i < accepted.Length; i++)
        {
            if (accepted[i] is string next && TryClock(next, out var later) && clock <= later)
                return false;
            if (accepted[i] is not null)
                break;
        }

        return true;
    }

    private static bool Inside(TimeSpan clock, Session session)
    {
        if (session.Start is TimeSpan start && session.End is TimeSpan end)
            return clock >= start.Add(TimeSpan.FromMinutes(-2)) && clock <= end.Add(TimeSpan.FromMinutes(2));
        return true;
    }

    private static bool TryClock(string text, out TimeSpan clock)
    {
        clock = default;
        var parts = text.Split(':');
        return parts.Length == 2
            && int.TryParse(parts[0], out var hour)
            && int.TryParse(parts[1], out var minute)
            && hour is >= 0 and <= 23
            && minute is >= 0 and <= 59
            && (clock = new TimeSpan(hour, minute, 0)) >= TimeSpan.Zero;
    }

    private static Dictionary<char, List<float[]>> BuildTemplates(List<ResolvedRow> rows, string?[] accepted)
    {
        var templates = new Dictionary<char, List<float[]>>();
        for (var i = 0; i < rows.Count; i++)
        {
            if (accepted[i] is null || rows[i].Glyphs.Count != 4)
                continue;
            var digits = accepted[i]!.Replace(":", "");
            for (var d = 0; d < 4; d++)
            {
                if (!templates.TryGetValue(digits[d], out var samples))
                    templates[digits[d]] = samples = [];
                samples.Add(rows[i].Glyphs[d]);
            }
        }

        return templates;
    }

    private static List<float[]> Segment(SKBitmap source)
    {
        var bits = Binarize(source, 175);
        var height = bits.GetLength(0);
        var width = bits.GetLength(1);
        var ink = new int[width];
        for (var x = 0; x < width; x++)
        for (var y = 0; y < height; y++)
            if (bits[y, x])
                ink[x]++;

        var raw = new List<(int X, int W, int H)>();
        var start = 0;
        while (start < width)
        {
            while (start < width && ink[start] <= 2)
                start++;
            if (start >= width)
                break;
            var end = start;
            while (end < width && ink[end] > 2)
                end++;
            var top = height;
            var bottom = 0;
            for (var y = 0; y < height; y++)
            for (var x = start; x < end; x++)
                if (bits[y, x])
                {
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }

            if (end - start >= 4 && bottom >= top)
                raw.Add((start, end - start, bottom - top + 1));
            start = end;
        }

        if (raw.Count == 0)
            return [];

        var medianHeight = raw.Select(part => part.H).OrderBy(value => value).ElementAt(raw.Count / 2);
        var medianWidth = raw.Select(part => part.W).OrderBy(value => value).ElementAt(raw.Count / 2);
        var digits = raw.Where(part => part.H >= medianHeight * 0.6 && part.W >= Math.Max(8, medianWidth * 0.45)).ToList();
        if (digits.Count == 5)
        {
            var narrowIndex = digits.Select((part, index) => (part, index)).OrderBy(item => item.part.W).First().index;
            var medianDigitWidth = digits.Select(part => part.W).OrderBy(value => value).ElementAt(2);
            if (digits[narrowIndex].W <= medianDigitWidth * 0.7)
                digits.RemoveAt(narrowIndex);
        }

        if (digits.Count == 3)
        {
            var wideIndex = digits.Select((part, index) => (part, index)).OrderByDescending(item => item.part.W).First().index;
            var wide = digits[wideIndex];
            var typical = digits.Where((_, index) => index != wideIndex).Average(part => part.W);
            if (wide.W >= typical * 1.35)
            {
                var split = wide.X + wide.W / 2;
                digits.RemoveAt(wideIndex);
                digits.Insert(wideIndex, (wide.X, Math.Max(1, split - wide.X), wide.H));
                digits.Insert(wideIndex + 1, (split, Math.Max(1, wide.X + wide.W - split), wide.H));
            }
        }

        return digits.Select(part => Normalize(bits, part.X, part.W)).ToList();
    }

    private static string? Classify(List<float[]> digits, Dictionary<char, List<float[]>> templates)
    {
        if (digits.Count != 4 || templates.Count < 4)
            return null;

        var chars = new char[4];
        var rejected = false;
        for (var i = 0; i < 4; i++)
        {
            var ranked = templates
                .Select(pair => (Digit: pair.Key, Dist: pair.Value.Min(sample => Distance(digits[i], sample))))
                .OrderBy(pair => pair.Dist)
                .ToList();
            chars[i] = ranked[0].Digit;
            if (ranked[0].Dist > 0.42 || (ranked.Count > 1 && ranked[1].Dist - ranked[0].Dist < 0.025))
                rejected = true;
        }

        if (rejected)
            return null;

        if (!int.TryParse(new string(chars)[..2], out var hour) || !int.TryParse(new string(chars)[2..], out var minute))
            return null;
        if (hour is < 0 or > 23 || minute is < 0 or > 59)
            return null;
        return $"{hour:00}:{minute:00}";
    }

    private static bool[,] Binarize(SKBitmap source, int threshold)
    {
        var bits = new bool[source.Height, source.Width];
        for (var y = 0; y < source.Height; y++)
        for (var x = 0; x < source.Width; x++)
        {
            var color = source.GetPixel(x, y);
            bits[y, x] = (int)(0.299 * color.Red + 0.587 * color.Green + 0.114 * color.Blue) < threshold;
        }

        return bits;
    }

    private static float[] Normalize(bool[,] bits, int x0, int width)
    {
        var height = bits.GetLength(0);
        var top = height;
        var bottom = 0;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
            if (bits[y, x0 + x])
            {
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }

        var pixels = new float[16 * 24];
        if (bottom < top)
            return pixels;

        var sourceHeight = bottom - top + 1;
        for (var y = 0; y < 24; y++)
        for (var x = 0; x < 16; x++)
        {
            var sourceX = Math.Min(width - 1, x * width / 16);
            var sourceY = top + Math.Min(sourceHeight - 1, y * sourceHeight / 24);
            pixels[y * 16 + x] = bits[sourceY, x0 + sourceX] ? 1f : 0f;
        }

        return pixels;
    }

    private static double Distance(float[] left, float[] right)
    {
        double sum = 0;
        for (var i = 0; i < left.Length; i++)
        {
            var delta = left[i] - right[i];
            sum += delta * delta;
        }

        return Math.Sqrt(sum / left.Length);
    }

    private static List<WordBox> ReadWords(TesseractEngine engine, SKBitmap image)
    {
        engine.SetVariable("tessedit_char_whitelist", "");
        using var pix = Pix.LoadFromMemory(Encode(image));
        using var page = engine.Process(pix, PageSegMode.Auto);
        using var iterator = page.GetIterator();
        iterator.Begin();
        var words = new List<WordBox>();
        do
        {
            if (!iterator.TryGetBoundingBox(PageIteratorLevel.Word, out var box))
                continue;
            var text = iterator.GetText(PageIteratorLevel.Word)?.Trim() ?? "";
            if (text.Length > 0)
                words.Add(new WordBox(text, box.X1, box.Y1, box.X2 - box.X1, box.Y2 - box.Y1));
        } while (iterator.Next(PageIteratorLevel.Word));
        return words;
    }

    private static string Ocr(TesseractEngine engine, SKBitmap image, PageSegMode mode, string? whitelist)
    {
        engine.SetVariable("tessedit_char_whitelist", whitelist ?? "");
        using var pix = Pix.LoadFromMemory(Encode(image));
        using var page = engine.Process(pix, mode);
        return page.GetText()?.Trim() ?? "";
    }

    private static SKBitmap ScaleBy(SKBitmap source, float scale)
    {
        if (Math.Abs(scale - 1f) < 0.02f)
            return source.Copy();
        return source.Resize(
            new SKImageInfo(
                Math.Max(1, (int)Math.Round(source.Width * scale)),
                Math.Max(1, (int)Math.Round(source.Height * scale))),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None)) ?? source.Copy();
    }

    private static SKBitmap ToGray(SKBitmap source)
    {
        var gray = new SKBitmap(source.Width, source.Height, SKColorType.Gray8, SKAlphaType.Opaque);
        for (var y = 0; y < source.Height; y++)
        for (var x = 0; x < source.Width; x++)
        {
            var color = source.GetPixel(x, y);
            var value = (byte)Math.Clamp((int)(0.299 * color.Red + 0.587 * color.Green + 0.114 * color.Blue), 0, 255);
            gray.SetPixel(x, y, new SKColor(value, value, value));
        }

        return gray;
    }

    private static SKBitmap Crop(SKBitmap source, int x, int y, int width, int height)
    {
        x = Math.Clamp(x, 0, source.Width - 1);
        y = Math.Clamp(y, 0, source.Height - 1);
        width = Math.Max(1, Math.Min(width, source.Width - x));
        height = Math.Max(1, Math.Min(height, source.Height - y));
        var crop = new SKBitmap(width, height);
        using var canvas = new SKCanvas(crop);
        canvas.DrawBitmap(
            source,
            new SKRect(x, y, x + width, y + height),
            new SKRect(0, 0, width, height),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        return crop;
    }

    private static byte[] Encode(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private sealed record WordBox(string Text, int X, int Y, int W, int H);
    private sealed record VitalsRow(int Systolic, int Diastolic, int X, int Y, int W, int H);
    private sealed record ResolvedRow(int Systolic, int Diastolic, int? Pulse, List<string> Candidates, List<float[]> Glyphs, string? Comment);
    private sealed record Session(DateTime? Date, TimeSpan? Start, TimeSpan? End);
}
