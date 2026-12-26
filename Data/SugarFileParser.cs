using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MedicalManager.Data;

public sealed record ImportedSugarReading(
    decimal Value,
    SugarKind Kind,
    DateTime RecordedAt,
    string? Notes);

public sealed record SugarParseResult(
    IReadOnlyList<ImportedSugarReading> Readings,
    int SkippedMissingDate,
    int SkippedByGuide);

public static class SugarFileParser
{
    public const int MaxReadings = 400;
    private const decimal MmolToMgDl = 18.0182m;

    private static readonly string[] ValueNames =
        ["glucose", "sugar", "bloodsugar", "bloodglucose", "bg", "value", "mgdl", "reading", "result", "glucosemgdl"];
    private static readonly string[] KindNames =
        ["type", "kind", "meal", "context", "tag", "flag", "whenmeal", "readingtype"];
    private static readonly string[] DateNames =
        ["recordedat", "recorded", "datetime", "date", "timestamp", "when", "measuredat", "taken"];
    private static readonly string[] TimeNames = ["time", "clock", "hourofday"];
    private static readonly string[] NoteNames =
        ["notes", "note", "comment", "comments", "remark", "remarks"];
    private static readonly string[] UnitNames = ["unit", "units", "uom"];

    private static readonly Regex BloodPressurePair = new(
        @"\b\d{2,3}\s*/\s*\d{2,3}\b",
        RegexOptions.Compiled);

