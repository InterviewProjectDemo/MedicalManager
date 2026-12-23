using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace MedicalManager.Data;

public sealed record BloodPressureImportRequest(
    string? Instruction,
    string? SourceKind,
    string? FileName,
    string? FileLocation,
    string? SourceNotes,
    string? PastedText,
    byte[]? FileBytes,
    string? ContentType,
    byte[]? PastedImageBytes = null,
    string? PastedImageType = null,
    string? FolderFileType = null,
    DateTime? FilesFrom = null,
    DateTime? FilesTo = null);

public sealed record BloodPressureImportPreview(
    IReadOnlyList<ImportedBloodPressureReading> Readings,
    string Summary,
    string? Warning,
    string? FileName,
    string? FileLocation);

public sealed record BloodPressureImportResult(int Saved, int Skipped, string Message, int Updated = 0);

public sealed record UploadedFolderFile(string Name, DateTime LastModified, byte[] Bytes);

public sealed class PickedFolderFile
{
    public int Index { get; set; }
    public string Name { get; set; } = "";
    public long Size { get; set; }
    public long LastModified { get; set; }
}

public sealed record BloodPressureImportProgress(
    int Current,
    int Total,
    string Message,
    int Saved = 0,
    int Updated = 0,
    int Skipped = 0);

