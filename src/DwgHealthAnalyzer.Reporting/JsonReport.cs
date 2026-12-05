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
                xref.PathKind == "relative" ? xref : xref with { SavedPath = null }).ToArray() };
        return JsonSerializer.SerializeAsync(destination, result, AnalysisProtocol.Json, cancellationToken);
    }
}
