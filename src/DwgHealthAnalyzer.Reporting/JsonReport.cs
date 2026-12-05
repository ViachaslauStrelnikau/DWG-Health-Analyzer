using System.Text.Json;
using DwgHealthAnalyzer.Core;

namespace DwgHealthAnalyzer.Reporting;

public static class JsonReport
{
    public static Task WriteAsync(Stream destination, AnalysisResult result, CancellationToken cancellationToken = default,
        bool includeAbsolutePaths = false)
    {
        if (!includeAbsolutePaths)
            result = result with { Xrefs = result.Xrefs.Select(xref =>
                xref with { SavedPath = ReportExport.SavedPath(xref, includeAbsolutePaths) }).ToArray() };
        return JsonSerializer.SerializeAsync(destination, result, AnalysisProtocol.Json, cancellationToken);
    }
}
