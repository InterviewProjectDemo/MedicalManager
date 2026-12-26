using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MedicalManager.Data;

public sealed record ImportedBloodPressureReading(
    int Systolic,
    int Diastolic,
    int? Pulse,
    DateTime RecordedAt,
    string? Notes);

public sealed record BloodPressureParseResult(
    IReadOnlyList<ImportedBloodPressureReading> Readings,
    int SkippedMissingDate,
    int SkippedByGuide);

public static class BloodPressureFileParser
{
    public const int MaxReadings = 400;

    private static readonly string[] SystolicNames =
        ["systolic", "sys", "sbp", "high", "upper", "sys_mmhg", "systolicmmhg"];
    private static readonly string[] DiastolicNames =
        ["diastolic", "dia", "dbp", "low", "lower", "dia_mmhg", "diastolicmmhg"];
    private static readonly string[] PulseNames =
        ["pulse", "hr", "heart", "heartrate", "bpm", "pulserate"];
    private static readonly string[] WhenNames =
        ["recordedat", "recorded", "datetime", "date", "time", "timestamp", "when", "measuredat", "taken"];
    private static readonly string[] NoteNames =
        ["notes", "note", "comment", "comments", "remark", "remarks"];

    private static readonly Regex PairRegex = new(
        @"(?<sys>\d{2,3})\s*[\/\\]\s*(?<dia>\d{2,3})\.?(?:\s*[\/\\|]\s*(?<pulse>\d{2,3})|\s+(?<pulse>\d{2,3})(?=\s*(?:mmhg)?(?:\s|$|[|\\/])))?(?:\s*(?:mmhg)?)?(?:\s*(?:pulse|hr|bpm)\s*[:=]?\s*(?<pulse>\d{2,3}))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex WhenRegex = new(
        @"\b(?:\d{4}-\d{1,2}-\d{1,2}(?:[ T](?:at\s+)?\d{1,2}:\d{2}(?::\d{2})?(?:\s*[APap][Mm])?)?|\d{1,2}/\d{1,2}/\d{2,4}(?:\s+(?:at\s+)?\d{1,2}:\d{2}(?::\d{2})?(?:\s*[APap][Mm])?)?)\b",
        RegexOptions.Compiled);

    private static readonly Regex ClockRegex = new(
        @"(?<!\d)(?<hour>[01]?\d|2[0-3])[:\.](?<minute>[0-5]\d)(?:[:\.](?<second>[0-5]\d))?\s*(?<ampm>[APap][Mm])?",
        RegexOptions.Compiled);

    private static readonly Regex TreatmentDateRegex = new(
        @"(?:treatment\s*date|date\s*of\s*(?:treatment|service)|visit\s*date|service\s*date)\s*[:\-]?\s*(?<when>\d{1,2}/\d{1,2}/\d{2,4}|\d{4}-\d{1,2}-\d{1,2}|\d{1,2}-[A-Za-z]{3}-\d{2,4})(?:\s+(?<start>\d{1,2}:\d{2})\s*[-–]\s*(?<end>\d{1,2}:\d{2}))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex FileDateRegex = new(
        @"(?<day>\d{1,2})(?<mon>Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)(?<year>\d{2}|\d{4})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex DobRegex = new(
        @"\b(?:dob|date\s*of\s*birth|birth\s*date)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex GeneratedRegex = new(
        @"\bgenerated\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex NearbyClockRegex = new(
        @"^\s*(?:at\s+)?(?<clock>\d{1,2}:\d{2}(?::\d{2})?\s*(?:[APap][Mm])?)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex NamedRegex = new(
        @"(?:sys(?:tolic)?|sbp)\s*[:=]?\s*(?<sys>\d{2,3}).{0,40}?(?:dia(?:stolic)?|dbp)\s*[:=]?\s*(?<dia>\d{2,3})(?:.{0,40}?(?:pulse|hr|bpm)\s*[:=]?\s*(?<pulse>\d{2,3}))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static IReadOnlyList<ImportedBloodPressureReading> Parse(string? text, string? instruction = null) =>
        Analyze(text, instruction).Readings;

    public static IReadOnlyList<ImportedBloodPressureReading> Parse(string? text, string? instruction, string? sourceNotes) =>
        Analyze(text, instruction, sourceNotes).Readings;

    public static DateTime? FileNameDate(string? fileName) => ParseFileNameDate(fileName);

    public static BloodPressureParseResult Analyze(string? text, string? instruction = null, string? sourceNotes = null, string? fileName = null)
    {
        var guide = BloodPressureImportGuide.From(instruction, sourceNotes);
        if (string.IsNullOrWhiteSpace(text))
            return new BloodPressureParseResult([], 0, 0);

        var body = StripBom(text).Trim();
        if (guide.SkipRows > 0)
            body = SkipLines(body, guide.SkipRows);

        guide = guide.WithDocumentContext(
            FindDocumentDate(body, guide, fileName),
            FindSessionBound(body, "start"),
            FindSessionBound(body, "end"));

        var missingDate = 0;
        var found = TryJson(body, guide, ref missingDate);
        if (found.Count == 0)
        {
            missingDate = 0;
            found = TryXml(body, guide, ref missingDate);
        }
        if (found.Count == 0)
        {
            missingDate = 0;
            found = TryTable(body, guide, ref missingDate);
        }
        if (found.Count == 0)
        {
            missingDate = 0;
            found = TryFreeText(body, guide, ref missingDate);
        }

        found = ApplyDocumentDate(body, found, guide, ref missingDate);
        found = AttachFileComments(body, found, guide);
        var kept = new List<ImportedBloodPressureReading>();
        var skippedByGuide = 0;
        foreach (var reading in Deduplicate(found))
        {
            if (!guide.Allows(reading.RecordedAt))
            {
                skippedByGuide++;
                continue;
            }

            kept.Add(reading);
        }

        return new BloodPressureParseResult(kept, missingDate, skippedByGuide);
    }

    internal static DateTime? FindWhen(string? text, BloodPressureDateOrder order = BloodPressureDateOrder.Auto)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        return ParseWhen(text, order: order);
    }