    private static readonly Regex GlucoseRegex = new(
        @"(?<value>\d{1,3}(?:\.\d+)?)\s*(?<unit>mg\s*/?\s*d[lL]|mmol\s*/?\s*[lL])?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex KindRegex = new(
        @"\b(?<kind>fasting|before\s*meal|after\s*meal|pre[-\s]?meal|post[-\s]?meal|preprandial|postprandial|random|bedtime|casual|ac|pc)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex DobRegex = new(
        @"\b(?:dob|date\s*of\s*birth|birth\s*date)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static DateTime? FileNameDate(string? fileName) => BloodPressureFileParser.FileNameDate(fileName);

    public static SugarParseResult Analyze(string? text, string? instruction = null, string? sourceNotes = null, string? fileName = null)
    {
        var guide = BloodPressureImportGuide.From(instruction, sourceNotes);
        if (string.IsNullOrWhiteSpace(text))
            return new SugarParseResult([], 0, 0);

        var body = text.Trim().TrimStart('\uFEFF');
        if (guide.SkipRows > 0)
            body = string.Join('\n', SplitLines(body).Skip(guide.SkipRows));

        var documentDate = FindDocumentDate(body, guide, fileName);
        guide = guide.WithDocumentContext(documentDate, null, null);

        var statedKind = ReadStatedKind(guide.Combined);
        var mmolContext = WantsMmol(guide.Combined) || WantsMmol(body);
        var missingDate = 0;
        var found = TryJson(body, guide, statedKind, mmolContext, ref missingDate);
        if (found.Count == 0)
        {
            missingDate = 0;
            found = TryXml(body, guide, statedKind, mmolContext, ref missingDate);
        }
        if (found.Count == 0)
        {
            missingDate = 0;
            found = TryTable(body, guide, statedKind, mmolContext, ref missingDate);
        }
        if (found.Count == 0)
        {
            missingDate = 0;
            found = TryFreeText(body, guide, statedKind, mmolContext, ref missingDate);
        }

        found = ApplyDocumentDate(body, found, guide, statedKind, mmolContext, ref missingDate);

        var kept = new List<ImportedSugarReading>();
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

        return new SugarParseResult(kept, missingDate, skippedByGuide);
    }

    public static string KindLabel(SugarKind kind) => kind switch
    {
        SugarKind.BeforeMeal => "Before meal",
        SugarKind.AfterMeal => "After meal",
        SugarKind.Fasting => "Fasting",
        _ => "Random"
    };

    private static List<ImportedSugarReading> TryJson(
        string body,
        BloodPressureImportGuide guide,
        SugarKind? statedKind,
        bool mmolContext,
        ref int missingDate)
    {
        if (body.Length == 0 || (body[0] != '{' && body[0] != '['))
            return [];

        try
        {
            using var doc = JsonDocument.Parse(body);
            var list = new List<ImportedSugarReading>();
            CollectJson(doc.RootElement, guide, statedKind, mmolContext, list, ref missingDate);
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
        SugarKind? statedKind,
        bool mmolContext,
        List<ImportedSugarReading> list,
        ref int missingDate)
    {
        if (list.Count >= MaxReadings)
            return;

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                CollectJson(item, guide, statedKind, mmolContext, list, ref missingDate);
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
            return;

        if (TryReadingFromMap(ToMap(element), guide, statedKind, mmolContext, list, ref missingDate))
            return;

        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
                CollectJson(property.Value, guide, statedKind, mmolContext, list, ref missingDate);
        }
    }

    private static List<ImportedSugarReading> TryXml(
        string body,
        BloodPressureImportGuide guide,
        SugarKind? statedKind,
        bool mmolContext,
        ref int missingDate)
    {
        if (!body.StartsWith('<'))
            return [];

        try
        {
            var xml = XDocument.Parse(body);
            var list = new List<ImportedSugarReading>();
            foreach (var node in xml.Descendants())
            {
                var map = node.Elements()
                    .GroupBy(x => NormalizeName(x.Name.LocalName))
                    .ToDictionary(g => g.Key, g => g.First().Value.Trim(), StringComparer.OrdinalIgnoreCase);
                foreach (var attr in node.Attributes())
                    map[NormalizeName(attr.Name.LocalName)] = attr.Value.Trim();
                TryReadingFromMap(map, guide, statedKind, mmolContext, list, ref missingDate);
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

    private static List<ImportedSugarReading> TryTable(
        string body,
        BloodPressureImportGuide guide,
        SugarKind? statedKind,
        bool mmolContext,
        ref int missingDate)
    {
        var lines = SplitLines(body);
        if (lines.Count == 0)
            return [];

        var delimiter = DetectDelimiter(lines);
        var rows = lines.Select(line => SplitRow(line, delimiter)).Where(row => row.Count > 0).ToList();
        if (rows.Count == 0)
            return [];

        var headerIndex = FindHeaderRow(rows, guide);
        if (headerIndex < 0)
            return [];

        var columns = MapColumns(rows[headerIndex], guide);
        var start = headerIndex + 1;

        var list = new List<ImportedSugarReading>();
        for (var i = start; i < rows.Count && list.Count < MaxReadings; i++)
        {
            var row = rows[i];
            if (TryReadingFromRow(row, columns, guide, statedKind, mmolContext, list, ref missingDate))
                continue;
            TryReadingFromLooseRow(row, guide, statedKind, mmolContext, list, ref missingDate);
        }

        return list;
    }

    private static List<ImportedSugarReading> TryFreeText(
        string body,
        BloodPressureImportGuide guide,
        SugarKind? statedKind,
        bool mmolContext,
        ref int missingDate)
    {
        var list = new List<ImportedSugarReading>();
        var lines = SplitLines(body);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (DobRegex.IsMatch(line) || LooksLikeBloodPressure(line))
                continue;

            var value = ReadGlucose(line, mmolContext);
            if (value is null)
                continue;

            var window = line;
            for (var j = i + 1; j < lines.Count; j++)
            {
                if (ReadGlucose(lines[j], mmolContext) is not null)
                    break;
                window += " " + lines[j];
            }

            var when = ReadWhen(window, guide) ?? ReadWhen(line, guide);
            AddReading(value.Value, ReadKind(window, statedKind), when, NotesFromLine(window), window, guide, list, ref missingDate);
            if (list.Count >= MaxReadings)
                break;
        }

        return list;
    }

    private static bool TryReadingFromMap(
        Dictionary<string, string> map,
        BloodPressureImportGuide guide,
        SugarKind? statedKind,
        bool mmolContext,
        List<ImportedSugarReading> list,
        ref int missingDate)
    {
        var raw = ReadNamed(map, ValueNames);
        var unit = ReadNamed(map, UnitNames);
        var value = ReadGlucose(string.Join(" ", new[] { raw, unit }.Where(item => !string.IsNullOrWhiteSpace(item))), mmolContext);
        if (value is null)
            return false;

        var when = ReadWhen(string.Join(" ", map.Values), guide)
            ?? CombineDateAndTime(ReadNamed(map, DateNames), ReadNamed(map, TimeNames), guide);
        var kindText = ReadNamed(map, KindNames) ?? string.Join(" ", map.Values);
        var notes = ReadNamed(map, NoteNames);
        AddReading(value.Value, ReadKind(kindText, statedKind), when, notes, string.Join(" ", map.Values), guide, list, ref missingDate);
        return true;
    }

    private static bool TryReadingFromRow(
        IReadOnlyList<string> row,
        Dictionary<string, int> columns,
        BloodPressureImportGuide guide,
        SugarKind? statedKind,
        bool mmolContext,
        List<ImportedSugarReading> list,
        ref int missingDate)
    {
        string Cell(string role) =>
            columns.TryGetValue(role, out var index) && index >= 0 && index < row.Count ? row[index] : "";

        var value = ReadGlucose(string.Join(" ", new[] { Cell("value"), Cell("unit") }), mmolContext);
        if (value is null)
            return false;

        var when = CombineDateAndTime(Cell("when").Length > 0 ? Cell("when") : Cell("date"), Cell("time"), guide)
            ?? ReadWhen(string.Join(" ", row), guide);
        AddReading(value.Value, ReadKind(Cell("kind").Length > 0 ? Cell("kind") : string.Join(" ", row), statedKind), when, Cell("notes"), string.Join(" ", row), guide, list, ref missingDate);
        return true;
    }

    private static void TryReadingFromLooseRow(
        IReadOnlyList<string> row,
        BloodPressureImportGuide guide,
        SugarKind? statedKind,
        bool mmolContext,
        List<ImportedSugarReading> list,
        ref int missingDate)
    {
        var joined = string.Join(" ", row);
        if (LooksLikeBloodPressure(joined))
            return;

        var value = ReadGlucose(joined, mmolContext);
        if (value is null)
            return;

        AddReading(value.Value, ReadKind(joined, statedKind), ReadWhen(joined, guide), NotesFromLine(joined), joined, guide, list, ref missingDate);
    }

    private static void AddReading(
        decimal value,
        SugarKind kind,
        DateTime? recordedAt,
        string? fileNotes,
        string? clockText,
        BloodPressureImportGuide guide,
        List<ImportedSugarReading> list,
        ref int missingDate)
    {
        var clock = ReadClock(clockText);
        var when = recordedAt;
        if (when is null || when.Value.TimeOfDay == TimeSpan.Zero)
            when = guide.Combine(when ?? guide.DocumentDate, clock) ?? when ?? guide.StatedWhen;
        if (when is null || when == default)
        {
            missingDate++;
            return;
        }

        if (when.Value.TimeOfDay == TimeSpan.Zero && guide.StatedWhen is DateTime stated && stated.TimeOfDay != TimeSpan.Zero)
            when = when.Value.Date + stated.TimeOfDay;

        var notes = guide.ResolveNotes(fileNotes);
        list.Add(new ImportedSugarReading(value, kind, when.Value, notes));
    }

    private static List<ImportedSugarReading> ApplyDocumentDate(
        string body,
        List<ImportedSugarReading> found,
        BloodPressureImportGuide guide,
        SugarKind? statedKind,
        bool mmolContext,
        ref int missingDate)
    {
        if (found.Count > 0 || missingDate == 0)
            return found;

        var recovered = guide.DocumentDate ?? guide.StatedWhen ?? FindDocumentDate(body, guide, null);
        if (recovered is null)
            return found;

        missingDate = 0;
        var retryMissing = 0;
        var recoveredGuide = guide.WithStatedWhen(recovered.Value);
        var retry = TryFreeText(body, recoveredGuide, statedKind, mmolContext, ref retryMissing);
        if (retry.Count == 0)
            retry = TryTable(body, recoveredGuide, statedKind, mmolContext, ref retryMissing);
        missingDate = retryMissing;
        return retry;
    }

    private static readonly Regex DateOrClockRegex = new(
        @"\b(?:\d{4}-\d{1,2}-\d{1,2}|\d{1,2}/\d{1,2}/\d{2,4}|\d{1,2}:\d{2}(?::\d{2})?\s*(?:[APap][Mm])?)\b",
        RegexOptions.Compiled);

    private static decimal? ReadGlucose(string? text, bool mmolContext)
    {
        if (string.IsNullOrWhiteSpace(text) || LooksLikeBloodPressure(text))
            return null;

        decimal? withoutUnit = null;
        foreach (Match match in GlucoseRegex.Matches(text))
        {
            if (!decimal.TryParse(match.Groups["value"].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var raw))
                continue;
            var after = match.Index + match.Length;
            if ((match.Index > 0 && char.IsDigit(text[match.Index - 1]))
                || (after < text.Length && char.IsDigit(text[after]))
                || LooksLikeDateOrClockFragment(text, match))
                continue;

            var unit = match.Groups["unit"].Value;
            var mmol = mmolContext || unit.Contains("mmol", StringComparison.OrdinalIgnoreCase);
            if (mmol)
            {
                if (raw is < 1.1m or > 44.4m)
                    continue;
                return Math.Round(raw * MmolToMgDl, 1, MidpointRounding.AwayFromZero);
            }

            if (raw is < 20m or > 800m)
                continue;
            if (!string.IsNullOrWhiteSpace(unit))
                return raw;
            withoutUnit ??= raw;
        }

        return withoutUnit;
    }

    private static bool LooksLikeDateOrClockFragment(string text, Match match)
    {
        if (!string.IsNullOrWhiteSpace(match.Groups["unit"].Value))
            return false;

        foreach (Match stamp in DateOrClockRegex.Matches(text))
        {
            if (match.Index >= stamp.Index && match.Index < stamp.Index + stamp.Length)
                return true;
        }

        var after = match.Index + match.Length;
        if (after < text.Length && text[after] is '/' or '-' or ':')
            return true;
        if (match.Index > 0 && text[match.Index - 1] is '/' or '-' or ':')
            return true;
        return false;
    }

    private static SugarKind ReadKind(string? text, SugarKind? statedKind)
    {
        var match = KindRegex.Match(text ?? "");
        if (match.Success)
        {
            var kind = Regex.Replace(match.Groups["kind"].Value, @"[\s\-]", "").ToLowerInvariant();
            return kind switch
            {
                "fasting" => SugarKind.Fasting,
                "beforemeal" or "premeal" or "preprandial" or "ac" => SugarKind.BeforeMeal,
                "aftermeal" or "postmeal" or "postprandial" or "pc" => SugarKind.AfterMeal,
                _ => SugarKind.Random
            };
        }

        return statedKind ?? SugarKind.Random;
    }

    private static SugarKind? ReadStatedKind(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        if (Regex.IsMatch(text, @"\b(?:all|every|each)\b.{0,40}\bfasting\b|\btype\s+(?:is|=)\s+fasting\b|\buse\s+fasting\b", RegexOptions.IgnoreCase))
            return SugarKind.Fasting;
        if (Regex.IsMatch(text, @"\b(?:all|every|each)\b.{0,40}\b(?:before\s*meal|pre[-\s]?meal)\b|\btype\s+(?:is|=)\s+before\s*meal\b", RegexOptions.IgnoreCase))
            return SugarKind.BeforeMeal;
        if (Regex.IsMatch(text, @"\b(?:all|every|each)\b.{0,40}\b(?:after\s*meal|post[-\s]?meal)\b|\btype\s+(?:is|=)\s+after\s*meal\b", RegexOptions.IgnoreCase))
            return SugarKind.AfterMeal;
        if (Regex.IsMatch(text, @"\b(?:all|every|each)\b.{0,40}\brandom\b|\btype\s+(?:is|=)\s+random\b", RegexOptions.IgnoreCase))
            return SugarKind.Random;
        return null;
    }

    private static bool WantsMmol(string? text) =>
        !string.IsNullOrWhiteSpace(text) &&
        Regex.IsMatch(text, @"\bmmol(?:\s*/\s*l)?\b", RegexOptions.IgnoreCase);

    private static DateTime? ReadWhen(string text, BloodPressureImportGuide guide)
    {
        if (DobRegex.IsMatch(text))
            return null;
        var parsed = BloodPressureFileParser.FindWhen(text, guide.DateOrder);
        if (parsed is DateTime when && when.TimeOfDay == TimeSpan.Zero)
        {
            var clock = Regex.Match(text, @"\b(?<hour>[01]?\d|2[0-3]):(?<minute>[0-5]\d)(?::[0-5]\d)?\s*(?<ampm>[APap][Mm])?\b");
            if (clock.Success
                && int.TryParse(clock.Groups["hour"].Value, out var hour)
                && int.TryParse(clock.Groups["minute"].Value, out var minute))
            {
                var ampm = clock.Groups["ampm"].Value;
                if (ampm.StartsWith("P", StringComparison.OrdinalIgnoreCase) && hour < 12)
                    hour += 12;
                if (ampm.StartsWith("A", StringComparison.OrdinalIgnoreCase) && hour == 12)
                    hour = 0;
                if (hour is >= 0 and <= 23)
                    return when.Date + new TimeSpan(hour, minute, 0);
            }
        }

        return parsed;
    }

    private static bool LooksLikeBloodPressure(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        foreach (Match match in BloodPressurePair.Matches(text))
        {
            var parts = match.Value.Split('/');
            if (parts.Length != 2
                || !int.TryParse(parts[0].Trim(), out var systolic)
                || !int.TryParse(parts[1].Trim(), out var diastolic))
                continue;
            if (systolic is >= 70 and <= 250 && diastolic is >= 40 and <= 150 && systolic > diastolic)
                return true;
        }

        return false;
    }

    private static TimeSpan? ReadClock(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || DobRegex.IsMatch(text))
            return null;

        var clock = Regex.Match(text, @"\b(?<hour>[01]?\d|2[0-3]):(?<minute>[0-5]\d)(?::[0-5]\d)?\s*(?<ampm>[APap][Mm])?\b");
        if (!clock.Success
            || !int.TryParse(clock.Groups["hour"].Value, out var hour)
            || !int.TryParse(clock.Groups["minute"].Value, out var minute))
            return null;

        var ampm = clock.Groups["ampm"].Value;
        if (ampm.StartsWith("P", StringComparison.OrdinalIgnoreCase) && hour < 12)
            hour += 12;
        if (ampm.StartsWith("A", StringComparison.OrdinalIgnoreCase) && hour == 12)
            hour = 0;
        return hour is >= 0 and <= 23 ? new TimeSpan(hour, minute, 0) : null;
    }

    private static DateTime? CombineDateAndTime(string? date, string? time, BloodPressureImportGuide guide)
    {
        var joined = string.Join(" ", new[] { date, time }.Where(value => !string.IsNullOrWhiteSpace(value)));
        return string.IsNullOrWhiteSpace(joined) ? null : ReadWhen(joined, guide);
    }

    private static DateTime? FindDocumentDate(string body, BloodPressureImportGuide guide, string? fileName)
    {
        if (guide.StatedWhen is DateTime stated)
            return stated.Date;

        var days = new HashSet<DateTime>();
        foreach (var line in SplitLines(body))
        {
            if (DobRegex.IsMatch(line))
                continue;
            if (BloodPressureFileParser.FindWhen(line, guide.DateOrder) is DateTime when)
                days.Add(when.Date);
        }

        if (days.Count == 1)
            return days.First();

        return FileNameDate(fileName);
    }

    private static string? NotesFromLine(string line)
    {
        var cleaned = KindRegex.Replace(line, " ");
        cleaned = GlucoseRegex.Replace(cleaned, " ");
        cleaned = Regex.Replace(cleaned, @"\b(?:\d{4}-\d{1,2}-\d{1,2}|\d{1,2}/\d{1,2}/\d{2,4}|\d{1,2}:\d{2}(?::\d{2})?\s*(?:[APap][Mm])?)\b", " ");
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim(' ', ',', ';', '|', '-');
        return cleaned.Length >= 2 ? cleaned : null;
    }

    private static int FindHeaderRow(List<List<string>> rows, BloodPressureImportGuide guide)
    {
        for (var i = 0; i < Math.Min(rows.Count, 12); i++)
        {
            var mapped = MapColumns(rows[i], guide);
            if (mapped.ContainsKey("value") && (mapped.ContainsKey("when") || mapped.ContainsKey("date") || mapped.ContainsKey("kind") || mapped.ContainsKey("time")))
                return i;
        }

        return -1;
    }

    private static Dictionary<string, int> MapColumns(IReadOnlyList<string> header, BloodPressureImportGuide guide)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < header.Count; i++)
        {
            var role = guide.RoleForHeader(header[i]) ?? RoleFromName(header[i]);
            if (role is null || map.ContainsKey(role))
                continue;
            map[role] = i;
        }

        return map;
    }

