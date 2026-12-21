using System.Text.RegularExpressions;

namespace MedicalManager.Data;

internal enum BloodPressureDateOrder
{
    Auto,
    MonthDay,
    DayMonth,
    YearMonth
}

internal sealed class BloodPressureImportGuide
{
    private static readonly Regex SkipRegex = new(
        @"skip\s+(?:the\s+)?(?:first\s+)?(\d+)\s+(?:lines?|rows?)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AliasRegex = new(
        @"(?:\b(?:use|take|treat|map)\s+)?[""']?(?<label>[A-Za-z][A-Za-z0-9 _/\-]{0,40}?)[""']?\s+(?:as|is|=)\s+(?<role>systolic|diastolic|pulse|heart\s*rate|glucose|blood\s*sugar|sugar|bg|value|type|kind|meal|date|time|when|notes?)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RoleFirstRegex = new(
        @"(?<role>systolic|diastolic|pulse|heart\s*rate|glucose|blood\s*sugar|sugar|bg|value|type|kind|meal|date|time|when|notes?)\s+(?:is|from|column|=)\s+[""']?(?<label>[A-Za-z][A-Za-z0-9 _/\-]{0,40})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public string Combined { get; }
    public int SkipRows { get; }
    public BloodPressureDateOrder DateOrder { get; }
    public DateTime? StatedWhen { get; }
    public DateTime? DocumentDate { get; }
    public TimeSpan? SessionStart { get; }
    public TimeSpan? SessionEnd { get; }
    public DateTime? OnlyOn { get; }
    public DateTime? OnOrAfter { get; }
    public DateTime? OnOrBefore { get; }
    public IReadOnlyDictionary<string, string> ColumnRoles { get; }
    public bool UseFileCommentsAsNotes { get; }
    public bool LeaveNotesBlank { get; }
    public string? StatedNotes { get; }

    private BloodPressureImportGuide(
        string combined,
        int skipRows,
        BloodPressureDateOrder dateOrder,
        DateTime? statedWhen,
        DateTime? documentDate,
        TimeSpan? sessionStart,
        TimeSpan? sessionEnd,
        DateTime? onlyOn,
        DateTime? onOrAfter,
        DateTime? onOrBefore,
        Dictionary<string, string> columnRoles,
        bool useFileCommentsAsNotes,
        bool leaveNotesBlank,
        string? statedNotes)
    {
        Combined = combined;
        SkipRows = skipRows;
        DateOrder = dateOrder;
        StatedWhen = statedWhen;
        DocumentDate = documentDate;
        SessionStart = sessionStart;
        SessionEnd = sessionEnd;
        OnlyOn = onlyOn;
        OnOrAfter = onOrAfter;
        OnOrBefore = onOrBefore;
        ColumnRoles = columnRoles;
        UseFileCommentsAsNotes = useFileCommentsAsNotes;
        LeaveNotesBlank = leaveNotesBlank;
        StatedNotes = statedNotes;
    }

    public static BloodPressureImportGuide From(string? instruction, string? sourceNotes)
    {
        var combined = string.Join('\n', new[] { instruction, sourceNotes }.Where(value => !string.IsNullOrWhiteSpace(value)));
        var skip = 0;
        var skipMatch = SkipRegex.Match(combined);
        if (skipMatch.Success && int.TryParse(skipMatch.Groups[1].Value, out var count))
            skip = Math.Clamp(count, 0, 50);

        var dateOrder = BloodPressureDateOrder.Auto;
        if (Regex.IsMatch(combined, @"\b(?:dd\s*[/\-]\s*mm|day\s*[/\-]\s*month|day\s+first|european)\b", RegexOptions.IgnoreCase))
            dateOrder = BloodPressureDateOrder.DayMonth;
        else if (Regex.IsMatch(combined, @"\b(?:mm\s*[/\-]\s*dd|month\s*[/\-]\s*day|month\s+first|us\s+dates?)\b", RegexOptions.IgnoreCase))
            dateOrder = BloodPressureDateOrder.MonthDay;
        else if (Regex.IsMatch(combined, @"\b(?:yyyy\s*[/\-]\s*mm\s*[/\-]\s*dd|year\s+first|iso\s+dates?)\b", RegexOptions.IgnoreCase))
            dateOrder = BloodPressureDateOrder.YearMonth;

        var roles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        CollectRoles(AliasRegex, combined, roles);
        CollectRoles(RoleFirstRegex, combined, roles);

        DateTime? statedWhen = BloodPressureFileParser.FindWhen(combined, dateOrder);
        DateTime? onlyOn = null;
        DateTime? onOrAfter = null;
        DateTime? onOrBefore = null;

        if (Regex.IsMatch(combined, @"\bonly\b", RegexOptions.IgnoreCase) && statedWhen is DateTime only)
            onlyOn = only.Date;
        if (Regex.IsMatch(combined, @"\b(?:on or after|after|since)\b", RegexOptions.IgnoreCase) && statedWhen is DateTime after)
            onOrAfter = after;
        if (Regex.IsMatch(combined, @"\b(?:on or before|before|until|through)\b", RegexOptions.IgnoreCase) && statedWhen is DateTime before)
            onOrBefore = before;

        if (onlyOn is not null || onOrAfter is not null || onOrBefore is not null)
            statedWhen = null;

        var leaveBlank = WantsBlankNotes(combined);
        var notesPrefix = leaveBlank ? null : ReadNotesPrefix(combined);
        var useComments = !leaveBlank && (WantsFileCommentsAsNotes(combined) || notesPrefix is not null);
        var statedNotes = leaveBlank ? null : notesPrefix ?? ReadStatedNotes(combined);
        if (!useComments && LooksLikeCommentSource(statedNotes))
        {
            useComments = true;
            statedNotes = null;
        }

        if (!leaveBlank && !useComments && string.IsNullOrWhiteSpace(statedNotes) && MentionsNotesField(combined))
            useComments = true;
        if (!leaveBlank && notesPrefix is not null)
            useComments = true;

        return new BloodPressureImportGuide(combined, skip, dateOrder, statedWhen, statedWhen?.Date, null, null, onlyOn, onOrAfter, onOrBefore, roles, useComments, leaveBlank, statedNotes);
    }

    public BloodPressureImportGuide WithStatedWhen(DateTime when) =>
        new(Combined, SkipRows, DateOrder, when, DocumentDate ?? when.Date, SessionStart, SessionEnd, OnlyOn, OnOrAfter, OnOrBefore, ColumnRoles.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase), UseFileCommentsAsNotes, LeaveNotesBlank, StatedNotes);