    public static bool LooksLikeText(string? contentType, string? fileName)
    {
        var type = contentType ?? "";
        var name = fileName ?? "";
        if (type.StartsWith("text/", StringComparison.OrdinalIgnoreCase))
            return true;
        if (type.Contains("json", StringComparison.OrdinalIgnoreCase) ||
            type.Contains("xml", StringComparison.OrdinalIgnoreCase) ||
            type.Contains("csv", StringComparison.OrdinalIgnoreCase))
            return true;

        return HasExtension(name, ".csv", ".tsv", ".txt", ".json", ".xml", ".log", ".md");
    }

    public static bool LooksLikeImage(string? contentType, string? fileName)
    {
        var type = contentType ?? "";
        if (type.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            return true;
        return HasExtension(fileName, ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp");
    }

    private static List<ImportedBloodPressureReading> TryJson(string body, BloodPressureImportGuide guide, ref int missingDate)
    {
        if (body.Length == 0 || (body[0] != '{' && body[0] != '['))
            return [];

        try
        {
            using var doc = JsonDocument.Parse(body);
            var list = new List<ImportedBloodPressureReading>();
            CollectJson(doc.RootElement, guide, list, ref missingDate);
            return list;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static void CollectJson(
        JsonElement element,
        BloodPressureImportGuide guide,
        List<ImportedBloodPressureReading> list,
        ref int missingDate)
    {
        if (list.Count >= MaxReadings)
            return;

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                CollectJson(item, guide, list, ref missingDate);
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
            return;

        if (TryReadingFromMap(ToMap(element), guide, list, ref missingDate))
            return;

        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
                CollectJson(property.Value, guide, list, ref missingDate);
        }
    }

    private static List<ImportedBloodPressureReading> TryXml(string body, BloodPressureImportGuide guide, ref int missingDate)
    {
        if (!body.StartsWith('<'))
            return [];

        try
        {
            var xml = XDocument.Parse(body);
            var list = new List<ImportedBloodPressureReading>();
            foreach (var node in xml.Descendants())
            {
                var map = node.Elements()
                    .GroupBy(x => NormalizeName(x.Name.LocalName))
                    .ToDictionary(g => g.Key, g => g.First().Value.Trim(), StringComparer.OrdinalIgnoreCase);
                foreach (var attr in node.Attributes())
                    map[NormalizeName(attr.Name.LocalName)] = attr.Value.Trim();
                TryReadingFromMap(map, guide, list, ref missingDate);
                if (list.Count >= MaxReadings)
                    break;
            }

            return list;
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidOperationException)
        {
            return [];
        }
    }

    private static List<ImportedBloodPressureReading> TryTable(string body, BloodPressureImportGuide guide, ref int missingDate)
    {
        var lines = SplitLines(body);
        if (lines.Count == 0)
            return [];

        var delimiter = DetectDelimiter(lines);
        var rows = lines.Select(line => SplitRow(line, delimiter)).Where(row => row.Count > 0).ToList();
        if (rows.Count == 0)
            return [];

        var headerIndex = FindHeaderRow(rows, guide);
        Dictionary<string, int>? columns = null;
        var start = 0;
        if (headerIndex >= 0)
        {
            columns = MapColumns(rows[headerIndex], guide);
            start = headerIndex + 1;
        }

        var list = new List<ImportedBloodPressureReading>();
        for (var i = start; i < rows.Count && list.Count < MaxReadings; i++)
        {
            var row = rows[i];
            if (columns is not null && TryReadingFromRow(row, columns, guide, list, ref missingDate))
                continue;
            TryReadingFromLooseRow(row, guide, list, ref missingDate);
        }

        return list;
    }

    private static List<ImportedBloodPressureReading> TryFreeText(string body, BloodPressureImportGuide guide, ref int missingDate)
    {
        var list = new List<ImportedBloodPressureReading>();
        foreach (Match match in PairRegex.Matches(body))
        {
            AddMatch(match, NearbyTime(body, match.Index, guide), guide, list, ref missingDate, body, match);
            if (list.Count >= MaxReadings)
                return list;
        }

        foreach (Match match in NamedRegex.Matches(body))
        {
            AddMatch(match, NearbyTime(body, match.Index, guide), guide, list, ref missingDate, body, match);
            if (list.Count >= MaxReadings)
                return list;
        }

        return list;
    }

    private static bool TryReadingFromMap(
        Dictionary<string, string> map,
        BloodPressureImportGuide guide,
        List<ImportedBloodPressureReading> list,
        ref int missingDate)
    {
        var sys = ReadInt(map, SystolicNames);
        var dia = ReadInt(map, DiastolicNames);
        if (sys is null || dia is null)
        {
            var pair = map.Values.Select(value => PairRegex.Match(value)).FirstOrDefault(m => m.Success);
            if (pair is { Success: true })
            {
                sys = ParseInt(pair.Groups["sys"].Value);
                dia = ParseInt(pair.Groups["dia"].Value);
            }
        }

        if (sys is null || dia is null)
            return false;

        var pulse = ReadInt(map, PulseNames);
        var when = ReadWhen(map, guide) ?? ParseWhen(string.Join(" ", map.Values), order: guide.DateOrder);
        var notes = guide.ResolveNotes(ReadText(map, NoteNames));
        AddReading(sys.Value, dia.Value, pulse, when, notes, guide, list, ref missingDate);
        return true;
    }

    private static bool TryReadingFromRow(
        IReadOnlyList<string> row,
        Dictionary<string, int> columns,
        BloodPressureImportGuide guide,
        List<ImportedBloodPressureReading> list,
        ref int missingDate)
    {
        string Cell(string key) =>
            columns.TryGetValue(key, out var index) && index < row.Count ? row[index] : "";

        var sys = ParseInt(Cell("sys"));
        var dia = ParseInt(Cell("dia"));
        if (sys is null || dia is null)
        {
            var pair = PairRegex.Match(string.Join(" ", row));
            if (!pair.Success)
                return false;
            sys = ParseInt(pair.Groups["sys"].Value);
            dia = ParseInt(pair.Groups["dia"].Value);
        }

        if (sys is null || dia is null)
            return false;

        var pulse = ParseInt(Cell("pulse"));
        var when = ParseWhen(Cell("when"), order: guide.DateOrder)
            ?? ParseWhen(Cell("date"), Cell("time"), guide.DateOrder)
            ?? ParseExcelSerial(Cell("when"))
            ?? ParseExcelSerial(Cell("date"))
            ?? FirstWhen(row, guide);
        var notes = guide.ResolveNotes(EmptyToNull(Cell("notes")));
        AddReading(sys.Value, dia.Value, pulse, when, notes, guide, list, ref missingDate);
        return true;
    }

    private static void TryReadingFromLooseRow(
        IReadOnlyList<string> row,
        BloodPressureImportGuide guide,
        List<ImportedBloodPressureReading> list,
        ref int missingDate)
    {
        var joined = string.Join(" ", row);
        var pair = PairRegex.Match(joined);
        if (pair.Success)
        {
            AddMatch(pair, FirstWhen(row, guide), guide, list, ref missingDate, joined, pair);
            return;
        }

        var numbers = row.Select(ParseInt).Where(n => n is not null).Select(n => n!.Value).ToList();
        if (numbers.Count >= 2 && LooksLikePressure(numbers[0], numbers[1]))
        {
            int? pulse = numbers.Count >= 3 && numbers[2] is >= 30 and <= 220 ? numbers[2] : null;
            AddReading(numbers[0], numbers[1], pulse, FirstWhen(row, guide), guide.ResolveNotes(null), guide, list, ref missingDate);
            return;
        }

        TryPressuresAfterWhen(joined, FirstWhen(row, guide), guide, list, ref missingDate);
    }

    // OCR of column reports often drops the slash, so a line is "date time 137 60" instead of "137/60".
    private static readonly Regex LooseNumberRegex = new(@"\b\d{2,3}\b", RegexOptions.Compiled);

    private static void TryPressuresAfterWhen(
        string line,
        DateTime? when,
        BloodPressureImportGuide guide,
        List<ImportedBloodPressureReading> list,
        ref int missingDate)
    {
        if (DobRegex.IsMatch(line))
            return;

        var lineWhen = ParseWhen(line, order: guide.DateOrder);
        if (lineWhen is DateTime parsed && parsed.TimeOfDay != TimeSpan.Zero)
            when = parsed;
        else if (when is DateTime dateOnly && dateOnly.TimeOfDay == TimeSpan.Zero && ReadClock(line) is TimeSpan clock)
            when = dateOnly.Date + clock;
        if (when is null)
            return;

        var remainder = WhenRegex.Replace(line, " ");
        remainder = ClockRegex.Replace(remainder, " ");
        var numbers = LooseNumberRegex.Matches(remainder)
            .Select(match => ParseInt(match.Value))
            .Where(value => value is not null)
            .Select(value => value!.Value)
            .ToList();
        for (var i = 0; i < numbers.Count - 1; i++)
        {
            if (!LooksLikePressure(numbers[i], numbers[i + 1]))
                continue;

            int? pulse = i + 2 < numbers.Count && numbers[i + 2] is >= 30 and <= 220 ? numbers[i + 2] : null;
            AddReading(numbers[i], numbers[i + 1], pulse, when, guide.ResolveNotes(null), guide, list, ref missingDate);
            return;
        }
    }

    private static void AddMatch(
        Match match,
        DateTime? when,
        BloodPressureImportGuide guide,
        List<ImportedBloodPressureReading> list,
        ref int missingDate,
        string? body = null,
        Match? source = null)
    {
        var sys = ParseInt(match.Groups["sys"].Value);
        var dia = ParseInt(match.Groups["dia"].Value);
        if (sys is null || dia is null)
            return;
        if (!LooksLikePressure(sys.Value, dia.Value) && TryRepairPair(match.Value, out var repairedSys, out var repairedDia))
        {
            sys = repairedSys;
            dia = repairedDia;
        }
        var pulse = match.Groups["pulse"].Success ? ParseInt(match.Groups["pulse"].Value) : null;
        if (pulse is null && body is not null && source is not null)
            pulse = PulseAfter(body, source.Index + source.Length);
        var comment = body is not null && source is not null ? CommentNear(body, source.Index) : null;
        var submittedBy = body is not null && source is not null ? SubmittedNear(body, source.Index) : null;
        var notes = guide.ResolveNotes(comment, submittedBy);
        AddReading(sys.Value, dia.Value, pulse, when, notes, guide, list, ref missingDate);
    }

    private static List<ImportedBloodPressureReading> AttachFileComments(
        string body,
        List<ImportedBloodPressureReading> found,
        BloodPressureImportGuide guide)
    {
        if (found.Count == 0 || guide.LeaveNotesBlank)
            return found;
        if (found.All(reading => !string.IsNullOrWhiteSpace(reading.Notes))
            && !guide.UseFileCommentsAsNotes
            && string.IsNullOrWhiteSpace(guide.StatedNotes))
            return found;

        var unused = found.Select((reading, index) => (reading, index)).ToList();
        var notesByIndex = found.Select(reading => reading.Notes).ToArray();

        foreach (Match match in PairRegex.Matches(body))
        {
            var sys = ParseInt(match.Groups["sys"].Value);
            var dia = ParseInt(match.Groups["dia"].Value);
            if (sys is null || dia is null || !LooksLikePressure(sys.Value, dia.Value))
                continue;

            var slot = unused.FindIndex(item => item.reading.Systolic == sys && item.reading.Diastolic == dia);
            if (slot < 0)
                continue;

            var current = unused[slot];
            unused.RemoveAt(slot);
            var comment = CommentNear(body, match.Index);
            var submittedBy = SubmittedNear(body, match.Index);
            notesByIndex[current.index] = guide.ResolveNotes(comment, submittedBy);
        }

        return found
            .Select((reading, index) =>
                string.Equals(reading.Notes, notesByIndex[index], StringComparison.Ordinal)
                    ? reading
                    : reading with { Notes = notesByIndex[index] })
            .ToList();
    }

    private static string? SubmittedNear(string body, int index)
    {
        if (index <= 0 || index > body.Length)
            return null;

        var start = Math.Max(0, index - 180);
        var before = body[start..index];
        var match = Regex.Match(
            before,
            @"Submitted\s+(?:by\s+)?(?<who>[A-Za-z][A-Za-z0-9 .,'\-]{1,70}?)(?:\s+By)?\s*$",
            RegexOptions.IgnoreCase);
        if (!match.Success)
            return null;

        var who = Regex.Replace(match.Groups["who"].Value, @"\s+", " ").Trim(' ', ',', ';', '-', '.');
        who = Regex.Replace(who, @"\.(?=(?:RN|PCT|LPN|CNA)\b)", " ", RegexOptions.IgnoreCase);
        who = Regex.Replace(who, @"\s+", " ").Trim();
        return who.Length >= 2 ? who : null;
    }

    private static string? CommentNear(string body, int index)
    {
        if (index < 0 || index >= body.Length)
            return null;

        var slice = body[index..];
        var nextPair = PairRegex.Match(slice, Math.Min(8, slice.Length));
        if (nextPair.Success)
            slice = slice[..nextPair.Index];

        var nextTime = Regex.Match(slice, @"\n\s*[«\.]?\d{1,2}\s*:\s*\d{2}\b");
        if (nextTime.Success)
            slice = slice[..nextTime.Index];

        var stop = Regex.Match(
            slice,
            @"disclaimer|printing information from|\btreatment\s+start\b|\btreatment\s+end\b|\bdischarge\s+status\b|\bstart\s+time\b|did blood hit",
            RegexOptions.IgnoreCase);
        if (stop.Success)
            slice = slice[..stop.Index];

        if (slice.Length > 700)
            slice = slice[..700];

        var match = Regex.Match(
            slice,
            @"(?:Comments?|Events?(?:\s*(?:and|&)\s*Comments?)?|Remarks?|Notes?)\s*(?:\([^)]*\))?\s*:\s*(?<note>[\s\S]+)",
            RegexOptions.IgnoreCase);
        if (!match.Success)
            match = Regex.Match(slice, @"Manual Entry\)?\s*:\s*(?<note>[\s\S]+)", RegexOptions.IgnoreCase);
        if (!match.Success)
            return null;

        var note = Regex.Replace(match.Groups["note"].Value, @"\s+", " ").Trim();
        note = Regex.Replace(note, @"\b(?:Submitted|Treatment Date|Treatment Start|Treatment End|Discharge Status|Disclaimer|Generated)\b.*$", "", RegexOptions.IgnoreCase);
        note = Regex.Replace(note, @"[|\\]+", " ").Trim(' ', '.', ';', '|', '-', ':');
        return note.Length >= 3 ? note : null;
    }

    private static int? PulseAfter(string body, int index)
    {
        if (index < 0 || index >= body.Length)
            return null;

        var tail = body[index..];
        var match = Regex.Match(tail, @"^\s*(?:mmhg)?\s*(?:\r?\n\s*By\s*/?m?m?Hg\s*)?(?:\r?\n\s*)?(?<pulse>\d{2,3})\b", RegexOptions.IgnoreCase);
        if (!match.Success)
            return null;
        var pulse = ParseInt(match.Groups["pulse"].Value);
        return pulse is >= 30 and <= 220 ? pulse : null;
    }

    private static bool AddReading(
        int systolic,
        int diastolic,
        int? pulse,
        DateTime? recordedAt,
        string? notes,
        BloodPressureImportGuide guide,
        List<ImportedBloodPressureReading> list,
        ref int missingDate)
    {
        if (!LooksLikePressure(systolic, diastolic))
            return false;
        if (pulse is int value && (value < 20 || value > 250))
            pulse = null;

        var when = recordedAt ?? guide.Combine(guide.DocumentDate, null) ?? guide.StatedWhen;
        if (when is DateTime candidate)
            when = guide.Combine(candidate, candidate.TimeOfDay == TimeSpan.Zero ? null : candidate.TimeOfDay) ?? when;
        if (when is null || (guide.SessionStart is not null && when.Value.TimeOfDay == TimeSpan.Zero))
        {
            missingDate++;
            return false;
        }

        list.Add(new ImportedBloodPressureReading(
            systolic,
            diastolic,
            pulse,
            when.Value,
            TrimNotes(notes)));
        return true;
    }

    private static List<ImportedBloodPressureReading> ApplyDocumentDate(
        string body,
        List<ImportedBloodPressureReading> found,
        BloodPressureImportGuide guide,
        ref int missingDate)
    {
        if (found.Count > 0 || missingDate == 0)
            return found;

        var recovered = guide.DocumentDate ?? guide.StatedWhen ?? UniqueDocumentDate(body, guide.DateOrder);
        if (recovered is null)
            return found;

        missingDate = 0;
        var retryMissing = 0;
        var recoveredGuide = guide.WithStatedWhen(recovered.Value);
        var retry = TryFreeText(body, recoveredGuide, ref retryMissing);
        if (retry.Count == 0)
            retry = TryTable(body, recoveredGuide, ref retryMissing);
        missingDate = retryMissing;
        return retry;
    }

    private static IReadOnlyList<ImportedBloodPressureReading> Deduplicate(
        IEnumerable<ImportedBloodPressureReading> readings) =>
        readings
            .GroupBy(x => (x.RecordedAt, x.Systolic, x.Diastolic, x.Pulse))
            .Select(g => g.First())
            .OrderBy(x => x.RecordedAt)
            .Take(MaxReadings)
            .ToList();

    private static int FindHeaderRow(List<List<string>> rows, BloodPressureImportGuide guide)
    {
        for (var i = 0; i < Math.Min(rows.Count, 8); i++)
        {
            var mapped = MapColumns(rows[i], guide);
            if (mapped.ContainsKey("sys") && mapped.ContainsKey("dia"))
                return i;
        }

        return -1;
    }

    private static Dictionary<string, int> MapColumns(IReadOnlyList<string> header, BloodPressureImportGuide guide)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < header.Count; i++)
        {
            var role = guide.RoleForHeader(header[i]);
            if (role is not null)
            {
                map[role] = i;
                continue;
            }

            var name = NormalizeName(header[i]);
            if (SystolicNames.Contains(name) || name.Contains("systolic"))
                map["sys"] = i;
            else if (DiastolicNames.Contains(name) || name.Contains("diastolic"))
                map["dia"] = i;
            else if (PulseNames.Contains(name) || name.Contains("pulse") || name.Contains("heart"))
                map["pulse"] = i;
            else if (name is "date")
                map["date"] = i;
            else if (name is "time")
                map["time"] = i;
            else if (WhenNames.Contains(name) || name.Contains("date") || name.Contains("time"))
                map["when"] = i;
            else if (NoteNames.Contains(name) || name.Contains("note") || name.Contains("comment") || name.Contains("remark") || name.Contains("event"))
                map["notes"] = i;
        }

        return map;
    }

    private static Dictionary<string, string> ToMap(JsonElement element)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in element.EnumerateObject())
        {
            map[NormalizeName(property.Name)] = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString() ?? "",
                JsonValueKind.Number => property.Value.ToString(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => property.Value.ToString()
            };
        }

