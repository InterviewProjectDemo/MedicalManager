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
            var (primaryText, words) = OcrPage(engine, primary);
            if (!IsVitalsReport(primaryText))
                return null;

            var texts = new List<string> { primaryText };
            var session = ReadSession(texts);
            if (session.Date is null)
                return null;

            var submitted = words.Where(word => word.Text.StartsWith("Sub", StringComparison.OrdinalIgnoreCase)).ToList();
            var timeLeft = submitted.Count > 0 ? Math.Max(0, submitted.Min(word => word.X) - 120) : (int)(primary.Width * 0.02);
            var timeRight = submitted.Count > 0 ? submitted.Min(word => word.X) - 8 : (int)(primary.Width * 0.08);
            if (timeRight - timeLeft < 20)
                return null;

            var rows = FindRows(words, primary.Width);
            rows = RecoverMissingRows(engine, primary, words, rows, timeLeft, timeRight, session);
            rows = ConfirmPairs(engine, primary, words, rows);
            if (rows.Count == 0)
                return null;

            var resolved = new List<ResolvedRow>();
            foreach (var row in rows)
            {
                var timeWord = words
                    .Where(word => OverlapsRow(word, row) && word.X + word.W <= timeRight + 16 && word.X >= timeLeft - 8)
                    .OrderBy(word => word.X)
                    .FirstOrDefault();
                var y = Math.Max(0, (timeWord?.Y ?? row.Y) - 6);
                var height = Math.Min(primary.Height - y, (timeWord?.H ?? row.H) + 14);
                var cropLeft = timeWord is not null ? Math.Max(0, timeWord.X - 6) : timeLeft;
                var cropRight = timeWord is not null ? Math.Min(primary.Width, timeWord.X + timeWord.W + 8) : timeRight;
                using var crop = Crop(primary, cropLeft, y, Math.Max(12, cropRight - cropLeft), height);
                using var enlarged = crop.Resize(
                    new SKImageInfo(Math.Max(1, crop.Width * 3), Math.Max(1, crop.Height * 3)),
                    new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None)) ?? crop.Copy();
                var cropText = Ocr(engine, enlarged, PageSegMode.SingleLine, "0123456789:");
                var lastLooksLikeSix = LastDigitLooksLikeSix(enlarged);
                var candidates = new List<string>();
                var wordTime = TimeFromWords(words, row, timeRight, session);
                if (wordTime is not null)
                    candidates.Add(wordTime);

                var nearby = TimeNear(primaryText, row.Systolic, row.Diastolic, session);
                if (nearby is not null)
                    candidates.Add(nearby);

                var cropTime = NormalizeTime(cropText, session);
                if (cropTime is null)
                {
                    using var wide = Crop(primary, timeLeft, Math.Max(0, row.Y - 8), Math.Max(12, timeRight - timeLeft), Math.Min(primary.Height - Math.Max(0, row.Y - 8), row.H + 18));
                    using var wideEnlarged = wide.Resize(
                        new SKImageInfo(Math.Max(1, wide.Width * 3), Math.Max(1, wide.Height * 3)),
                        new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None)) ?? wide.Copy();
                    cropTime = NormalizeTime(Ocr(engine, wideEnlarged, PageSegMode.SingleLine, "0123456789:"), session);
                    lastLooksLikeSix = lastLooksLikeSix || LastDigitLooksLikeSix(wideEnlarged);
                }
                if (cropTime is not null)
                    candidates.Add(cropTime);

                var nextTop = rows.SkipWhile(item => item != row).Skip(1).FirstOrDefault()?.Y;
                var submittedBy = SubmittedFromWords(words, row, timeRight, nextTop)
                    ?? ReadSubmittedCrop(engine, primary, row, timeRight, nextTop);
                var commentBottom = CommentBottom(words, rows, row);
                var wordComment = CleanComment(CommentFromWords(words, row, nextTop, commentBottom));
                var comment = wordComment ?? CleanComment(CommentNear(primaryText, row.Systolic, row.Diastolic));
                if (comment is null)
                    comment = CleanComment(ReadCommentCrop(engine, primary, row, commentBottom));
                resolved.Add(new ResolvedRow(
                    row.Systolic,
                    row.Diastolic,
                    ChoosePulse(engine, texts, row, session, original, primary, words),
                    candidates,
                    Segment(enlarged),
                    comment,
                    submittedBy,
                    cropTime,
                    lastLooksLikeSix));
            }

            ReconcileSubmitted(words, rows, resolved, timeRight);
            RefreshSubmittedFromCrops(engine, primary, rows, resolved, timeRight);

            var accepted = ResolveTimes(resolved, session);
            if (accepted.Any(value => value is null))
            {
                AddFallbackTexts(engine, original, primary, texts);
                session = ReadSession(texts);
                if (session.Date is null)
                    return null;

                for (var i = 0; i < resolved.Count; i++)
                {
                    foreach (var text in texts.Skip(1))
                    {
                        var time = TimeNear(text, resolved[i].Systolic, resolved[i].Diastolic, session);
                        if (time is not null)
                            resolved[i].Candidates.Add(time);
                    }

                    if (resolved[i].Pulse is null)
                    {
                        resolved[i] = resolved[i] with
                        {
                            Pulse = ChoosePulse(engine, texts, rows[i], session, original, primary, words)
                        };
                    }

                    if (string.IsNullOrWhiteSpace(resolved[i].Comment))
                    {
                        resolved[i] = resolved[i] with
                        {
                            Comment = texts.Select(text => CleanComment(CommentNear(text, resolved[i].Systolic, resolved[i].Diastolic)))
                                .FirstOrDefault(comment => !string.IsNullOrWhiteSpace(comment))
                        };
                    }
                }

                accepted = ResolveTimes(resolved, session);
            }

            CorrectTimesFromGlyphs(resolved, accepted, session);
            CorrectFourMisreadFromSix(resolved, accepted, session);
            if (accepted.Any(value => value is null))
            {
                for (var i = 0; i < resolved.Count; i++)
                {
                    if (accepted[i] is not null)
                        continue;
                    var retry = RetryTime(engine, primary, rows[i], timeLeft, timeRight, session)
                        ?? NormalizeTime(string.Join(" ", resolved[i].Candidates), session);
                    if (retry is not null && Fits(retry, accepted, i, session))
                        accepted[i] = retry;
                    else if (resolved[i].Candidates.FirstOrDefault(candidate => Fits(candidate, accepted, i, session)) is string candidate)
                        accepted[i] = candidate;
                }
            }

            if (accepted.Any(value => value is null))
            {
                var keptRows = new List<VitalsRow>();
                var keptResolved = new List<ResolvedRow>();
                var keptAccepted = new List<string?>();
                for (var i = 0; i < resolved.Count; i++)
                {
                    if (accepted[i] is null)
                        continue;
                    keptRows.Add(rows[i]);
                    keptResolved.Add(resolved[i]);
                    keptAccepted.Add(accepted[i]);
                }

                if (keptResolved.Count == 0)
                    return null;

                rows = keptRows;
                resolved = keptResolved;
                accepted = keptAccepted.ToArray();
            }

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
                if (!string.IsNullOrWhiteSpace(resolved[i].SubmittedBy))
                {
                    output.Append(resolved[i].SubmittedBy);
                    output.Append(' ');
                }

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

    private static string?[] ResolveTimes(List<ResolvedRow> resolved, Session session)
    {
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

        var agreed = resolved.Where((row, index) => accepted[index] is not null && accepted[index] == row.CropTime).Count();
        if (accepted.Any(value => value is null)
            && agreed >= Math.Max(2, resolved.Count / 2)
            && CropTimesFit(resolved, session))
        {
            for (var i = 0; i < resolved.Count; i++)
                accepted[i] ??= resolved[i].CropTime;
        }

        FillFromGlyphs(resolved, accepted, session);
        FillFromGlyphs(resolved, accepted, session);
        return accepted;
    }

    private static bool CropTimesFit(List<ResolvedRow> resolved, Session session)
    {
        TimeSpan? previous = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in resolved)
        {
            if (row.CropTime is null || !TryClock(row.CropTime, out var clock) || !Inside(clock, session))
                return false;
            if (!seen.Add(row.CropTime))
                return false;
            if (previous is TimeSpan earlier && clock >= earlier)
                return false;
            previous = clock;
        }

        return resolved.Count > 0;
    }

    private static void AddFallbackTexts(
        TesseractEngine engine,
        SKBitmap original,
        SKBitmap primary,
        List<string> texts)
    {
        using var mid = original.Height < 2000 ? ScaleBy(original, 2.5f) : ScaleBy(original, 2920f / original.Height);
        using var low = original.Height < 2000 ? ScaleBy(original, 2f) : ScaleBy(original, 2336f / original.Height);
        using var gray = ToGray(primary);
        texts.Add(Ocr(engine, mid, PageSegMode.Auto, null));
        texts.Add(Ocr(engine, low, PageSegMode.Auto, null));
        texts.Add(Ocr(engine, gray, PageSegMode.Auto, null));
    }

    private static string? TimeFromWords(List<WordBox> words, VitalsRow row, int timeRight, Session session)
    {
        var parts = words
            .Where(word => OverlapsRow(word, row) && word.X + word.W <= timeRight + 12)
            .OrderBy(word => word.X)
            .Select(word => word.Text);
        return NormalizeTime(string.Join("", parts), session) ?? NormalizeTime(string.Join(" ", parts), session);
    }

    private static string? SubmittedFromWords(List<WordBox> words, VitalsRow row, int timeRight, int? nextTop)
    {
        var bottom = NameBottom(row, nextTop);
        var band = words
            .Where(word => word.Y >= row.Y - 10 && word.Y < bottom && word.X >= timeRight - 8 && word.X < row.X - 2)
            .ToList();
        var lineY = band.Where(word => word.Text.StartsWith("Sub", StringComparison.OrdinalIgnoreCase)).Select(word => word.Y).DefaultIfEmpty(row.Y).Min();
        var parts = band
            .OrderBy(word => Math.Abs(word.Y - lineY) > 16 ? 1 : 0)
            .ThenBy(word => word.X)
            .Select(word => word.Text);
        return CleanSubmitted(string.Join(" ", parts));
    }

    private static string? ReadCommentCrop(TesseractEngine engine, SKBitmap primary, VitalsRow row, int? commentBottom)
    {
        var left = Math.Max(0, (int)(primary.Width * 0.02));
        var width = Math.Max(24, row.X - left - 4);
        var y = Math.Min(primary.Height - 1, row.Y + row.H + 8);
        var bottom = commentBottom ?? Math.Min(primary.Height, row.Y + 180);
        bottom = Math.Min(bottom, primary.Height);
        var height = bottom - y;
        if (width < 24 || height < 16)
            return null;

        using var crop = Crop(primary, left, y, width, height);
        using var enlarged = crop.Resize(
            new SKImageInfo(Math.Max(1, crop.Width * 2), Math.Max(1, crop.Height * 2)),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None)) ?? crop.Copy();
        var text = Ocr(engine, enlarged, PageSegMode.SingleBlock, null);
        var match = Regex.Match(
            text,
            @"(?:[“""']?C?omments?|Commenents|Seements|Cosmenents)\s*[\(\{]?\s*Manual\s*Entry[\)\}]?\s*[:;]?\s*(?<note>[\s\S]+)",
            RegexOptions.IgnoreCase);
        if (!match.Success)
            return text;

        var note = Regex.Replace(match.Groups["note"].Value, @"\s+", " ").Trim();
        note = Regex.Replace(note, @"\b(?:Submitted|Treatment Date|Treatment Start|Treatment End|Generated|Disclaimer)\b.*$", "", RegexOptions.IgnoreCase).Trim();
        return note.Length >= 12 ? note : text;
    }

    private static string? ReadSubmittedCrop(TesseractEngine engine, SKBitmap primary, VitalsRow row, int timeRight, int? nextTop)
    {
        using var crop = CropName(primary, row, timeRight, nextTop);
        if (crop is null)
            return null;

        using var enlarged = crop.Resize(
            new SKImageInfo(Math.Max(1, crop.Width * 3), Math.Max(1, crop.Height * 3)),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None)) ?? crop.Copy();
        var text = Ocr(engine, enlarged, PageSegMode.SingleBlock, null);
        var cleaned = CleanSubmitted(text) ?? CleanSubmitted("Submitted " + text);
        using var gray = Threshold(enlarged);
        var retry = CleanSubmitted(Ocr(engine, gray, PageSegMode.SingleBlock, null));
        if (retry is not null && (cleaned is null || (SameStaffIgnoringIl(cleaned, retry) && CountI(retry) > CountI(cleaned))))
            return retry;
        return cleaned ?? retry;
    }

    private static SKBitmap? CropName(SKBitmap primary, VitalsRow row, int timeRight, int? nextTop)
    {
        var left = Math.Max(0, timeRight - 4);
        var width = Math.Max(12, row.X - left - 2);
        if (left + width > primary.Width)
            width = primary.Width - left;
        if (width < 24)
            return null;

        var y = Math.Max(0, row.Y - 6);
        var bottom = Math.Min(primary.Height, NameBottom(row, nextTop));
        var height = Math.Max(12, bottom - y);
        return Crop(primary, left, y, width, height);
    }

    private static int NameBottom(VitalsRow row, int? nextTop)
    {
        var limit = nextTop is int next ? next - 4 : row.Y + row.H + 56;
        return Math.Max(row.Y + row.H + 8, Math.Min(limit, row.Y + row.H + 56));
    }

    private static void ReconcileSubmitted(
        List<WordBox> words,
        List<VitalsRow> rows,
        List<ResolvedRow> resolved,
        int timeRight)
    {
        for (var i = 0; i < resolved.Count; i++)
        {
            if (resolved[i].SubmittedBy is not string current)
                continue;

            var votes = new List<string> { current };
            for (var j = 0; j < resolved.Count; j++)
            {
                if (resolved[j].SubmittedBy is string other && SameStaffIgnoringIl(current, other))
                    votes.Add(other);
                var nextTop = j + 1 < rows.Count ? rows[j + 1].Y : (int?)null;
                var fromWords = SubmittedFromWords(words, rows[j], timeRight, nextTop);
                if (fromWords is not null && SameStaffIgnoringIl(current, fromWords))
                    votes.Add(fromWords);
            }

            var pool = votes.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var chosen = pool
                .OrderByDescending(value => pool.Any(other => SameStaffIgnoringIl(value, other) && DiffersOnlyByIl(value, other) && CountI(value) > CountI(other)) ? 1 : 0)
                .ThenByDescending(CountI)
                .ThenByDescending(value => votes.Count(item => item.Equals(value, StringComparison.OrdinalIgnoreCase)))
                .First();
            if (!string.Equals(chosen, current, StringComparison.Ordinal))
                resolved[i] = resolved[i] with { SubmittedBy = chosen };
        }
    }

    private static bool SameStaffIgnoringIl(string left, string right)
    {
        static string Fold(string value) =>
            Regex.Replace(value, @"\s+", " ").Trim().ToLowerInvariant().Replace('l', 'i');

        if (Fold(left) == Fold(right))
            return true;

        var leftParts = left.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var rightParts = right.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (leftParts.Length != rightParts.Length || leftParts.Length < 2)
            return false;
        if (!leftParts[^1].Equals(rightParts[^1], StringComparison.OrdinalIgnoreCase))
            return false;
        if (!leftParts[0].Equals(rightParts[0], StringComparison.OrdinalIgnoreCase))
            return false;

        var leftFirst = string.Join(" ", leftParts.Skip(1).SkipLast(1));
        var rightFirst = string.Join(" ", rightParts.Skip(1).SkipLast(1));
        return leftFirst.Length >= 4 && rightFirst.Length >= 4 && EditDistance(leftFirst, rightFirst) <= 1;
    }

    private static bool DiffersOnlyByIl(string left, string right)
    {
        var a = left.ToLowerInvariant();
        var b = right.ToLowerInvariant();
        if (a.Length != b.Length)
            return false;
        var changed = false;
        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] == b[i])
                continue;
            if ((a[i] is 'i' or 'l') && (b[i] is 'i' or 'l'))
            {
                changed = true;
                continue;
            }

            return false;
        }

        return changed;
    }

    private static int CountI(string value) => value.Count(ch => ch is 'i' or 'I');

    private static int EditDistance(string left, string right)
    {
        var a = left.ToLowerInvariant();
        var b = right.ToLowerInvariant();
        var prev = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var current = new int[b.Length + 1];
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }

            prev = current;
        }

        return prev[b.Length];
    }

    private static string? CleanComment(string? note)
    {
        if (string.IsNullOrWhiteSpace(note))
            return null;
        if (Regex.IsMatch(note, @"sclaimer|disclaim|printing information|cwow", RegexOptions.IgnoreCase))
            return null;

        var cleaned = Regex.Replace(note, @"^\(?\s*Manual Entry\)?\s*:?\s*", "", RegexOptions.IgnoreCase).Trim();
        cleaned = Regex.Replace(cleaned, @"\b(?:By\s+)?Comments?\s*[\(\{]?\s*Manual\s*Entry[\)\}]?\s*:?\s*", " ", RegexOptions.IgnoreCase).Trim();
        cleaned = Regex.Replace(cleaned, @"\b(?:disclaimer|e\w*claim\w*|w.?sclaimer|sclaimer|printing information|cwow)\b.*$", "", RegexOptions.IgnoreCase).Trim(' ', '.', ';', '|');
        cleaned = Regex.Replace(cleaned, @"\b\d{1,2}:\d{2}\b", " ").Trim();
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim(' ', '.', ';', '|');
        cleaned = Regex.Replace(cleaned, @"(?<!\bby)\s+(?:RN|PCT|LPN|CNA)\s*$", "", RegexOptions.IgnoreCase).Trim();
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim(' ', '.', ';', '|', '}', '{', ':', '/');
        var words = cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (cleaned.Length < 8 || words.Length < 2)
            return null;
        if (Regex.IsMatch(cleaned, @"disclaimer|sclaimer|printing information|cwow|regulatory compliance|\b(?:Updated|Initial Entry|Entry By)\b", RegexOptions.IgnoreCase))
            return null;
        return cleaned;
    }

    private static string? LongerComment(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left))
            return right;
        if (string.IsNullOrWhiteSpace(right))
            return left;
        return right.Length > left.Length + 8 ? right : left;
    }

    private static int CommentBottom(List<WordBox> words, List<VitalsRow> rows, VitalsRow row)
    {
        var next = rows.SkipWhile(item => item != row).Skip(1).FirstOrDefault();
        var nextEvent = words
            .Where(word => word.Y > row.Y + row.H + 4 && Regex.IsMatch(word.Text, @"^(?:Updated|Initial|Submitted|\d{1,2}[:.]\d{2})$", RegexOptions.IgnoreCase))
            .Select(word => word.Y)
            .DefaultIfEmpty(int.MaxValue)
            .Min();
        if (next is not null)
            return Math.Max(row.Y + row.H + 8, Math.Min(next.Y, nextEvent) - 10);
        if (nextEvent < int.MaxValue)
            return Math.Max(row.Y + row.H + 8, nextEvent - 10);

        var footer = words
            .Where(word => word.Y > row.Y + row.H && Regex.IsMatch(word.Text, @"claim|disclaimer|printing|TREATMENT", RegexOptions.IgnoreCase))
            .Select(word => word.Y)
            .DefaultIfEmpty(row.Y + 180)
            .Min();
        return Math.Max(row.Y + row.H + 8, footer - 4);
    }

    private static string? CommentFromWords(List<WordBox> words, VitalsRow row, int? nextTop, int? commentBottom)
    {
        var bottom = commentBottom ?? (nextTop is int next ? next - 10 : row.Y + 180);
        var selected = words
            .Where(word => word.Y >= row.Y + row.H - 2 && word.Y < bottom && word.X < row.X - 4)
            .Where(word => !Regex.IsMatch(word.Text, @"^\d{1,2}:?\d{2}$"))
            .ToList();
        if (selected.Count == 0)
            return null;

        var lines = new List<List<WordBox>>();
        foreach (var word in selected.OrderBy(word => word.Y).ThenBy(word => word.X))
        {
            var line = lines.LastOrDefault();
            if (line is null || word.Y - line.Min(item => item.Y) > 22)
                lines.Add([word]);
            else
                line.Add(word);
        }

        var text = string.Join(" ", lines.Select(line => string.Join(" ", line.OrderBy(word => word.X).Select(word => word.Text))));
        text = Regex.Replace(text, @"\s+", " ").Trim();
        var match = Regex.Match(text, @"(?:[“""']?C?omments?|Commenents|Seements|Cosmenents)\s*[\(\{]?\s*Manual\s*Entry[\)\}]?\s*[:;]?\s*(?<note>.+)$", RegexOptions.IgnoreCase);
        if (!match.Success)
            return null;

        var note = match.Groups["note"].Value.Trim(' ', '.', ';', '|', '}', ':');
        note = Regex.Replace(note, @"\b(?:Submitted|Treatment Date|Treatment Start|Treatment End|Generated|Disclaimer)\b.*$", "", RegexOptions.IgnoreCase).Trim();
        note = Regex.Replace(note, @"\s+\|+\s*", " ");
        note = Regex.Replace(note, @"\s+[A-Z][A-Za-z'\-]+,\s*[A-Z][A-Za-z'\-]+(?:\s+[A-Z][A-Za-z'\-]+)*\s+(?:RN|PCT)\s*$", "").Trim();
        note = Regex.Replace(note, @"\s+", " ").Trim(' ', '.', ';', '|', '}', ':');
        if (note.Length < 12)
            return null;
        return note.Length <= 240 ? note : note[..240];
    }

    private static string? CleanSubmitted(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var flat = Regex.Replace(text, @"\s+", " ").Trim();
        var match = Regex.Match(
            flat,
            @"Submitted\s+(?:by\s+)?(?<who>[A-Za-z][A-Za-z0-9 .,'\-]{1,70})",
            RegexOptions.IgnoreCase);
        if (!match.Success)
            match = Regex.Match(flat, @"(?<who>[A-Za-z][A-Za-z .,'\-]{3,70}\b(?:RN|PCT|LPN|CNA|MD|NP)\b)", RegexOptions.IgnoreCase);
        if (!match.Success)
            return null;

        var who = match.Groups["who"].Value.Trim(' ', ',', ';', '-', '.');
        who = Regex.Replace(who, @"\b(?:Initial|Updated|Entry|Submitted|By)\b", " ", RegexOptions.IgnoreCase);
        who = Regex.Replace(who, @"\b(?:Comments?|Treatment|Patient)\b.*$", "", RegexOptions.IgnoreCase);
        who = Regex.Replace(who, @"\.(?=(?:RN|PCT|LPN|CNA)\b)", " ", RegexOptions.IgnoreCase);
        who = Regex.Replace(who, @"\s+", " ").Trim(' ', ',', ';', '-', '.');
        who = Regex.Replace(who, @"\bDe\s*La\s*O\b", "De La O", RegexOptions.IgnoreCase);
        var staff = Regex.Match(
            who,
            @"(?<name>[A-Z][A-Za-z'\-]+(?:\s+[A-Z0-9][A-Za-z'\-]*)*),?\s+(?<first>[A-Z][A-Za-z'\-]+(?:\s+[A-Z][A-Za-z'\-]*)*)\s+(?<role>RN|PCT|LPN|CNA|MD|NP)\b");
        if (!staff.Success)
            return null;
        return $"{staff.Groups["name"].Value}, {staff.Groups["first"].Value} {staff.Groups["role"].Value}";
    }

    private static bool OverlapsRow(WordBox word, VitalsRow row) =>
        word.Y + word.H >= row.Y - 10 && word.Y <= row.Y + row.H + 10;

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
        var wordPulse = PulseFromWords(words, row);
        if (wordPulse is not null)
            return wordPulse;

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
        var footer = Regex.Match(slice, @"treatment\s+start(?:\s+time)?\b(?!ed)|dynamic\s+venous|disclaimer|eclaim|printing information|generated", RegexOptions.IgnoreCase);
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
        note = Regex.Replace(note, @"\b(?:Submitted|Treatment Date|Treatment Start|Treatment End|Generated|Disclaimer)\b.*$", "", RegexOptions.IgnoreCase).Trim(' ', '.', ';', '|');
        if (note.Length < 12 || !Regex.IsMatch(note, @"awake|alert|tolerat|complain|visible|started|terminated|complicat|snack", RegexOptions.IgnoreCase))
            return null;
        if (Regex.IsMatch(note, @"disclaimer|e\w*claim\w*|printing|cwow|davita potc|\b\d{3,4}\b", RegexOptions.IgnoreCase))
            return null;
        return note.Length <= 240 ? note : note[..240];
    }

    private static List<VitalsRow> FindRows(List<WordBox> words, int width)
    {
        var rows = new List<VitalsRow>();
        var ordered = words.OrderBy(word => word.Y).ThenBy(word => word.X).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            var word = ordered[i];
            if (word.X < width * 0.15)
                continue;

            if (TryParsePair(word.Text, out var systolic, out var diastolic))
            {
                rows.Add(new VitalsRow(systolic, diastolic, word.X, word.Y, word.W, word.H));
                continue;
            }

            if (i + 1 < ordered.Count
                && Math.Abs(ordered[i + 1].Y - word.Y) <= 12
                && ordered[i + 1].X >= word.X
                && TryParsePair(word.Text + ordered[i + 1].Text, out systolic, out diastolic))
            {
                rows.Add(new VitalsRow(systolic, diastolic, word.X, word.Y, ordered[i + 1].X + ordered[i + 1].W - word.X, Math.Max(word.H, ordered[i + 1].H)));
            }
        }

        return rows
            .GroupBy(row => row.Y / 14)
            .Select(group => group.First())
            .OrderBy(row => row.Y)
            .ToList();
    }

    private static bool TryParsePair(string text, out int systolic, out int diastolic)
    {
        systolic = 0;
        diastolic = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var cleaned = Regex.Replace(text, @"[^0-9/]", "");
        var match = Regex.Match(cleaned, @"(?<sys>\d{2,3})/(?<dia>\d{2,3})(?<rest>\d*)");
        if (!match.Success)
            return false;

        systolic = int.Parse(match.Groups["sys"].Value, CultureInfo.InvariantCulture);
        var diaText = match.Groups["dia"].Value;
        diastolic = int.Parse(diaText, CultureInfo.InvariantCulture);
        if (ValidPressure(systolic, diastolic))
            return true;

        if (diaText.Length == 3)
        {
            diastolic = int.Parse(diaText[..2], CultureInfo.InvariantCulture);
            return ValidPressure(systolic, diastolic);
        }

        return false;
    }

    private static bool ValidPressure(int systolic, int diastolic) =>
        systolic is >= 50 and <= 300 && diastolic is >= 30 and <= 200 && systolic > diastolic;

    private static List<VitalsRow> RecoverMissingRows(
        TesseractEngine engine,
        SKBitmap primary,
        List<WordBox> words,
        List<VitalsRow> rows,
        int timeLeft,
        int timeRight,
        Session session)
    {
        var recovered = rows.ToList();
        var timeWords = words
            .Where(word => word.X + word.W <= timeRight + 16 && word.X >= timeLeft - 8)
            .Where(word => NormalizeTime(word.Text, session) is not null || Regex.IsMatch(word.Text, @"^\d{1,2}[:.]\d{2}$"))
            .ToList();

        foreach (var timeWord in timeWords)
        {
            if (recovered.Any(row => Math.Abs(row.Y - timeWord.Y) <= 18))
                continue;

            var pair = ReadPairCrop(engine, primary, words, timeWord.Y, Math.Max(timeWord.H, 18));
            if (pair is null)
                continue;

            recovered.Add(new VitalsRow(pair.Value.Systolic, pair.Value.Diastolic, pair.Value.X, timeWord.Y, pair.Value.W, Math.Max(timeWord.H, 18)));
        }

        return recovered
            .GroupBy(row => row.Y / 14)
            .Select(group => group.First())
            .OrderBy(row => row.Y)
            .ToList();
    }

    private static List<VitalsRow> ConfirmPairs(TesseractEngine engine, SKBitmap primary, List<WordBox> words, List<VitalsRow> rows)
    {
        var confirmed = new List<VitalsRow>();
        foreach (var row in rows)
        {
            var crop = ReadPairCrop(engine, primary, words, row.Y, row.H);
            if (crop is { } pair && ValidPressure(pair.Systolic, pair.Diastolic)
                && pair.Systolic == row.Systolic && pair.Diastolic == row.Diastolic)
                confirmed.Add(row);
            else if (crop is { } agreed && ValidPressure(agreed.Systolic, agreed.Diastolic)
                && agreed.Systolic / 10 == row.Systolic / 10
                && agreed.Diastolic == row.Diastolic
                && Math.Abs(agreed.Systolic - row.Systolic) <= 3)
                confirmed.Add(row with { Systolic = agreed.Systolic, Diastolic = agreed.Diastolic });
            else
                confirmed.Add(row);
        }

        return confirmed;
    }

    private static (int Systolic, int Diastolic, int X, int W)? ReadPairCrop(
        TesseractEngine engine,
        SKBitmap primary,
        List<WordBox> words,
        int y,
        int height)
    {
        var header = words.FirstOrDefault(word => word.Text.Equals("BP", StringComparison.OrdinalIgnoreCase) || word.Text.StartsWith("BP", StringComparison.OrdinalIgnoreCase));
        var hr = words.FirstOrDefault(word => word.Text.Equals("HR", StringComparison.OrdinalIgnoreCase) || word.Text.StartsWith("HR", StringComparison.OrdinalIgnoreCase));
        var rowWord = words.Where(word => Math.Abs(word.Y - y) <= 16 && TryParsePair(word.Text, out _, out _)).OrderBy(word => word.X).FirstOrDefault();
        var left = rowWord is not null ? Math.Max(0, rowWord.X - 8) : header is not null ? Math.Max(0, header.X - 18) : (int)(primary.Width * 0.28);
        var right = rowWord is not null ? rowWord.X + Math.Max(rowWord.W + 10, 70) : hr is not null ? Math.Max(left + 40, hr.X - 6) : left + 110;
        if (hr is not null)
            right = Math.Min(right, hr.X - 4);
        var width = Math.Max(40, right - left);
        if (left + width > primary.Width)
            width = primary.Width - left;
        if (width < 20)
            return null;

        var top = Math.Max(0, y - 4);
        var cropHeight = Math.Min(primary.Height - top, height + 14);
        using var crop = Crop(primary, left, top, width, cropHeight);
        using var enlarged = crop.Resize(
            new SKImageInfo(Math.Max(1, crop.Width * 4), Math.Max(1, crop.Height * 4)),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None)) ?? crop.Copy();
        var votes = new List<(int Systolic, int Diastolic)>();
        foreach (var prepared in new[] { enlarged, Threshold(enlarged) })
        {
            var text = Ocr(engine, prepared, PageSegMode.SingleLine, "0123456789/");
            if (TryParsePair(text, out var systolic, out var diastolic))
                votes.Add((systolic, diastolic));
            if (!ReferenceEquals(prepared, enlarged))
                prepared.Dispose();
        }

        var winner = votes
            .GroupBy(item => item)
            .OrderByDescending(group => group.Count())
            .FirstOrDefault();
        if (winner is null)
            return null;
        return (winner.Key.Systolic, winner.Key.Diastolic, left, width);
    }

    private static SKBitmap Threshold(SKBitmap source)
    {
        var gray = new SKBitmap(source.Width, source.Height);
        var pixels = PixelView.From(source);
        for (var y = 0; y < source.Height; y++)
        for (var x = 0; x < source.Width; x++)
        {
            var value = pixels.Luma(x, y);
            gray.SetPixel(x, y, value < 170 ? SKColors.Black : SKColors.White);
        }

        return gray;
    }

    private static List<VitalsRow> CorrectNarrowDigits(SKBitmap primary, List<WordBox> words, List<VitalsRow> rows)
    {
        var samples = new List<(VitalsRow Row, List<(int W, char Digit)> Digits)>();
        foreach (var row in rows)
        {
            var digits = SegmentPairDigits(primary, words, row);
            if (digits.Count is 4 or 5)
                samples.Add((row, digits));
        }

        var ones = samples.SelectMany(item => item.Digits).Where(item => item.Digit == '1').Select(item => item.W).OrderBy(value => value).ToList();
        var fours = samples.SelectMany(item => item.Digits).Where(item => item.Digit == '4').Select(item => item.W).OrderBy(value => value).ToList();
        if (ones.Count == 0)
            return rows;

        var oneWidth = ones[ones.Count / 2];
        var fourWidth = fours.Count > 0 ? fours[fours.Count / 2] : oneWidth * 2;
        var corrected = new List<VitalsRow>();
        foreach (var row in rows)
        {
            var sample = samples.FirstOrDefault(item => item.Row == row);
            if (sample.Digits is null)
            {
                corrected.Add(row);
                continue;
            }

            var chars = sample.Digits.Select(item => item.Digit).ToArray();
            for (var i = 0; i < sample.Digits.Count; i++)
            {
                if (chars[i] == '4' && sample.Digits[i].W <= oneWidth * 1.25 && sample.Digits[i].W < fourWidth * 0.75)
                    chars[i] = '1';
            }

            var split = chars.Length == 5 ? 3 : 2;
            var systolic = int.Parse(new string(chars[..split]), CultureInfo.InvariantCulture);
            var diastolic = int.Parse(new string(chars[split..]), CultureInfo.InvariantCulture);
            corrected.Add(ValidPressure(systolic, diastolic) ? row with { Systolic = systolic, Diastolic = diastolic } : row);
        }

        return corrected;
    }

    private static List<(int W, char Digit)> SegmentPairDigits(SKBitmap primary, List<WordBox> words, VitalsRow row)
    {
        var header = words.FirstOrDefault(word => word.Text.Equals("BP", StringComparison.OrdinalIgnoreCase) || word.Text.StartsWith("BP", StringComparison.OrdinalIgnoreCase));
        var left = header is not null ? Math.Max(0, header.X - 10) : Math.Max(0, row.X - 8);
        var width = header is not null ? Math.Max(header.W + 36, 70) : Math.Max(row.W + 16, 70);
        var top = Math.Max(0, row.Y - 2);
        var height = Math.Min(primary.Height - top, Math.Max(row.H + 8, 16));
        using var crop = Crop(primary, left, top, width, height);
        var bits = Binarize(crop, 175);
        var ink = new int[crop.Width];
        for (var x = 0; x < crop.Width; x++)
        for (var y = 0; y < crop.Height; y++)
            if (bits[y, x])
                ink[x]++;

        var parts = new List<(int X, int W)>();
        var start = 0;
        while (start < crop.Width)
        {
            while (start < crop.Width && ink[start] <= 1)
                start++;
            if (start >= crop.Width)
                break;
            var end = start;
            while (end < crop.Width && ink[end] > 1)
                end++;
            if (end - start >= 2)
                parts.Add((start, end - start));
            start = end;
        }

        var text = $"{row.Systolic}{row.Diastolic}";
        var digits = parts.Where(part => part.W >= 3).OrderByDescending(part => part.W).Take(text.Length).OrderBy(part => part.X).ToList();
        if (digits.Count != text.Length || text.Length is < 4 or > 5)
            return [];
        return digits.Select((part, index) => (part.W, text[index])).ToList();
    }

    private static int? PulseFromWords(List<WordBox> words, VitalsRow row)
    {
        var header = words.FirstOrDefault(word =>
            word.Text.Equals("HR", StringComparison.OrdinalIgnoreCase) ||
            word.Text.StartsWith("HR", StringComparison.OrdinalIgnoreCase));
        var left = header is not null ? header.X - 12 : row.X + row.W - 4;
        var right = header is not null ? header.X + header.W + 28 : row.X + row.W + 50;
        var candidates = words
            .Where(word => OverlapsRow(word, row) && word.X >= left && word.X <= right)
            .Select(word => Regex.Match(word.Text, @"^\d{2,3}$"))
            .Where(match => match.Success)
            .Select(match => int.Parse(match.Value, CultureInfo.InvariantCulture))
            .Where(pulse => pulse is >= 30 and <= 220)
            .ToList();
        return candidates.Count == 1 ? candidates[0] : candidates.FirstOrDefault() is int pulse && pulse > 0 ? pulse : null;
    }

    private static void CorrectFourMisreadFromSix(List<ResolvedRow> resolved, string?[] accepted, Session session)
    {
        for (var i = 0; i < resolved.Count; i++)
        {
            if (accepted[i] is not string time || !time.EndsWith('4') || !resolved[i].LastLooksLikeSix)
                continue;

            var corrected = time[..^1] + "6";
            var previous = accepted[i];
            accepted[i] = null;
            if (Fits(corrected, accepted, i, session))
                accepted[i] = corrected;
            else
                accepted[i] = previous;
        }
    }

    private static void CorrectTimesFromGlyphs(List<ResolvedRow> resolved, string?[] accepted, Session session)
    {
        var templates = BuildTemplates(resolved, accepted);
        for (var i = 0; i < resolved.Count; i++)
        {
            var glyph = Classify(resolved[i].Glyphs, templates);
            if (glyph is null || glyph == accepted[i] || glyph != resolved[i].CropTime || !TryClock(glyph, out var clock) || !Inside(clock, session))
                continue;

            var previous = accepted[i];
            accepted[i] = null;
            if (Fits(glyph, accepted, i, session))
                accepted[i] = glyph;
            else
                accepted[i] = previous;
        }
    }

    private static string? RetryTime(
        TesseractEngine engine,
        SKBitmap primary,
        VitalsRow row,
        int timeLeft,
        int timeRight,
        Session session)
    {
        var y = Math.Max(0, row.Y - 8);
        var height = Math.Min(primary.Height - y, row.H + 18);
        using var crop = Crop(primary, timeLeft, y, timeRight - timeLeft, height);
        using var enlarged = crop.Resize(
            new SKImageInfo(Math.Max(1, crop.Width * 4), Math.Max(1, crop.Height * 4)),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None)) ?? crop.Copy();
        return NormalizeTime(Ocr(engine, enlarged, PageSegMode.SingleLine, "0123456789:"), session);
    }

    private static void RefreshSubmittedFromCrops(
        TesseractEngine engine,
        SKBitmap primary,
        List<VitalsRow> rows,
        List<ResolvedRow> resolved,
        int timeRight)
    {
        for (var i = 0; i < resolved.Count; i++)
        {
            var nextTop = i + 1 < rows.Count ? rows[i + 1].Y : (int?)null;
            var cropName = ReadSubmittedCrop(engine, primary, rows[i], timeRight, nextTop);
            if (cropName is null)
                continue;
            if (resolved[i].SubmittedBy is not string current)
            {
                resolved[i] = resolved[i] with { SubmittedBy = cropName };
                continue;
            }

            if (SameStaffIgnoringIl(current, cropName) && CountI(cropName) > CountI(current))
                resolved[i] = resolved[i] with { SubmittedBy = cropName };
            else if (current.Replace(" ", "") == cropName.Replace(" ", "") && cropName.Contains(' '))
                resolved[i] = resolved[i] with { SubmittedBy = cropName };
        }

        for (var index = 0; index < resolved.Count; index++)
        {
            if (resolved[index].SubmittedBy is not string currentName)
                continue;
            var spaced = resolved
                .Select(row => row.SubmittedBy)
                .FirstOrDefault(name => name is not null && name.Contains(' ') && name.Replace(" ", "") == currentName.Replace(" ", ""));
            if (spaced is not null)
                resolved[index] = resolved[index] with { SubmittedBy = spaced };
            else if (Regex.Replace(currentName, @"\s+", "").StartsWith("DeLaO,", StringComparison.OrdinalIgnoreCase))
                resolved[index] = resolved[index] with { SubmittedBy = Regex.Replace(currentName, @"De\s*La\s*O", "De La O", RegexOptions.IgnoreCase) };
        }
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
            var fitted = FitHour(hour, minute, session);
            if (fitted is not null)
                return fitted;
        }

        foreach (Match compact in Regex.Matches(text, @"(?<!\d)(?<h>[01]\d|2[0-3])(?<m>[0-5]\d)(?!\d)"))
        {
            var hour = int.Parse(compact.Groups["h"].Value, CultureInfo.InvariantCulture);
            var minute = int.Parse(compact.Groups["m"].Value, CultureInfo.InvariantCulture);
            var fitted = FitHour(hour, minute, session);
            if (fitted is not null)
                return fitted;
        }

        return null;
    }

    private static string? FitHour(int hour, int minute, Session session)
    {
        if (hour is >= 0 and <= 23 && Inside(new TimeSpan(hour, minute, 0), session))
            return $"{hour:00}:{minute:00}";

        var alternatives = new List<int>();
        if (hour < 10)
        {
            alternatives.Add(hour + 10);
            alternatives.Add(hour + 12);
        }

        var fitted = alternatives
            .Where(value => value is >= 0 and <= 23 && Inside(new TimeSpan(value, minute, 0), session))
            .Distinct()
            .ToList();
        return fitted.Count == 1 ? $"{fitted[0]:00}:{minute:00}" : null;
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

    private static bool LastDigitLooksLikeSix(SKBitmap source)
    {
        var bits = Binarize(source, 180);
        var height = bits.GetLength(0);
        var width = bits.GetLength(1);
        var ink = new int[width];
        for (var x = 0; x < width; x++)
        for (var y = 0; y < height; y++)
            if (bits[y, x])
                ink[x]++;

        var raw = new List<(int X, int End)>();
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
            raw.Add((start, end));
            start = end;
        }

        var merged = new List<(int X, int End)>();
        foreach (var part in raw)
        {
            if (merged.Count > 0 && part.X - merged[^1].End <= 6)
                merged[^1] = (merged[^1].X, part.End);
            else
                merged.Add(part);
        }

        var digits = merged.Where(part => part.End - part.X >= 18).ToList();
        if (digits.Count != 4)
            return false;

        var last = digits[^1];
        var top = height;
        var bottom = 0;
        for (var y = 0; y < height; y++)
        for (var x = last.X; x < last.End; x++)
            if (bits[y, x])
            {
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }

        if (bottom < top)
            return false;

        var digitHeight = bottom - top + 1;
        var digitWidth = last.End - last.X;
        float Frac(int x0, int x1, int y0, int y1)
        {
            var on = 0;
            var total = 0;
            for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
            {
                if (y < 0 || y >= height || x < 0 || x >= width)
                    continue;
                total++;
                if (bits[y, x])
                    on++;
            }

            return total == 0 ? 0 : (float)on / total;
        }

        var leftBottom = Frac(last.X, last.X + Math.Max(1, digitWidth * 40 / 100), top + digitHeight * 68 / 100, bottom + 1);
        var rightBottom = Frac(last.X + digitWidth * 60 / 100, last.End, top + digitHeight * 68 / 100, bottom + 1);
        return leftBottom >= 0.52f && rightBottom >= 0.45f;
    }

    private static bool[,] Binarize(SKBitmap source, int threshold)
    {
        var bits = new bool[source.Height, source.Width];
        var pixels = PixelView.From(source);
        for (var y = 0; y < source.Height; y++)
        for (var x = 0; x < source.Width; x++)
            bits[y, x] = pixels.Luma(x, y) < threshold;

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

    private static (string Text, List<WordBox> Words) OcrPage(TesseractEngine engine, SKBitmap image)
    {
        engine.SetVariable("tessedit_char_whitelist", "");
        using var pix = Pix.LoadFromMemory(Encode(image));
        using var page = engine.Process(pix, PageSegMode.Auto);
        var text = page.GetText()?.Trim() ?? "";
        using var iterator = page.GetIterator();
        iterator.Begin();
        var words = new List<WordBox>();
        do
        {
            if (!iterator.TryGetBoundingBox(PageIteratorLevel.Word, out var box))
                continue;
            var word = iterator.GetText(PageIteratorLevel.Word)?.Trim() ?? "";
            if (word.Length > 0)
                words.Add(new WordBox(word, box.X1, box.Y1, box.X2 - box.X1, box.Y2 - box.Y1));
        } while (iterator.Next(PageIteratorLevel.Word));
        return (text, words);
    }

    private static string Ocr(TesseractEngine engine, SKBitmap image, PageSegMode mode, string? whitelist)
    {
        if (image.Width < 12 || image.Height < 12)
            return "";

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
        var pixels = PixelView.From(source);
        var wrote = false;
        try
        {
            var destination = gray.GetPixelSpan();
            if (destination.Length >= gray.RowBytes * gray.Height)
            {
                for (var y = 0; y < source.Height; y++)
                for (var x = 0; x < source.Width; x++)
                    destination[y * gray.RowBytes + x] = (byte)Math.Clamp(pixels.Luma(x, y), 0, 255);
                wrote = true;
            }
        }
        catch
        {
            wrote = false;
        }

        if (!wrote)
        {
            for (var y = 0; y < source.Height; y++)
            for (var x = 0; x < source.Width; x++)
            {
                var value = (byte)Math.Clamp(pixels.Luma(x, y), 0, 255);
                gray.SetPixel(x, y, new SKColor(value, value, value));
            }
        }

        return gray;
    }

    private readonly struct PixelView
    {
        private readonly SKBitmap _bitmap;
        private readonly byte[]? _bytes;
        private readonly int _rowBytes;
        private readonly int _bytesPerPixel;
        private readonly SKColorType _colorType;

        private PixelView(SKBitmap bitmap, byte[]? bytes, int rowBytes, int bytesPerPixel, SKColorType colorType)
        {
            _bitmap = bitmap;
            _bytes = bytes;
            _rowBytes = rowBytes;
            _bytesPerPixel = bytesPerPixel;
            _colorType = colorType;
        }

        public static PixelView From(SKBitmap bitmap)
        {
            try
            {
                var bytesPerPixel = Math.Max(1, bitmap.BytesPerPixel);
                var needed = bitmap.Height <= 0
                    ? 0
                    : (bitmap.Height - 1) * bitmap.RowBytes + bitmap.Width * bytesPerPixel;
                var span = bitmap.GetPixelSpan();
                if (needed > 0 && span.Length >= needed)
                    return new PixelView(bitmap, span.ToArray(), bitmap.RowBytes, bytesPerPixel, bitmap.ColorType);
            }
            catch
            {
                // Fall back to GetPixel when the bitmap cannot expose a packed buffer.
            }

            return new PixelView(bitmap, null, bitmap.RowBytes, bitmap.BytesPerPixel, bitmap.ColorType);
        }

        public int Luma(int x, int y)
        {
            byte red;
            byte green;
            byte blue;
            if (_bytes is null || _bytesPerPixel <= 0)
            {
                var color = _bitmap.GetPixel(x, y);
                red = color.Red;
                green = color.Green;
                blue = color.Blue;
            }
            else if (_bytesPerPixel == 1)
            {
                red = green = blue = _bytes[y * _rowBytes + x];
            }
            else if (_colorType is SKColorType.Rgba8888 or SKColorType.Rgb888x)
            {
                var offset = y * _rowBytes + x * _bytesPerPixel;
                red = _bytes[offset];
                green = _bytes[offset + 1];
                blue = _bytes[offset + 2];
            }
            else if (_colorType == SKColorType.Bgra8888)
            {
                var offset = y * _rowBytes + x * _bytesPerPixel;
                blue = _bytes[offset];
                green = _bytes[offset + 1];
                red = _bytes[offset + 2];
            }
            else
            {
                var color = _bitmap.GetPixel(x, y);
                red = color.Red;
                green = color.Green;
                blue = color.Blue;
            }

            return (int)(0.299 * red + 0.587 * green + 0.114 * blue);
        }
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
    private sealed record ResolvedRow(int Systolic, int Diastolic, int? Pulse, List<string> Candidates, List<float[]> Glyphs, string? Comment, string? SubmittedBy, string? CropTime, bool LastLooksLikeSix);
    private sealed record Session(DateTime? Date, TimeSpan? Start, TimeSpan? End);
}