    public BloodPressureImportGuide WithDocumentContext(DateTime? documentDate, TimeSpan? sessionStart, TimeSpan? sessionEnd) =>
        new(Combined, SkipRows, DateOrder, StatedWhen, documentDate ?? DocumentDate, sessionStart ?? SessionStart, sessionEnd ?? SessionEnd, OnlyOn, OnOrAfter, OnOrBefore, ColumnRoles.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase), UseFileCommentsAsNotes, LeaveNotesBlank, StatedNotes);

    public string? ResolveNotes(string? fileNotes, string? submittedBy = null)
    {
        if (LeaveNotesBlank)
            return null;

        var source = string.IsNullOrWhiteSpace(fileNotes) ? null : CleanSourceNote(fileNotes);
        var prefix = ExpandNotesTemplate(StatedNotes, submittedBy, source);
        if (source is not null && AlreadyHasNotesPrefix(source, prefix))
            return TrimNote(source);

        var additional = source is null ? null : StartAsSentence(source);
        if (!string.IsNullOrWhiteSpace(prefix) && additional is not null && UseFileCommentsAsNotes)
            return TrimNote($"{EndAsSentence(prefix)} {additional}");
        if (!string.IsNullOrWhiteSpace(prefix))
            return TrimNote(EndAsSentence(prefix));
        if (additional is not null)
            return TrimNote(additional);
        return source;
    }

    public bool MentionsEntryNotes =>
        LeaveNotesBlank || UseFileCommentsAsNotes || !string.IsNullOrWhiteSpace(StatedNotes) || MentionsNotesField(Combined);

    private static bool WantsBlankNotes(string text) =>
        Regex.IsMatch(text, @"\bnotes?(?:\s+field)?\b.{0,30}\b(?:blank|empty|none|omit|leave\s+(?:it\s+)?(?:blank|empty))\b|\b(?:leave|keep)\s+(?:the\s+)?notes?(?:\s+field)?\s+(?:blank|empty)\b", RegexOptions.IgnoreCase);

    private static bool WantsFileCommentsAsNotes(string text) =>
        Regex.IsMatch(text, @"\b(?:comments?|events?(?:\s*(?:and|&)\s*comments?)?|remarks?)\b.{0,50}\bnotes?\b|\bnotes?\b.{0,50}\b(?:comments?|events?|remarks?)\b", RegexOptions.IgnoreCase);

    private static bool MentionsNotesField(string text) =>
        Regex.IsMatch(text, @"\bnotes?(?:\s+field)?(?:\s+of\s+(?:the\s+)?(?:entry|reading))?\b", RegexOptions.IgnoreCase);

    private static bool LooksLikeCommentSource(string? text) =>
        !string.IsNullOrWhiteSpace(text) &&
        Regex.IsMatch(text, @"\b(?:comments?|events?|remarks?|each row|the sheet|the file|the source)\b", RegexOptions.IgnoreCase);

    private static string? ReadNotesPrefix(string text)
    {
        var match = Regex.Match(
            text,
            @"(?:(?:the\s+)?(?:entry\s+)?notes?(?:\s+(?:field|section))?(?:\s+of\s+(?:the\s+)?(?:entry|reading))?\s+(?:should|must|shall|will)\s+(?:start|begin)\s+with|(?:start|begin|prefix)\s+(?:the\s+)?(?:entry\s+)?notes?(?:\s+(?:field|section))?\s+with)\s+(?:the\s+)?(?:text|words?|phrase)?\s*:?\s*",
            RegexOptions.IgnoreCase);
        if (!match.Success)
            return null;

        return CleanNotesTemplate(ExtractNotesTemplate(text[(match.Index + match.Length)..]));
    }

    private static string? ExtractNotesTemplate(string remainder)
    {
        var text = (remainder ?? "").TrimStart();
        if (text.Length == 0)
            return null;

        if (text[0] is '"' or '\'')
        {
            var quote = text[0];
            var end = text.IndexOf(quote, 1);
            if (end > 1)
                return text[1..end];
        }

        var lineEnd = text.IndexOfAny(['\r', '\n']);
        var line = lineEnd >= 0 ? text[..lineEnd] : text;
        var cut = FindNotesTemplateEnd(line);
        var template = line[..cut].Trim();
        return template.Length >= 2 ? template : null;
    }

    private static int FindNotesTemplateEnd(string line)
    {
        var angle = 0;
        var square = 0;
        var brace = 0;
        var inQuote = false;
        var quote = '\0';

        for (var i = 0; i < line.Length; i++)
        {
            var current = line[i];
            if (inQuote)
            {
                if (current == quote)
                    inQuote = false;
                continue;
            }

            if (current is '"' or '\'')
            {
                inQuote = true;
                quote = current;
                continue;
            }

            if (current == '<') angle++;
            else if (current == '>' && angle > 0) angle--;
            else if (current == '[') square++;
            else if (current == ']' && square > 0) square--;
            else if (current == '{') brace++;
            else if (current == '}' && brace > 0) brace--;

            if (angle + square + brace > 0)
                continue;

            if (current is '.' or '!' or '?' && i + 1 < line.Length && char.IsWhiteSpace(line[i + 1]))
            {
                var rest = line[(i + 1)..].TrimStart();
                if (rest.Length > 0 && char.IsLetter(rest[0]))
                    return i;
            }

            if (current is '>' or ']' or '}' && i + 1 < line.Length && char.IsWhiteSpace(line[i + 1]))
            {
                var rest = line[(i + 1)..].TrimStart();
                if (LooksLikeNextInstructionSentence(rest))
                    return i + 1;
            }
        }

        return line.Length;
    }

    private static bool LooksLikeNextInstructionSentence(string rest) =>
        Regex.IsMatch(
            rest,
            @"^(?:note|do not|don't|dates?|use|each|the file|the sheet|never|if|put|comments?|so there|this|please|make sure|ensure|there should|all the values|no missing)\b",
            RegexOptions.IgnoreCase);

    private static string? CleanNotesTemplate(string? value)
    {
        var note = (value ?? "").Trim().Trim('.', ';', ',', '"', '\'');
        note = Regex.Replace(note, @"^(?:the\s+)?(?:text|words?|phrase)\s*:?\s*", "", RegexOptions.IgnoreCase).Trim();
        note = StripLaterInstructionSentences(note);
        return note.Length >= 2 ? note : null;
    }

    private static string StripLaterInstructionSentences(string note)
    {
        var cut = FindNotesTemplateEnd(note);
        var trimmed = cut < note.Length ? note[..cut].Trim().TrimEnd('.', ';', ',', ' ') : note;
        trimmed = Regex.Replace(
            trimmed,
            @"\s+(?:note the file|so there should be no missing|there should be no missing)\b.*$",
            "",
            RegexOptions.IgnoreCase).Trim();
        return trimmed;
    }

    private string? ExpandNotesTemplate(string? template, string? submittedBy, string? comments)
    {
        if (string.IsNullOrWhiteSpace(template))
            return null;

        var expanded = Regex.Replace(template, @"[<\[\{]\s*(?<name>[^>\]\}]+?)\s*[>\]\}]", match =>
        {
            var name = Regex.Replace(match.Groups["name"].Value, @"\s+", " ").Trim().ToLowerInvariant();
            if (name.Contains("submit") || name.Contains("staff") || name.Contains("nurse") || name.Contains("clinician") || name is "rn" or "pct")
                return submittedBy ?? "";
            if (name.Contains("comment") || name.Contains("event") || name.Contains("remark"))
                return comments ?? "";
            return "";
        });

        expanded = Regex.Replace(expanded, @"\s+", " ").Trim().Trim(':', '-', ' ');
        if (expanded.EndsWith(':'))
            expanded = expanded.TrimEnd(':', ' ');
        return string.IsNullOrWhiteSpace(expanded) ? null : expanded;
    }

    private bool AlreadyHasNotesPrefix(string notes, string? prefix)
    {
        if (!string.IsNullOrWhiteSpace(prefix) &&
            (notes.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
             || notes.StartsWith(EndAsSentence(prefix), StringComparison.OrdinalIgnoreCase)))
            return true;

        var lead = StaticNotesLead(StatedNotes);
        return !string.IsNullOrWhiteSpace(lead) && notes.StartsWith(lead, StringComparison.OrdinalIgnoreCase);
    }

    private static string? StaticNotesLead(string? template)
    {
        if (string.IsNullOrWhiteSpace(template))
            return null;

        var lead = Regex.Replace(template, @"[<\[\{][^>\]\}]+[>\]\}]", " ");
        lead = Regex.Replace(lead, @"\s+", " ").Trim().Trim(':', '-', ' ');
        return lead.Length >= 2 ? lead : null;
    }

    private static string EndAsSentence(string text)
    {
        var trimmed = text.Trim();
        return trimmed.EndsWith('.') || trimmed.EndsWith('!') || trimmed.EndsWith('?')
            ? trimmed
            : trimmed + ".";
    }

    private static string StartAsSentence(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
            return trimmed;

        var chars = trimmed.ToCharArray();
        chars[0] = char.ToUpperInvariant(chars[0]);
        var sentence = new string(chars).Trim();
        return EndAsSentence(sentence);
    }

    private static string? ReadStatedNotes(string text)
    {
        var patterns = new[]
        {
            @"(?:the\s+)?notes?(?:\s+field)?(?:\s+of\s+(?:the\s+)?(?:entry|reading))?\s+(?:should\s+be|must\s+be|shall\s+be|will\s+be|should\s+contain|must\s+contain|should\s+say|must\s+say|is|are|=|:)\s+[""']?(?<note>[^""'\r\n]{2,240}?)[""']?(?=(?:\.\s+(?:do not|don't|dates?|use|each|the file|never|if)\b)|$|\r|\n)",
            @"(?:put|write|save|store|use)\s+[""']?(?<note>[^""'\r\n]{2,240}?)[""']?\s+(?:in|into|as|for)\s+(?:the\s+)?notes?(?:\s+field)?",
            @"(?:set|fill)\s+(?:the\s+)?notes?(?:\s+field)?\s+(?:to|with)\s+[""']?(?<note>[^""'\r\n]{2,240}?)[""']?(?=(?:\.\s+)|$|\r|\n)",
            @"(?:for|in)\s+(?:the\s+)?notes?(?:\s+field)?\s*[,:]?\s+(?:use|put|write)\s+[""']?(?<note>[^""'\r\n]{2,240}?)[""']?(?=(?:\.\s+)|$|\r|\n)"
        };

        foreach (var pattern in patterns)
        {
            var match = Regex.Match(text, pattern, RegexOptions.IgnoreCase);
            if (!match.Success)
                continue;

            var captured = ExtractNotesTemplate(match.Groups["note"].Value) ?? match.Groups["note"].Value;
            var note = CleanStatedNote(StripLaterInstructionSentences(captured));
            if (note is not null)
                return note;
        }

        return null;
    }

    private static string? CleanStatedNote(string? value)
    {
        var note = (value ?? "").Trim().Trim('.', ';', ',', '"', '\'');
        note = Regex.Replace(note, @"^(?:the\s+)?(?:text|words?|phrase)\s+", "", RegexOptions.IgnoreCase).Trim();
        if (note.Length < 2 || LooksLikeCommentSource(note))
            return null;
        if (Regex.IsMatch(note, @"\b(?:mm\s*/\s*dd|dd\s*/\s*mm|systolic|diastolic|pulse|mmhg|treatment date|column)\b", RegexOptions.IgnoreCase))
            return null;
        return note;
    }

    private static string? CleanSourceNote(string notes)
    {
        var cleaned = Regex.Replace(notes, @"\s+", " ").Trim().Trim('|', '-', ' ');
        return string.IsNullOrWhiteSpace(cleaned) ? null : cleaned;
    }

    private static string TrimNote(string notes) =>
        notes.Length <= 400 ? notes : notes[..400];

    public DateTime? Combine(DateTime? recordedAt, TimeSpan? rowTime)
    {
        if (recordedAt is DateTime when && when.TimeOfDay != TimeSpan.Zero)
            return AllowsSession(when.TimeOfDay) ? when : null;

        var date = recordedAt?.Date ?? DocumentDate ?? StatedWhen?.Date;
        var time = rowTime ?? (StatedWhen is DateTime stated && stated.TimeOfDay != TimeSpan.Zero ? stated.TimeOfDay : null);
        if (date is null || time is null)
            return recordedAt is DateTime dateOnly && dateOnly.TimeOfDay == TimeSpan.Zero && rowTime is null
                ? dateOnly
                : recordedAt;

        if (!AllowsSession(time.Value))
            return null;

        return date.Value.Date + time.Value;
    }

    internal bool AllowsSession(TimeSpan time)
    {
        if (SessionStart is TimeSpan start && SessionEnd is TimeSpan end)
        {
            if (start <= end)
                return time >= start.Add(TimeSpan.FromMinutes(-20)) && time <= end.Add(TimeSpan.FromMinutes(20));
            return time >= start.Add(TimeSpan.FromMinutes(-20)) || time <= end.Add(TimeSpan.FromMinutes(20));
        }

        return true;
    }

    public bool Allows(DateTime recordedAt)
    {
        if (OnlyOn is DateTime day && recordedAt.Date != day)
            return false;
        if (OnOrAfter is DateTime after && recordedAt < after)
            return false;
        if (OnOrBefore is DateTime before && recordedAt > before)
            return false;
        return true;
    }

    public string? RoleForHeader(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
            return null;

        var trimmed = header.Trim();
        if (ColumnRoles.TryGetValue(trimmed, out var role))
            return role;

        var normalized = Normalize(trimmed);
        foreach (var pair in ColumnRoles)
        {
            if (Normalize(pair.Key) == normalized)
                return pair.Value;
        }

        if (!string.IsNullOrWhiteSpace(Combined) && Combined.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
        {
            if (normalized.Contains("diastolic") || normalized is "dia" or "dbp")
                return "dia";
            if (normalized.Contains("systolic") || normalized is "sys" or "sbp")
                return "sys";
            if (normalized.Contains("pulse") || normalized.Contains("heart"))
                return "pulse";
            if (normalized.Contains("date") || normalized.Contains("time") || normalized is "when")
                return "when";
            if (normalized.Contains("note") || normalized.Contains("comment") || normalized.Contains("remark") || normalized.Contains("event"))
                return "notes";
            if (normalized.Contains("glucose") || normalized is "bg" or "sugar" or "bloodsugar" or "value")
                return "value";
            if (normalized is "type" or "kind" or "meal")
                return "kind";
        }

        return null;
    }

    private static void CollectRoles(Regex regex, string text, Dictionary<string, string> roles)
    {
        foreach (Match match in regex.Matches(text))
        {
            var label = CleanLabel(match.Groups["label"].Value);
            var role = NormalizeRole(match.Groups["role"].Value);
            if (label.Length < 1 || role is null)
                continue;
            roles[label] = role;
        }
    }

    private static string CleanLabel(string? value)
    {
        var label = (value ?? "").Trim().Trim('"', '\'');
        label = Regex.Replace(label, @"^(?:please\s+)?(?:use|take|treat|map)\s+", "", RegexOptions.IgnoreCase).Trim();
        label = Regex.Replace(label, @"^(?:the\s+)?(?:column|field|header)\s+", "", RegexOptions.IgnoreCase).Trim();
        return label;
    }

    private static string? NormalizeRole(string role)
    {
        var value = Normalize(role);
        if (value.Contains("diastolic")) return "dia";
        if (value.Contains("systolic")) return "sys";
        if (value.Contains("pulse") || value.Contains("heartrate")) return "pulse";
        if (value.Contains("glucose") || value is "bg" or "sugar" or "bloodsugar" or "value") return "value";
        if (value is "type" or "kind" or "meal") return "kind";
        if (value is "date") return "date";
        if (value is "time") return "time";
        if (value is "when") return "when";
        if (value.Contains("note")) return "notes";
        return null;
    }

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";
        return new string(value.Trim().ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    }
}