    private static string? RoleFromName(string? header)
    {
        var name = NormalizeName(header);
        if (ValueNames.Contains(name)) return "value";
        if (KindNames.Contains(name)) return "kind";
        if (DateNames.Contains(name)) return name is "date" ? "date" : "when";
        if (TimeNames.Contains(name)) return "time";
        if (NoteNames.Contains(name)) return "notes";
        if (UnitNames.Contains(name)) return "unit";
        return null;
    }

    private static string? ReadNamed(Dictionary<string, string> map, string[] names)
    {
        foreach (var name in names)
        {
            if (map.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value))
                return value;
        }

        return null;
    }

    private static Dictionary<string, string> ToMap(JsonElement element)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                continue;
            map[NormalizeName(property.Name)] = property.Value.ToString();
        }

        return map;
    }

    private static List<ImportedSugarReading> Deduplicate(IEnumerable<ImportedSugarReading> readings) =>
        readings
            .GroupBy(item => (item.RecordedAt, item.Value, item.Kind))
            .Select(group => group.First())
            .OrderBy(item => item.RecordedAt)
            .Take(MaxReadings)
            .ToList();

    private static List<string> SplitLines(string body) =>
        body.Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

    private static char DetectDelimiter(List<string> lines)
    {
        var sample = string.Join('\n', lines.Take(8));
        if (sample.Contains('\t')) return '\t';
        var commas = sample.Count(ch => ch == ',');
        var semis = sample.Count(ch => ch == ';');
        if (commas >= semis && commas > 0) return ',';
        if (semis > 0) return ';';
        return '\0';
    }

    private static List<string> SplitRow(string line, char delimiter)
    {
        if (delimiter == '\0')
            return Regex.Split(line.Trim(), @"\s{2,}|\s*\|\s*").Where(part => part.Length > 0).ToList();

        var cells = new List<string>();
        var current = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var ch in line)
        {
            if (ch == '"')
            {
                quoted = !quoted;
                continue;
            }

            if (ch == delimiter && !quoted)
            {
                cells.Add(current.ToString().Trim());
                current.Clear();
                continue;
            }

            current.Append(ch);
        }

        cells.Add(current.ToString().Trim());
        return cells;
    }

    private static string NormalizeName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";
        return new string(value.Trim().ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    }
}