public sealed class BloodPressureImportService(
    IHttpClientFactory httpFactory,
    IOptions<ResourceSearchOptions> options,
    IConfiguration configuration,
    IHostEnvironment environment,
    IWebHostEnvironment webHost,
    HealthRecordService records,
    ILogger<BloodPressureImportService> logger)
{
    public const int MaxBytes = 10 * 1024 * 1024;
    public const int MaxFolderFiles = 40;

    public async Task<BloodPressureImportPreview> PreviewAsync(
        BloodPressureImportRequest request,
        CancellationToken cancellationToken = default,
        IProgress<BloodPressureImportProgress>? progress = null)
    {
        if (LooksLikeFolderRequest(request))
            return await PreviewFolderAsync(request, cancellationToken, progress);

        progress?.Report(new BloodPressureImportProgress(0, 1, "Reading the file…"));
        var loaded = await LoadContentAsync(request, cancellationToken);
        var preview = await PreviewLoadedAsync(request, loaded, cancellationToken);
        progress?.Report(new BloodPressureImportProgress(1, 1, preview.Summary));
        return preview;
    }

    private async Task<BloodPressureImportPreview> PreviewLoadedAsync(
        BloodPressureImportRequest request,
        LoadedContent loaded,
        CancellationToken cancellationToken)
    {
        if (loaded.Error is not null)
            return new BloodPressureImportPreview([], loaded.Error, loaded.Error, loaded.FileName, loaded.Location);

        var parsed = BloodPressureFileParser.Analyze(loaded.Text, request.Instruction, request.SourceNotes, loaded.FileName ?? request.FileName);
        var readings = parsed.Readings.ToList();
        string? warning = null;

        if (readings.Count == 0 || NeedsAssistant(request, parsed, loaded))
        {
            var assisted = await AskAssistantAsync(request, loaded, cancellationToken);
            if (assisted.Count > 0)
                readings = KeepAccurate(assisted, request);
            else if (readings.Count == 0)
                warning = MissingDateWarning(parsed)
                    ?? (loaded.IsImage || loaded.Images.Count > 0
                        ? "The assistant could not read numbers from that picture or PDF. Try a clearer screenshot, or paste the readings."
                        : "No blood pressure readings were found. Add a clearer instruction, or check that the file has systolic and diastolic values.");
        }

        readings = KeepAccurate(readings, request);
        readings = ApplyInstructionNotes(readings, request);
        if (readings.Count == 0)
        {
            warning ??= MissingDateWarning(parsed) ?? "No readings found.";
            return new BloodPressureImportPreview(
                [],
                warning,
                warning,
                loaded.FileName,
                loaded.Location);
        }

        warning ??= MissingDateWarning(parsed);
        var summary = readings.Count == 1
            ? "Found 1 reading. Review the date, time, and numbers, then import."
            : $"Found {readings.Count} readings. Review the dates, times, and numbers, then import.";
        return new BloodPressureImportPreview(readings, summary, warning, loaded.FileName, loaded.Location);
    }

    private async Task<BloodPressureImportPreview> PreviewFolderAsync(
        BloodPressureImportRequest request,
        CancellationToken cancellationToken,
        IProgress<BloodPressureImportProgress>? progress = null)
    {
        if (NeedsFolderPicker(request.FileLocation))
        {
            var choose = "That folder is on your computer. Use Select folder to choose it.";
            return new BloodPressureImportPreview([], choose, choose, null, request.FileLocation);
        }

        var folder = ResolveFolderPath(request.FileLocation);
        if (folder is null)
            return new BloodPressureImportPreview([], "Type the folder location, such as C:\\Amma-Dialysis.", "Type the folder location, such as C:\\Amma-Dialysis.", null, request.FileLocation);

        if (IsBlockedPath(folder))
            return new BloodPressureImportPreview([], "That folder cannot be opened. Choose a folder of readings files.", "That folder cannot be opened. Choose a folder of readings files.", null, folder);

        if (!Directory.Exists(folder))
            return new BloodPressureImportPreview([], "No folder was found at that location. Check the folder location.", "No folder was found at that location. Check the folder location.", null, folder);

        List<string> files;
        try
        {
            files = ListFolderFiles(folder, request.FolderFileType, request.FilesFrom, request.FilesTo);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Blood pressure folder list failed.");
            return new BloodPressureImportPreview([], "That folder could not be opened. Check permission, or type the folder location again.", "That folder could not be opened. Check permission, or type the folder location again.", null, folder);
        }

        if (files.Count == 0)
        {
            var empty = request.FilesFrom is not null || request.FilesTo is not null
                ? "No files of that type were found in the folder for those dates. Clear the date range to read every matching file."
                : "No files of that type were found in the folder. Choose another file type, or check the folder location.";
            return new BloodPressureImportPreview([], empty, empty, null, folder);
        }

        var readings = new List<ImportedBloodPressureReading>();
        var warnings = new List<string>();
        var read = 0;
        var index = 0;
        foreach (var path in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            index++;
            progress?.Report(new BloodPressureImportProgress(
                index - 1,
                files.Count,
                $"Reading file {index} of {files.Count}: {Path.GetFileName(path)}"));
            await Task.Yield();
            var fileRequest = request with
            {
                SourceKind = "computer",
                FileName = Path.GetFileName(path),
                FileLocation = path,
                FileBytes = null,
                PastedText = null,
                PastedImageBytes = null
            };
            var loaded = await Task.Run(() => ReadLocalFile(path, Path.GetFileName(path)), cancellationToken);
            var preview = await PreviewLoadedAsync(fileRequest, loaded, cancellationToken);
            if (preview.Readings.Count == 0)
            {
                if (!string.IsNullOrWhiteSpace(preview.Warning))
                    warnings.Add($"{Path.GetFileName(path)}: {preview.Warning}");
                continue;
            }

            read++;
            readings.AddRange(preview.Readings);
            if (!string.IsNullOrWhiteSpace(preview.Warning))
                warnings.Add($"{Path.GetFileName(path)}: {preview.Warning}");
            progress?.Report(new BloodPressureImportProgress(
                index,
                files.Count,
                $"Read {index} of {files.Count} files. Found {readings.Count} readings so far."));
            await Task.Yield();
        }

        readings = readings
            .GroupBy(item => (item.RecordedAt, item.Systolic, item.Diastolic, item.Pulse))
            .Select(group => group.First())
            .OrderBy(item => item.RecordedAt)
            .Take(BloodPressureFileParser.MaxReadings)
            .ToList();

        if (readings.Count == 0)
        {
            var none = warnings.Count > 0
                ? "No readings were found in the matching files. " + warnings[0]
                : "No blood pressure readings were found in the matching files.";
            return new BloodPressureImportPreview([], none, none, null, folder);
        }

        var fileWord = read == 1 ? "file" : "files";
        var readingWord = readings.Count == 1 ? "reading" : "readings";
        var summary = $"Found {readings.Count} {readingWord} in {read} {fileWord}. Review the dates, times, and numbers, then import.";
        var warning = warnings.Count == 0 ? null : string.Join(" ", warnings.Take(3));
        if (files.Count >= MaxFolderFiles)
            warning = string.Join(" ", new[] { warning, $"Only the first {MaxFolderFiles} matching files were read." }.Where(value => !string.IsNullOrWhiteSpace(value)));
        return new BloodPressureImportPreview(readings, summary, warning, null, folder);
    }

    public static bool FolderFileMatches(string fileName, DateTime lastWrite, string? fileType, DateTime? from, DateTime? to)
    {
        if (!MatchesFileType(fileName, fileType))
            return false;
        if (from is null && to is null)
            return true;

        var named = BloodPressureFileParser.FileNameDate(fileName);
        var day = (named ?? lastWrite).Date;
        if (from is DateTime start && day < start.Date)
            return false;
        if (to is DateTime end && day > end.Date)
            return false;
        return true;
    }

    public async Task<BloodPressureImportPreview> PreviewUploadedFolderAsync(
        BloodPressureImportRequest request,
        string? folderName,
        IReadOnlyList<UploadedFolderFile> files,
        CancellationToken cancellationToken = default,
        IProgress<BloodPressureImportProgress>? progress = null)
    {
        var folder = string.IsNullOrWhiteSpace(folderName) ? "Selected folder" : folderName.Trim();
        var matching = files
            .Where(file => FolderFileMatches(file.Name, file.LastModified, request.FolderFileType, request.FilesFrom, request.FilesTo))
            .OrderBy(file => BloodPressureFileParser.FileNameDate(file.Name) ?? file.LastModified)
            .ThenBy(file => file.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxFolderFiles)
            .ToList();

        if (matching.Count == 0)
        {
            var empty = request.FilesFrom is not null || request.FilesTo is not null
                ? "No files of that type were found in the folder for those dates. Clear the date range to read every matching file."
                : "No files of that type were found in the folder. Choose another file type, or choose the folder again.";
            return new BloodPressureImportPreview([], empty, empty, null, folder);
        }

        return await PreviewMatchedFolderAsync(
            request,
            folder,
            matching.Select(file => (file.Name, file.LastModified, (Func<Task<byte[]>>)(() => Task.FromResult(file.Bytes)))).ToList(),
            matching.Count,
            cancellationToken,
            progress);
    }

    public async Task<BloodPressureImportPreview> PreviewPickedFolderAsync(
        BloodPressureImportRequest request,
        string? folderName,
        IReadOnlyList<PickedFolderFile> files,
        Func<PickedFolderFile, Task<byte[]>> readFile,
        CancellationToken cancellationToken = default,
        IProgress<BloodPressureImportProgress>? progress = null)
    {
        var folder = string.IsNullOrWhiteSpace(folderName) ? "Selected folder" : folderName.Trim();
        var matching = files
            .Where(file => FolderFileMatches(file.Name, FolderFileTime(file.LastModified), request.FolderFileType, request.FilesFrom, request.FilesTo))
            .OrderBy(file => BloodPressureFileParser.FileNameDate(file.Name) ?? FolderFileTime(file.LastModified))
            .ThenBy(file => file.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxFolderFiles)
            .ToList();

        if (matching.Count == 0)
        {
            var empty = request.FilesFrom is not null || request.FilesTo is not null
                ? "No files of that type were found in the folder for those dates. Clear the date range to read every matching file."
                : "No files of that type were found in the folder. Choose another file type, or choose the folder again.";
            return new BloodPressureImportPreview([], empty, empty, null, folder);
        }

        return await PreviewMatchedFolderAsync(
            request,
            folder,
            matching.Select(file => (file.Name, FolderFileTime(file.LastModified), (Func<Task<byte[]>>)(() => readFile(file)))).ToList(),
            matching.Count,
            cancellationToken,
            progress);
    }

    private async Task<BloodPressureImportPreview> PreviewMatchedFolderAsync(
        BloodPressureImportRequest request,
        string folder,
        IReadOnlyList<(string Name, DateTime LastModified, Func<Task<byte[]>> Read)> matching,
        int matchedCount,
        CancellationToken cancellationToken,
        IProgress<BloodPressureImportProgress>? progress)
    {
        var readings = new List<ImportedBloodPressureReading>();
        var warnings = new List<string>();
        var read = 0;
        var index = 0;
        foreach (var file in matching)
        {
            cancellationToken.ThrowIfCancellationRequested();
            index++;
            progress?.Report(new BloodPressureImportProgress(
                index - 1,
                matching.Count,
                $"Reading file {index} of {matching.Count}: {file.Name}"));
            await Task.Yield();
            byte[] bytes;
            try
            {
                bytes = await file.Read();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                warnings.Add($"{file.Name}: That file could not be read.");
                continue;
            }

            if (bytes.Length <= 0 || bytes.Length > MaxBytes)
            {
                warnings.Add($"{file.Name}: Choose a file up to 10 MB.");
                continue;
            }

            var fileRequest = request with
            {
                SourceKind = "computer",
                FileName = file.Name,
                FileLocation = file.Name,
                FileBytes = bytes,
                PastedText = null,
                PastedImageBytes = null
            };
            var preview = await PreviewAsync(fileRequest, cancellationToken);
            if (preview.Readings.Count == 0)
            {
                if (!string.IsNullOrWhiteSpace(preview.Warning))
                    warnings.Add($"{file.Name}: {preview.Warning}");
                continue;
            }

            read++;
            readings.AddRange(preview.Readings);
            if (!string.IsNullOrWhiteSpace(preview.Warning))
                warnings.Add($"{file.Name}: {preview.Warning}");
            progress?.Report(new BloodPressureImportProgress(
                index,
                matching.Count,
                $"Read {index} of {matching.Count} files. Found {readings.Count} readings so far."));
            await Task.Yield();
        }

        readings = readings
            .GroupBy(item => (item.RecordedAt, item.Systolic, item.Diastolic, item.Pulse))
            .Select(group => group.First())
            .OrderBy(item => item.RecordedAt)
            .Take(BloodPressureFileParser.MaxReadings)
            .ToList();

        if (readings.Count == 0)
        {
            var none = warnings.Count > 0
                ? "No readings were found in the matching files. " + warnings[0]
                : "No blood pressure readings were found in the matching files.";
            return new BloodPressureImportPreview([], none, none, null, folder);
        }

        var fileWord = read == 1 ? "file" : "files";
        var readingWord = readings.Count == 1 ? "reading" : "readings";
        var summary = $"Found {readings.Count} {readingWord} in {read} {fileWord}. Review the dates, times, and numbers, then import.";
        var warning = warnings.Count == 0 ? null : string.Join(" ", warnings.Take(3));
        if (matchedCount >= MaxFolderFiles)
            warning = string.Join(" ", new[] { warning, $"Only the first {MaxFolderFiles} matching files were read." }.Where(value => !string.IsNullOrWhiteSpace(value)));
        return new BloodPressureImportPreview(readings, summary, warning, null, folder);
    }

    private static DateTime FolderFileTime(long lastModified) =>
        lastModified > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(lastModified).LocalDateTime
            : DateTime.MinValue;

    public async Task<BloodPressureImportResult> ImportAsync(
        string userId,
        IReadOnlyList<ImportedBloodPressureReading> readings,
        CancellationToken cancellationToken = default,
        string? instruction = null,
        string? sourceNotes = null,
        IProgress<BloodPressureImportProgress>? progress = null)
    {
        var existing = await records.GetBloodPressureAsync(userId, 500);
        var guide = BloodPressureImportGuide.From(instruction, sourceNotes);
        var saved = 0;
        var updated = 0;
        var skipped = 0;

        var batch = readings.Take(BloodPressureFileParser.MaxReadings).ToList();
        var current = 0;
        progress?.Report(new BloodPressureImportProgress(0, batch.Count, $"Importing 0 of {batch.Count} readings…"));
        await Task.Yield();
        foreach (var item in batch)
        {
            cancellationToken.ThrowIfCancellationRequested();
            current++;
            if (item.RecordedAt == default || item.Systolic <= item.Diastolic)
            {
                skipped++;
                progress?.Report(new BloodPressureImportProgress(current, batch.Count, $"Importing {current} of {batch.Count} readings…", saved, updated, skipped));
                await Task.Yield();
                continue;
            }

            var notes = ResolveImportNotes(item.Notes, guide);
            var duplicate = existing.FirstOrDefault(row =>
                row.Systolic == item.Systolic &&
                row.Diastolic == item.Diastolic &&
                row.RecordedAt == item.RecordedAt);
            if (duplicate is not null)
            {
                if (ShouldReplaceNotes(duplicate.Notes, notes, guide))
                {
                    duplicate.Notes = notes;
                    await records.SaveBloodPressureAsync(duplicate);
                    updated++;
                }
                else
                {
                    skipped++;
                }

                progress?.Report(new BloodPressureImportProgress(current, batch.Count, $"Importing {current} of {batch.Count} readings…", saved, updated, skipped));
                await Task.Yield();
                continue;
            }

            var reading = new BloodPressureReading
            {
                UserId = userId,
                Systolic = item.Systolic,
                Diastolic = item.Diastolic,
                Pulse = item.Pulse,
                RecordedAt = item.RecordedAt,
                Notes = notes,
                AllowOutOfRange = item.Systolic is < 60 or > 250
                    || item.Diastolic is < 40 or > 160
                    || item.Pulse is < 30 or > 220
            };
            await records.SaveBloodPressureAsync(reading);
            existing.Add(reading);
            saved++;
            progress?.Report(new BloodPressureImportProgress(current, batch.Count, $"Importing {current} of {batch.Count} readings…", saved, updated, skipped));
            await Task.Yield();
        }

        var changed = saved + updated;
        var message = changed == 0
            ? skipped > 0
                ? "Those readings are already in the chart."
                : "No readings were imported."
            : saved == 0
                ? updated == 1 ? "Updated notes on 1 reading." : $"Updated notes on {updated} readings."
                : skipped == 0 && updated == 0
                    ? saved == 1 ? "Imported 1 reading." : $"Imported {saved} readings."
                    : updated > 0 && saved > 0
                        ? $"Imported {saved} readings and updated notes on {updated}."
                        : updated > 0
                            ? $"Updated notes on {updated} readings. Skipped {skipped} already in the chart."
                            : $"Imported {saved} readings. Skipped {skipped} already in the chart.";
        var finished = "Finished. " + message;
        progress?.Report(new BloodPressureImportProgress(batch.Count, batch.Count, finished, saved, updated, skipped));
        return new BloodPressureImportResult(changed, skipped, finished, updated);
    }

    private static string? ResolveImportNotes(string? itemNotes, BloodPressureImportGuide guide)
    {
        if (guide.LeaveNotesBlank)
            return null;
        if (!string.IsNullOrWhiteSpace(itemNotes))
        {
            var kept = itemNotes.Trim();
            return kept.Length <= 400 ? kept : kept[..400];
        }

        var notes = guide.ResolveNotes(null);
        if (!string.IsNullOrWhiteSpace(notes))
            return notes.Length <= 400 ? notes.Trim() : notes.Trim()[..400];
        if (guide.MentionsEntryNotes)
            return null;
        return "Imported from file";
    }

    private static bool ShouldReplaceNotes(string? existingNotes, string? incomingNotes, BloodPressureImportGuide guide)
    {
        if (string.IsNullOrWhiteSpace(existingNotes))
            return !string.IsNullOrWhiteSpace(incomingNotes);

        var existing = existingNotes.Trim();
        if (existing.Equals("Imported from file", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(incomingNotes))
                return !incomingNotes.Trim().Equals("Imported from file", StringComparison.OrdinalIgnoreCase);
            return guide.MentionsEntryNotes || guide.LeaveNotesBlank;
        }

        if (string.IsNullOrWhiteSpace(incomingNotes) || existing.Equals(incomingNotes.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;

        var incoming = incomingNotes.Trim();
        var existingCore = existing.TrimEnd('.', '!', '?');
        if (incoming.Contains(existingCore, StringComparison.OrdinalIgnoreCase)
            && incoming.Length > existing.Length)
            return true;

        return NotesSwallowedInstruction(existing, incoming, guide);
    }

    private static bool NotesSwallowedInstruction(string existing, string incoming, BloodPressureImportGuide guide)
    {
        if (existing.Length <= incoming.Length)
            return false;

        var lead = existing.Split('.', 2)[0].Trim();
        if (lead.Length < 2 || !incoming.StartsWith(lead, StringComparison.OrdinalIgnoreCase))
            return false;

        foreach (var sentence in Regex.Split(guide.Combined, @"(?<=[\.!?])\s+"))
        {
            var fragment = sentence.Trim().TrimEnd('.', '!', '?');
            if (fragment.Length < 18)
                continue;
            if (existing.Contains(fragment, StringComparison.OrdinalIgnoreCase)
                && !incoming.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private async Task<LoadedContent> LoadContentAsync(
        BloodPressureImportRequest request,
        CancellationToken cancellationToken)
    {
        if (request.FileBytes is { Length: > 0 } bytes)
        {
            if (bytes.Length > MaxBytes)
                return LoadedContent.Fail("That file is larger than 10 MB. Choose a smaller file.");
            return await ReadBytesAsync(bytes, request.FileName, request.ContentType, request.FileLocation ?? request.FileName, cancellationToken);
        }

        if (request.PastedImageBytes is { Length: > 0 } pastedImage)
        {
            if (pastedImage.Length > MaxBytes)
                return LoadedContent.Fail("That screenshot is larger than 10 MB. Paste a smaller picture.");
            return await ReadBytesAsync(
                pastedImage,
                request.FileName ?? "screenshot.png",
                request.PastedImageType ?? "image/png",
                request.FileLocation ?? "Pasted screenshot",
                cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(request.PastedText))
        {
            return new LoadedContent(
                request.PastedText,
                request.FileName ?? "pasted-readings.txt",
                request.FileLocation ?? "Pasted text",
                "text/plain",
                false,
                null);
        }

        var location = CombineLocation(request.FileLocation, request.FileName);
        if (LooksLikeUrl(location))
            return await DownloadAsync(location!, request.FileName, cancellationToken);

        if (LooksLikeLocalPath(location) || LooksLikeLocalPath(request.FileLocation))
            return await Task.Run(() => ReadLocalFile(location ?? request.FileLocation, request.FileName), cancellationToken);

        if (!string.IsNullOrWhiteSpace(request.SourceNotes) || !string.IsNullOrWhiteSpace(request.Instruction))
        {
            return LoadedContent.Fail(
                "Choose a file, type the file location, paste a cloud or web link, or paste a screenshot. The note about where the file lives helps the assistant after the file is loaded.");
        }

        return LoadedContent.Fail("Choose a file, type its location, paste a link, or paste a screenshot to continue.");
    }

    private bool LooksLikeFolderRequest(BloodPressureImportRequest request)
    {
        if (request.FileBytes is { Length: > 0 } || request.PastedImageBytes is { Length: > 0 } || !string.IsNullOrWhiteSpace(request.PastedText))
            return false;
        if (string.Equals(request.SourceKind, "folder", StringComparison.OrdinalIgnoreCase))
            return true;

        var expanded = ResolveExpandedPath(request.FileLocation);
        if (string.IsNullOrWhiteSpace(expanded))
            return false;

        try
        {
            var full = Path.GetFullPath(expanded);
            if (File.Exists(full) || !Directory.Exists(full))
                return false;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(request.FileName) || LooksLikeTypeFilter(request.FileName);
    }

    private static bool LooksLikeTypeFilter(string? value)
    {
        var text = (value ?? "").Trim().TrimStart('.').ToLowerInvariant();
        return text is "png" or "jpg" or "jpeg" or "pdf" or "csv" or "excel" or "xls" or "xlsx" or "image" or "images" or "all" or "word" or "doc" or "docx" or "txt";
    }

    private static bool NeedsFolderPicker(string? location)
    {
        if (OperatingSystem.IsWindows())
            return false;

        var value = (location ?? "").Trim().Trim('"');
        return value.Length >= 3
            && char.IsLetter(value[0])
            && value[1] == ':'
            && (value[2] == '\\' || value[2] == '/');
    }

    private string? ResolveFolderPath(string? location)
    {
        var expanded = ResolveExpandedPath(location);
        if (string.IsNullOrWhiteSpace(expanded))
            return null;

        try
        {
            var full = Path.GetFullPath(expanded);
            if (Directory.Exists(full))
                return full;
            if (File.Exists(full))
                return Path.GetDirectoryName(full);
            return full;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static List<string> ListFolderFiles(string folder, string? fileType, DateTime? from, DateTime? to)
    {
        var files = Directory.EnumerateFiles(folder)
            .Where(path => MatchesFileType(path, fileType))
            .Where(path => MatchesFileDate(path, from, to))
            .OrderBy(path => BloodPressureFileParser.FileNameDate(path) ?? File.GetLastWriteTime(path))
            .ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
            .Take(MaxFolderFiles)
            .ToList();
        return files;
    }

    private static bool MatchesFileType(string path, string? fileType)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var type = (fileType ?? "all").Trim().TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(type) || type is "all" or "any")
            return SupportedFolderExtensions.Contains(ext);

        return type switch
        {
            "png" => ext is ".png",
            "jpg" or "jpeg" => ext is ".jpg" or ".jpeg",
            "image" or "images" or "picture" or "pictures" => ImageFolderExtensions.Contains(ext),
            "pdf" => ext is ".pdf",
            "excel" or "xls" or "xlsx" or "xlsm" => ext is ".xls" or ".xlsx" or ".xlsm",
            "csv" or "txt" or "text" => ext is ".csv" or ".tsv" or ".txt" or ".json" or ".xml" or ".log",
            "word" or "doc" or "docx" => ext is ".doc" or ".docx",
            _ => ext == "." + type || SupportedFolderExtensions.Contains(ext) && type == "all"
        };
    }

    private static bool MatchesFileDate(string path, DateTime? from, DateTime? to)
    {
        if (from is null && to is null)
            return true;

        var named = BloodPressureFileParser.FileNameDate(path);
        var day = (named ?? File.GetLastWriteTime(path)).Date;
        if (from is DateTime start && day < start.Date)
            return false;
        if (to is DateTime end && day > end.Date)
            return false;
        return true;
    }

    private static readonly HashSet<string> ImageFolderExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".tif", ".tiff"
    };

    private static readonly HashSet<string> SupportedFolderExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".csv", ".tsv", ".txt", ".json", ".xml", ".log", ".md", ".html", ".htm", ".rtf",
        ".pdf", ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".tif", ".tiff",
        ".xls", ".xlsx", ".xlsm", ".doc", ".docx"
    };

    private LoadedContent ReadLocalFile(string? location, string? fileName)
    {
        var path = ResolveLocalPath(location, fileName);
        if (path is null)
            return LoadedContent.Fail("Type the full file location, including the file name, or use Browse.");

        if (IsBlockedPath(path))
            return LoadedContent.Fail("That location cannot be opened. Choose a readings file, screenshot, PDF, or spreadsheet.");

        if (!File.Exists(path))
            return LoadedContent.Fail("No file was found at that location. Check the path, or use Browse.");

        var info = new FileInfo(path);
        if (info.Length <= 0 || info.Length > MaxBytes)
            return LoadedContent.Fail("That file is larger than 10 MB. Choose a smaller file.");

        try
        {
            var bytes = File.ReadAllBytes(path);
            return FromBytes(bytes, Path.GetFileName(path), null, path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Blood pressure local file read failed.");
            return LoadedContent.Fail("That file could not be opened from the location. Check permission, or use Browse.");
        }
    }

    private static string? CombineLocation(string? location, string? fileName)
    {
        var path = location?.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(path))
            return fileName;
        if (!string.IsNullOrWhiteSpace(fileName) && DirectoryLooksLikeFolder(path))
            return Path.Combine(path, fileName);
        return path;
    }

    private static bool DirectoryLooksLikeFolder(string path)
    {
        try
        {
            return Directory.Exists(ResolveExpandedPath(path) ?? path);
        }
        catch
        {
            return path.EndsWith('\\') || path.EndsWith('/');
        }
    }

    private static string? ResolveLocalPath(string? location, string? fileName)
    {
        var combined = CombineLocation(location, fileName);
        var expanded = ResolveExpandedPath(combined);
        if (string.IsNullOrWhiteSpace(expanded))
            return null;

        try
        {
            var full = Path.GetFullPath(expanded);
            if (Directory.Exists(full) && !string.IsNullOrWhiteSpace(fileName))
                full = Path.GetFullPath(Path.Combine(full, fileName));
            return full;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static string? ResolveExpandedPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        var value = path.Trim().Trim('"');
        if (value.StartsWith("file:", StringComparison.OrdinalIgnoreCase) &&
            Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            uri.IsFile)
            value = uri.LocalPath;

        if (value.StartsWith("~/") || value.StartsWith("~\\"))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            value = Path.Combine(home, value[2..]);
        }

        return Environment.ExpandEnvironmentVariables(value);
    }

    private bool IsBlockedPath(string fullPath)
    {
        var name = Path.GetFileName(fullPath);
        if (name.Equals("appsettings.json", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("appsettings.Development.json", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".db", StringComparison.OrdinalIgnoreCase) ||
            name.Equals(".env", StringComparison.OrdinalIgnoreCase))
            return true;

        var normalized = fullPath.Replace('/', '\\');
        string[] blocked =
        [
            @"\Windows\",
            @"\Program Files",
            @"/etc/",
            @"/proc/",
            @"/sys/",
            @"\keys\",
            Path.Combine(webHost.ContentRootPath, "Data")
        ];
        return blocked.Any(item => normalized.Contains(item, StringComparison.OrdinalIgnoreCase) ||
                                   fullPath.Contains(item, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<LoadedContent> DownloadAsync(string url, string? fileName, CancellationToken cancellationToken)
    {
        if (!TryBuildDownloadUri(url, out var uri, out var error))
            return LoadedContent.Fail(error ?? "That link could not be used.");

        try
        {
            var client = httpFactory.CreateClient("BloodPressureImport");
            using var response = await FollowAsync(client, uri, cancellationToken);
            if (!response.IsSuccessStatusCode)
                return LoadedContent.Fail($"The file link returned {(int)response.StatusCode}. Check that the link is shared and try again.");

            var bytes = await ReadLimitedAsync(response.Content, cancellationToken);
            if (bytes is null)
                return LoadedContent.Fail("That file is larger than 10 MB. Choose a smaller file.");

            var name = fileName
                ?? FileNameFrom(response, uri)
                ?? "cloud-blood-pressure.csv";
            var type = response.Content.Headers.ContentType?.MediaType;
            return await ReadBytesAsync(bytes, name, type, url, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Blood pressure file download failed.");
            return LoadedContent.Fail("The file could not be downloaded from that link. Check sharing, or download it and use Browse.");
        }
    }

    private async Task<HttpResponseMessage> FollowAsync(HttpClient client, Uri uri, CancellationToken cancellationToken)
    {
        var current = uri;
        for (var hop = 0; hop < 5; hop++)
        {
            if (!await IsAllowedUriAsync(current, cancellationToken))
                throw new InvalidOperationException("That link is not allowed.");

            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));
            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is Uri next)
            {
                current = next.IsAbsoluteUri ? next : new Uri(current, next);
                response.Dispose();
                continue;
            }

            return response;
        }

        throw new InvalidOperationException("The file link redirected too many times.");
    }

    private async Task<bool> IsAllowedUriAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return false;
        if (uri.IsLoopback)
            return environment.IsDevelopment();

        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(uri.DnsSafeHost, cancellationToken);
        }
        catch (SocketException)
        {
            return false;
        }

        return addresses.Length > 0 && addresses.All(IsPublicAddress);
    }

    private static bool IsPublicAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address) || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal)
            return false;
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return bytes[0] != 0
                && bytes[0] != 10
                && bytes[0] != 127
                && !(bytes[0] == 169 && bytes[1] == 254)
                && !(bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                && !(bytes[0] == 192 && bytes[1] == 168)
                && !(bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127);
        }

        return true;
    }

    private Task<LoadedContent> ReadBytesAsync(
        byte[] bytes,
        string? fileName,
        string? contentType,
        string? location,
        CancellationToken cancellationToken) =>
        Task.Run(() => FromBytes(bytes, fileName, contentType, location), cancellationToken);

    private LoadedContent FromBytes(byte[] bytes, string? fileName, string? contentType, string? location)
    {
        var extracted = BloodPressureFileExtractor.Extract(bytes, fileName, contentType, webHost.ContentRootPath);
        if (extracted.Error is not null)
            return LoadedContent.Fail(extracted.Error);

        return new LoadedContent(
            extracted.Text,
            extracted.FileName ?? fileName,
            location,
            extracted.ContentType ?? contentType,
            extracted.IsImage,
            null)
        {
            Images = extracted.Images
        };
    }

    private async Task<List<ImportedBloodPressureReading>> AskAssistantAsync(
        BloodPressureImportRequest request,
        LoadedContent loaded,
        CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var groqKey = FirstNonEmpty(settings.GroqApiKey, configuration["GROQ_API_KEY"]);
        var openAiKey = FirstNonEmpty(settings.OpenAiApiKey, configuration["OPENAI_API_KEY"]);
        var geminiKey = FirstNonEmpty(settings.GeminiApiKey, configuration["GEMINI_API_KEY"]);
        var prompt = BuildPrompt(request, loaded);

        try
        {
            if (!string.IsNullOrWhiteSpace(geminiKey))
            {
                var gemini = await CompleteGeminiAsync(geminiKey, settings.GeminiModel, prompt, loaded, cancellationToken);
                if (gemini.Count > 0) return gemini;
            }

            if (!string.IsNullOrWhiteSpace(openAiKey))
            {
                var openAi = await CompleteOpenAiAsync(
                    "https://api.openai.com/v1/chat/completions", openAiKey, settings.OpenAiModel, prompt, loaded, cancellationToken);
                if (openAi.Count > 0) return openAi;
            }

            if (!string.IsNullOrWhiteSpace(groqKey) && loaded.Images.Count == 0)
            {
                var groq = await CompleteOpenAiAsync(
                    "https://api.groq.com/openai/v1/chat/completions", groqKey, settings.GroqModel, prompt, loaded, cancellationToken);
                if (groq.Count > 0) return groq;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Blood pressure import assistant failed.");
        }

        return [];
    }

    private async Task<List<ImportedBloodPressureReading>> CompleteGeminiAsync(
        string apiKey,
        string model,
        string prompt,
        LoadedContent loaded,
        CancellationToken cancellationToken)
    {
        var client = httpFactory.CreateClient("ResourceSearch");
        var endpoint =
            $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent?key={Uri.EscapeDataString(apiKey)}";

        var parts = new List<object> { new { text = prompt } };
        foreach (var image in loaded.Images.Take(4))
        {
            parts.Add(new
            {
                inline_data = new
                {
                    mime_type = image.ContentType,
                    data = Convert.ToBase64String(image.Bytes)
                }
            });
        }

        var body = new
        {
            contents = new[] { new { parts } },
            generationConfig = new { temperature = 0.1, responseMimeType = "application/json" }
        };

        using var response = await client.PostAsJsonAsync(endpoint, body, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Gemini import assist returned {Status}", (int)response.StatusCode);
            return [];
        }

        using var doc = JsonDocument.Parse(text);
        var content = doc.RootElement
            .GetProperty("candidates")[0]
            .GetProperty("content")
            .GetProperty("parts")[0]
            .GetProperty("text")
            .GetString();
        return ParseAssistantJson(content);
    }

    private async Task<List<ImportedBloodPressureReading>> CompleteOpenAiAsync(
        string endpoint,
        string apiKey,
        string model,
        string prompt,
        LoadedContent loaded,
        CancellationToken cancellationToken)
    {
        var client = httpFactory.CreateClient("ResourceSearch");
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        object userContent = prompt;
        if (loaded.Images.Count > 0)
        {
            var parts = new List<object> { new { type = "text", text = prompt } };
            foreach (var image in loaded.Images.Take(4))
            {
                parts.Add(new
                {
                    type = "image_url",
                    image_url = new { url = $"data:{image.ContentType};base64,{Convert.ToBase64String(image.Bytes)}" }
                });
            }

            userContent = parts;
        }

        var body = new
        {
            model,
            temperature = 0.1,
            response_format = new { type = "json_object" },
            messages = new object[]
            {
                new { role = "system", content = "Extract blood pressure readings. Reply with JSON only." },
                new { role = "user", content = userContent }
            }
        };
        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            return [];

        using var doc = JsonDocument.Parse(text);
        var content = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
        return ParseAssistantJson(content);
    }

    private static List<ImportedBloodPressureReading> ParseAssistantJson(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
            return [];

        var json = content.Trim();
        if (json.StartsWith("```"))
        {
            var start = json.IndexOf('\n');
            var end = json.LastIndexOf("```", StringComparison.Ordinal);
            if (start >= 0 && end > start)
                json = json[(start + 1)..end].Trim();
        }

        return BloodPressureFileParser.Analyze(json).Readings.ToList();
    }

    private static List<ImportedBloodPressureReading> ApplyInstructionNotes(
        IEnumerable<ImportedBloodPressureReading> readings,
        BloodPressureImportRequest request)
    {
        var guide = BloodPressureImportGuide.From(request.Instruction, request.SourceNotes);
        return readings
            .Select(item =>
            {
                if (guide.LeaveNotesBlank)
                    return item.Notes is null ? item : item with { Notes = null };
                if (!string.IsNullOrWhiteSpace(item.Notes) && NotesMatchInstruction(item.Notes, guide))
                    return item;
                var notes = guide.ResolveNotes(item.Notes);
                return string.Equals(notes, item.Notes, StringComparison.Ordinal) ? item : item with { Notes = notes };
            })
            .ToList();
    }

    private static bool NotesMatchInstruction(string notes, BloodPressureImportGuide guide)
    {
        if (string.IsNullOrWhiteSpace(guide.StatedNotes))
            return true;

        var lead = Regex.Replace(guide.StatedNotes, @"[<\[\{][^>\]\}]+[>\]\}]", " ");
        lead = Regex.Replace(lead, @"\s+", " ").Trim().Trim(':', '-', ' ');
        if (lead.Length < 2)
            return true;
        if (!notes.StartsWith(lead, StringComparison.OrdinalIgnoreCase))
            return false;
        if (!guide.StatedNotes.Contains('<') && !guide.StatedNotes.Contains('[') && !guide.StatedNotes.Contains('{'))
            return true;

        var remainder = notes[lead.Length..].Trim(' ', ':', '-', '.');
        return remainder.Length >= 2;
    }

    private static string BuildPrompt(BloodPressureImportRequest request, LoadedContent loaded)
    {
        var clip = loaded.Text.Length > 12000 ? loaded.Text[..12000] : loaded.Text;
        return
            "Extract every blood pressure reading from this file. This is medical information, so accuracy matters more than filling gaps. " +
            "Follow the user's instruction and notes exactly, including column names, date format, skip rules, any date or time they provided, and what should be written in each reading's Notes field. " +
            "Return JSON: {\"readings\":[{\"systolic\":120,\"diastolic\":80,\"pulse\":72,\"recordedAt\":\"2026-12-01T08:15:00\",\"notes\":\"\"}]}. " +
            "Use the date and time printed in the file, or the date and time given in the instruction. " +
            "Never use the current upload date or time as the reading date or time. " +
            "If the instruction says what the Notes field should contain or start with, use only that start-with text, including placeholders such as Submitted by. Later instruction sentences are parsing guidance and must not be copied into Notes. If comments are also taken from the file, put the start-with text first and start the comment as a new sentence with a capital first letter. " +
            "If a reading has no date and the instruction does not give one, omit that reading. " +
            "Do not invent systolic, diastolic, pulse, dates, or notes. If a value is missing, omit that reading.\n" +
            $"Instruction from the user: {request.Instruction}\n" +
            $"Notes about where the file came from: {request.SourceNotes}\n" +
            $"File name: {loaded.FileName}\n" +
            $"File location: {loaded.Location}\n" +
            $"Source: {request.SourceKind}\n\n" +
            clip;
    }

    private static bool NeedsAssistant(
        BloodPressureImportRequest request,
        BloodPressureParseResult parsed,
        LoadedContent loaded) =>
        parsed.Readings.Count == 0 &&
        (parsed.SkippedMissingDate > 0
         || loaded.IsImage
         || loaded.Images.Count > 0
         || !string.IsNullOrWhiteSpace(request.Instruction)
         || !string.IsNullOrWhiteSpace(request.SourceNotes)
         || string.IsNullOrWhiteSpace(loaded.Text));

    private static List<ImportedBloodPressureReading> KeepAccurate(
        IEnumerable<ImportedBloodPressureReading> readings,
        BloodPressureImportRequest request)
    {
        var guide = BloodPressureImportGuide.From(request.Instruction, request.SourceNotes);
        return readings
            .Where(item => item.RecordedAt != default && item.Systolic > item.Diastolic && guide.Allows(item.RecordedAt))
            .ToList();
    }

    private static string? MissingDateWarning(BloodPressureParseResult parsed)
    {
        if (parsed.SkippedMissingDate <= 0)
            return parsed.SkippedByGuide > 0
                ? "Some readings were left out because they did not match the instruction."
                : null;

        return parsed.SkippedMissingDate == 1
            ? "1 reading was left out because the date and time were missing. Add the date and time in the instruction, or use a file that includes them. The upload time is never used as the reading time."
            : $"{parsed.SkippedMissingDate} readings were left out because the date and time were missing. Add the date and time in the instruction, or use a file that includes them. The upload time is never used as the reading time.";
    }

    private static bool TryBuildDownloadUri(string url, out Uri uri, out string? error)
    {
        error = null;
        uri = null!;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var parsed))
        {
            error = "Enter a full link that starts with https://.";
            return false;
        }

        uri = RewriteCloudLink(parsed);
        return true;
    }

    private static Uri RewriteCloudLink(Uri uri)
    {
        var host = uri.Host.ToLowerInvariant();
        var text = uri.ToString();

        if (host.Contains("drive.google.com") || host.Contains("docs.google.com"))
        {
            var id = GoogleId(text);
            if (id is not null)
            {
                if (host.Contains("docs.google.com") && text.Contains("/spreadsheets/", StringComparison.OrdinalIgnoreCase))
                    return new Uri($"https://docs.google.com/spreadsheets/d/{id}/export?format=csv");
                return new Uri($"https://drive.google.com/uc?export=download&id={id}");
            }
        }

        if (host.Contains("dropbox.com"))
        {
            var builder = new UriBuilder(uri) { Query = ReplaceQuery(uri.Query, "dl", "1") };
            return builder.Uri;
        }

        return uri;
    }

    private static string? GoogleId(string text)
    {
        var marker = "/d/";
        var start = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            var idMarker = "id=";
            start = text.IndexOf(idMarker, StringComparison.OrdinalIgnoreCase);
            if (start < 0) return null;
            start += idMarker.Length;
        }
        else
        {
            start += marker.Length;
        }

        var end = start;
        while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] is '-' or '_'))
            end++;
        return end > start ? text[start..end] : null;
    }

    private static string ReplaceQuery(string query, string key, string value)
    {
        var trimmed = query.TrimStart('?');
        var parts = trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(part => !part.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
            .ToList();
        parts.Add($"{key}={value}");
        return string.Join('&', parts);
    }

    private static string? FileNameFrom(HttpResponseMessage response, Uri uri)
    {
        var header = response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName;
        if (!string.IsNullOrWhiteSpace(header))
            return header.Trim('"');
        var last = uri.Segments.LastOrDefault()?.Trim('/');
        return string.IsNullOrWhiteSpace(last) ? null : last;
    }

    private static async Task<byte[]?> ReadLimitedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken);
            if (read == 0) break;
            if (memory.Length + read > MaxBytes)
                return null;
            memory.Write(buffer, 0, read);
        }

        return memory.ToArray();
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

    private static bool LooksLikeUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static bool LooksLikeLocalPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;
        return value.Contains('\\')
            || value.StartsWith('/')
            || value.Contains(":\\")
            || value.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("~/")
            || value.StartsWith("~\\")
            || value.Contains('%');
    }

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    private sealed class LoadedContent
    {
        public LoadedContent(string text, string? fileName, string? location, string? contentType, bool isImage, string? error)
        {
            Text = text;
            FileName = fileName;
            Location = location;
            ContentType = contentType;
            IsImage = isImage;
            Error = error;
        }

        public string Text { get; }
        public string? FileName { get; }
        public string? Location { get; }
        public string? ContentType { get; }
        public bool IsImage { get; }
        public string? Error { get; }
        public IReadOnlyList<VisionImage> Images { get; init; } = [];

        public static LoadedContent Fail(string error) => new("", null, null, null, false, error);
    }
}