        return map;
    }

    private static int? ReadInt(Dictionary<string, string> map, IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            if (map.TryGetValue(name, out var value) && ParseInt(value) is int number)
                return number;
        }

        return null;
    }

    private static string? ReadText(Dictionary<string, string> map, IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            if (map.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value))
                return value.Trim();
        }

        return null;
    }

    private static DateTime? ReadWhen(Dictionary<string, string> map, BloodPressureImportGuide guide)
    {
        foreach (var name in WhenNames)
        {
            if (map.TryGetValue(name, out var value) && (ParseWhen(value, order: guide.DateOrder) ?? ParseExcelSerial(value)) is DateTime when)
                return when;
        }

        if (map.TryGetValue("date", out var date))
            return ParseWhen(date, map.GetValueOrDefault("time"), guide.DateOrder) ?? ParseExcelSerial(date);
        return null;
    }

    private static DateTime? FirstWhen(IReadOnlyList<string> row, BloodPressureImportGuide guide)
    {
        foreach (var cell in row)
        {
            if ((ParseWhen(cell, order: guide.DateOrder) ?? ParseExcelSerial(cell)) is DateTime when)
                return guide.Combine(when, when.TimeOfDay == TimeSpan.Zero ? ReadClock(cell) : when.TimeOfDay) ?? when;
        }

        var joined = string.Join(" ", row);
        return guide.Combine(ParseWhen(joined, order: guide.DateOrder) ?? guide.DocumentDate, RecoverSessionClock(ReadClock(joined), guide));
    }

    private static DateTime? NearbyTime(string body, int index, BloodPressureImportGuide guide)
    {
        var lines = body.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var consumed = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var next = consumed + lines[i].Length + 1;
            if (index < next)
            {
                var same = LineWhen(lines[i], guide);
                if (same is not null)
                    return same;
                if (i > 0 && LineWhen(lines[i - 1], guide) is DateTime previous)
                    return previous;
                if (i + 1 < lines.Length && LineWhen(lines[i + 1], guide) is DateTime following)
                    return following;
                break;
            }

            consumed = next;
        }

        var start = Math.Max(0, index - 80);
        var snippet = body.Substring(start, Math.Min(body.Length - start, 160));
        return LineWhen(snippet, guide);
    }

    private static DateTime? LineWhen(string line, BloodPressureImportGuide guide)
    {
        if (DobRegex.IsMatch(line) && !PairRegex.IsMatch(line))
            return null;

        var parsed = ParseWhen(line, order: guide.DateOrder);
        var clock = RecoverSessionClock(ReadClock(line), guide);
        return guide.Combine(parsed ?? guide.DocumentDate, clock) ?? parsed;
    }

    private static TimeSpan? RecoverSessionClock(TimeSpan? clock, BloodPressureImportGuide guide)
    {
        if (clock is not TimeSpan time)
            return null;
        if (guide.AllowsSession(time) || time.Hours >= 10)
            return time;

        var recovered = time.Add(TimeSpan.FromHours(10));
        return guide.AllowsSession(recovered) ? recovered : time;
    }

    private static TimeSpan? ReadClock(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || DobRegex.IsMatch(text))
            return null;

        foreach (Match match in ClockRegex.Matches(text))
        {
            if (!int.TryParse(match.Groups["hour"].Value, out var hour) ||
                !int.TryParse(match.Groups["minute"].Value, out var minute))
                continue;

            var ampm = match.Groups["ampm"].Value;
            if (ampm.StartsWith("P", StringComparison.OrdinalIgnoreCase) && hour < 12)
                hour += 12;
            if (ampm.StartsWith("A", StringComparison.OrdinalIgnoreCase) && hour == 12)
                hour = 0;
            if (hour is >= 0 and <= 23 && minute is >= 0 and <= 59)
                return new TimeSpan(hour, minute, 0);
        }

        return null;
    }

    private static DateTime? FindDocumentDate(string body, BloodPressureImportGuide guide, string? fileName)
    {
        var treatment = TreatmentDateRegex.Match(body);
        if (treatment.Success && ParseWhen(treatment.Groups["when"].Value, order: guide.DateOrder) is DateTime treatmentDate)
            return treatmentDate.Date;

        if (guide.StatedWhen is DateTime stated)
            return stated.Date;

        if (UniqueDocumentDate(body, guide.DateOrder) is DateTime unique)
            return unique.Date;

        return ParseFileNameDate(fileName);
    }

    private static TimeSpan? FindSessionBound(string body, string bound)
    {
        var treatment = TreatmentDateRegex.Match(body);
        if (!treatment.Success)
            return null;
        var value = bound == "end" ? treatment.Groups["end"].Value : treatment.Groups["start"].Value;
        return ReadClock(value);
    }

    private static DateTime? UniqueDocumentDate(string body, BloodPressureDateOrder order)
    {
        var days = new HashSet<DateTime>();
        foreach (var line in SplitLines(body))
        {
            if (DobRegex.IsMatch(line) || GeneratedRegex.IsMatch(line))
                continue;
            foreach (var when in FindAllWhen(line, order))
                days.Add(when.Date);
        }

        return days.Count == 1 ? days.First() : null;
    }

    private static DateTime? ParseFileNameDate(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return null;

        var match = FileDateRegex.Match(Path.GetFileName(fileName));
        if (!match.Success)
            return ParseWhen(Path.GetFileNameWithoutExtension(fileName));

        var day = int.Parse(match.Groups["day"].Value);
        var yearText = match.Groups["year"].Value;
        var year = yearText.Length == 2 ? 2000 + int.Parse(yearText) : int.Parse(yearText);
        var month = DateTime.ParseExact(match.Groups["mon"].Value, "MMM", CultureInfo.InvariantCulture).Month;
        try
        {
            return new DateTime(year, month, day);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static List<DateTime> FindAllWhen(string body, BloodPressureDateOrder order)
    {
        var found = new List<DateTime>();
        foreach (Match match in WhenRegex.Matches(body))
        {
            if (ParseWhen(match.Value, order: order) is DateTime when &&
                found.All(existing => existing != when))
                found.Add(when);
        }

        return found;
    }

    private static DateTime? ParseExcelSerial(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        if (!double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var serial))
            return null;
        if (serial is < 20000 or > 60000)
            return null;
        try
        {
            return DateTime.FromOADate(serial);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static DateTime? ParseWhen(string? value, string? time = null, BloodPressureDateOrder order = BloodPressureDateOrder.Auto)
    {
        var text = string.Join(" ", new[] { value, time }.Where(x => !string.IsNullOrWhiteSpace(x))).Trim();
        if (text.Length == 0)
            return null;

        var formats = FormatsFor(order);
        if (DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var exact))
            return exact;
        if (DateTime.TryParseExact(text, formats, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out var exactLocal))
            return exactLocal;

        if (order == BloodPressureDateOrder.Auto)
        {
            if (DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out var local) && LooksLikeDateText(text))
                return local;
            if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var invariant) && LooksLikeDateText(text))
                return invariant;
        }
        else
        {
            var culture = order == BloodPressureDateOrder.DayMonth
                ? CultureInfo.GetCultureInfo("en-GB")
                : CultureInfo.GetCultureInfo("en-US");
            if (DateTime.TryParse(text, culture, DateTimeStyles.AssumeLocal, out var ordered) && LooksLikeDateText(text))
                return ordered;
        }

        var match = WhenRegex.Match(text);
        if (match.Success)
        {
            var parsed = string.Equals(match.Value, text, StringComparison.Ordinal)
                ? ParseExactWhen(match.Value, order)
                : ParseWhen(match.Value, order: order);
            if (parsed is DateTime when)
            {
                if (when.TimeOfDay == TimeSpan.Zero)
                {
                    var after = text[(match.Index + match.Length)..];
                    var clock = NearbyClockRegex.Match(after);
                    if (clock.Success && ParseWhen($"{when:yyyy-MM-dd} {clock.Groups["clock"].Value}", order: BloodPressureDateOrder.YearMonth) is DateTime withTime)
                        return withTime;
                }

                return when;
            }
        }

        var loose = Regex.Match(
            text,
            @"\b(?:Jan(?:uary)?|Feb(?:ruary)?|Mar(?:ch)?|Apr(?:il)?|May|Jun(?:e)?|Jul(?:y)?|Aug(?:ust)?|Sep(?:t(?:ember)?)?|Oct(?:ober)?|Nov(?:ember)?|Dec(?:ember)?)\s+\d{1,2},?\s+\d{4}(?:\s+\d{1,2}:\d{2}(?::\d{2})?\s*(?:[APap][Mm])?)?",
            RegexOptions.IgnoreCase);
        if (loose.Success)
            return ParseWhen(loose.Value, order: BloodPressureDateOrder.Auto);

        return null;
    }

    private static DateTime? ParseExactWhen(string text, BloodPressureDateOrder order)
    {
        var formats = FormatsFor(order);
        if (DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var exact))
            return exact;
        if (DateTime.TryParseExact(text, formats, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out var exactLocal))
            return exactLocal;
        return null;
    }

    private static bool LooksLikeDateText(string text) =>
        WhenRegex.IsMatch(text) ||
        Regex.IsMatch(text, @"\b(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)", RegexOptions.IgnoreCase) ||
        FileDateRegex.IsMatch(text);

    private static string[] FormatsFor(BloodPressureDateOrder order)
    {
        string[] common =
        [
            "yyyy-MM-dd HH:mm", "yyyy-MM-dd H:mm", "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss",
            "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd h:mm tt", "yyyy-MM-dd 'at' h:mm tt", "yyyy-MM-dd 'at' H:mm",
            "dd-MMM-yyyy HH:mm", "dd-MMM-yyyy h:mm tt", "ddMMMyy", "ddMMMyyyy", "dMMMyy",
            "dd-MMM-yy", "d-MMM-yy", "dd MMM yyyy", "d MMM yyyy", "dd MMM yy",
            "MMM d, yyyy h:mm tt", "MMMM d, yyyy h:mm tt", "MMM d, yyyy HH:mm",
            "yyyy-MM-dd", "dd-MMM-yyyy"
        ];
        string[] monthDay =
        [
            "MM/dd/yyyy HH:mm", "M/d/yyyy h:mm tt", "M/d/yyyy H:mm", "M/d/yyyy HH:mm",
            "MM/dd/yyyy h:mm tt", "M/d/yyyy 'at' h:mm tt", "MM/dd/yyyy 'at' h:mm tt",
            "MM/dd/yyyy", "M/d/yyyy", "M/d/yy", "MM/dd/yy"
        ];
        string[] dayMonth =
        [
            "dd/MM/yyyy HH:mm", "d/M/yyyy h:mm tt", "d/M/yyyy H:mm", "d/M/yyyy HH:mm",
            "dd/MM/yyyy h:mm tt", "d/M/yyyy 'at' h:mm tt", "dd/MM/yyyy 'at' h:mm tt",
            "dd/MM/yyyy", "d/M/yyyy", "d/M/yy", "dd/MM/yy"
        ];

        return order switch
        {
            BloodPressureDateOrder.DayMonth => [.. common, .. dayMonth],
            BloodPressureDateOrder.MonthDay => [.. common, .. monthDay],
            BloodPressureDateOrder.YearMonth => common,
            _ => [.. common, .. monthDay, .. dayMonth]
        };
    }

    private static int? ParseInt(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        if (value.Contains(':') || value.Contains('/') || Regex.IsMatch(value.Trim(), @"^\d{4}-\d{1,2}-\d{1,2}"))
            return null;
        var digits = new string(value.Trim().TakeWhile(ch => char.IsDigit(ch) || ch == '.' || ch == '-').ToArray());
        if (int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var whole))
            return whole;
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            return (int)Math.Round(number);
        return null;
    }

    private static bool LooksLikePressure(int systolic, int diastolic) =>
        systolic is >= 50 and <= 300 && diastolic is >= 30 and <= 200 && systolic > diastolic;

    private static bool TryRepairPair(string text, out int systolic, out int diastolic)
    {
        systolic = 0;
        diastolic = 0;
        var cleaned = Regex.Replace(text ?? "", @"[^0-9/]", "");
        var match = Regex.Match(cleaned, @"(?<sys>\d{2,3})/(?<dia>\d{3,})");
        if (!match.Success)
            return false;
        systolic = int.Parse(match.Groups["sys"].Value, CultureInfo.InvariantCulture);
        diastolic = int.Parse(match.Groups["dia"].Value[..2], CultureInfo.InvariantCulture);
        return LooksLikePressure(systolic, diastolic);
    }

    private static char DetectDelimiter(IReadOnlyList<string> lines)
    {
        var sample = string.Join('\n', lines.Take(6));
        var comma = sample.Count(ch => ch == ',');
        var tab = sample.Count(ch => ch == '\t');
        var semi = sample.Count(ch => ch == ';');
        var pipe = sample.Count(ch => ch == '|');
        if (tab >= comma && tab >= semi && tab >= pipe && tab > 0) return '\t';
        if (semi > comma && semi >= pipe) return ';';
        if (pipe > comma && pipe > semi) return '|';
        return comma > 0 ? ',' : '\t';
    }

    private static List<string> SplitRow(string line, char delimiter)
    {
        var cells = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    quoted = !quoted;
                }
            }
            else if (ch == delimiter && !quoted)
            {
                cells.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        cells.Add(current.ToString().Trim());
        return cells;
    }

    private static List<string> SplitLines(string body) =>
        body.Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

    private static string SkipLines(string body, int count)
    {
        var lines = body.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        return string.Join('\n', lines.Skip(count));
    }

    private static string NormalizeName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";
        var chars = value.Trim().ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray();
        return new string(chars);
    }

    private static string StripBom(string text) =>
        text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? TrimNotes(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes))
            return null;
        var trimmed = notes.Trim();
        return trimmed.Length <= 400 ? trimmed : trimmed[..400];
    }

    private static bool HasExtension(string? fileName, params string[] extensions)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return false;
        return extensions.Any(ext => fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
    }
}
