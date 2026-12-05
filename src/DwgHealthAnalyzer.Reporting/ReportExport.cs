using DwgHealthAnalyzer.Core;

namespace DwgHealthAnalyzer.Reporting;

public enum ReportFormat { Html, Json }

public static class ReportExport
{
    public static bool IsOfficialLink(string url) => RecommendationCatalog.All.Any(entry =>
        entry.Commands.Any(command => command.SourceUrl == url) || entry.ReferenceUrls.Contains(url, StringComparer.Ordinal));

    public static string? SavedPath(XrefFact xref, bool includeAbsolutePaths) =>
        includeAbsolutePaths || (xref.PathKind == "relative" && xref.SavedPath is { } path &&
            !Path.IsPathRooted(path) && !path.Contains(':')) ? xref.SavedPath : null;

    public static async Task SaveNewAsync(string destination, ReportFormat format, AnalysisResult report,
        bool includeAbsolutePaths = false, CancellationToken cancellationToken = default)
    {
        string extension = format switch { ReportFormat.Html => ".html", ReportFormat.Json => ".json",
            _ => throw new ArgumentOutOfRangeException(nameof(format)) };
        string fullPath = Path.GetFullPath(destination);
        string root = Path.GetPathRoot(fullPath) ?? "";
        if (!Path.GetExtension(fullPath).Equals(extension, StringComparison.OrdinalIgnoreCase) ||
            fullPath.AsSpan(root.Length).Contains(':') ||
            fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) || fullPath.StartsWith(@"\\.\", StringComparison.Ordinal))
            throw new ArgumentException($"Допустимо расширение {extension}.", nameof(destination));

        string directory = Path.GetDirectoryName(fullPath)!;
        string temporary = Path.Combine(directory, $".dwg-health-{Guid.NewGuid():N}.tmp");
        bool temporaryCreated = false;
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                8192, FileOptions.Asynchronous))
            {
                temporaryCreated = true;
                if (format == ReportFormat.Html)
                    await HtmlReport.WriteAsync(stream, report, includeAbsolutePaths, cancellationToken).ConfigureAwait(false);
                else
                    await JsonReport.WriteAsync(stream, report, cancellationToken, includeAbsolutePaths).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            // The final operation is atomic and never replaces an existing name, including aliases and hard links.
            File.Move(temporary, fullPath, overwrite: false);
            temporaryCreated = false;
        }
        finally
        {
            if (temporaryCreated)
                File.Delete(temporary);
        }
    }
}
